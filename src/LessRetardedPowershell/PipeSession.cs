using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LessRetardedPowershell;

/// <summary>
/// Pipe-mode shell session: spawns pwsh.exe (or powershell.exe) with
/// stdin/stdout/stderr redirected through anonymous pipes instead of a
/// ConPTY. No pseudoconsole is created at all, so the Windows 11 26H2
/// ConPTY/conhost regression that kills every ConPTY child on this PC
/// (zero bytes, 0xC0000005, proven with the inbox host, the bundled
/// 1.25.x host, and WezTerm's exact 1.22.x host) cannot bite.
///
/// Tradeoffs, stated plainly:
/// - No real console: programs that demand one (full-screen TUIs,
///   hidden-input password prompts, anything calling console APIs
///   directly) cannot run. pwsh itself and normal commands work.
/// - No PSReadLine: the shell cannot echo or edit the input line,
///   so TerminalControl does its own line editing (local echo,
///   history; completion is NOT available).
/// - No shell prompt: with stdin redirected pwsh prints no prompt,
///   so TerminalControl prints its own prompt (or renders the prompt
///   the shell's prompt function emits, when it emits one).
/// - Break (Ctrl+Shift+C) is GenerateConsoleCtrlEvent against a
///   hidden console the child is given at spawn (CREATE_NEW_CONSOLE
///   + SW_HIDE, so no window ever shows). If that fails, the
///   fallback is kill-and-respawn, which loses shell state
///   (variables, history, cwd) — the caller says so on screen.
///
/// The public surface mirrors ConPtySession (Start / OutputStream /
/// Write / WriteText / Resize / GetExitCode / Dispose) so the
/// terminal control can swap sessions without other changes.
/// Generation increments on every Start (including a respawn after
/// a failed break), so a reader can tell a respawn from a real exit.
/// </summary>
internal sealed class PipeSession : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public bool InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2;
        public IntPtr Reserved3;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    private const int HandleFlagInherit = 0x00000001;
    private const int StartfUseShowWindow = 0x00000001;
    private const int StartfUseStdHandles = 0x00000100;
    private const short SwHide = 0;
    private const int CreateNewConsole = 0x00000010;
    private const int CreateUnicodeEnvironment = 0x00000400;
    private const uint CtrlCEvent = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(
        out IntPtr hReadPipe,
        out IntPtr hWritePipe,
        ref SecurityAttributes lpPipeAttributes,
        int nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(IntPtr hObject, int dwMask, int dwFlags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(
        string? lpApplicationName,
        string lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        int dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref StartupInfo lpStartupInfo,
        out ProcessInformation lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out int lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

    /// <summary>What serves the shell: pipes, never a pseudoconsole.</summary>
    public static string SessionKind =>
        "pipe (anonymous pipes, hidden console for Ctrl-C)";

    private IntPtr _processHandle = IntPtr.Zero;
    private int _processId;
    private FileStream? _inputStream;
    private FileStream? _outputStream;
    private string _commandLine = string.Empty;
    private short _cols;
    private short _rows;
    private bool _disposed;

    public bool IsRunning { get; private set; }

    public Stream OutputStream => _outputStream!;

    /// <summary>Increments on every Start, including a respawn.</summary>
    public int Generation { get; private set; }

    public int ProcessId => _processId;

    public void Start(string commandLine, short cols, short rows)
    {
        _commandLine = commandLine;
        _cols = cols;
        _rows = rows;
        Generation++;

        var sa = new SecurityAttributes
        {
            Length = Marshal.SizeOf<SecurityAttributes>(),
            SecurityDescriptor = IntPtr.Zero,
            InheritHandle = true
        };

        if (!CreatePipe(out IntPtr inputRead, out IntPtr inputWrite, ref sa, 0))
            throw new InvalidOperationException("CreatePipe (input) failed: " + Marshal.GetLastWin32Error());
        if (!CreatePipe(out IntPtr outputRead, out IntPtr outputWrite, ref sa, 0))
        {
            CloseHandle(inputRead);
            CloseHandle(inputWrite);
            throw new InvalidOperationException("CreatePipe (output) failed: " + Marshal.GetLastWin32Error());
        }

        // Our ends of the pipes must not be inherited by the child.
        SetHandleInformation(inputWrite, HandleFlagInherit, 0);
        SetHandleInformation(outputRead, HandleFlagInherit, 0);

        var startup = new StartupInfo();
        startup.cb = Marshal.SizeOf<StartupInfo>();
        startup.Flags = StartfUseShowWindow | StartfUseStdHandles;
        startup.ShowWindow = SwHide;
        startup.StdInput = inputRead;
        // stdout AND stderr go to the same pipe: the reader sees one
        // merged stream, so error records are visible, not lost.
        startup.StdOutput = outputWrite;
        startup.StdError = outputWrite;

        // CREATE_NEW_CONSOLE gives the child its own console (hidden
        // by SW_HIDE, so no window ever shows) purely so Break can
        // deliver a real Ctrl-C event to it. The std handles are
        // pipes, so the shell reads from stdin and writes to the
        // pipe, never to that console.
        bool ok = CreateProcess(
            null,
            commandLine,
            IntPtr.Zero,
            IntPtr.Zero,
            true,
            CreateNewConsole | CreateUnicodeEnvironment,
            IntPtr.Zero,
            null,
            ref startup,
            out ProcessInformation pi);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            CloseHandle(inputRead);
            CloseHandle(inputWrite);
            CloseHandle(outputRead);
            CloseHandle(outputWrite);
            throw new InvalidOperationException("CreateProcess failed: " + err);
        }

        _processHandle = pi.Process;
        _processId = pi.ProcessId;
        CloseHandle(pi.Thread);

        _inputStream = new FileStream(new SafeFileHandle(inputWrite, ownsHandle: true), FileAccess.Write);
        _outputStream = new FileStream(new SafeFileHandle(outputRead, ownsHandle: true), FileAccess.Read);

        // The child owns the other pipe ends now.
        CloseHandle(inputRead);
        CloseHandle(outputWrite);

        IsRunning = true;
    }

    public void Write(byte[] bytes)
    {
        if (!IsRunning || _inputStream == null)
            return;
        try
        {
            _inputStream.Write(bytes, 0, bytes.Length);
            _inputStream.Flush();
        }
        catch
        {
            // The child may have exited; the reader thread reports that.
        }
    }

    public void WriteText(string text)
    {
        Write(Encoding.UTF8.GetBytes(text));
    }

    public void Resize(short cols, short rows)
    {
        // Pipes have no dimensions. The numbers are recorded only so
        // a respawn after a failed break restarts at the same size.
        _cols = cols;
        _rows = rows;
    }

    public int GetExitCode()
    {
        if (_processHandle == IntPtr.Zero)
            return -1;
        if (GetExitCodeProcess(_processHandle, out int code))
            return code;
        return -1;
    }

    /// <summary>
    /// Interrupt the running command. First choice: a real Ctrl-C
    /// event to the child's hidden console, which keeps the session
    /// alive (the shell stops the command and returns to the prompt).
    /// Fallback: kill the shell outright. The session is then dead
    /// and the caller must respawn it (variables, history, and cwd
    /// are lost) — that cost is the caller's to report on screen.
    /// </summary>
    public PipeBreakResult Break()
    {
        if (!IsRunning || _processHandle == IntPtr.Zero)
            return PipeBreakResult.Failed;

        bool attached = false;
        try
        {
            attached = AttachConsole(_processId);
        }
        catch
        {
            attached = false;
        }
        if (attached)
        {
            try
            {
                if (GenerateConsoleCtrlEvent(CtrlCEvent, 0))
                    return PipeBreakResult.CtrlCEventSent;
            }
            catch
            {
            }
            finally
            {
                try { FreeConsole(); } catch { }
            }
        }

        try
        {
            TerminateProcess(_processHandle, 1);
        }
        catch
        {
        }
        TeardownProcess();
        return PipeBreakResult.Killed;
    }

    /// <summary>Restart the shell after a break that killed it.</summary>
    public void Respawn()
    {
        TeardownProcess();
        Start(_commandLine, _cols, _rows);
    }

    private void TeardownProcess()
    {
        IsRunning = false;
        try { _inputStream?.Dispose(); } catch { }
        try { _outputStream?.Dispose(); } catch { }
        _inputStream = null;
        _outputStream = null;
        if (_processHandle != IntPtr.Zero)
        {
            CloseHandle(_processHandle);
            _processHandle = IntPtr.Zero;
        }
        _processId = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // Closing stdin does not reliably end pwsh, so kill the child
        // outright: a closed tab must not leave a shell behind.
        if (_processHandle != IntPtr.Zero)
        {
            try
            {
                if (GetExitCodeProcess(_processHandle, out int code) && code == 259)
                    TerminateProcess(_processHandle, 1);
            }
            catch
            {
            }
        }
        TeardownProcess();
    }
}

/// <summary>Outcome of PipeSession.Break().</summary>
internal enum PipeBreakResult
{
    /// <summary>A real Ctrl-C event was delivered; the session lives.</summary>
    CtrlCEventSent,
    /// <summary>The shell was killed; the caller must respawn it.</summary>
    Killed,
    /// <summary>Nothing was done (no session, or both paths failed).</summary>
    Failed
}

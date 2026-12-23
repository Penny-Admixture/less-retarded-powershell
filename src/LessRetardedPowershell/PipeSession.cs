using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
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
///   history, file/dir tab completion — command-name completion is
///   NOT implemented).
/// - No shell prompt: with stdin redirected pwsh prints no prompt,
///   so TerminalControl prints its own prompt (or renders the prompt
///   the shell's prompt function emits, when it emits one).
/// - Break (Ctrl+Shift+C) is GenerateConsoleCtrlEvent against a
///   hidden console the child is given at spawn (CREATE_NEW_CONSOLE
///   + SW_HIDE, so no window ever shows), sent by a throwaway
///   helper copy of this exe (--send-ctrl-c). The GUI process
///   itself NEVER AttachConsole's: U22 root cause was the app
///   attaching to the shell console, receiving its own Ctrl-C
///   event, and dying with every tab. The helper absorbs that
///   risk alone; other tabs have separate consoles and are
///   untouched. If the helper fails, the fallback is kill-and-
///   respawn of this tab's shell only, which loses shell state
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
    private const int CreateNoWindow = 0x08000000;
    private const int CreateUnicodeEnvironment = 0x00000400;
    private const uint CtrlCEvent = 0;
    private const int CreateSuspended = 0x00000004;
    private const uint StillActive = 259;
    private const uint ProcessTerminate = 0x0001;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Th32csSnapProcess = 0x00000002;
    // KILL_ON_JOB_CLOSE: closing the job handle kills every
    // process in the job. BREAKAWAY_OK so programs that
    // explicitly request breakaway (browsers, some build
    // tools) still launch instead of failing to spawn; the
    // descendant snapshot in KillTree catches the rest.
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const uint JobObjectLimitBreakawayOk = 0x00000800;
    private const int JobObjectExtendedLimitInformation = 9;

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

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(
        IntPtr hJob, int jobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessId);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32First(IntPtr hSnapshot, ref ProcessEntry32 lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32Next(IntPtr hSnapshot, ref ProcessEntry32 lppe);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformationStruct
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    // The Ctrl-C event is delivered to every process attached to the
    // child's console — including us, once we AttachConsole to send
    // it. Without a handler that swallows it, the default action
    // terminates the calling process too. The handler is registered
    // once, kept alive in a static field so the GC never collects
    // the delegate out from under the OS.
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate bool ConsoleCtrlDelegate(uint dwCtrlType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(ConsoleCtrlDelegate handler, bool add);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);

    private static ConsoleCtrlDelegate? _ctrlHandler;

    private static bool OnConsoleCtrl(uint type)
    {
        return type == 0 || type == 1;
    }

    /// <summary>What serves the shell: pipes, never a pseudoconsole.</summary>
    public static string SessionKind =>
        "pipe (anonymous pipes, hidden console for Ctrl-C)";

    private IntPtr _processHandle = IntPtr.Zero;
    private IntPtr _jobHandle = IntPtr.Zero;
    private int _processId;
    private FileStream? _inputStream;
    private FileStream? _outputStream;
    private string _commandLine = string.Empty;
    private string? _workingDirectory;
    private short _cols;
    private short _rows;
    private bool _withConsole = true;
    private bool _disposed;

    public bool IsRunning { get; private set; }

    public Stream OutputStream => _outputStream!;

    /// <summary>Increments on every Start, including a respawn.</summary>
    public int Generation { get; private set; }

    public int ProcessId => _processId;

    /// <summary>
    /// Start the shell. workingDirectory is passed straight to
    /// CreateProcess lpCurrentDirectory, so the shell starts in that
    /// directory — never faked with a Set-Location first command,
    /// which would pollute the log and the history. Null means the
    /// app's own working directory. Stored so Respawn restarts in
    /// the same directory.
    /// </summary>
    public void Start(string commandLine, short cols, short rows, bool withConsole = true, string? workingDirectory = null)
    {
        _commandLine = commandLine;
        _cols = cols;
        _rows = rows;
        _withConsole = withConsole;
        _workingDirectory = workingDirectory;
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
        // pipe, never to that console. withConsole=false (probe only)
        // spawns with no console at all, so Break can only kill.
        // CREATE_SUSPENDED so the shell can be put in this
        // tab's job object before it spawns anything: every
        // program it launches is then in the job and a break
        // escalation can kill the whole tree, not just the
        // shell (U25: killing only pwsh orphaned the actual
        // program, which kept running - Penny's "never closes").
        int creationFlags = (_withConsole
            ? CreateNewConsole | CreateUnicodeEnvironment
            : CreateNoWindow | CreateUnicodeEnvironment)
            | CreateSuspended;
        bool ok = CreateProcess(
            null,
            commandLine,
            IntPtr.Zero,
            IntPtr.Zero,
            true,
            creationFlags,
            IntPtr.Zero,
            _workingDirectory,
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
        _jobHandle = CreateKillOnCloseJob();
        if (_jobHandle != IntPtr.Zero
            && !AssignProcessToJobObject(_jobHandle, _processHandle))
        {
            // Job assignment is best-effort: the descendant
            // snapshot kill still works without it.
            CloseHandle(_jobHandle);
            _jobHandle = IntPtr.Zero;
        }
        ResumeThread(pi.Thread);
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

    private static IntPtr CreateKillOnCloseJob()
    {
        try
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
                return IntPtr.Zero;
            var info = new JobObjectExtendedLimitInformationStruct();
            info.BasicLimitInformation.LimitFlags =
                JobObjectLimitKillOnJobClose | JobObjectLimitBreakawayOk;
            int size = Marshal.SizeOf<JobObjectExtendedLimitInformationStruct>();
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, buffer, false);
                if (!SetInformationJobObject(job,
                        JobObjectExtendedLimitInformation, buffer, (uint)size))
                {
                    CloseHandle(job);
                    return IntPtr.Zero;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return job;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    // All descendant pids of rootPid, deepest first, from one
    // process snapshot. Parent pids can be reused after a
    // parent dies, so this runs while the shell is still
    // alive (or just killed) and only walks its own subtree.
    private static List<int> DescendantsDeepestFirst(int rootPid)
    {
        var children = new Dictionary<int, List<int>>();
        IntPtr snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1))
            return new List<int>();
        try
        {
            var entry = new ProcessEntry32();
            entry.dwSize = (uint)Marshal.SizeOf<ProcessEntry32>();
            if (Process32First(snap, ref entry))
            {
                do
                {
                    int parent = (int)entry.th32ParentProcessID;
                    int pid = (int)entry.th32ProcessID;
                    if (!children.TryGetValue(parent, out List<int>? list))
                    {
                        list = new List<int>();
                        children[parent] = list;
                    }
                    list.Add(pid);
                    entry.dwSize = (uint)Marshal.SizeOf<ProcessEntry32>();
                } while (Process32Next(snap, ref entry));
            }
        }
        catch
        {
        }
        finally
        {
            CloseHandle(snap);
        }
        var ordered = new List<int>();
        var seen = new HashSet<int> { rootPid };
        void Walk(int pid)
        {
            if (!children.TryGetValue(pid, out List<int>? kids))
                return;
            foreach (int kid in kids)
            {
                if (!seen.Add(kid))
                    continue;
                Walk(kid);
                ordered.Add(kid);
            }
        }
        Walk(rootPid);
        return ordered;
    }

    private static bool ProcessAlive(int pid)
    {
        IntPtr h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero)
            return false;
        try
        {
            return GetExitCodeProcess(h, out int code)
                && (uint)code == StillActive;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>
    /// Kill the shell AND every program it launched, then
    /// verify they are actually dead. U25 root cause of
    /// "break never closes anything": escalation terminated
    /// only pwsh, orphaning the real program, which kept
    /// running (and kept the output pipe open). Job object
    /// first, descendant snapshot as belt and braces, wait
    /// and verify before returning.
    /// </summary>
    public bool KillTree()
    {
        if (_processId <= 0 && _processHandle == IntPtr.Zero)
            return true;
        int rootPid = _processId;
        List<int> descendants = rootPid > 0
            ? DescendantsDeepestFirst(rootPid)
            : new List<int>();
        try
        {
            if (_jobHandle != IntPtr.Zero)
                TerminateJobObject(_jobHandle, 1);
        }
        catch { }
        foreach (int pid in descendants)
        {
            IntPtr h = OpenProcess(ProcessTerminate, false, pid);
            if (h == IntPtr.Zero)
                continue;
            try { TerminateProcess(h, 1); } catch { }
            CloseHandle(h);
        }
        if (_processHandle != IntPtr.Zero)
        {
            try { TerminateProcess(_processHandle, 1); } catch { }
            // Verify the shell itself is dead before the caller
            // respawns into the same tab.
            WaitForSingleObject(_processHandle, 1500);
        }
        // Verify descendants are gone (short grace: terminate
        // is asynchronous at the OS level).
        DateTime deadline = DateTime.UtcNow.AddSeconds(1.5);
        while (DateTime.UtcNow < deadline)
        {
            bool anyAlive = false;
            foreach (int pid in descendants)
                if (ProcessAlive(pid)) { anyAlive = true; break; }
            if (!anyAlive)
                return true;
            Thread.Sleep(50);
        }
        foreach (int pid in descendants)
            if (ProcessAlive(pid))
                return false;
        return true;
    }

    /// <summary>
    /// Interrupt the running command in THIS tab only. A throwaway
    /// helper copy of the current exe attaches to the child's
    /// hidden console and sends a real Ctrl-C event, which keeps
    /// the session alive (the shell stops the command and returns
    /// to the prompt). The GUI process never attaches, so it can
    /// never receive the event and die with all tabs (U22).
    /// Fallback: kill this tab's shell outright. The session is
    /// then dead and the caller must respawn it (variables,
    /// history, and cwd are lost) - that cost is the caller's to
    /// report on screen.
    /// </summary>
    public PipeBreakResult Break()
    {
        if (!IsRunning || _processHandle == IntPtr.Zero)
            return PipeBreakResult.Failed;

        if (SendCtrlCViaHelper(_processId))
            return PipeBreakResult.CtrlCEventSent;

        KillTree();
        TeardownProcess();
        return PipeBreakResult.Killed;
    }

    private static bool SendCtrlCViaHelper(int processId)
    {
        try
        {
            string exe = Environment.ProcessPath ?? string.Empty;
            if (exe.Length == 0)
                return false;
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("--send-ctrl-c");
            start.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
            using Process? helper = Process.Start(start);
            if (helper == null)
                return false;
            if (!helper.WaitForExit(2000))
            {
                try { helper.Kill(); } catch { }
                return false;
            }
            return helper.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Helper-process entry: --send-ctrl-c &lt;pid&gt;. Returns true
    /// when the arg was present (exitCode then decides the process
    /// exit code). This process is disposable: it detaches any
    /// inherited console, installs a swallow handler, attaches to
    /// the target shell's hidden console, sends Ctrl-C to that
    /// console only, waits for delivery, and exits. Even if the
    /// event kills this helper, the GUI and every tab survive.
    /// </summary>
    public static bool TryRunSendCtrlCArg(string[] args, out int exitCode)
    {
        exitCode = 1;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != "--send-ctrl-c")
                continue;
            if (i + 1 >= args.Length
                || !int.TryParse(args[i + 1], NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int pid)
                || pid <= 0)
                return true;
            exitCode = SendCtrlCToConsole(pid) ? 0 : 1;
            return true;
        }
        return false;
    }

    private static bool SendCtrlCToConsole(int processId)
    {
        // Ignore Ctrl-C in this helper FIRST. The documented
        // SetConsoleCtrlHandler(NULL, TRUE) ignore proved necessary:
        // a managed swallow handler alone let the helper die with
        // STATUS_CONTROL_C_EXIT on Penny PC (BreakTest Dec 17 2026).
        // The delegate handler stays as a second line, kept alive
        // in a static field so the GC never collects it.
        try { SetConsoleCtrlHandler(IntPtr.Zero, true); } catch { }
        if (_ctrlHandler == null)
        {
            _ctrlHandler = OnConsoleCtrl;
            try { SetConsoleCtrlHandler(_ctrlHandler, true); } catch { }
        }
        // Detach any inherited console: AttachConsole fails for a
        // process that already has one.
        try { FreeConsole(); } catch { }
        bool attached = false;
        try
        {
            attached = AttachConsole(processId);
        }
        catch
        {
            attached = false;
        }
        if (!attached)
            return false;
        try
        {
            bool sent = GenerateConsoleCtrlEvent(CtrlCEvent, 0);
            // Delivery is asynchronous; stay attached briefly so
            // the event lands before this helper exits.
            Thread.Sleep(150);
            return sent;
        }
        catch
        {
            return false;
        }
        finally
        {
            try { FreeConsole(); } catch { }
        }
    }

    /// <summary>
    /// Kill the shell if it is still alive, then start fresh.
    /// A non-null workingDirectory replaces the stored starting
    /// directory; TerminalControl passes the last prompt directory.
    /// </summary>
    public void Respawn(string? workingDirectory = null, bool replaceWorkingDirectory = false)
    {
        if (replaceWorkingDirectory)
            _workingDirectory = workingDirectory;
        // Bump the generation BEFORE tearing the old stream down: the
        // reader thread wakes on the disposed stream and must see the
        // new generation, or it would conclude the process exited.
        Generation++;
        KillTree();
        TeardownProcess();
        Start(_commandLine, _cols, _rows, _withConsole, _workingDirectory);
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
        if (_jobHandle != IntPtr.Zero)
        {
            // KILL_ON_JOB_CLOSE backstop for any straggler.
            CloseHandle(_jobHandle);
            _jobHandle = IntPtr.Zero;
        }
        _processId = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // Closing stdin does not reliably end pwsh, so kill the
        // whole tree outright: a closed tab must not leave a
        // shell or its programs behind.
        KillTree();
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

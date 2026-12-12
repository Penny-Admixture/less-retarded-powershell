using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LessRetardedPowershell;

/// <summary>
/// Minimal ConPTY wrapper (Windows Pseudo Console API) via P/Invoke.
/// Owns the pseudo console, the PowerShell child process, and the two pipes:
/// we write to the input pipe, we read from the output pipe.
/// </summary>
internal sealed class ConPtySession : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Coord
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public bool InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr AttributeList;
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

    private const int ProcThreadAttributePseudoConsole = 0x00020016;
    private const int ExtendedStartupInfoPresent = 0x00080000;
    private const int CreateUnicodeEnvironment = 0x00000400;
    private const int CreateNoWindow = 0x08000000;
    private const int HandleFlagInherit = 0x00000001;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(
        out IntPtr hReadPipe,
        out IntPtr hWritePipe,
        ref SecurityAttributes lpPipeAttributes,
        int nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(IntPtr hObject, int dwMask, int dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int CreatePseudoConsoleKernel32(
        Coord size,
        IntPtr hInput,
        IntPtr hOutput,
        int dwFlags,
        out IntPtr phPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int ClosePseudoConsoleKernel32(IntPtr hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int ResizePseudoConsoleKernel32(IntPtr hPC, Coord size);

    // Bundled ConPTY host (WezTerm route). The app loads conpty.dll
    // from beside the exe and resolves the three ConPTY entry points
    // from it, so the pseudoconsole is served by the bundled
    // OpenConsole.exe instead of the inbox conhost.exe. Falls back to
    // the kernel32 imports above when the bundled DLL is absent.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreatePseudoConsoleDelegate(
        Coord size, IntPtr hInput, IntPtr hOutput, int dwFlags, out IntPtr phPC);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ClosePseudoConsoleDelegate(IntPtr hPC);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ResizePseudoConsoleDelegate(IntPtr hPC, Coord size);

    private static CreatePseudoConsoleDelegate? _createBundled;
    private static ClosePseudoConsoleDelegate? _closeBundled;
    private static ResizePseudoConsoleDelegate? _resizeBundled;
    private static IntPtr _bundledLibrary = IntPtr.Zero;
    private static bool _conPtyResolved;
    private static bool _conPtyBundled;

    /// <summary>Which console host serves the pseudoconsole.</summary>
    public static string ConPtyHost => _conPtyBundled
        ? "bundled-conpty.dll (OpenConsole.exe)"
        : "kernel32 (inbox conhost)";

    private static void ResolveConPty()
    {
        if (_conPtyResolved)
            return;
        _conPtyResolved = true;
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "conpty.dll");
            if (!File.Exists(path))
                return;
            IntPtr lib = NativeLibrary.Load(path);
            IntPtr create = NativeLibrary.GetExport(lib, "CreatePseudoConsole");
            IntPtr close = NativeLibrary.GetExport(lib, "ClosePseudoConsole");
            IntPtr resize = NativeLibrary.GetExport(lib, "ResizePseudoConsole");
            _createBundled = Marshal.GetDelegateForFunctionPointer<CreatePseudoConsoleDelegate>(create);
            _closeBundled = Marshal.GetDelegateForFunctionPointer<ClosePseudoConsoleDelegate>(close);
            _resizeBundled = Marshal.GetDelegateForFunctionPointer<ResizePseudoConsoleDelegate>(resize);
            _bundledLibrary = lib;
            _conPtyBundled = true;
        }
        catch
        {
            // Bundled host unavailable; fall back to the inbox conhost.
            _createBundled = null;
            _closeBundled = null;
            _resizeBundled = null;
            _bundledLibrary = IntPtr.Zero;
            _conPtyBundled = false;
        }
    }

    private static int CreatePseudoConsole(
        Coord size, IntPtr hInput, IntPtr hOutput, int dwFlags, out IntPtr phPC)
    {
        if (_createBundled != null)
            return _createBundled(size, hInput, hOutput, dwFlags, out phPC);
        return CreatePseudoConsoleKernel32(size, hInput, hOutput, dwFlags, out phPC);
    }

    private static int ClosePseudoConsole(IntPtr hPC)
    {
        if (_closeBundled != null)
            return _closeBundled(hPC);
        return ClosePseudoConsoleKernel32(hPC);
    }

    private static int ResizePseudoConsole(IntPtr hPC, Coord size)
    {
        if (_resizeBundled != null)
            return _resizeBundled(hPC, size);
        return ResizePseudoConsoleKernel32(hPC, size);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(
        IntPtr lpAttributeList,
        int dwAttributeCount,
        int dwFlags,
        ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(
        IntPtr lpAttributeList,
        uint dwFlags,
        IntPtr attribute,
        IntPtr lpValue,
        IntPtr cbSize,
        IntPtr lpPreviousValue,
        IntPtr lpReturnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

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
        ref StartupInfoEx lpStartupInfo,
        out ProcessInformation lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out int lpExitCode);

    private IntPtr _pseudoConsole = IntPtr.Zero;
    private IntPtr _processHandle = IntPtr.Zero;
    private FileStream? _inputStream;
    private FileStream? _outputStream;
    private bool _disposed;

    public bool IsRunning { get; private set; }

    public Stream OutputStream => _outputStream!;

    public void Start(string commandLine, short cols, short rows)
    {
        // Pick the console host first: bundled conpty.dll when it sits
        // beside the exe, inbox conhost otherwise.
        ResolveConPty();

        var sa = new SecurityAttributes
        {
            Length = Marshal.SizeOf<SecurityAttributes>(),
            SecurityDescriptor = IntPtr.Zero,
            InheritHandle = true
        };

        if (!CreatePipe(out IntPtr inputRead, out IntPtr inputWrite, ref sa, 0))
            throw new InvalidOperationException("CreatePipe (input) failed: " + Marshal.GetLastWin32Error());
        if (!CreatePipe(out IntPtr outputRead, out IntPtr outputWrite, ref sa, 0))
            throw new InvalidOperationException("CreatePipe (output) failed: " + Marshal.GetLastWin32Error());

        // CreatePseudoConsole returns an HRESULT (0 is S_OK); the console
        // handle comes out through phPC. Do not read the return as a handle.
        int createResult = CreatePseudoConsole(
            new Coord { X = cols, Y = rows }, inputRead, outputWrite, 0, out IntPtr hPC);
        if (createResult != 0)
        {
            CloseHandle(inputRead);
            CloseHandle(outputWrite);
            CloseHandle(inputWrite);
            CloseHandle(outputRead);
            throw new InvalidOperationException("CreatePseudoConsole failed: HRESULT 0x"
                + createResult.ToString("X8", CultureInfo.InvariantCulture));
        }
        _pseudoConsole = hPC;

        // Our ends of the pipes must not be inherited by the child.
        SetHandleInformation(inputWrite, HandleFlagInherit, 0);
        SetHandleInformation(outputRead, HandleFlagInherit, 0);

        _inputStream = new FileStream(new SafeFileHandle(inputWrite, ownsHandle: true), FileAccess.Write);
        _outputStream = new FileStream(new SafeFileHandle(outputRead, ownsHandle: true), FileAccess.Read);

        // The console itself owns the other pipe ends now.
        CloseHandle(inputRead);
        CloseHandle(outputWrite);

        IntPtr attrListSize = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrListSize);
        IntPtr attrList = Marshal.AllocHGlobal(attrListSize);
        try
        {
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrListSize))
                throw new InvalidOperationException("InitializeProcThreadAttributeList failed: " + Marshal.GetLastWin32Error());

            IntPtr pcValue = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(pcValue, _pseudoConsole);
                if (!UpdateProcThreadAttribute(attrList, 0, (IntPtr)ProcThreadAttributePseudoConsole,
                    pcValue, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                    throw new InvalidOperationException("UpdateProcThreadAttribute failed: " + Marshal.GetLastWin32Error());

                var startup = new StartupInfoEx();
                startup.StartupInfo.cb = Marshal.SizeOf<StartupInfoEx>();
                startup.AttributeList = attrList;

                bool ok = CreateProcess(
                    null,
                    commandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    ExtendedStartupInfoPresent | CreateUnicodeEnvironment | CreateNoWindow,
                    IntPtr.Zero,
                    null,
                    ref startup,
                    out ProcessInformation pi);
                if (!ok)
                    throw new InvalidOperationException("CreateProcess failed: " + Marshal.GetLastWin32Error());

                _processHandle = pi.Process;
                CloseHandle(pi.Thread);
                IsRunning = true;
            }
            finally
            {
                Marshal.FreeHGlobal(pcValue);
            }
        }
        finally
        {
            DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);
        }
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
        if (_pseudoConsole == IntPtr.Zero || cols < 1 || rows < 1)
            return;
        ResizePseudoConsole(_pseudoConsole, new Coord { X = cols, Y = rows });
    }

    public int GetExitCode()
    {
        if (_processHandle == IntPtr.Zero)
            return -1;
        if (GetExitCodeProcess(_processHandle, out int code))
            return code;
        return -1;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        IsRunning = false;
        try { _inputStream?.Dispose(); } catch { }
        try { _outputStream?.Dispose(); } catch { }
        if (_pseudoConsole != IntPtr.Zero)
        {
            ClosePseudoConsole(_pseudoConsole);
            _pseudoConsole = IntPtr.Zero;
        }
        if (_processHandle != IntPtr.Zero)
        {
            CloseHandle(_processHandle);
            _processHandle = IntPtr.Zero;
        }
    }
}

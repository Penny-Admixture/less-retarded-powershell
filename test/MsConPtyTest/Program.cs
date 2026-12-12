// MsConPtyTest — Microsoft-sample ConPTY diagnostic.
// Translated to C# from Microsoft's official EchoCon sample
// (microsoft/terminal, samples/ConPTY/EchoCon/EchoCon.cpp).
// Deliberately shares NO code with the less-retarded-powershell
// ConPtySession class: fresh P/Invoke written from the sample's flow
// so this test splits "bug in ConPtySession" from "environmental on
// this PC". Usage: MsConPtyTest.exe [powershell|pwsh|cmd]
//   powershell: starts powershell.exe -NoLogo -NoExit, reads 5s,
//     writes "echo MARKER_PS", reads 3s more.
//   pwsh: same protocol against pwsh.exe (PowerShell 7), marker MARKER_PWSH.
//   cmd: same protocol against cmd.exe, marker MARKER_CMD.
//   bundled: same protocol against pwsh.exe, but the ConPTY functions
//     are resolved from the BUNDLED conpty.dll sitting beside this exe
//     (the WezTerm route) instead of kernel32.dll; marker
//     MARKER_BUNDLED. If the bundled DLL is missing the test FAILS
//     loudly (exit 2) instead of silently testing the inbox host.
// Sets SetErrorMode SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX
// FIRST, before anything else: a faulting ConPTY child must never
// pop a GUI error dialog on Penny's desktop (the ~08:35 EST dialogs
// were the previous test missing this). Prints byte counts + escaped
// received text to stdout so the road can capture it. ASCII only.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class Program
{
    private const int STD_OUTPUT_HANDLE = -11;
    private const uint ENABLE_VIRTUAL_TERMINAL_PROCESSING = 0x0004;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    private const uint STILL_ACTIVE = 259;
    private const uint SEM_FAILCRITICALERRORS = 0x0001;
    private const uint SEM_NOGPFAULTERRORBOX = 0x8000;
    private static readonly IntPtr PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = (IntPtr)0x00020016;

    [StructLayout(LayoutKind.Sequential)]
    private struct COORD
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SMALL_RECT
    {
        public short Left;
        public short Top;
        public short Right;
        public short Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CONSOLE_SCREEN_BUFFER_INFO
    {
        public COORD dwSize;
        public COORD dwCursorPosition;
        public ushort wAttributes;
        public SMALL_RECT srWindow;
        public COORD dwMaximumWindowSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public uint cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public uint dwX;
        public uint dwY;
        public uint dwXSize;
        public uint dwYSize;
        public uint dwXCountChars;
        public uint dwYCountChars;
        public uint dwFillAttribute;
        public uint dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleScreenBufferInfo(IntPtr hConsoleOutput, out CONSOLE_SCREEN_BUFFER_INFO lpConsoleScreenBufferInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, IntPtr lpPipeAttributes, uint nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int CreatePseudoConsole(COORD size, IntPtr hInput, IntPtr hOutput, uint dwFlags, out IntPtr phPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void ClosePseudoConsole(IntPtr hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    // Bundled ConPTY host (WezTerm route): same three entry points,
    // resolved from conpty.dll beside this exe instead of kernel32.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreatePseudoConsoleDelegate(COORD size, IntPtr hInput, IntPtr hOutput, uint dwFlags, out IntPtr phPC);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ClosePseudoConsoleDelegate(IntPtr hPC);

    private static CreatePseudoConsoleDelegate? _createBundled;
    private static ClosePseudoConsoleDelegate? _closeBundled;

    private static bool ResolveBundledConPty()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "conpty.dll");
            if (!File.Exists(path))
            {
                Console.WriteLine("BUNDLED-DLL missing: " + path);
                return false;
            }
            IntPtr lib = NativeLibrary.Load(path);
            _createBundled = Marshal.GetDelegateForFunctionPointer<CreatePseudoConsoleDelegate>(
                NativeLibrary.GetExport(lib, "CreatePseudoConsole"));
            _closeBundled = Marshal.GetDelegateForFunctionPointer<ClosePseudoConsoleDelegate>(
                NativeLibrary.GetExport(lib, "ClosePseudoConsole"));
            Console.WriteLine("CONPTY-HOST bundled-conpty.dll");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("BUNDLED-DLL load failed: " + ex.Message);
            return false;
        }
    }

    private static int CreatePseudoConsoleResolved(COORD size, IntPtr hInput, IntPtr hOutput, uint dwFlags, out IntPtr phPC)
    {
        if (_createBundled != null)
            return _createBundled(size, hInput, hOutput, dwFlags, out phPC);
        return CreatePseudoConsole(size, hInput, hOutput, dwFlags, out phPC);
    }

    private static void ClosePseudoConsoleResolved(IntPtr hPC)
    {
        if (_closeBundled != null)
        {
            _closeBundled(hPC);
            return;
        }
        ClosePseudoConsole(hPC);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, uint dwFlags, ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(string? lpApplicationName, StringBuilder lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string? lpCurrentDirectory, ref STARTUPINFOEX lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    private static readonly StringBuilder Received = new StringBuilder();
    private static readonly object ReceivedLock = new object();

    private static int Main(string[] args)
    {
        // FIRST: suppress Windows fault dialogs for this process and
        // for the ConPTY children it spawns (error mode is inherited).
        // A faulting child must never pop a GUI error box on her desktop.
        try
        {
            SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
        }
        catch
        {
            // Best-effort; the test must still run.
        }

        string shell = args.Length > 0 ? args[0].ToLowerInvariant() : "powershell";
        string commandLine;
        string marker;
        bool bundled = false;
        if (shell == "bundled")
        {
            bundled = true;
            shell = "bundled-pwsh";
            commandLine = "pwsh.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null\"";
            marker = "echo MARKER_BUNDLED\r\n";
        }
        else if (shell == "cmd")
        {
            commandLine = "cmd.exe";
            marker = "echo MARKER_CMD\r\n";
        }
        else if (shell == "pwsh")
        {
            commandLine = "pwsh.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null\"";
            marker = "echo MARKER_PWSH\r\n";
        }
        else
        {
            shell = "powershell";
            commandLine = "powershell.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null\"";
            marker = "echo MARKER_PS\r\n";
        }

        Console.WriteLine("MS-CONPTY-TEST start shell=" + shell);

        // Bundled mode must use the bundled host; refusing to fall back
        // keeps the test honest (a silent fallback would re-test the
        // inbox conhost and prove nothing).
        if (bundled && !ResolveBundledConPty())
        {
            Console.WriteLine("BUNDLED mode requires conpty.dll beside the exe; aborting.");
            return 2;
        }
        if (!bundled)
        {
            Console.WriteLine("CONPTY-HOST kernel32 (inbox conhost)");
        }

        // EchoCon: enable VT processing on our own stdout. Best effort.
        IntPtr hConsole = GetStdHandle(STD_OUTPUT_HANDLE);
        if (GetConsoleMode(hConsole, out uint mode))
        {
            bool vt = SetConsoleMode(hConsole, mode | ENABLE_VIRTUAL_TERMINAL_PROCESSING);
            Console.WriteLine("VT-MODE set=" + vt);
        }
        else
        {
            Console.WriteLine("VT-MODE no-console GLE=" + Marshal.GetLastWin32Error());
        }

        // EchoCon CreatePseudoConsoleAndPipes: two pipes, NULL attributes.
        if (!CreatePipe(out IntPtr hPipePTYIn, out IntPtr hAppWrite, IntPtr.Zero, 0))
        {
            Console.WriteLine("CREATEPIPE-IN failed GLE=" + Marshal.GetLastWin32Error());
            return 1;
        }
        if (!CreatePipe(out IntPtr hAppRead, out IntPtr hPipePTYOut, IntPtr.Zero, 0))
        {
            Console.WriteLine("CREATEPIPE-OUT failed GLE=" + Marshal.GetLastWin32Error());
            return 1;
        }
        Console.WriteLine("PIPES ok");

        // EchoCon: size from our console window; fall back to 80x24 when
        // there is no console (road-launched processes have none).
        COORD size = new COORD { X = 80, Y = 24 };
        if (GetConsoleScreenBufferInfo(hConsole, out CONSOLE_SCREEN_BUFFER_INFO csbi))
        {
            size.X = (short)(csbi.srWindow.Right - csbi.srWindow.Left + 1);
            size.Y = (short)(csbi.srWindow.Bottom - csbi.srWindow.Top + 1);
        }
        else
        {
            Console.WriteLine("SIZE-FALLBACK 80x24 (no console) GLE=" + Marshal.GetLastWin32Error());
        }
        Console.WriteLine("SIZE " + size.X + "x" + size.Y);

        int hr = CreatePseudoConsoleResolved(size, hPipePTYIn, hPipePTYOut, 0, out IntPtr hPC);
        if (hr != 0)
        {
            Console.WriteLine("CREATEPSEUDOCONSOLE failed hr=" + hr + " GLE=" + Marshal.GetLastWin32Error());
            return 1;
        }
        Console.WriteLine("CREATEPSEUDOCONSOLE ok hPC=" + hPC);

        // EchoCon: PTY-end handles are duped into conhost; close ours.
        CloseHandle(hPipePTYOut);
        CloseHandle(hPipePTYIn);

        // EchoCon PipeListener: blocking ReadFile on a thread, 512 bytes.
        var reader = new Thread(() =>
        {
            var buffer = new byte[512];
            while (true)
            {
                bool ok = ReadFile(hAppRead, buffer, (uint)buffer.Length, out uint read, IntPtr.Zero);
                if (!ok)
                {
                    Console.WriteLine("READER ReadFile-failed GLE=" + Marshal.GetLastWin32Error());
                    return;
                }
                if (read == 0)
                {
                    Console.WriteLine("READER pipe-closed read=0");
                    return;
                }
                string text = Encoding.UTF8.GetString(buffer, 0, (int)read);
                lock (ReceivedLock)
                {
                    Received.Append(text);
                }
            }
        });
        reader.IsBackground = true;
        reader.Start();
        Console.WriteLine("READER started");

        // EchoCon InitializeStartupInfoAttachedToPseudoConsole.
        var siex = new STARTUPINFOEX();
        siex.StartupInfo.cb = (uint)Marshal.SizeOf<STARTUPINFOEX>();
        IntPtr attrSize = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
        siex.lpAttributeList = Marshal.AllocHGlobal(attrSize);
        if (!InitializeProcThreadAttributeList(siex.lpAttributeList, 1, 0, ref attrSize))
        {
            Console.WriteLine("ATTRLIST-INIT failed GLE=" + Marshal.GetLastWin32Error());
            return 1;
        }
        IntPtr pHpc = Marshal.AllocHGlobal(IntPtr.Size);
        Marshal.WriteIntPtr(pHpc, hPC);
        if (!UpdateProcThreadAttribute(siex.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, pHpc, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
        {
            Console.WriteLine("UPDATE-ATTR failed GLE=" + Marshal.GetLastWin32Error());
            return 1;
        }
        Console.WriteLine("ATTR ok");

        // EchoCon CreateProcess: NULL app name, FALSE inherit, EXTENDED_STARTUPINFO_PRESENT.
        bool created = CreateProcess(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false, EXTENDED_STARTUPINFO_PRESENT, IntPtr.Zero, null, ref siex, out PROCESS_INFORMATION pi);
        if (!created)
        {
            Console.WriteLine("CREATEPROCESS failed GLE=" + Marshal.GetLastWin32Error());
            return 1;
        }
        Console.WriteLine("STARTED child-pid=" + pi.dwProcessId);

        Thread.Sleep(5000);
        string first;
        lock (ReceivedLock)
        {
            first = Received.ToString();
        }
        Console.WriteLine("AFTER-5S bytes=" + Encoding.UTF8.GetByteCount(first));
        Console.WriteLine("AFTER-5S text=[" + first.Replace("\r", "<CR>").Replace("\n", "<LF>") + "]");

        Console.WriteLine("WRITING " + marker.Trim());
        byte[] markerBytes = Encoding.ASCII.GetBytes(marker);
        bool wrote = WriteFile(hAppWrite, markerBytes, (uint)markerBytes.Length, out uint written, IntPtr.Zero);
        Console.WriteLine("WRITE ok=" + wrote + " written=" + written + " GLE=" + Marshal.GetLastWin32Error());

        Thread.Sleep(3000);
        string second;
        lock (ReceivedLock)
        {
            second = Received.ToString();
        }
        Console.WriteLine("AFTER-WRITE bytes=" + Encoding.UTF8.GetByteCount(second));
        Console.WriteLine("AFTER-WRITE text=[" + second.Replace("\r", "<CR>").Replace("\n", "<LF>") + "]");

        bool gotExit = GetExitCodeProcess(pi.hProcess, out uint exitCode);
        Console.WriteLine("CHILD gotExit=" + gotExit + " exit=" + exitCode + (exitCode == STILL_ACTIVE ? " (STILL_ACTIVE)" : ""));

        // EchoCon closedown.
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        DeleteProcThreadAttributeList(siex.lpAttributeList);
        Marshal.FreeHGlobal(siex.lpAttributeList);
        Marshal.FreeHGlobal(pHpc);
        ClosePseudoConsoleResolved(hPC);
        CloseHandle(hAppWrite);
        CloseHandle(hAppRead);

        Console.WriteLine("MS-CONPTY-TEST done");
        return 0;
    }
}

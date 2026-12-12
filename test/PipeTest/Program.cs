using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using LessRetardedPowershell;

// Diagnostic only: isolates PipeSession from TerminalControl.
// Starts pwsh through anonymous pipes (no ConPTY at all), reads
// output, writes test commands, reads again. Prints everything to
// stdout so the road can capture it.
//
// Variants: A is the plain shell, B is the app's real startup
// command line (OutputRendering + prompt function) with a break
// test, C is a byte-by-byte probe (per-byte echo? backspace?
// Up arrow?), D is the app command line with NO console at all
// (does the prompt/echo behavior change without the hidden
// console?). ASCII only.
internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    private const uint SemFailCriticalErrors = 0x0001;
    private const uint SemNoGpfaultErrorBox = 0x8000;

    private static readonly StringBuilder Received = new StringBuilder();
    private static readonly object ReceivedLock = new object();

    private const string AppCommandLine =
        "pwsh.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null; $PSStyle.OutputRendering = 'Ansi'; function prompt { 'PS ' + $executionContext.SessionState.Path.CurrentLocation + ('>' * ($nestedPromptLevel + 1)) + ' ' }\"";

    private static void Main()
    {
        // Suppress fault dialogs FIRST, before anything else runs:
        // a faulting child must never pop a GUI error box on her
        // desktop while she works in ACID.
        try
        {
            SetErrorMode(SemFailCriticalErrors | SemNoGpfaultErrorBox);
        }
        catch
        {
        }

        Console.WriteLine("PIPE-TEST start session-kind=" + PipeSession.SessionKind);

        RunVariant("A-plain",
            "pwsh.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null\"",
            breakTest: false, withConsole: true);
        RunVariant("B-app",
            AppCommandLine,
            breakTest: true, withConsole: true);
        RunProbe();
        RunVariant("D-noconsole",
            AppCommandLine,
            breakTest: false, withConsole: false);

        Console.WriteLine("PIPE-TEST done");
    }

    private static Thread StartReader(PipeSession session)
    {
        var reader = new Thread(() =>
        {
            var buffer = new byte[4096];
            try
            {
                while (true)
                {
                    int read = session.OutputStream.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        Console.WriteLine("READER pipe-closed read=" + read);
                        return;
                    }
                    string text = Encoding.UTF8.GetString(buffer, 0, read);
                    lock (ReceivedLock)
                    {
                        Received.Append(text);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("READER exception: " + ex.GetType().Name + " " + ex.Message);
            }
        });
        reader.IsBackground = true;
        reader.Start();
        return reader;
    }

    private static void RunVariant(string name, string commandLine, bool breakTest, bool withConsole)
    {
        lock (ReceivedLock)
        {
            Received.Clear();
        }
        Console.WriteLine("=== VARIANT " + name + " ===");
        Console.WriteLine("CMD=" + commandLine);
        var session = new PipeSession();
        try
        {
            session.Start(commandLine, 80, 24, withConsole);
        }
        catch (Exception ex)
        {
            Console.WriteLine("START-FAILED: " + ex.GetType().Name + " " + ex.Message);
            return;
        }
        Console.WriteLine("STARTED IsRunning=" + session.IsRunning + " pid=" + session.ProcessId);

        StartReader(session);

        Thread.Sleep(3000);
        Dump("AFTER-3S");

        Console.WriteLine("WRITING echo MARKER_PIPE");
        session.WriteText("echo MARKER_PIPE\r\n");
        Thread.Sleep(2000);
        Dump("AFTER-MARKER");

        Console.WriteLine("WRITING Get-Location");
        session.WriteText("Get-Location\r\n");
        Thread.Sleep(2000);
        Dump("AFTER-LOCATION");

        Console.WriteLine("WRITING Write-Error TESTERR123");
        session.WriteText("Write-Error TESTERR123\r\n");
        Thread.Sleep(1500);
        Dump("AFTER-ERROR");

        if (breakTest)
        {
            Console.WriteLine("WRITING Start-Sleep -Seconds 30");
            session.WriteText("Start-Sleep -Seconds 30\r\n");
            Thread.Sleep(1000);
            // This harness is a console app, so it already owns a
            // console and AttachConsole would fail. Detach first,
            // and swallow our own Ctrl-C so the event aimed at the
            // child cannot kill this process too.
            Console.WriteLine("DETACHING own console for Break test");
            try
            {
                bool freed = FreeConsole();
                Console.WriteLine("FREECONSOLE=" + freed);
            }
            catch (Exception ex)
            {
                Console.WriteLine("FREECONSOLE-FAILED: " + ex.GetType().Name + " " + ex.Message);
            }
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; };
            Console.WriteLine("CALLING Break()");
            PipeBreakResult result = session.Break();
            Console.WriteLine("BREAK-RESULT=" + result);
            Thread.Sleep(2000);
            Dump("AFTER-BREAK");
            if (result == PipeBreakResult.Killed)
            {
                Console.WriteLine("RESPAWNING after killed break");
                try
                {
                    session.Respawn();
                    Console.WriteLine("RESPAWNED IsRunning=" + session.IsRunning + " pid=" + session.ProcessId);
                    StartReader(session);
                    Thread.Sleep(2000);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("RESPAWN-FAILED: " + ex.GetType().Name + " " + ex.Message);
                }
            }
            Console.WriteLine("WRITING echo MARKER_AFTER_BREAK");
            session.WriteText("echo MARKER_AFTER_BREAK\r\n");
            Thread.Sleep(2000);
            Dump("AFTER-BREAK-MARKER");
        }

        Console.WriteLine("WRITING exit");
        session.WriteText("exit\r\n");
        Thread.Sleep(2000);
        Console.WriteLine("END IsRunning=" + session.IsRunning + " exit=" + session.GetExitCode());
        Dump("FINAL");

        string all;
        lock (ReceivedLock)
        {
            all = Received.ToString();
        }
        Console.WriteLine("VERDICT " + name
            + " marker=" + all.Contains("MARKER_PIPE")
            + " location=" + all.Contains("C:")
            + " stderr=" + all.Contains("TESTERR123")
            + " ansi=" + all.Contains("\x1b")
            + " prompt=" + (all.Contains("PS ") || all.Contains("> ")));
        if (breakTest)
        {
            Console.WriteLine("VERDICT " + name
                + " after-break-marker=" + all.Contains("MARKER_AFTER_BREAK"));
        }
    }

    private static void RunProbe()
    {
        lock (ReceivedLock)
        {
            Received.Clear();
        }
        Console.WriteLine("=== VARIANT C-probe ===");
        Console.WriteLine("CMD=" + AppCommandLine);
        var session = new PipeSession();
        try
        {
            session.Start(AppCommandLine, 80, 24, true);
        }
        catch (Exception ex)
        {
            Console.WriteLine("START-FAILED: " + ex.GetType().Name + " " + ex.Message);
            return;
        }
        Console.WriteLine("STARTED IsRunning=" + session.IsRunning + " pid=" + session.ProcessId);
        StartReader(session);
        Thread.Sleep(2000);
        Dump("PROBE-START");

        // One byte at a time, with a pause and a dump after each:
        // does the shell echo per-byte as keys arrive, or only the
        // completed line after Enter?
        Console.WriteLine("PROBE sending 'e'");
        session.WriteText("e");
        Thread.Sleep(400);
        Dump("PROBE-AFTER-e");
        Console.WriteLine("PROBE sending 'c'");
        session.WriteText("c");
        Thread.Sleep(400);
        Dump("PROBE-AFTER-c");
        Console.WriteLine("PROBE sending 'h'");
        session.WriteText("h");
        Thread.Sleep(400);
        Dump("PROBE-AFTER-h");
        Console.WriteLine("PROBE sending 'o'");
        session.WriteText("o");
        Thread.Sleep(400);
        Dump("PROBE-AFTER-o");

        // Backspace: does the shell's line reader erase the last
        // char, echo something, or take the DEL byte literally?
        Console.WriteLine("PROBE sending backspace 0x7f");
        session.Write(new byte[] { 0x7f });
        Thread.Sleep(400);
        Dump("PROBE-AFTER-BACKSPACE");

        // Enter: what command actually executes — "ech" (backspace
        // worked) or "echo" + a DEL byte (it did not)?
        Console.WriteLine("PROBE sending Enter");
        session.WriteText("\r\n");
        Thread.Sleep(1500);
        Dump("PROBE-AFTER-ENTER");

        // Up arrow: history recall, or garbage in the line?
        Console.WriteLine("PROBE sending Up arrow ESC [ A");
        session.WriteText("\x1b[A");
        Thread.Sleep(400);
        Dump("PROBE-AFTER-UP");
        Console.WriteLine("PROBE sending Enter");
        session.WriteText("\r\n");
        Thread.Sleep(1500);
        Dump("PROBE-AFTER-UP-ENTER");

        Console.WriteLine("WRITING exit");
        session.WriteText("exit\r\n");
        Thread.Sleep(1500);
        Console.WriteLine("END IsRunning=" + session.IsRunning + " exit=" + session.GetExitCode());
        Dump("PROBE-FINAL");
    }

    private static void Dump(string label)
    {
        string text;
        lock (ReceivedLock)
        {
            text = Received.ToString();
        }
        string shown = text.Replace("\r", "<CR>").Replace("\n", "<LF>").Replace("\x1b", "<ESC>").Replace("\x7f", "<DEL>");
        Console.WriteLine(label + " bytes=" + Encoding.UTF8.GetByteCount(text));
        Console.WriteLine(label + " text=[" + shown + "]");
    }
}

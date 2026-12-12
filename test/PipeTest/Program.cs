using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using LessRetardedPowershell;

// Diagnostic only: isolates PipeSession from TerminalControl.
// Starts pwsh through anonymous pipes (no ConPTY at all), reads
// output for a few seconds, writes test commands, reads again.
// Prints everything to stdout so the road can capture it.
// Two variants: A is the plain shell, B is the app's real startup
// command line (OutputRendering + prompt function). B also runs a
// break test: Start-Sleep 30, then Break(), then proves the shell
// is still alive and responsive. ASCII only.
internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    private const uint SemFailCriticalErrors = 0x0001;
    private const uint SemNoGpfaultErrorBox = 0x8000;

    private static readonly StringBuilder Received = new StringBuilder();
    private static readonly object ReceivedLock = new object();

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
            breakTest: false);
        RunVariant("B-app",
            "pwsh.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null; $PSStyle.OutputRendering = 'Ansi'; function prompt { 'PS ' + $executionContext.SessionState.Path.CurrentLocation + ('>' * ($nestedPromptLevel + 1)) + ' ' }\"",
            breakTest: true);

        Console.WriteLine("PIPE-TEST done");
    }

    private static void RunVariant(string name, string commandLine, bool breakTest)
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
            session.Start(commandLine, 80, 24);
        }
        catch (Exception ex)
        {
            Console.WriteLine("START-FAILED: " + ex.GetType().Name + " " + ex.Message);
            return;
        }
        Console.WriteLine("STARTED IsRunning=" + session.IsRunning + " pid=" + session.ProcessId);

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

    private static void Dump(string label)
    {
        string text;
        lock (ReceivedLock)
        {
            text = Received.ToString();
        }
        string shown = text.Replace("\r", "<CR>").Replace("\n", "<LF>").Replace("\x1b", "<ESC>");
        Console.WriteLine(label + " bytes=" + Encoding.UTF8.GetByteCount(text));
        Console.WriteLine(label + " text=[" + shown + "]");
    }
}

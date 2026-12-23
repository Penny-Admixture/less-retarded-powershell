using System;
using System.Text;
using System.Threading;
using LessRetardedPowershell;

// U22 regression: Ctrl+Shift+C break must interrupt only the
// target tab shell. The parent process (standing in for the GUI
// with all its tabs) must survive, the other tab shell must keep
// answering, and the broken shell must return to its prompt in
// the same process when the Ctrl-C event lands. ASCII only.
internal static class Program
{
    private static int _checks, _fail;

    private static void Check(bool ok, string name)
    {
        _checks++;
        Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name);
        Console.Out.Flush();
        if (!ok) _fail++;
    }

    private sealed class Reader
    {
        private readonly StringBuilder _text = new StringBuilder();
        private readonly object _lock = new object();
        public Reader(PipeSession session)
        {
            var t = new Thread(() =>
            {
                var buffer = new byte[4096];
                try
                {
                    while (true)
                    {
                        int read = session.OutputStream.Read(buffer, 0, buffer.Length);
                        if (read <= 0) return;
                        lock (_lock) _text.Append(Encoding.UTF8.GetString(buffer, 0, read));
                    }
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }
        public string Text { get { lock (_lock) return _text.ToString(); } }
        public bool WaitFor(string marker, int seconds)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                if (Text.Contains(marker)) return true;
                Thread.Sleep(100);
            }
            return Text.Contains(marker);
        }
    }

    private const string Cmd =
        "pwsh.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null; function prompt { 'PS> ' }\"";

    private static int Main(string[] args)
    {
        if (PipeSession.TryRunSendCtrlCArg(args, out int helperExit))
            return helperExit;

        Console.WriteLine("BREAK-TEST start parent-pid=" + Environment.ProcessId);
        var a = new PipeSession();
        var b = new PipeSession();
        a.Start(Cmd, 80, 24, withConsole: true);
        b.Start(Cmd, 80, 24, withConsole: true);
        var ra = new Reader(a);
        var rb = new Reader(b);
        int pidA = a.ProcessId, pidB = b.ProcessId;
        Console.WriteLine("tabA pid=" + pidA + " tabB pid=" + pidB);
        Check(pidA > 0 && pidB > 0 && pidA != pidB, "two tab shells running");

        a.WriteText("echo READY_A\r\n");
        b.WriteText("echo READY_B\r\n");
        Check(ra.WaitFor("READY_A", 15), "tab A shell answers before break");
        Check(rb.WaitFor("READY_B", 15), "tab B shell answers before break");

        a.WriteText("Start-Sleep -Seconds 60\r\n");
        Thread.Sleep(1500);
        PipeBreakResult result = a.Break();
        Console.WriteLine("BREAK-RESULT=" + result);
        Check(result == PipeBreakResult.CtrlCEventSent, "break delivered via helper, not kill");
        Check(true, "parent process survived break");

        a.WriteText("echo AFTER_BREAK_A\r\n");
        Check(ra.WaitFor("AFTER_BREAK_A", 15), "tab A prompt returned, sleep interrupted");
        Check(a.ProcessId == pidA && a.IsRunning, "tab A same shell process, state kept");

        b.WriteText("echo STILL_B\r\n");
        Check(rb.WaitFor("STILL_B", 15), "tab B untouched by tab A break");
        Check(b.ProcessId == pidB && b.IsRunning, "tab B same shell process");

        // Idle-prompt break: must not kill the shell either.
        PipeBreakResult idle = b.Break();
        Console.WriteLine("IDLE-BREAK-RESULT=" + idle);
        Check(idle == PipeBreakResult.CtrlCEventSent, "idle break delivered via helper");
        b.WriteText("echo AFTER_IDLE_B\r\n");
        Check(rb.WaitFor("AFTER_IDLE_B", 15), "tab B answers after idle break");
        Check(b.ProcessId == pidB && b.IsRunning, "tab B shell not respawned by idle break");

        // U25: stubborn native child tree. Launch a child
        // pwsh sleeper from tab A, then Respawn (the break
        // escalation path). Old code killed only the shell
        // and orphaned the child; KillTree must kill both
        // and verify. Also a chatty loop must not matter:
        // escalation no longer cancels on output (UI logic).
        a.WriteText("$p = Start-Process pwsh -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 120' -PassThru; echo CHILD_PID_IS_$($p.Id)\r\n");
        Check(ra.WaitFor("CHILD_PID_IS_", 15), "child sleeper launched from tab A");
        int childPid = 0;
        // Wait for the OUTPUT line (marker + digits), not the
        // echoed command which contains the marker first.
        for (int i = 0; i < 150 && childPid == 0; i++)
        {
            string t = ra.Text;
            int m = t.LastIndexOf("CHILD_PID_IS_");
            if (m >= 0 && m + 13 < t.Length && char.IsDigit(t[m + 13]))
                break;
            Thread.Sleep(100);
        }
        string textA = ra.Text;
        int at = textA.LastIndexOf("CHILD_PID_IS_");
        if (at >= 0)
        {
            string tail = textA.Substring(at + 13);
            string digits = "";
            foreach (char c in tail)
            {
                if (char.IsDigit(c)) digits += c;
                else if (digits.Length > 0) break;
            }
            int.TryParse(digits, out childPid);
        }
        Console.WriteLine("CHILD-PID=" + childPid);
        Check(childPid > 0, "child pid parsed");
        bool childAliveBefore = false;
        try { childAliveBefore = !System.Diagnostics.Process.GetProcessById(childPid).HasExited; }
        catch { }
        Check(childAliveBefore, "child alive before respawn");
        a.Respawn();
        Thread.Sleep(500);
        bool childAliveAfter = false;
        try { childAliveAfter = !System.Diagnostics.Process.GetProcessById(childPid).HasExited; }
        catch { childAliveAfter = false; }
        Check(!childAliveAfter, "U25 child tree killed by respawn, not orphaned");
        var ra2 = new Reader(a);
        a.WriteText("echo AFTER_RESPAWN_A\r\n");
        Check(ra2.WaitFor("AFTER_RESPAWN_A", 15), "tab A new shell answers after tree kill");

        a.Dispose();
        b.Dispose();
        Console.WriteLine("VERDICT " + (_fail == 0 ? "PASS" : "FAIL")
            + " checks=" + _checks + " failures=" + _fail);
        return _fail == 0 ? 0 : 1;
    }
}

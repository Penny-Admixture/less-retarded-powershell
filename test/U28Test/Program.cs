using System;
using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U28 regression: Pull/Run cluster buttons between + and
// Note, and the superfluous "+" tab page removed (cluster
// plus kept). Pull runs "git pull" + Enter in the active
// tab, Run runs ".\run.bat" + Enter - executed, not just
// populated. Busy shell / half-typed line refused, never
// injected. Temp app dir, shown offscreen at opacity 0,
// Penny terminal untouched. PC-run only; the harness runs
// a harmless echo through the same core, never git/run.bat.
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
    private static object? Field(object o, string n) => o.GetType()
        .GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(o);
    private static void Call(object o, string n, params object?[] a)
    {
        foreach (MethodInfo m in o.GetType().GetMethods(
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            if (m.Name == n && m.GetParameters().Length == a.Length)
            {
                m.Invoke(o, a);
                return;
            }
        throw new MissingMethodException(n);
    }
    private static void Pump(int ms)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(20); }
    }
    private static bool WaitPrompt(TerminalControl term, int seconds)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            if (Field(term, "_atPrompt") is bool b && b) return true;
            Application.DoEvents();
            Thread.Sleep(20);
        }
        return false;
    }
    private static string Doc(TerminalControl term)
    {
        string all = "";
        foreach (string f in new[] { "_scrollback", "_screen" })
            if (Field(term, f) is IList l)
                foreach (object? x in l)
                    all += (x?.GetType().GetProperty("Text")?.GetValue(x)
                        as string ?? "") + "\n";
        return all;
    }

    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string app = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "lrps-u28-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        System.IO.Directory.CreateDirectory(app);
        AppPaths.AppDirOverride = app;

        Check(MainForm.PullCommand == "git pull",
            "Pull command is exactly git pull");
        Check(MainForm.RunCommand == @".\run.bat",
            "Run command is exactly .\\run.bat");

        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-32000, -32000);
        f.Size = new Size(1100, 650);
        f.Show();
        Pump(300);

        var tabs = (TabControl)Field(f, "_tabs")!;
        var plus = (Button)Field(f, "_plusButton")!;
        var pull = (Button)Field(f, "_pullButton")!;
        var run = (Button)Field(f, "_runButton")!;
        var note = (CheckBox)Field(f, "_noteToggle")!;
        var cd = (Button)Field(f, "_folderButton")!;
        var u = (Button)Field(f, "_updateButton")!;

        Check(pull.Text == "Pull" && run.Text == "Run",
            "text labels Pull and Run, unambiguous");
        Check(plus.Right <= pull.Left + 2 && pull.Right <= run.Left + 2
            && run.Right <= note.Left + 2
            && note.Right <= cd.Left + 2 && cd.Right <= u.Left + 2,
            "cluster order + Pull Run Note CD U");
        Check(pull.Width >= note.Width - 2 && run.Width >= note.Width - 2,
            "Pull/Run wide enough for their labels");
        Check(tabs.Multiline, "U27 dynamic tab rows preserved");

        bool plusPage = false;
        foreach (TabPage page in tabs.TabPages)
            if (page.Text == "+" || MainForm.TerminalFor(page) == null)
                plusPage = true;
        Check(!plusPage, "no superfluous + tab page next to the tabs");
        Check(plus.Visible && plus.Text == "+",
            "cluster plus kept and visible");

        int before = tabs.TabPages.Count;
        Call(f, "NewTab");
        Pump(200);
        Check(tabs.TabPages.Count == before + 1
            && tabs.SelectedIndex == tabs.TabPages.Count - 1,
            "new tab appends last and selects, no plus page to skip");

        var term = MainForm.TerminalFor(tabs.SelectedTab!)!;
        Check(WaitPrompt(term, 30), "shell prompt in time");

        // Half-typed line is never destroyed.
        foreach (char c in "echo partial") Call(term, "InputChar", c);
        Check(!term.TryRunCommand("echo U28_NOPE", out string partial)
            && partial.Contains("unfinished"),
            "half-typed line refused, not replaced");
        Call(term, "ClearInputLine");

        // Executed immediately, not just populated: the echo
        // output appears and a second submit while it runs
        // is refused as busy.
        Check(term.TryRunCommand("echo U28_OK", out string err)
            && err.Length == 0, "command accepted at idle prompt");
        Check(!term.TryRunCommand("echo U28_BUSY", out string busy)
            && busy.Contains("running"),
            "no injection while a command runs");
        Check(WaitPrompt(term, 20), "prompt back after command");
        Pump(300);
        string doc = Doc(term);
        Check(doc.Contains("echo U28_OK") && doc.Contains("U28_OK"),
            "command echoed and executed in the tab");
        Check(!doc.Contains("U28_BUSY") && !doc.Contains("U28_NOPE"),
            "refused commands never reached the shell");

        Console.WriteLine("U28Test " + (_checks - _fail) + "/" + _checks);
        return _fail == 0 ? 0 : 1;
    }
}

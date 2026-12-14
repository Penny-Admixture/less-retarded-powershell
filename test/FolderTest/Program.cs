using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using LessRetardedPowershell;

// U15 headless verification: folder picker CD core. Real
// TerminalControl, hidden form, real pipe pwsh, temp app dir.
// The native dialog itself is not opened; cancel is the plain
// DialogResult check in MainForm.PickFolder.
internal static class Program
{
    private static TerminalControl? _c;
    private static int _step, _fail, _checks, _dirEvents;
    private static DateTime _deadline;
    private static bool _done;
    private static string _target = "";

    private static void Check(bool ok, string name)
    {
        _checks++;
        Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name);
        if (!ok) _fail++;
    }
    private static object? Field(string n) => typeof(TerminalControl)
        .GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(_c);
    private static bool AtPrompt() => Field("_atPrompt") is bool b && b;
    private static void Call(string n, params object[] a) => typeof(TerminalControl)
        .GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(_c, a);
    private static List<string> Lines(string f)
    {
        var r = new List<string>();
        if (Field(f) is IList l) foreach (object? x in l)
            r.Add(x?.GetType().GetProperty("Text")?.GetValue(x) as string ?? "");
        return r;
    }
    private static string Doc() => string.Join("\n", Lines("_scrollback")) + "\n" + string.Join("\n", Lines("_screen"));
    private static void Type(string s) { foreach (char ch in s) Call("InputChar", ch); }
    private static void Finish()
    {
        if (_done) return; _done = true;
        Console.WriteLine("RESULT " + (_checks - _fail) + "/" + _checks);
        Application.Exit();
    }

    [STAThread]
    private static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lrps-foldertest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        AppPaths.AppDirOverride = dir;
        _target = Path.Combine(dir, "Penny's [literal] folder $x");
        Directory.CreateDirectory(_target);
        var form = new Form { ShowInTaskbar = false, Opacity = 0 };
        _c = new TerminalControl { Size = new System.Drawing.Size(1600, 720) };
        _c.DirectoryChanged += (s, e) => _dirEvents++;
        form.Controls.Add(_c);
        _ = form.Handle; _ = _c.Handle;
        _deadline = DateTime.UtcNow.AddSeconds(30);
        var t = new System.Windows.Forms.Timer { Interval = 200 };
        t.Tick += (s, e) => Step(); t.Start();
        Application.Run();
        Environment.Exit(_fail == 0 ? 0 : 1);
    }

    private static void Step()
    {
        if (_done || _c == null) return;
        if (!AtPrompt())
        {
            if (DateTime.UtcNow > _deadline) { Check(false, "prompt in time step " + _step); Finish(); }
            return;
        }
        _deadline = DateTime.UtcNow.AddSeconds(20);
        switch (_step)
        {
            case 0:
                Check(TerminalControl.BuildChangeDirectoryCommand(@"C:\a b\Penny's [x] $y")
                    == @"Set-Location -LiteralPath 'C:\a b\Penny''s [x] $y'",
                    "escaping: spaces, doubled apostrophe, literal brackets and dollar");
                Check(!_c.TryChangeDirectory(Path.Combine(_target, "missing"), out string missing)
                    && missing.Contains("does not exist"), "missing folder refused");
                Type("echo partial");
                Check(!_c.TryChangeDirectory(_target, out string partial)
                    && partial.Contains("unfinished"), "partly typed line not destroyed");
                Check(Doc().Contains("echo partial"), "partial line still visible");
                Call("ClearInputLine");
                Check(_c.TryChangeDirectory(_target, out string err) && err.Length == 0,
                    "cd accepted at idle prompt");
                Check(!_c.TryChangeDirectory(_target, out string busy)
                    && busy.Contains("running"), "no injection while command runs");
                _step = 1; break;
            case 1:
                Check(string.Equals(_c.CurrentDirectory, _target,
                    StringComparison.OrdinalIgnoreCase),
                    "real pwsh landed in spaces/apostrophe/brackets/dollar folder: " + _c.CurrentDirectory);
                Check(_dirEvents > 0, "DirectoryChanged fired for session save");
                Check(Doc().Contains("Set-Location -LiteralPath"), "command echoed in transcript");
                Type("echo U15_OK"); Call("SubmitInputLine"); _step = 2; break;
            case 2:
                Check(Doc().Contains("U15_OK"), "typing and shell still work after cd");
                _c.SelectAll(); string all = _c.GetSelectedText(); _c.ClearSelection();
                Check(all.Contains("PS ") && all.Contains("U15_OK"), "Ctrl+A whole session intact");
                Finish(); break;
        }
    }
}

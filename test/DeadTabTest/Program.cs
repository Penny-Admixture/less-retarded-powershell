using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using LessRetardedPowershell;

// U16 headless verification: dead tab restart, rename dialog layout,
// duplicate numbering. Real TerminalControl and pipe pwsh, hidden
// form, temp app dir. Penny's terminal and clipboard untouched.
internal static class Program
{
    private static TerminalControl? _c;
    private static int _step, _fail, _checks, _restarted;
    private static DateTime _deadline, _deadSince;
    private static bool _done;
    private static string _target = "", _log = "";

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
    private static void Key(Keys k) => Call("OnKeyDown", new KeyEventArgs(k));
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
    private static void Collect(Control c, Point origin, List<(Control C, Rectangle R)> all)
    {
        foreach (Control x in c.Controls)
        {
            var at = new Point(origin.X + x.Left, origin.Y + x.Top);
            all.Add((x, new Rectangle(at, x.Size)));
            Collect(x, at, all);
        }
    }
    private static void StaticChecks()
    {
        Check(MainForm.NextDuplicateTitle("finn-game", new[] { "finn-game" }) == "finn-game (1)",
            "duplicate finn-game gets (1)");
        Check(MainForm.NextDuplicateTitle("finn-game (exited)", new[] { "finn-game (exited)", "finn-game (1)" }) == "finn-game (2)",
            "exited stripped and collision gives (2)");
        Check(MainForm.NextDuplicateTitle("finn-game (1)", new[] { "finn-game", "finn-game (1)", "FINN-GAME (2)" }) == "finn-game (3)",
            "duplicating a copy continues family, case-insensitive");
        Check(MainForm.NextDuplicateTitle("finn-game", new[] { "finn-game", "finn-game (2)" }) == "finn-game (1)",
            "lowest unused number");
        Check(SessionStore.StripExitedSuffix("finn-game (1) (exited)") == "finn-game (1)",
            "restart suffix strip keeps duplicate number");

        using var d = new RenameDialog("finn-game");
        _ = d.Handle;
        d.PerformLayout();
        var all = new List<(Control C, Rectangle R)>();
        Collect(d, Point.Empty, all);
        int labels = 0, boxes = 0, buttons = 0;
        bool inside = true, boxTall = false;
        foreach (var (c, r) in all)
        {
            if (c is Label) labels++;
            if (c is TextBox) { boxes++; boxTall = r.Height >= c.Font.Height + 4 && r.Width >= 300; }
            if (c is Button) buttons++;
            if (r.Left < 0 || r.Top < 0 || r.Right > d.ClientSize.Width || r.Bottom > d.ClientSize.Height)
                inside = false;
            Console.WriteLine("DIALOG " + c.GetType().Name + " " + r + " client=" + d.ClientSize);
        }
        Check(labels == 1 && boxes == 1 && buttons == 2, "rename dialog has label, text box, OK and Cancel");
        Check(inside, "every rename control fully inside client area");
        Check(boxTall, "rename text box full height and wide");
        Check(d.ClientSize.Height >= 100, "rename client area not eaten by title bar: " + d.ClientSize);
    }

    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string dir = Path.Combine(Path.GetTempPath(), "lrps-u16-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        _target = Path.Combine(dir, "finn-game");
        Directory.CreateDirectory(_target);
        AppPaths.AppDirOverride = Path.Combine(dir, "app");
        Directory.CreateDirectory(AppPaths.AppDirOverride);
        StaticChecks();
        var form = new Form { ShowInTaskbar = false, Opacity = 0 };
        _c = new TerminalControl { Size = new Size(3200, 900), StartingDirectory = _target };
        _log = _c.LogPath;
        _c.ProcessRestarted += (s, e) => _restarted++;
        form.Controls.Add(_c);
        _ = form.Handle; _ = _c.Handle;
        _deadline = DateTime.UtcNow.AddSeconds(30);
        var t = new System.Windows.Forms.Timer { Interval = 150 };
        t.Tick += (s, e) => Step(); t.Start();
        Application.Run();
        Environment.Exit(_fail == 0 ? 0 : 1);
    }

    private static void Step()
    {
        if (_done || _c == null) return;
        if (DateTime.UtcNow > _deadline) { Check(false, "in time step " + _step + " doc=" + Doc()); Finish(); return; }
        switch (_step)
        {
            case 0:
                if (!AtPrompt()) return;
                Check(string.Equals(_c.CurrentDirectory, _target, StringComparison.OrdinalIgnoreCase), "started in target");
                Type("echo U16_BEFORE"); Call("SubmitInputLine"); _step = 1; break;
            case 1:
                if (!AtPrompt()) return;
                Type("exit"); Call("SubmitInputLine"); _step = 2; break;
            case 2:
                if (!_c.IsExited) return;
                _deadSince = DateTime.UtcNow; _step = 3; break;
            case 3:
                if (DateTime.UtcNow < _deadSince.AddMilliseconds(700)) return;
                Check(_c.IsExited && _restarted == 0, "no auto-respawn loop");
                Check(Doc().Contains("[shell exited, code 0 (0x00000000). Press Enter to restart in " + _target + ".]"),
                    "clear exited note with directory");
                _c.SelectAll();
                Check(_c.GetSelectedText().Contains("U16_BEFORE"), "dead tab Ctrl+A text copyable");
                _c.ClearSelection();
                Call("OnKeyPress", new KeyPressEventArgs('x'));
                Check(Field("_inputLine")?.ToString()?.Length == 0, "dead typing buffers nothing");
                Key(Keys.Return); _step = 4; break;
            case 4:
                if (!AtPrompt()) return;
                Check(!_c.IsExited && _restarted == 1, "Enter restarted same tab and fired suffix-clear event");
                Check(string.Equals(_c.CurrentDirectory, _target, StringComparison.OrdinalIgnoreCase), "restarted in last prompt directory");
                Check(Doc().Contains("U16_BEFORE") && _c.LogPath == _log && File.Exists(_log), "scrollback and same log preserved");
                Call("HistoryPrev");
                Check(Doc().Contains("exit"), "Up history still works after restart");
                Call("ClearInputLine");
                Type("echo U16_AFTER"); Call("SubmitInputLine"); _step = 5; break;
            case 5:
                if (!AtPrompt()) return;
                Check(Doc().Contains("U16_AFTER"), "new shell reader works");
                Type("exit"); Call("SubmitInputLine"); _step = 6; break;
            case 6:
                if (!_c.IsExited) return;
                Key(Keys.C | Keys.Control | Keys.Shift); _step = 7; break;
            case 7:
                if (!AtPrompt()) return;
                Check(!_c.IsExited && _restarted == 2, "Ctrl+Shift+C also restarts dead tab");
                Check(string.Equals(_c.CurrentDirectory, _target, StringComparison.OrdinalIgnoreCase), "second restart same directory");
                Finish(); break;
        }
    }
}

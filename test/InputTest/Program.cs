using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using LessRetardedPowershell;

// U14 headless verification: typed characters visible before Enter.
// Real TerminalControl, hidden form, real pipe pwsh, temp app dir,
// clipboard untouched (PasteText is the clipboard-free core).
internal static class Program
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetUpdateRect(IntPtr h, out RECT r, bool erase);
    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr h, IntPtr r);

    private static TerminalControl? _c;
    private static int _step, _fail, _checks;
    private static DateTime _deadline;
    private static bool _done;
    private static int _invalidated;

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
    private static int CountLines(string s)
    {
        int n = 0;
        foreach (string l in Doc().Split('\n')) if (l.Contains(s)) n++;
        return n;
    }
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
        string dir = Path.Combine(Path.GetTempPath(), "lrps-inputtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        AppPaths.AppDirOverride = dir;
        var form = new Form { ShowInTaskbar = false, Opacity = 0 };
        _c = new TerminalControl { Size = new System.Drawing.Size(1280, 720) };
        form.Controls.Add(_c);
        _ = form.Handle; _ = _c.Handle;
        _c.Invalidated += (s, e) => _invalidated++;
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
                int before = _invalidated;
                Type("echo U14_TYPEDX");
                Check(Doc().Contains("echo U14_TYPEDX"), "typed chars in grid before Enter");
                Check(_invalidated > before,
                    "typing invalidated paint (the U14 bug)");
                Call("BackspaceInput");
                Check(Doc().Contains("echo U14_TYPED") && !Doc().Contains("U14_TYPEDX"), "backspace edits visible line");
                Call("HomeInput");
                Check(Field("_inputCursor") is int h && h == 0, "home");
                Call("EndInput");
                Call("MoveInputCursor", -1); Call("MoveInputCursor", 1);
                Check(Field("_inputCursor") is int e2 && e2 == 14, "end and arrows");
                Call("SubmitInputLine"); _step = 1; break;
            case 1:
                Check(CountLines("U14_TYPED") == 2, "command plus output exactly once, no duplicate echo");
                Call("PasteText", "echo U14_PASTE");
                Check(Doc().Contains("echo U14_PASTE"), "paste visible before Enter");
                Call("SubmitInputLine"); _step = 2; break;
            case 2:
                Check(CountLines("U14_PASTE") == 2, "pasted command ran once");
                Call("HistoryPrev");
                Check(Doc().Contains("echo U14_PASTE"), "history up visible");
                Call("ClearInputLine");
                _c.SelectAll(); string all = _c.GetSelectedText(); _c.ClearSelection();
                Check(all.Contains("PS ") && all.Contains("U14_TYPED"), "Ctrl+A whole session with prompt");
                Type("cls"); Call("SubmitInputLine"); _step = 3; break;
            case 3:
                string log = "";
                using (var s = new FileStream(_c.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var rd = new StreamReader(s, Encoding.UTF8)) log = rd.ReadToEnd();
                Check(log.Contains("U14_TYPED"), "log keeps typed command/output after cls");
                Check(Lines("_screen")[0].StartsWith("PS "), "cls still works");
                Finish(); break;
        }
    }
}

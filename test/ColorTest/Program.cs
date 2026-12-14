using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using LessRetardedPowershell;

// U17 headless verification: command-block colors. Real
// TerminalControl, hidden form, real pipe pwsh, temp app dir.
// Clipboard and Penny's running terminal are untouched.
internal static class Program
{
    private static readonly Color Sky = Color.FromArgb(159, 216, 255);
    private static readonly Color Yellow = Color.FromArgb(255, 255, 0);
    private static readonly Color Green = Color.FromArgb(0, 255, 0);
    private static readonly Color Cyan = Color.FromArgb(0, 255, 255);
    private static readonly Color Blue = Color.FromArgb(0, 0, 255);
    private static readonly Color Pink = Color.FromArgb(255, 126, 182);
    private static readonly Color Red = Color.FromArgb(255, 0, 0);
    private static readonly Color Orange = Color.FromArgb(255, 128, 0);

    private static TerminalControl? _c;
    private static int _step, _fail, _checks;
    private static DateTime _deadline;
    private static bool _done;

    private sealed class Row
    {
        public string Text = string.Empty;
        public List<Color> Fore = new List<Color>();
    }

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
    private static void Type(string s) { foreach (char ch in s) Call("InputChar", ch); }
    private static void Submit(string s) { Type(s); Call("SubmitInputLine"); }

    private static List<Row> Rows(string field)
    {
        var result = new List<Row>();
        if (Field(field) is not IList lines) return result;
        foreach (object? line in lines)
        {
            if (line == null) continue;
            var row = new Row
            {
                Text = line.GetType().GetProperty("Text")?.GetValue(line) as string ?? string.Empty
            };
            if (line.GetType().GetField("Cells")?.GetValue(line) is IList cells)
                foreach (object? cell in cells)
                    row.Fore.Add(cell?.GetType().GetField("Fore")?.GetValue(cell) is Color c ? c : Color.Empty);
            result.Add(row);
        }
        return result;
    }
    private static List<Row> Doc()
    {
        var r = Rows("_scrollback"); r.AddRange(Rows("_screen")); return r;
    }
    private static bool SpanIs(Row? row, string text, Color color)
    {
        if (row == null) return false;
        int start = row.Text.IndexOf(text, StringComparison.Ordinal);
        if (start < 0 || start + text.Length > row.Fore.Count) return false;
        for (int i = start; i < start + text.Length; i++)
            if (row.Fore[i].ToArgb() != color.ToArgb()) return false;
        return true;
    }
    private static Row? Find(Func<Row, bool> test)
    {
        foreach (Row r in Doc()) if (test(r)) return r;
        return null;
    }
    private static Row? LastPrompt()
    {
        Row? found = null;
        foreach (Row r in Doc())
            if (r.Text.StartsWith("PS ", StringComparison.Ordinal)) found = r;
        return found;
    }
    private static bool PromptIs(Color color) => SpanIs(LastPrompt(), "PS ", color);
    private static void Finish()
    {
        if (_done) return; _done = true;
        Console.WriteLine("RESULT " + (_checks - _fail) + "/" + _checks);
        Application.Exit();
    }

    [STAThread]
    private static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lrps-colortest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        AppPaths.AppDirOverride = dir;

        var palette = typeof(TerminalControl).GetField("RainbowColors",
            BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as Color[];
        Color[] expected = { Red, Orange, Yellow, Green, Cyan, Blue, Pink };
        bool paletteOk = palette != null && palette.Length == expected.Length;
        if (paletteOk)
            for (int i = 0; i < expected.Length; i++)
                if (palette![i].ToArgb() != expected[i].ToArgb()) paletteOk = false;
        Check(paletteOk, "palette order with bright pink FF7EB6 replacing FF00FF");
        object? def = typeof(TerminalControl).GetField("DefaultFore",
            BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        Check(def is Color d && d.ToArgb() == Sky.ToArgb(), "default is sky blue 9FD8FF");

        var form = new Form { ShowInTaskbar = false, Opacity = 0 };
        _c = new TerminalControl
        {
            Size = new Size(900, 720),
            StartingDirectory = Path.GetPathRoot(dir)
        };
        _c.AppendSessionNote("U17_UNATTACHED");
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
                Check(SpanIs(Find(r => r.Text == "U17_UNATTACHED"), "U17_UNATTACHED", Sky),
                    "unattached startup note is sky blue");
                Check(PromptIs(Yellow), "first prompt yellow");
                Submit("Write-Output U17_ONE; Write-Output U17_TWO");
                _step = 1; break;
            case 1:
                Check(SpanIs(Find(r => r.Text.Contains("Write-Output U17_ONE")),
                    "Write-Output U17_ONE; Write-Output U17_TWO", Yellow),
                    "typed command matches yellow prompt");
                Check(SpanIs(Find(r => r.Text == "U17_ONE"), "U17_ONE", Yellow)
                    && SpanIs(Find(r => r.Text == "U17_TWO"), "U17_TWO", Yellow),
                    "multiline default output matches yellow prompt");
                Check(PromptIs(Green), "next prompt green");
                Submit("[Console]::WriteLine([char]27+'[91mU17_RED'+[char]27+'[0mU17_AFTER')");
                _step = 2; break;
            case 2:
                Row? ansi = Find(r => r.Text == "U17_REDU17_AFTER");
                Check(SpanIs(ansi, "U17_RED", Red), "explicit ANSI bright red preserved");
                Check(SpanIs(ansi, "U17_AFTER", Green), "ANSI reset returns to green block");
                Check(PromptIs(Cyan), "prompt after ANSI cyan");
                Call("SubmitInputLine"); // blank Enter
                _step = 3; break;
            case 3:
                Check(PromptIs(Blue), "blank Enter advances to blue prompt");
                int cols = Field("_cols") is int n ? n : 80;
                Submit("[Console]::WriteLine(('W'*" + (cols + 20) + ")+'U17_WRAP_END')");
                _step = 4; break;
            case 4:
                Check(SpanIs(Find(r => r.Text.Contains("U17_WRAP_END") && !r.Text.StartsWith("PS ")),
                    "U17_WRAP_END", Blue), "wrapped output tail stays blue");
                Check(PromptIs(Pink), "next prompt is bright pink");
                Submit("Write-Output U17_PINK");
                _step = 5; break;
            case 5:
                Check(SpanIs(Find(r => r.Text.Contains("Write-Output U17_PINK")),
                    "Write-Output U17_PINK", Pink), "pink typed command");
                Check(SpanIs(Find(r => r.Text == "U17_PINK"), "U17_PINK", Pink),
                    "pink output");
                Check(PromptIs(Red), "successive prompt red");
                Submit("cls");
                _step = 6; break;
            case 6:
                List<Row> screen = Rows("_screen");
                Check(screen.Count > 0 && SpanIs(screen[0], "PS ", Orange),
                    "cls leaves orange prompt at screen row zero");
                Check(SpanIs(Find(r => r.Text == "U17_PINK"), "U17_PINK", Pink),
                    "scrollback keeps block colors after cls");
                _c.SelectAll(); string all = _c.GetSelectedText(); _c.ClearSelection();
                Check(all.Contains("U17_PINK") && !all.Contains("\x1b"),
                    "Ctrl+A plain text has history and no color codes");
                string log = string.Empty;
                using (var s = new FileStream(_c.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var rd = new StreamReader(s, Encoding.UTF8)) log = rd.ReadToEnd();
                Check(log.Contains("U17_PINK") && !log.Contains("\x1b"),
                    "log plain text has history and no color codes");
                Finish(); break;
        }
    }
}

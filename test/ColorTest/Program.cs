using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using LessRetardedPowershell;

// U18 headless verification: seven solids, fifteen patterned
// command blocks, then repeat. Real TerminalControl, hidden form,
// real pipe pwsh, temp app dir. Clipboard and Penny's running
// terminal are untouched. Also renders the proof sheet named by
// LRPS_PROOF_PATH at actual terminal font size with a 3x inset.
internal static class Program
{
    private static readonly Color Sky = Color.FromArgb(159, 216, 255);
    private static readonly Color Yellow = Color.FromArgb(255, 255, 0);
    private static readonly Color Green = Color.FromArgb(0, 255, 0);
    private static readonly Color Periwinkle = Color.FromArgb(143, 168, 255);
    private static readonly Color Blue = Color.FromArgb(0, 0, 255);
    private static readonly Color Pink = Color.FromArgb(255, 126, 182);
    private static readonly Color Red = Color.FromArgb(255, 0, 0);
    private static readonly Color Orange = Color.FromArgb(255, 128, 0);

    private static TerminalControl? _c;
    private static int _prompt, _fail, _checks;
    private static DateTime _deadline;
    private static bool _done, _clsOk;
    private static readonly List<string> _styles = new List<string>();

    private sealed class Row
    {
        public string Text = string.Empty;
        public List<Color> Fore = new List<Color>();
        public List<int> Pattern = new List<int>();
    }

    private static void Check(bool ok, string name)
    {
        _checks++;
        Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name);
        if (!ok) _fail++;
    }
    private static object? Field(string n) => typeof(TerminalControl)
        .GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(_c);
    private static object? Static(string n) => typeof(TerminalControl)
        .GetField(n, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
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
                {
                    row.Fore.Add(cell?.GetType().GetField("Fore")?.GetValue(cell) is Color c ? c : Color.Empty);
                    row.Pattern.Add(cell?.GetType().GetField("Pattern")?.GetValue(cell) is int p ? p : -99);
                }
            result.Add(row);
        }
        return result;
    }
    private static List<Row> Doc()
    {
        var r = Rows("_scrollback"); r.AddRange(Rows("_screen")); return r;
    }
    private static bool SpanIs(Row? row, string text, Color? color, int pattern)
    {
        if (row == null) return false;
        int start = row.Text.IndexOf(text, StringComparison.Ordinal);
        if (start < 0 || start + text.Length > row.Fore.Count) return false;
        for (int i = start; i < start + text.Length; i++)
        {
            if (row.Pattern[i] != pattern) return false;
            if (color.HasValue && row.Fore[i].ToArgb() != color.Value.ToArgb()) return false;
        }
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

        var palette = Static("RainbowColors") as Color[];
        Color[] expected = { Yellow, Green, Periwinkle, Blue, Pink, Red, Orange };
        bool paletteOk = palette != null && palette.Length == expected.Length;
        if (paletteOk)
            for (int i = 0; i < expected.Length; i++)
                if (palette![i].ToArgb() != expected[i].ToArgb()) paletteOk = false;
        Check(paletteOk, "solids in seen order, periwinkle 8FA8FF replaces cyan");
        var names = Static("PatternNames") as string[];
        Check(names != null && names.Length == 15, "fifteen pattern presets, 22-step cycle");
        if (names != null)
            for (int i = 0; i < names.Length; i++) Console.WriteLine("PATTERN " + i + ": " + names[i]);
        Check(Static("DefaultFore") is Color d && d.ToArgb() == Sky.ToArgb(),
            "unattached default stays sky blue 9FD8FF");

        var other = new TerminalControl();
        object? otherCycle = typeof(TerminalControl).GetField("_cycleIndex",
            BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(other);
        Check(otherCycle is int n && n == -1, "second tab has independent cycle state");
        other.Dispose();

        var form = new Form { ShowInTaskbar = false, Opacity = 0 };
        _c = new TerminalControl
        {
            Size = new Size(900, 720),
            StartingDirectory = Path.GetPathRoot(dir)
        };
        _c.AppendSessionNote("U18_UNATTACHED");
        form.Controls.Add(_c);
        _ = form.Handle; _ = _c.Handle;
        _deadline = DateTime.UtcNow.AddSeconds(30);
        var t = new System.Windows.Forms.Timer { Interval = 100 };
        t.Tick += (s, e) => Step(); t.Start();
        Application.Run();
        Environment.Exit(_fail == 0 ? 0 : 1);
    }

    private static void Step()
    {
        if (_done || _c == null) return;
        if (!AtPrompt())
        {
            if (DateTime.UtcNow > _deadline) { Check(false, "prompt in time " + _prompt); Finish(); }
            return;
        }
        _deadline = DateTime.UtcNow.AddSeconds(20);
        Row? prompt = LastPrompt();
        if (prompt == null || prompt.Fore.Count == 0) return;
        _styles.Add(prompt.Pattern[0] >= 0
            ? "pattern:" + prompt.Pattern[0]
            : "solid:" + prompt.Fore[0].ToArgb().ToString("X8"));
        int cols = Field("_cols") is int c ? c : 80;

        switch (_prompt)
        {
            case 0:
                Check(SpanIs(Find(r => r.Text == "U18_UNATTACHED"), "U18_UNATTACHED", Sky, -1),
                    "unattached startup note is sky blue");
                Submit("Write-Output U18_ONE; Write-Output U18_TWO"); break;
            case 1:
                Check(SpanIs(Find(r => r.Text.Contains("Write-Output U18_ONE")),
                    "Write-Output U18_ONE; Write-Output U18_TWO", Yellow, -1)
                    && SpanIs(Find(r => r.Text == "U18_ONE"), "U18_ONE", Yellow, -1)
                    && SpanIs(Find(r => r.Text == "U18_TWO"), "U18_TWO", Yellow, -1),
                    "solid typed and multiline output match prompt");
                Submit("[Console]::WriteLine([char]27+'[91mU18_SRED'+[char]27+'[0mU18_SAFTER')"); break;
            case 2:
                Row? ansi = Find(r => r.Text == "U18_SREDU18_SAFTER");
                Check(SpanIs(ansi, "U18_SRED", Red, -1) && SpanIs(ansi, "U18_SAFTER", Green, -1),
                    "solid explicit ANSI preserved and reset returns to block");
                Call("SubmitInputLine"); break;
            case 3:
                Submit("[Console]::WriteLine(('W'*" + (cols + 20) + ")+'U18_WRAP_END')"); break;
            case 4:
                Check(SpanIs(Find(r => r.Text.Contains("U18_WRAP_END") && !r.Text.StartsWith("PS ")),
                    "U18_WRAP_END", Blue, -1), "solid wrapped output stays in block");
                Submit("Write-Output U18_PINK"); break;
            case 7:
                Submit("Write-Output U18_PATTERN; [Console]::WriteLine([char]27+'[91mU18_PRED'+[char]27+'[0mU18_PAFTER')"); break;
            case 8:
                Check(SpanIs(Find(r => r.Text.Contains("Write-Output U18_PATTERN")),
                    "Write-Output U18_PATTERN", null, 0)
                    && SpanIs(Find(r => r.Text == "U18_PATTERN"), "U18_PATTERN", null, 0),
                    "pattern typed and default output match prompt");
                Row? pansi = Find(r => r.Text == "U18_PREDU18_PAFTER");
                Check(SpanIs(pansi, "U18_PRED", Red, -1) && SpanIs(pansi, "U18_PAFTER", null, 0),
                    "pattern explicit ANSI solid and reset returns to pattern");
                Submit("cls"); break;
            case 9:
                List<Row> screen = Rows("_screen");
                _clsOk = screen.Count > 0 && SpanIs(screen[0], "PS ", null, 2);
                Submit("[Console]::WriteLine(('P'*" + (cols + 20) + ")+'U18_PWRAP_END')"); break;
            case 10:
                Check(_clsOk, "cls leaves next pattern prompt at screen row zero");
                Check(SpanIs(Find(r => r.Text.Contains("U18_PWRAP_END") && !r.Text.StartsWith("PS ")),
                    "U18_PWRAP_END", null, 2), "pattern wrapped output stays in block");
                Call("SubmitInputLine"); break;
            case 22:
                FinalChecks(); Finish(); return;
            default:
                Call("SubmitInputLine"); break;
        }
        _prompt++;
    }

    private static Bitmap Glyph(int pattern, char ch)
    {
        return (Bitmap)typeof(TerminalControl).GetMethod("GetPatternGlyph",
            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(_c, new object[] { pattern, ch })!;
    }

    private static void FinalChecks()
    {
        var expected = new List<string>();
        foreach (Color c in new[] { Yellow, Green, Periwinkle, Blue, Pink, Red, Orange })
            expected.Add("solid:" + c.ToArgb().ToString("X8"));
        for (int i = 0; i < 15; i++) expected.Add("pattern:" + i);
        expected.Add(expected[0]);
        bool order = _styles.Count == 23;
        if (order)
            for (int i = 0; i < 23; i++) if (_styles[i] != expected[i]) order = false;
        Check(order, "23 prompts are 7 solids, 15 patterns, then yellow repeat");
        Check(new HashSet<string>(_styles.GetRange(0, 22)).Count == 22,
            "no style repeats inside the 22-step cycle");
        Check(SpanIs(Find(r => r.Text == "U18_PATTERN"), "U18_PATTERN", null, 0),
            "scrollback keeps pattern after cls and full cycle");

        bool pixels = true;
        for (int p = 0; p < 15; p++)
        {
            var colors = new HashSet<int>();
            Bitmap b = Glyph(p, 'M');
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    Color c = b.GetPixel(x, y);
                    if (c.A > 128) colors.Add(c.ToArgb() & 0x00FFFFFF);
                }
            Console.WriteLine("PATTERN-PIXELS " + p + " colors=" + colors.Count);
            if (colors.Count < 2) pixels = false;
        }
        Check(pixels, "every pattern has at least two visible glyph colors at real size");
        Bitmap cursor = Glyph(0, '\0');
        Check(cursor.GetPixel(0, 0).A == 255
            && cursor.GetPixel(cursor.Width - 1, cursor.Height - 1).A == 255,
            "pattern cursor tile is full cell");

        _c!.SelectAll(); string all = _c.GetSelectedText(); _c.ClearSelection();
        Check(all.Contains("U18_PATTERN") && !all.Contains("\x1b"),
            "Ctrl+A plain text has history and no style codes");
        string log;
        using (var s = new FileStream(_c.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var rd = new StreamReader(s, Encoding.UTF8)) log = rd.ReadToEnd();
        Check(log.Contains("U18_PATTERN") && !log.Contains("\x1b"),
            "log plain text has history and no style codes");

        string proof = Environment.GetEnvironmentVariable("LRPS_PROOF_PATH")
            ?? Path.Combine(Path.GetTempPath(), "lrps-u18-proof.png");
        RenderProof(proof);
        Check(File.Exists(proof) && new FileInfo(proof).Length > 10000,
            "proof sheet rendered");
        Console.WriteLine("PROOF=" + proof + " bytes=" + new FileInfo(proof).Length
            + " cell=" + _c.CharWidth + "x" + _c.LineHeight);

        using var canvas = new Bitmap(900, 720);
        using Graphics g = Graphics.FromImage(canvas);
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 5000; i++)
            g.DrawImageUnscaled(Glyph(i % 15, (char)('A' + i % 26)), (i % 80) * _c.CharWidth, (i / 80 % 30) * _c.LineHeight);
        watch.Stop();
        Console.WriteLine("PERF cached-5000-ms=" + watch.ElapsedMilliseconds);
        Check(watch.ElapsedMilliseconds < 2000, "5000 cached patterned glyph draws under 2 seconds");
    }

    private static void DrawSample(Graphics g, string text, int x, int y, Color? solid, int pattern)
    {
        var font = (Font)Field("_font")!;
        if (pattern < 0)
        {
            TextRenderer.DrawText(g, text, font, new Point(x, y), solid!.Value,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            return;
        }
        for (int i = 0; i < text.Length; i++)
            if (text[i] != ' ')
                g.DrawImageUnscaled(Glyph(pattern, text[i]), x + i * _c!.CharWidth, y);
    }

    private static void RenderProof(string path)
    {
        string[] names = (string[])Static("PatternNames")!;
        Color[] solids = (Color[])Static("RainbowColors")!;
        string[] solidNames = { "yellow", "green", "periwinkle", "blue", "bright pink", "red", "orange" };
        int rowH = _c!.LineHeight * 3 + 10;
        int width = 980;
        int height = 58 + rowH * 22 + 16;
        using var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(image);
        g.Clear(Color.FromArgb(10, 14, 20));
        using var title = new Font("Segoe UI", 15f, FontStyle.Bold);
        using var label = new Font("Segoe UI", 10f);
        TextRenderer.DrawText(g, "Less Retarded PowerShell U18 - actual size, then 3x inset",
            title, new Point(16, 12), Color.White);
        for (int i = 0; i < 22; i++)
        {
            int y = 58 + i * rowH;
            bool pattern = i >= 7;
            string name = (i + 1) + ". " + (pattern ? names[i - 7] : solidNames[i]);
            TextRenderer.DrawText(g, name, label, new Point(16, y + 2), Color.White);
            DrawSample(g, "PS C:\\finn-game> dir Ag9", 330, y,
                pattern ? null : solids[i], pattern ? i - 7 : -1);

            string inset = "PS> Ag9";
            using var small = new Bitmap(inset.Length * _c.CharWidth, _c.LineHeight,
                PixelFormat.Format32bppArgb);
            using (Graphics sg = Graphics.FromImage(small))
            {
                sg.Clear(Color.FromArgb(10, 14, 20));
                DrawSample(sg, inset, 0, 0, pattern ? null : solids[i], pattern ? i - 7 : -1);
            }
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(small, new Rectangle(700, y, small.Width * 3, small.Height * 3));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        image.Save(path, ImageFormat.Png);
    }
}

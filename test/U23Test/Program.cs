using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U23 regression: note title height, 60/40 divider ratio
// persistence, tab colors + swatch menu, new-tab unused color,
// per-tab history after restart, already-selected tab click
// focus, and wrapped-prompt detection. Temp app dir, shown
// offscreen at opacity 0, Penny terminal untouched.
internal static class Program
{
    private static int _checks, _fail;
    private static string _app = "";

    private static void Check(bool ok, string name)
    {
        _checks++;
        Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name);
        Console.Out.Flush();
        if (!ok) _fail++;
    }
    private static object? Field(object o, string n) => o.GetType()
        .GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(o);
    private static object? Call(object o, string n, params object[] a)
    {
        foreach (MethodInfo m in o.GetType().GetMethods(
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            if (m.Name == n && m.GetParameters().Length == a.Length)
                return m.Invoke(o, a);
        throw new MissingMethodException(n);
    }
    private static TabControl Tabs(MainForm f) => (TabControl)Field(f, "_tabs")!;
    private static List<TabPage> Pages(MainForm f)
    {
        var r = new List<TabPage>();
        foreach (TabPage p in Tabs(f).TabPages) if (p.Text != "+") r.Add(p);
        return r;
    }
    private static TerminalControl Term(TabPage p) => MainForm.TerminalFor(p)!; // U29 host panel
    private static string ColorOf(TabPage p) => p.Tag as string ?? "";
    private static void Pump(int ms)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(20); }
    }
    private static MainForm OpenForm()
    {
        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-32000, -32000);
        f.Size = new Size(1600, 900);
        f.Show();
        Pump(250);
        return f;
    }

    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string root = Path.Combine(Path.GetTempPath(),
            "lrps-u23-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        _app = Path.Combine(root, "app");
        string cloudDir = Path.Combine(root, "cloud-fastlane");
        string otherDir = Path.Combine(root, "other");
        foreach (string d in new[] { _app, cloudDir, otherDir,
            Path.Combine(_app, "histories") })
            Directory.CreateDirectory(d);
        string cloudId = Guid.NewGuid().ToString("D");
        string otherId = Guid.NewGuid().ToString("D");
        File.WriteAllText(Path.Combine(_app, "histories", cloudId + ".txt"),
            "git pull\n.\\\\run.bat\n");
        string Esc(string s) => s.Replace("\\", "\\\\");
        // Pre-U23 session: absolute note width 640 on a 1600 form
        // is exactly the 60/40 screenshot ratio; no colors.
        File.WriteAllText(Path.Combine(_app, "session.json"),
            "{\"version\":1,\"noteVisible\":true,\"noteWidth\":640,\"tabs\":[" +
            "{\"id\":\"" + cloudId + "\",\"directory\":\"" + Esc(cloudDir) +
            "\",\"title\":\"cloud-fastlane\"}," +
            "{\"id\":\"" + otherId + "\",\"directory\":\"" + Esc(otherDir) +
            "\",\"title\":\"other\"}]}");
        AppPaths.AppDirOverride = _app;

        MainForm f = OpenForm();
        List<TabPage> p = Pages(f);
        Check(p.Count == 2, "two restored tabs");
        double ratio = (double)Field(f, "_noteWidthRatio")!;
        Check(Math.Abs(ratio - 0.40) < 0.02,
            "pre-U23 width migrates to about 40 percent note ratio");
        var panel = (Panel)Field(f, "_notePanel")!;
        Check(Math.Abs(panel.Width - f.ClientSize.Width * 0.40) <= 3,
            "divider lays out terminal about 60, note about 40");
        var title = (Label)Field(f, "_noteTitle")!;
        int topBar = (int)Call(f, "TopBarHeight")!;
        Check(title.Height == topBar && title.Height >= 30,
            "note title strip is full top-bar height, no clipping");

        Check(TabColors.IsPaletteColor(ColorOf(p[0]))
            && TabColors.IsPaletteColor(ColorOf(p[1]))
            && ColorOf(p[0]) != ColorOf(p[1]),
            "existing tabs assigned distinct palette colors");

        Tabs(f).SelectedTab = p[0];
        Pump(150);
        Check(title.Text == "Note - cloud-fastlane"
            && title.BackColor == TabColors.Parse(ColorOf(p[0])),
            "note header takes selected tab color");
        Check(title.ForeColor == TabColors.TextOn(title.BackColor),
            "note header text contrast follows fill");

        // History restored from the tab GUID file; Up recalls it.
        TerminalControl cloud = Term(p[0]);
        Call(cloud, "HistoryPrev");
        string input = Field(cloud, "_inputLine")!.ToString()!;
        Check(input == ".\\run.bat", "cloud Up after restart is .\\run.bat");
        Call(cloud, "HistoryNext");

        // Already-selected tab click must refocus terminal even
        // when the note box had the keyboard.
        var noteBox = (TextBox)Field(f, "_noteBox")!;
        noteBox.Focus();
        Pump(80);
        Rectangle rect = Tabs(f).GetTabRect(0);
        Call(f, "Tabs_MouseDown", Tabs(f),
            new MouseEventArgs(MouseButtons.Left, 1,
                rect.X + rect.Width / 2, rect.Y + rect.Height / 2, 0));
        Pump(150);
        Check(cloud.Focused, "clicking selected tab refocuses terminal for Up");

        // Swatch menu order and geometry.
        Field(f, "_tabMenuTarget");
        f.GetType().GetField("_tabMenuTarget",
            BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(f, p[0]);
        var realMenu = (ContextMenuStrip)Call(f, "BuildTabMenu")!;
        var labels = new List<string>();
        foreach (ToolStripItem item in realMenu.Items)
            labels.Add(item is ToolStripSeparator ? "|"
                : item is ToolStripControlHost ? "SWATCHES" : item.Text ?? "");
        Check(string.Join(",", labels) ==
            "New Tab,Duplicate Tab,Close Tab,Rename,|,Open Log,Save Log As,|,Tab Color,SWATCHES,|,Start with Windows",
            "swatches between dividers below Save Log As, above Start with Windows");
        var host = (ToolStripControlHost)Call(f, "BuildSwatchHost",
            new ContextMenuStrip())!;
        var swatches = (Panel)host.Control;
        Check(swatches.Height == Math.Max(30, swatches.Width / 7 + 8),
            "swatches are one row of 7, clickable");
        // U26: dropdown layout already places the host at the
        // menu text left edge; a left margin double-counted the
        // gutter (black square left of yellow). Margin moved to
        // the right, menu width unchanged.
        Check(host.Margin.Left == 0
            && host.Margin.Right
                == GhostMenus.ImageMarginWidth(new ContextMenuStrip()),
            "swatch panel scooted one cell left, no black placeholder");
        // U26 separator: line spans longest menu text, centered,
        // equal blank space both sides.
        (int sepLeft, int sepRight) = GhostMenus.SeparatorLine(400, 285);
        Check(sepRight - sepLeft == 285
            && Math.Abs(sepLeft - (400 - sepRight)) <= 1,
            "separator line symmetric inset, spans Start with Windows text");
        int textWidth = TextRenderer.MeasureText(
            "Start with Windows", new ContextMenuStrip().Font).Width;
        Check(Math.Abs(swatches.Width - Math.Max(120, textWidth)) <= 2,
            "swatch panel right aligns with Start with Windows text end");

        // Click first swatch: assigns, persists, note header follows.
        int cellW = swatches.Width / 7;
        swatches.GetType().GetMethod("OnMouseClick",
            BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(swatches, new object[] {
                new MouseEventArgs(MouseButtons.Left, 1, cellW / 2, 15, 0) });
        Pump(80);
        Check(ColorOf(p[0]) == TabColors.Palette[0].Hex
            && title.BackColor == TabColors.Parse(ColorOf(p[0])),
            "swatch click assigns tab and note header color");
        string session = File.ReadAllText(Path.Combine(_app, "session.json"));
        Check(session.Contains("\"color\": \"" + TabColors.Palette[0].Hex + "\"")
            && session.Contains("\"noteWidthRatio\""),
            "color and divider ratio persisted in session.json");

        // New tabs take unused colors until palette exhausted.
        var seen = new HashSet<string>();
        foreach (TabPage page in Pages(f)) seen.Add(ColorOf(page));
        bool unusedOk = true;
        while (Pages(f).Count < TabColors.Palette.Length)
        {
            Call(f, "NewTab");
            Pump(60);
            string c = ColorOf(Pages(f)[Pages(f).Count - 1]);
            if (seen.Contains(c)) unusedOk = false;
            seen.Add(c);
        }
        Check(unusedOk && seen.Count == TabColors.Palette.Length,
            "new tabs auto-assign random unused colors");
        Call(f, "NewTab");
        Pump(60);
        Check(TabColors.IsPaletteColor(ColorOf(Pages(f)[Pages(f).Count - 1])),
            "palette exhausted: new tab still gets a palette color");

        // Drag ratio persists across restart.
        f.GetType().GetField("_noteWidthRatio",
            BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(f, 0.33);
        Call(f, "LayoutMain");
        Call(f, "SaveSession");
        string cloudColor = ColorOf(Pages(f)[0]);
        f.Close();
        Pump(200);
        MainForm f2 = OpenForm();
        Check(Math.Abs((double)Field(f2, "_noteWidthRatio")! - 0.33) < 0.001,
            "divider ratio survives restart");
        Check(ColorOf(Pages(f2)[0]) == cloudColor,
            "tab color survives restart");
        Tabs(f2).SelectedTab = Pages(f2)[0];
        Pump(120);
        Call(Term(Pages(f2)[0]), "HistoryPrev");
        Check(Field(Term(Pages(f2)[0]), "_inputLine")!.ToString() == ".\\run.bat",
            "history survives second restart");
        f2.Close();
        Pump(150);

        // Wrapped prompt detection on a narrow terminal.
        var narrow = new TerminalControl(Guid.NewGuid().ToString("D"));
        narrow.Size = new Size(420, 300);
        _ = narrow.Handle;
        Pump(100);
        Call(narrow, "AppendText",
            "\r\nPS C:\\Users\\llm_development\\cloud-fastlane> ");
        Pump(80);
        Check(Field(narrow, "_atPrompt") is bool at && at,
            "wrapped long-directory prompt is detected");
        Check(narrow.CurrentDirectory.EndsWith("cloud-fastlane"),
            "wrapped prompt directory parsed");

        Console.WriteLine((_checks - _fail) + "/" + _checks);
        return _fail == 0 ? 0 : 1;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U21 regression: real MainForm, hidden window, temp app dir.
// Per-tab sidecar note keyed by the U19 stable GUID: switch,
// debounced autosave, flush on switch, cursor memory, new tab
// blank, duplicate snapshot then diverge, rename keeps note,
// close retains the orphan file, toggle and width persist across
// a full form restart. Penny terminal and real app data untouched.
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
    private static void Call(object o, string n, params object[] a)
    {
        foreach (MethodInfo m in o.GetType().GetMethods(BindingFlags.NonPublic | BindingFlags.Instance))
            if (m.Name == n && m.GetParameters().Length == a.Length) { m.Invoke(o, a); return; }
        throw new MissingMethodException(n);
    }
    private static TabControl Tabs(MainForm f) => (TabControl)Field(f, "_tabs")!;
    private static TextBox Box(MainForm f) => (TextBox)Field(f, "_noteBox")!;
    private static List<TabPage> Pages(MainForm f)
    {
        var r = new List<TabPage>();
        foreach (TabPage p in Tabs(f).TabPages) if (p.Text != "+") r.Add(p);
        return r;
    }
    private static TerminalControl Term(TabPage p) => MainForm.TerminalFor(p)!; // U29 host panel
    private static string NoteFile(string id) =>
        Path.Combine(_app, "notes", id + ".txt");
    private static string Read(string id) =>
        File.Exists(NoteFile(id)) ? File.ReadAllText(NoteFile(id)) : "<missing>";
    private static void Pump(int ms)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(20); }
    }
    private static void Select(MainForm f, TabPage p)
    {
        Tabs(f).SelectedTab = p;
        Pump(120);
    }
    private static MainForm OpenForm()
    {
        // The form must actually be Shown, offscreen at opacity 0:
        // a never-shown form reports every child Visible=false and
        // TabControl never raises SelectedIndexChanged, so the note
        // stayed bound to the last restored tab (PC run 14/24,
        // 2026-12-17). Shown-but-invisible is the real app state.
        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new System.Drawing.Point(-32000, -32000);
        f.Size = new System.Drawing.Size(1600, 900);
        f.Show();
        Pump(200);
        return f;
    }

    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string root = Path.Combine(Path.GetTempPath(),
            "lrps-u21-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        _app = Path.Combine(root, "app");
        string aDir = Path.Combine(root, "notes-tab");
        string bDir = Path.Combine(root, "coding-tab");
        foreach (string d in new[] { _app, aDir, bDir })
            Directory.CreateDirectory(d);
        string Esc(string s) => s.Replace("\\", "\\\\");
        // Pre-U21 session: no note fields at all.
        File.WriteAllText(Path.Combine(_app, "session.json"),
            "{\"version\":1,\"tabs\":[" +
            "{\"directory\":\"" + Esc(aDir) + "\",\"title\":\"Penny Marie Notes\"}," +
            "{\"directory\":\"" + Esc(bDir) + "\",\"title\":\"coding apparatus\"}]}");
        AppPaths.AppDirOverride = _app;

        MainForm f = OpenForm();
        List<TabPage> p = Pages(f);
        string aId = Term(p[0]).TabId, bId = Term(p[1]).TabId;
        Check(p.Count == 2 && aId != bId, "two tabs, distinct GUIDs");
        Check((bool)Field(f, "_noteVisible")!
            && ((Panel)Field(f, "_notePanel")!).Visible,
            "pre-U21 session shows the panel by default");
        Check(Tabs(f).Right < f.ClientSize.Width
            && ((Panel)Field(f, "_notePanel")!).Right == f.ClientSize.Width,
            "panel lined up on the right, tabs take the rest");
        Check(((Button)Field(f, "_updateButton")!).Right <= Tabs(f).Right,
            "U button stays on the tab strip, not under the note");

        Select(f, p[0]);
        Check(Box(f).Text == "", "first tab note starts blank");
        Box(f).Text = "notes tab important stuff\r\nsecond line";
        Pump(800);
        Check(Read(aId) == "notes tab important stuff\r\nsecond line",
            "debounced autosave writes notes/<guid>.txt");
        Check(!File.Exists(NoteFile(aId) + ".tmp"), "no temp file left behind");

        Box(f).Select(6, 3);
        Select(f, p[1]);
        Check(Box(f).Text == ""
            && ((Label)Field(f, "_noteTitle")!).Text.Contains("coding apparatus"),
            "switching tabs swaps in that tab blank note and title");
        Box(f).Text = "coding only";
        // No pump past the debounce: the switch itself must flush.
        Select(f, p[0]);
        Check(Read(bId) == "coding only", "tab switch flushes unsaved text");
        Check(Box(f).Text.StartsWith("notes tab"), "first note comes back");
        Check(Box(f).SelectionStart == 6 && Box(f).SelectionLength == 3,
            "cursor and selection remembered per tab");
        Check(((List<string>)Field(Term(p[0]), "_history")!).Count == 0,
            "note typing never enters shell history");

        Call(f, "NewTab");
        p = Pages(f);
        Check(p.Count == 3 && Box(f).Text == "", "new tab note blank");

        Select(f, p[1]);
        Call(f, "DuplicateTab", p[1]);
        p = Pages(f);
        string dupId = Term(p[3]).TabId;
        Check(dupId != bId && Box(f).Text == "coding only",
            "duplicate gets new GUID and note snapshot");
        Box(f).Text = "dup diverged";
        Select(f, p[1]);
        Check(Box(f).Text == "coding only" && Read(dupId) == "dup diverged",
            "duplicate and source diverge");

        f.RenameTab(p[1], "renamed coding");
        Check(Box(f).Text == "coding only"
            && ((Label)Field(f, "_noteTitle")!).Text.Contains("renamed coding"),
            "rename keeps the note, title follows");

        Call(f, "CloseTab", p[3]);
        Check(Read(dupId) == "dup diverged",
            "closing a tab retains its note file");

        var toggle = (CheckBox)Field(f, "_noteToggle")!;
        toggle.Checked = false;
        Pump(100);
        Check(!((Panel)Field(f, "_notePanel")!).Visible
            && Tabs(f).Width == f.ClientSize.Width,
            "toggle off gives the whole window back to tabs");
        toggle.Checked = true;
        Pump(100);
        f.GetType().GetField("_noteWidthRatio",
            BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(f, 500.0 / f.ClientSize.Width);
        Call(f, "LayoutMain");
        Call(f, "SaveSession");
        string session = File.ReadAllText(Path.Combine(_app, "session.json"));
        Check(session.Contains("\"noteVisible\": true")
            && session.Contains("\"noteWidth\": 500")
            && session.Contains("\"noteWidthRatio\""),
            "toggle and width ratio persisted in session.json");

        Box(f).Text = "coding only, edited last second";
        f.Close();
        Pump(200);
        Check(Read(bId) == "coding only, edited last second",
            "window close flushes the note");

        MainForm f2 = OpenForm();
        List<TabPage> p2 = Pages(f2);
        Check(p2.Count == 3 && Term(p2[0]).TabId == aId && Term(p2[1]).TabId == bId,
            "restart restores the same tab GUIDs");
        Check(Math.Abs((int)Field(f2, "_noteWidth")! - 500) <= 2
            && (bool)Field(f2, "_noteVisible")!,
            "restart restores panel width and visibility");
        Select(f2, p2[0]);
        Check(Box(f2).Text.StartsWith("notes tab"), "restart note A intact");
        Select(f2, p2[1]);
        Check(Box(f2).Text == "coding only, edited last second",
            "restart note B intact");
        f2.Close();
        Pump(200);

        Console.WriteLine((_checks - _fail) + "/" + _checks);
        return _fail == 0 ? 0 : 1;
    }
}

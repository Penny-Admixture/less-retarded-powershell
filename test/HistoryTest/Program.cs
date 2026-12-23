using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U19 regression: real MainForm, real pipe pwsh, hidden window,
// temp app dir. Exact reported sequence across finn-game, coding
// apparatus, and cloud-fastlane tabs, plus cursor isolation, new
// tab, duplicate divergence, rename/reorder, dead restart, and a
// full form restart. Penny terminal and real app data untouched.
internal static class Program
{
    private static int _checks, _fail;
    private static string _app = "", _legacy = "";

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
    private static List<TabPage> Pages(MainForm f)
    {
        var r = new List<TabPage>();
        foreach (TabPage p in Tabs(f).TabPages) if (p.Text != "+") r.Add(p);
        return r;
    }
    private static TerminalControl Term(TabPage p) => MainForm.TerminalFor(p)!; // U29 host panel
    private static bool AtPrompt(TerminalControl c) => Field(c, "_atPrompt") is bool b && b;
    private static List<string> History(TerminalControl c) =>
        new List<string>((List<string>)Field(c, "_history")!);
    private static int Index(TerminalControl c) => (int)Field(c, "_historyIndex")!;
    private static string Input(TerminalControl c) => Field(c, "_inputLine")!.ToString()!;
    private static bool Same(List<string> a, params string[] b) =>
        a.Count == b.Length && a.TrueForAll(x => true) && string.Join("\n", a) == string.Join("\n", b);
    private static void Pump(int ms)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(20); }
    }
    private static bool Wait(Func<bool> yes, int seconds = 30)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            Application.DoEvents();
            if (yes()) return true;
            Thread.Sleep(30);
        }
        return yes();
    }
    private static void Select(MainForm f, TabPage p)
    {
        Tabs(f).SelectedTab = p;
        Pump(120);
    }
    private static void Submit(TerminalControl c, string command)
    {
        if (!Wait(() => AtPrompt(c))) throw new TimeoutException("prompt before " + command);
        Call(c, "ClearInputLine");
        foreach (char ch in command) Call(c, "InputChar", ch);
        Call(c, "SubmitInputLine");
        if (!Wait(() => AtPrompt(c) || c.IsExited)) throw new TimeoutException("prompt after " + command);
    }
    private static void SizeTerm(TerminalControl c)
    {
        c.Dock = DockStyle.None;
        // 1600 px is only 79 cols at Penny PC DPI; the 83-char
        // coding-apparatus temp prompt wrapped and DetectPrompt
        // could not see it. 3200 matches the proven DeadTabTest.
        c.Size = new System.Drawing.Size(3200, 900);
    }
    private static bool EnsurePrompt(TerminalControl c)
    {
        SizeTerm(c);
        _ = c.Handle;
        if (Wait(() => AtPrompt(c), 6)) return true;
        // Hidden layout can wrap the first prompt. A raw blank line
        // asks pwsh for a fresh prompt without touching app history.
        Call(c, "SendTextRaw", "\r\n");
        return Wait(() => AtPrompt(c));
    }
    private static MainForm OpenForm()
    {
        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        try { f.PerformLayout(); } catch { }
        foreach (TabPage p in Pages(f)) SizeTerm(Term(p));
        _ = f.Handle;
        foreach (TabPage p in Pages(f)) _ = Term(p).Handle;
        Pump(200);
        return f;
    }

    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string root = Path.Combine(Path.GetTempPath(),
            "lrps-u19-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        _app = Path.Combine(root, "app");
        string finnDir = Path.Combine(root, "finn-game");
        string codingDir = Path.Combine(root, "coding-apparatus");
        string cloudDir = Path.Combine(root, "cloud-fastlane");
        foreach (string d in new[] { _app, finnDir, codingDir, cloudDir })
            Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(codingDir, "run.bat"),
            "@echo off\r\necho CODING_RUN\r\n");
        _legacy = ".\\\\run.bat\nlegacy mixed command\n";
        File.WriteAllText(Path.Combine(_app, "history.txt"), _legacy);
        string Esc(string s) => s.Replace("\\", "\\\\");
        File.WriteAllText(Path.Combine(_app, "session.json"),
            "{\"version\":1,\"tabs\":[" +
            "{\"directory\":\"" + Esc(finnDir) + "\",\"title\":\"finn-game\"}," +
            "{\"directory\":\"" + Esc(codingDir) + "\",\"title\":\"coding apparatus\"}," +
            "{\"directory\":\"" + Esc(cloudDir) + "\",\"title\":\"cloud-fastlane\"}]}");
        AppPaths.AppDirOverride = _app;

        MainForm f = OpenForm();
        List<TabPage> p = Pages(f);
        TerminalControl finn = Term(p[0]), coding = Term(p[1]), cloud = Term(p[2]);
        Check(p.Count == 3 && finn.TabId != coding.TabId && coding.TabId != cloud.TabId,
            "pre-U19 three tabs receive distinct stable GUIDs");
        Check(History(finn).Count == 0 && History(coding).Count == 0 && History(cloud).Count == 0,
            "legacy mixed history seeds no tab");
        Check(!ReferenceEquals(Field(finn, "_history"), Field(coding, "_history"))
            && !ReferenceEquals(Field(coding, "_history"), Field(cloud, "_history")),
            "history lists are separate objects");
        Check(EnsurePrompt(finn) && EnsurePrompt(coding) && EnsurePrompt(cloud),
            "three real shells reach prompts");

        Select(f, p[0]); Submit(finn, "echo FINN_ONE"); Submit(finn, "echo FINN_TWO");
        Select(f, p[1]); Submit(coding, "echo CODING_ONE");
        Select(f, p[2]); Submit(cloud, "echo CLOUD_ONE"); Submit(cloud, "echo CLOUD_TWO");

        Select(f, p[0]); Call(finn, "HistoryPrev");
        Check(Input(finn) == "echo FINN_TWO", "finn Up is finn newest");
        Call(finn, "HistoryPrev");
        Check(Input(finn) == "echo FINN_ONE", "finn Up again walks older");
        Call(finn, "HistoryNext");
        Check(Input(finn) == "echo FINN_TWO", "finn Down walks newer");
        Call(finn, "HistoryNext");
        Check(Input(finn) == "" && Index(finn) == -1, "finn Down returns to saved empty line");

        Select(f, p[1]); Call(coding, "HistoryPrev");
        Check(Input(coding) == "echo CODING_ONE", "coding Up is coding only");
        Call(coding, "HistoryNext");
        Select(f, p[2]); Call(cloud, "HistoryPrev");
        Check(Input(cloud) == "echo CLOUD_TWO", "cloud Up is cloud only");
        Call(cloud, "HistoryNext");

        // Exact reported sequence.
        Select(f, p[1]); Submit(coding, ".\\run.bat");
        Select(f, p[2]); Call(cloud, "HistoryPrev");
        Check(Input(cloud) == "echo CLOUD_TWO",
            "exact regression: coding run.bat does not become cloud Up");
        int cloudIndex = Index(cloud);
        List<string> cloudBefore = History(cloud);
        Select(f, p[1]); Submit(coding, "echo CODING_AFTER");
        Check(string.Join("\n", History(cloud)) == string.Join("\n", cloudBefore)
            && Index(cloud) == cloudIndex && Input(cloud) == "echo CLOUD_TWO",
            "new coding command changes neither cloud list nor cursor/input");
        Call(cloud, "HistoryNext");

        Call(f, "NewTab");
        p = Pages(f);
        TerminalControl fresh = Term(p[3]);
        _ = fresh.Handle;
        Check(p.Count == 4 && History(fresh).Count == 0, "new tab starts clean");
        Check(EnsurePrompt(fresh), "new tab shell reaches prompt");
        Submit(fresh, "echo FRESH_ONLY");

        Call(f, "DuplicateTab", p[1]);
        p = Pages(f);
        TerminalControl dup = Term(p[4]);
        _ = dup.Handle;
        Check(dup.TabId != coding.TabId
            && string.Join("\n", History(dup)) == string.Join("\n", History(coding)),
            "duplicate gets new GUID and source history snapshot");
        Check(EnsurePrompt(dup), "duplicate shell reaches prompt");
        Submit(dup, "echo DUP_ONLY");
        Check(!History(coding).Contains("echo DUP_ONLY"), "duplicate command stays out of source");
        Submit(coding, "echo SOURCE_ONLY");
        Check(!History(dup).Contains("echo SOURCE_ONLY"), "source command stays out of duplicate");

        string codingId = coding.TabId;
        f.RenameTab(p[1], "renamed coding");
        TabPage moved = p[1];
        Tabs(f).TabPages.Remove(moved);
        Tabs(f).TabPages.Insert(0, moved);
        Call(f, "SaveSession");
        Check(Pages(f)[0] == moved && Term(moved).TabId == codingId,
            "rename and reorder keep tab identity");

        Select(f, p[2]); Submit(cloud, "exit");
        Check(Wait(() => cloud.IsExited), "cloud shell exits");
        Call(cloud, "OnKeyDown", new KeyEventArgs(Keys.Return));
        Check(Wait(() => AtPrompt(cloud)), "dead cloud tab restarts");
        Call(cloud, "HistoryPrev");
        Check(Input(cloud) == "exit" && History(cloud).Contains("echo CLOUD_ONE"),
            "dead restart keeps same tab history");
        Call(cloud, "HistoryNext");

        var ids = new List<string>(); var titles = new List<string>();
        var histories = new List<string>();
        foreach (TabPage page in Pages(f))
        {
            ids.Add(Term(page).TabId); titles.Add(page.Text);
            histories.Add(string.Join("\n", History(Term(page))));
        }
        Call(f, "SaveSession");
        // Do not Dispose the first form in-harness: disposing a
        // pipe stream with a blocked reader hangs the test UI.
        // Session is saved; a fresh MainForm below is the restart.
        Pump(300);

        MainForm f2 = OpenForm();
        List<TabPage> q = Pages(f2);
        bool restored = q.Count == ids.Count;
        for (int i = 0; restored && i < q.Count; i++)
            restored = Term(q[i]).TabId == ids[i] && q[i].Text == titles[i]
                && string.Join("\n", History(Term(q[i]))) == histories[i];
        Check(restored, "full restart restores order, titles, GUIDs, and each history");
        Check(q.TrueForAll(x => EnsurePrompt(Term(x))), "restored shells reach prompts");
        TerminalControl restoredCoding = Term(q[0]);
        Call(restoredCoding, "HistoryPrev");
        Check(Input(restoredCoding) == "echo SOURCE_ONLY",
            "renamed/reordered tab Up still belongs to that tab");
        Check(File.ReadAllText(Path.Combine(_app, "history.txt")) == _legacy,
            "legacy shared history byte-for-byte untouched");
        Check(Directory.GetFiles(Path.Combine(_app, "histories"), "*.txt").Length >= 5,
            "separate history files exist per tab");
        Console.WriteLine("RESULT " + (_checks - _fail) + "/" + _checks);
        Environment.Exit(_fail == 0 ? 0 : 1);
    }
}

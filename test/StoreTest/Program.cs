using System;
using System.Collections.Generic;
using System.IO;
using LessRetardedPowershell;

// VM console test for AppState.cs (U7-1): SessionStore +
// HistoryStore round trips, escaping, the 10,000-entry cap, corrupt
// input handling, and the exited-suffix strip. Runs in a fresh temp
// dir so it never touches a real session or history. Exit 0 = all
// checks pass, 1 = any fail. ASCII only.
internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name);
        if (!ok)
            _failures++;
    }

    private static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "lrps-storetest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Run(root);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
        Console.WriteLine(_failures == 0
            ? "STORE-TEST VERDICT: PASS"
            : "STORE-TEST VERDICT: FAIL (" + _failures + " checks failed)");
        Environment.Exit(_failures == 0 ? 0 : 1);
    }

    private static void Run(string root)
    {
        // Escape / Unescape round trip, including the tricky bytes.
        string tricky = "cd C:\\Users\\x\rmulti\r\nline\nend\\";
        Check(HistoryStore.Unescape(HistoryStore.Escape(tricky)) == tricky,
            "escape round trip (backslash, CR, LF)");
        Check(HistoryStore.Escape("a\\b") == "a\\\\b", "escape doubles backslash");
        Check(HistoryStore.Escape("a\rb\nc") == "a\\rb\\nc", "escape CR and LF");
        Check(HistoryStore.Unescape("a\\qb") == "a\\qb",
            "unescape keeps unknown \\x literally");
        Check(HistoryStore.Escape(string.Empty) == string.Empty, "escape empty stays empty");

        // History append + load round trip.
        string tabA = Guid.NewGuid().ToString("D");
        File.WriteAllText(Path.Combine(root, "history.txt"), "legacy mixed command\n");
        var history = new HistoryStore(root, tabA);
        Check(history.Load().Count == 0, "new tab ignores legacy shared history and starts clean");
        history.Append("echo one");
        history.Append("cd C:\\Users\\llm_development");
        history.Append(tricky);
        history.Append(string.Empty);
        List<string> loaded = history.Load();
        Check(loaded.Count == 3, "history load returns 3 appended commands (empty skipped)");
        Check(loaded.Count > 0 && loaded[0] == "echo one", "history first entry is echo one");
        Check(loaded.Count > 1 && loaded[1] == "cd C:\\Users\\llm_development",
            "history second entry keeps backslashes");
        Check(loaded.Count > 2 && loaded[2] == tricky,
            "history third entry survives CR/LF round trip");

        // History cap: 10,005 entries in, 10,000 out, oldest trimmed.
        string capRoot = Path.Combine(root, "cap");
        Directory.CreateDirectory(capRoot);
        var capped = new HistoryStore(capRoot, Guid.NewGuid().ToString("D"));
        for (int i = 0; i < 10005; i++)
            capped.Append("cmd" + i);
        List<string> cappedLoad = capped.Load();
        Check(cappedLoad.Count == HistoryStore.MaxEntries,
            "history load caps at 10000 entries");
        Check(cappedLoad.Count > 0 && cappedLoad[0] == "cmd5",
            "history cap keeps the most recent entries (first is cmd5)");
        Check(cappedLoad.Count > 0 && cappedLoad[cappedLoad.Count - 1] == "cmd10004",
            "history cap keeps the newest entry last");
        string[] fileLines = File.ReadAllLines(capped.HistoryPath);
        Check(fileLines.Length == HistoryStore.MaxEntries,
            "history file rewritten to 10000 lines after trim");

        var other = new HistoryStore(root, Guid.NewGuid().ToString("D"));
        Check(other.Load().Count == 0 && other.HistoryPath != history.HistoryPath,
            "different tab GUID has a different empty history file");
        Check(File.ReadAllText(Path.Combine(root, "history.txt")) == "legacy mixed command\n",
            "legacy shared history untouched");

        // Session save + load round trip.
        var session = new SessionStore(root);
        Check(session.Load() == null, "session load with no file is null");
        var data = new SessionData();
        data.Tabs.Add(new SessionTab { Directory = "C:\\Users\\llm_development", Title = "PowerShell" });
        data.Tabs.Add(new SessionTab { Directory = "C:\\Users\\llm_development\\finn-game", Title = "Fin game" });
        data.Tabs.Add(new SessionTab { Directory = "C:\\Users\\llm_development\\less-retarded-powershell", Title = "less retarded PowerShell" });
        session.Save(data);
        Check(!File.Exists(session.SessionPath + ".tmp"),
            "session save leaves no .tmp file behind");
        SessionData? back = session.Load();
        Check(back != null, "session load returns data after save");
        Check(back != null && back.Version == 1, "session version is 1");
        Check(back != null && back.Tabs.Count == 3, "session load returns 3 tabs");
        Check(back != null && back.Tabs[1].Directory == "C:\\Users\\llm_development\\finn-game"
            && back.Tabs[1].Title == "Fin game",
            "session second tab keeps directory and renamed title");
        Check(back != null && back.Tabs.TrueForAll(t => Guid.TryParse(t.Id, out _))
            && back.Tabs[0].Id != back.Tabs[1].Id && back.Tabs[1].Id != back.Tabs[2].Id,
            "pre-U19 tabs get distinct GUIDs on load");
        string json = File.ReadAllText(session.SessionPath);
        Check(json.Contains("\"version\": 1") && json.Contains("\"directory\"")
            && json.Contains("\"title\""),
            "session file uses camelCase version/tabs/directory/title");

        // Corrupt session file loads as null, never throws.
        File.WriteAllText(session.SessionPath, "{ this is not json");
        Check(session.Load() == null, "session load of corrupt JSON is null");
        File.WriteAllText(session.SessionPath, "{ \"version\": 2, \"tabs\": [] }");
        Check(session.Load() == null, "session load of wrong version is null");
        File.WriteAllText(session.SessionPath, "[]");
        Check(session.Load() == null, "session load of wrong shape is null");

        // Exited-suffix strip.
        Check(SessionStore.StripExitedSuffix("Fin game (exited)") == "Fin game",
            "strip removes trailing ' (exited)'");
        Check(SessionStore.StripExitedSuffix("PowerShell") == "PowerShell",
            "strip leaves a live title alone");
        Check(SessionStore.StripExitedSuffix("my (exited) tab") == "my (exited) tab",
            "strip only removes a trailing suffix");
    }
}

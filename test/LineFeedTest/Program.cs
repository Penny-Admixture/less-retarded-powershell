using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using LessRetardedPowershell;

// U20 regression: a bare LF from a pipe program must start the next
// line at column zero. Real TerminalControl parser, no handle, so
// no shell starts and Penny running terminal is untouched.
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
    private static void Feed(TerminalControl c, string s)
    {
        MethodInfo m = c.GetType().GetMethod("FeedChar",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (char ch in s) m.Invoke(c, new object[] { ch });
    }
    private static string Row(TerminalControl c, int i)
    {
        IList screen = (IList)Field(c, "_screen")!;
        object line = screen[i]!;
        return (string)line.GetType().GetProperty("Text",
            BindingFlags.Public | BindingFlags.Instance)!.GetValue(line)!;
    }
    private static int Col(TerminalControl c) => (int)Field(c, "_cursorCol")!;
    private static int CurRow(TerminalControl c) => (int)Field(c, "_cursorRow")!;
    private static TerminalControl Fresh()
    {
        var c = new TerminalControl();
        c.GetType().GetField("_cols", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(c, 200);
        return c;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string root = Path.Combine(Path.GetTempPath(),
            "lrps-u20-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        AppPaths.AppDirOverride = root;

        TerminalControl c = Fresh();
        Feed(c, "Already up to date.\nPS C:\\x> ");
        Check(Row(c, 0) == "Already up to date." && Row(c, 1) == "PS C:\\x>",
            "bare LF: next prompt at column zero");

        c = Fresh();
        Feed(c, "one\r\nPS C:\\x> ");
        Check(CurRow(c) == 1 && Row(c, 1) == "PS C:\\x>",
            "CRLF: exactly one row, column zero");

        c = Fresh();
        Feed(c, "progress 10%\rprogress 90%");
        Check(CurRow(c) == 0 && Row(c, 0) == "progress 90%",
            "CR alone: same row overwrite preserved");

        c = Fresh();
        Feed(c, "no newlinePS C:\\x> ");
        Check(CurRow(c) == 0 && Row(c, 0) == "no newlinePS C:\\x>",
            "no trailing newline: no invented line break");

        c = Fresh();
        Feed(c, "done   \nPS C:\\x> ");
        Check(Row(c, 1) == "PS C:\\x>" && CurRow(c) == 1,
            "trailing spaces plus bare LF: column zero");

        c = Fresh();
        Feed(c, "PS C:\\Users\\llm_development\\penny-marie-notes> git pull\r\n"
            + "Already up to date.\n"
            + "PS C:\\Users\\llm_development\\penny-marie-notes> ");
        Check(Row(c, 2) == "PS C:\\Users\\llm_development\\penny-marie-notes>",
            "git-pull-like exact regression: prompt not offset");

        c = Fresh();
        Feed(c, "abc\x1b" + "DX");
        Check(CurRow(c) == 1 && Row(c, 1) == "   X",
            "VT index ESC D: column preserved");

        c = Fresh();
        Feed(c, "abc\x1b[1SX");
        Check(Col(c) == 4 && Row(c, CurRow(c)).EndsWith("X"),
            "VT scroll up: column preserved");

        c = Fresh();
        Feed(c, "a\n\nPS C:\\x> ");
        Check(CurRow(c) == 2 && Row(c, 1) == "" && Row(c, 2) == "PS C:\\x>",
            "blank bare-LF line kept");

        Console.WriteLine("RESULT " + (_checks - _fail) + "/" + _checks);
        return _fail == 0 ? 0 : 1;
    }
}

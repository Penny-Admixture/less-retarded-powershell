using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U31 regression: balanced tab rows. Penny screenshot
// Dec 26 2026: first row ends short, second row long -
// native Multiline greedy wrap plus selected-row-at-
// bottom. Fix: fixed tab width when overflowing so rows
// carry about equal counts; single row natural widths.
// Temp app dir, offscreen opacity 0. PC-run only for the
// live part; pure layout math runs anywhere it builds.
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
    private static void SetField(object o, string n, object v) => o.GetType()
        .GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(o, v);
    private static object? CallRet(object o, string n)
    {
        foreach (MethodInfo m in o.GetType().GetMethods(
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            if (m.Name == n && m.GetParameters().Length == 0)
                return m.Invoke(o, null);
        throw new MissingMethodException(n);
    }
    private static void Call(object o, string n, params object?[] a)
    {
        foreach (MethodInfo m in o.GetType().GetMethods(
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            if (m.Name == n && m.GetParameters().Length == a.Length)
            {
                m.Invoke(o, a);
                return;
            }
        throw new MissingMethodException(n);
    }
    private static void Pump(int ms)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(20); }
    }
    private static int[] RowCounts(TabControl tabs)
    {
        var byTop = new Dictionary<int, int>();
        for (int i = 0; i < tabs.TabPages.Count; i++)
        {
            int top = tabs.GetTabRect(i).Top;
            byTop[top] = byTop.TryGetValue(top, out int c) ? c + 1 : 1;
        }
        return byTop.Values.ToArray();
    }

    [STAThread]
    private static int Main()
    {
        // Pure layout math.
        var one = MainForm.BalancedTabLayout(
            new[] { 100, 120, 90 }, 1000);
        Check(one.Rows == 1 && one.FixedWidth == 0,
            "single row keeps natural widths");
        var empty = MainForm.BalancedTabLayout(
            Array.Empty<int>(), 1000);
        Check(empty.Rows == 1 && empty.FixedWidth == 0,
            "empty tab list is one natural row");
        // Penny case: 25 tabs, natural 110 each, strip 1400.
        // Greedy would pack 12 + 13 uneven by width; fixed
        // width must give 2 rows, perRow 13, all fit.
        var penny = MainForm.BalancedTabLayout(
            Enumerable.Repeat(110, 25).ToArray(), 1400);
        Check(penny.Rows == 2 && penny.PerRow == 13
            && penny.PerRow * penny.FixedWidth <= 1400,
            "25 tabs balance 13/12 over 2 rows (fixed "
            + penny.FixedWidth + ")");
        // Uneven widths: a few very long titles.
        var uneven = MainForm.BalancedTabLayout(
            new[] { 300, 80, 80, 80, 300, 80, 80, 80, 300, 80 },
            900);
        Check(uneven.Rows >= 2 && uneven.FixedWidth > 0
            && uneven.PerRow * uneven.FixedWidth <= 900,
            "uneven widths still balance and fit (rows "
            + uneven.Rows + ", perRow " + uneven.PerRow + ")");
        // Many tabs: 60 tabs, 3+ rows, counts differ by <=1
        // per full row by construction of perRow.
        var many = MainForm.BalancedTabLayout(
            Enumerable.Repeat(110, 60).ToArray(), 1400);
        Check(many.Rows >= 4
            && many.PerRow == (60 + many.Rows - 1) / many.Rows
            && many.PerRow * many.FixedWidth <= 1400,
            "60 tabs balance over " + many.Rows + " rows");
        // Resize wider: fewer rows; narrower: more rows.
        var wide = MainForm.BalancedTabLayout(
            Enumerable.Repeat(110, 25).ToArray(), 2800);
        var narrow = MainForm.BalancedTabLayout(
            Enumerable.Repeat(110, 25).ToArray(), 700);
        Check(wide.Rows == 1 && wide.FixedWidth == 0
            && narrow.Rows > penny.Rows,
            "resize wider unwraps to natural, narrower adds rows");

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string app = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "lrps-u31-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        System.IO.Directory.CreateDirectory(app);
        AppPaths.AppDirOverride = app;

        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-32000, -32000);
        f.Size = new Size(1600, 800);
        f.Show();
        Pump(400);
        var tabs = (TabControl)Field(f, "_tabs")!;
        Check(tabs.SizeMode == TabSizeMode.Normal,
            "live: single row natural SizeMode");

        while (tabs.TabPages.Count < 18)
            Call(f, "NewTab");
        Pump(500);
        int[] counts = RowCounts(tabs);
        Check(counts.Length >= 2 && tabs.SizeMode == TabSizeMode.Fixed,
            "live: overflow switches to fixed width ("
            + counts.Length + " rows)");
        Check(counts.Max() - counts.Min() <= 1,
            "live: row counts balanced, differ by at most 1 ("
            + string.Join("/", counts) + ")");

        // Resize much wider: back toward fewer rows.
        f.Size = new Size(3200, 900);
        Pump(500);
        int[] wideCounts = RowCounts(tabs);
        Check(wideCounts.Length <= counts.Length,
            "live: wider window same-or-fewer rows ("
            + counts.Length + " -> " + wideCounts.Length + ")");

        // U31 scroll snap: scrolled up, streaming output
        // does not yank, Enter snaps, fresh prompt snaps.
        var term = MainForm.TerminalFor(tabs.SelectedTab!)!;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 200; i++)
            sb.Append("history line " + i + "\r\n");
        sb.Append("PS C:\\> ");
        Call(term, "AppendText", sb.ToString());
        Pump(300);
        int maxOff = (int)CallRet(term, "MaxOffset")!;
        Check(maxOff > 0, "scroll: history exceeds viewport (max "
            + maxOff + ")");
        SetField(term, "_scrollOffset", 0);
        SetField(term, "_followBottom", false);
        Call(term, "AppendText", "streaming output\r\n");
        Pump(200);
        Check((int)Field(term, "_scrollOffset")! == 0,
            "scroll: streaming output does not yank view down");
        Call(term, "SubmitInputLine");
        Pump(200);
        Check((int)Field(term, "_scrollOffset")!
                == (int)CallRet(term, "MaxOffset")!
            && (bool)Field(term, "_followBottom")!,
            "scroll: Enter snaps view to bottom");
        SetField(term, "_scrollOffset", 0);
        SetField(term, "_followBottom", false);
        SetField(term, "_atPrompt", false);
        Call(term, "AppendText", "PS C:\\> ");
        Pump(200);
        Check((int)Field(term, "_scrollOffset")!
                == (int)CallRet(term, "MaxOffset")!,
            "scroll: fresh prompt snaps view to bottom");

        Console.WriteLine("U31Test " + (_checks - _fail) + "/" + _checks);
        return _fail == 0 ? 0 : 1;
    }
}

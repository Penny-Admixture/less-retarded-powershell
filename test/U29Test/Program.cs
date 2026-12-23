using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U29 regression: tab wrap threshold subtracts the
// + Pull Run Note CD U cluster AND the live notes pane.
// Penny live Dec 23 2026: Pull/Run worked, adding tabs
// past the visible room did NOT add a second row until an
// absolute fuck ton, because the strip spanned the whole
// terminal width and the cluster only overlaid it. Now the
// strip is sized to actual available width, terminals host
// below at full width, rows unlimited (2nd/3rd/4th...),
// splitter drag and window resize rewrap live.
// Temp app dir, offscreen opacity 0. PC-run only.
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
    private static HashSet<int> RowTops(TabControl tabs)
    {
        var rows = new HashSet<int>();
        for (int i = 0; i < tabs.TabPages.Count; i++)
            rows.Add(tabs.GetTabRect(i).Top);
        return rows;
    }
    private static bool AllLeftOf(TabControl tabs, int x)
    {
        for (int i = 0; i < tabs.TabPages.Count; i++)
            if (tabs.GetTabRect(i).Right > x + 2)
                return false;
        return true;
    }

    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string app = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "lrps-u29-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        System.IO.Directory.CreateDirectory(app);
        AppPaths.AppDirOverride = app;

        // Pure width math: cluster and strip subtraction.
        Check(MainForm.ClusterWidthFor(40) == 40 * 3 + 68 * 3 + 12,
            "cluster width = + Pull Run Note CD U + gaps");
        Check(MainForm.TabStripWidthFor(1000, 336) == 660,
            "strip width subtracts cluster from host width");
        Check(MainForm.TabStripWidthFor(300, 336) == 120,
            "strip width floors instead of going negative");

        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-32000, -32000);
        f.Size = new Size(1600, 800);
        f.Show();
        Pump(400);

        var tabs = (TabControl)Field(f, "_tabs")!;
        var host = (Panel)Field(f, "_terminalHost")!;
        var plus = (Button)Field(f, "_plusButton")!;
        var notePanel = (Panel)Field(f, "_notePanel")!;

        Check(tabs.Multiline, "tab strip is multiline");
        Check(notePanel.Visible && notePanel.Width > 300,
            "notes pane visible at live width (" + notePanel.Width + ")");
        Check(tabs.Right <= plus.Left + 2,
            "strip ends before cluster, cluster not overlaid (strip right "
            + tabs.Right + ", plus left " + plus.Left + ")");
        Check(host.Width > tabs.Width && host.Right <= notePanel.Left,
            "terminal host full width under cluster, left of notes");
        Check(RowTops(tabs).Count == 1, "one row while tabs fit");

        // Six tabs: past strip room, well under old host-width
        // threshold. Must already be two rows (the live bug).
        while (tabs.TabPages.Count < 6)
            Call(f, "NewTab");
        Pump(400);
        Check(RowTops(tabs).Count >= 2,
            "second row at visible overflow, not a fuck ton later ("
            + RowTops(tabs).Count + " rows, strip " + tabs.Width + "px)");
        Check(AllLeftOf(tabs, plus.Left),
            "no tab rect under the cluster");

        // Unlimited rows: keep going to 18, expect 3rd/4th row.
        while (tabs.TabPages.Count < 18)
            Call(f, "NewTab");
        Pump(500);
        int rowsMany = RowTops(tabs).Count;
        Check(rowsMany >= 3,
            "unlimited rows, third/fourth as needed (" + rowsMany + " rows)");
        Check(AllLeftOf(tabs, plus.Left),
            "still no tab rect under cluster at " + rowsMany + " rows");
        Check(host.Top >= tabs.Bottom - 2 && host.Height > 200,
            "terminal host below all rows, still tall");

        // Selected terminal visible in host, others hidden alive.
        var selected = MainForm.TerminalFor(tabs.SelectedTab!);
        Check(selected != null && selected.Visible && selected.Parent == host,
            "selected terminal visible in host panel");
        int hidden = 0;
        foreach (TabPage page in tabs.TabPages)
        {
            var term = MainForm.TerminalFor(page);
            if (term != null && !term.Visible)
                hidden++;
        }
        Check(hidden == tabs.TabPages.Count - 1,
            "unselected terminals hidden but alive");

        // Splitter: notes pane wider live -> strip narrower,
        // rewrap to same-or-more rows, still left of cluster.
        int stripBefore = tabs.Width;
        SetField(f, "_noteWidthRatio", 0.60);
        Call(f, "LayoutMain");
        Pump(300);
        Check(tabs.Width < stripBefore && AllLeftOf(tabs, plus.Left),
            "splitter wider notes rewraps strip narrower ("
            + stripBefore + " -> " + tabs.Width + ")");

        // Window wider + notes narrower -> rows unwrap down.
        SetField(f, "_noteWidthRatio", 0.15);
        f.Size = new Size(2600, 900);
        Pump(400);
        Check(RowTops(tabs).Count < rowsMany,
            "wider window/narrower notes unwraps rows ("
            + rowsMany + " -> " + RowTops(tabs).Count + ")");

        // Notes hidden -> strip gains the pane width.
        int stripWithNotes = tabs.Width;
        SetField(f, "_noteVisible", false);
        Call(f, "LayoutMain");
        Pump(300);
        Check(tabs.Width > stripWithNotes && AllLeftOf(tabs, plus.Left),
            "hiding notes gives strip the pane width");

        Console.WriteLine("U29Test " + (_checks - _fail) + "/" + _checks);
        return _fail == 0 ? 0 : 1;
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U27 regression: dynamic tab rows. One row while tabs fit,
// wraps to a second row on overflow instead of scrolling
// tabs out of sight. Colors, pinned +/Note/CD/U cluster,
// note title height, and wheel-over-strip (both rows) all
// preserved. Temp app dir, shown offscreen at opacity 0,
// Penny terminal untouched. PC-run only.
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

    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string app = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "lrps-u27-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        System.IO.Directory.CreateDirectory(app);
        AppPaths.AppDirOverride = app;

        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-32000, -32000);
        f.Size = new Size(900, 600);
        f.Show();
        Pump(300);

        var tabs = (TabControl)Field(f, "_tabs")!;
        var plus = (Button)Field(f, "_plusButton")!;
        var pull = (Button)Field(f, "_pullButton")!;
        var run = (Button)Field(f, "_runButton")!;
        var note = (CheckBox)Field(f, "_noteToggle")!;
        var cd = (Button)Field(f, "_folderButton")!;
        var u = (Button)Field(f, "_updateButton")!;
        var noteTitle = (Label)Field(f, "_noteTitle")!;

        Check(tabs.Multiline, "tab strip is multiline (dynamic wrap)");
        Check(RowTops(tabs).Count == 1,
            "one row while tabs fit, no empty row allocated");

        int plusLeft = plus.Left;
        for (int i = 0; i < 14; i++)
            Call(f, "NewTab");
        Pump(400);

        HashSet<int> rows = RowTops(tabs);
        Check(rows.Count >= 2,
            "overflow wraps to a second row (" + rows.Count + " rows, "
            + tabs.TabPages.Count + " pages)");

        bool allInside = true;
        for (int i = 0; i < tabs.TabPages.Count; i++)
        {
            Rectangle r = tabs.GetTabRect(i);
            if (r.Left < 0 || r.Right > tabs.Width + 2 || r.Width <= 0)
                allInside = false;
        }
        Check(allInside, "every tab rect inside strip width, none scrolled off");

        Check(plus.Visible && plus.Left == plusLeft,
            "pinned plus unmoved with wrapped rows");
        Check(plus.Right <= pull.Left + 2 && pull.Right <= run.Left + 2
            && run.Right <= note.Left + 2
            && note.Right <= cd.Left + 2 && cd.Right <= u.Left + 2,
            "cluster order + Pull Run Note CD U preserved");
        Check(u.Width >= 28 && u.Width <= 96,
            "cluster button width clamped, not stretched by wrap");
        Check(noteTitle.Height == u.Height,
            "note title height still exactly CD/U height");

        bool colorsOk = true;
        for (int i = 0; i < tabs.TabPages.Count; i++)
            if (!TabColors.IsPaletteColor(tabs.TabPages[i].Tag as string))
                colorsOk = false;
        Check(colorsOk, "every real tab keeps a palette color");

        // Wheel over the second row scrolls tabs (U27 fix:
        // strip bottom is the lowest row, not the first tab).
        int secondRowY = 0;
        for (int i = 0; i < tabs.TabPages.Count; i++)
            secondRowY = Math.Max(secondRowY, tabs.GetTabRect(i).Top + 2);
        tabs.SelectedIndex = 0;
        Pump(100);
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, secondRowY, -120));
        Check(tabs.SelectedIndex == 1,
            "wheel down over second row selects next tab");

        // Closing back down unwraps to one row again.
        while (tabs.TabPages.Count > 3)
            Call(f, "CloseTab", tabs.TabPages[0]);
        Pump(400);
        Check(RowTops(tabs).Count == 1,
            "closing tabs unwraps back to one row");

        Console.WriteLine("U27Test " + (_checks - _fail) + "/" + _checks);
        return _fail == 0 ? 0 : 1;
    }
}

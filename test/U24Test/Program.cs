using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LessRetardedPowershell;

// U24 regression: pinned "+" button always visible in the
// Note/CD/U cluster, mouse wheel over the tab strip scrolls
// through tabs (down = next, up = previous, clamped, never
// lands on the "+" page), wheel below the strip ignored.
// Temp app dir via LRP harness pattern, shown offscreen at
// opacity 0, Penny terminal untouched. PC-run only.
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

    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        string app = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "lrps-u24-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        System.IO.Directory.CreateDirectory(app);
        AppPaths.AppDirOverride = app;

        // Pure step logic.
        Check(MainForm.WheelTabIndex(0, 5, 1) == 1, "wheel down steps right");
        Check(MainForm.WheelTabIndex(3, 5, -1) == 2, "wheel up steps left");
        Check(MainForm.WheelTabIndex(4, 5, 1) == 4, "clamped at last real tab");
        Check(MainForm.WheelTabIndex(0, 5, -1) == 0, "clamped at first tab");
        Check(MainForm.WheelTabIndex(0, 5, 99) == 4, "multi-notch clamps, no wrap");
        Check(MainForm.WheelTabIndex(0, 0, 1) == -1, "no real tabs is -1");

        var f = new MainForm { ShowInTaskbar = false, Opacity = 0 };
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-32000, -32000);
        f.Size = new Size(900, 600);
        f.Show();
        Pump(300);

        var tabs = (TabControl)Field(f, "_tabs")!;
        var plus = (Button)Field(f, "_plusButton")!;
        var note = (CheckBox)Field(f, "_noteToggle")!;
        var cd = (Button)Field(f, "_folderButton")!;
        var u = (Button)Field(f, "_updateButton")!;

        Check(plus.Visible && plus.Text == "+", "pinned plus button visible");
        Check(plus.Right <= note.Left + 2, "plus fixed left of Note");
        Check(note.Right <= cd.Left + 2 && cd.Right <= u.Left + 2,
            "cluster order + Note CD U");
        Check(u.Right <= f.ClientSize.Width && plus.Left >= 0,
            "cluster inside window at narrow width");

        // Overflow: many tabs, plus button stays put.
        int plusLeft = plus.Left;
        for (int i = 0; i < 12; i++)
            Call(f, "NewTab");
        Pump(300);
        Check(plus.Visible && plus.Left == plusLeft,
            "plus pinned with 13 tabs overflowing strip");

        // Wheel over strip: down = next, up = previous.
        tabs.SelectedIndex = 0;
        Pump(100);
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 5, -120));
        Check(tabs.SelectedIndex == 1, "wheel down over strip selects next");
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 5, -240));
        Check(tabs.SelectedIndex == 3, "two notches move two tabs");
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 5, 120));
        Check(tabs.SelectedIndex == 2, "wheel up over strip selects previous");
        // Sub-notch deltas accumulate.
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 5, -40));
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 5, -40));
        Check(tabs.SelectedIndex == 2, "sub-notch deltas do not jump early");
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 5, -40));
        Check(tabs.SelectedIndex == 3, "accumulated notch steps once");
        // Wheel below the strip is ignored.
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 400, -120));
        Check(tabs.SelectedIndex == 3, "wheel below strip ignored");
        // Clamp at last real tab, never the "+" page.
        tabs.SelectedIndex = tabs.TabPages.Count - 2;
        Call(f, "Tabs_MouseWheel", tabs,
            new MouseEventArgs(MouseButtons.None, 0, 10, 5, -120));
        Check(tabs.SelectedIndex == tabs.TabPages.Count - 2,
            "wheel down clamps before plus page");

        // Pinned plus opens a tab.
        int before = tabs.TabPages.Count;
        plus.PerformClick();
        Pump(300);
        Check(tabs.TabPages.Count == before + 1, "pinned plus opens new tab");

        Console.WriteLine("U24Test: " + (_checks - _fail) + "/" + _checks);
        f.Close();
        return _fail == 0 ? 0 : 1;
    }
}

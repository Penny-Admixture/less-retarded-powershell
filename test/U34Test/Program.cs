using System;
using System.Drawing;
using System.IO;
using System.Linq;
using LessRetardedPowershell;

// U34 regression: Penny live Dec 27 2026 ~21:55 EST,
// after U33 update tabs cannot be selected at all.
// Root cause: U33 custom _tabStrip Panel BackColor was
// Fuchsia, the form TransparencyKey, so the strip was
// click-through. Fix: opaque WashColor strip, pure
// TabHitIndex, rects recomputed before hit testing.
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
    [STAThread]
    private static int Main()
    {
        int[] widths = Enumerable.Repeat(110, 25).ToArray();
        Rectangle[] rects = MainForm.StableTabRects(widths, 1400, 30);
        for (int i = 0; i < rects.Length; i++)
        {
            Rectangle r = rects[i];
            Check(MainForm.TabHitIndex(rects,
                new Point(r.X + r.Width / 2, r.Y + r.Height / 2)) == i,
                "click center selects tab " + i);
            Check(MainForm.TabHitIndex(rects,
                new Point(r.X + 1, r.Y + 1)) == i,
                "click corner selects tab " + i);
        }
        Check(MainForm.TabHitIndex(rects, new Point(1399, 59)) == 24
            || MainForm.TabHitIndex(rects, new Point(1399, 59)) == -1,
            "far corner sane");
        Check(MainForm.TabHitIndex(rects, new Point(-5, -5)) == -1,
            "outside selects nothing");
        Check(MainForm.TabHitIndex(rects, new Point(10, 500)) == -1,
            "below strip selects nothing");
        // Single row natural widths.
        Rectangle[] one = MainForm.StableTabRects(
            new[] { 100, 120, 90 }, 1000, 30);
        Check(MainForm.TabHitIndex(one, new Point(50, 15)) == 0
            && MainForm.TabHitIndex(one, new Point(150, 15)) == 1
            && MainForm.TabHitIndex(one, new Point(250, 15)) == 2,
            "single row clicks select own tab");
        // U33 invariants preserved.
        Check(rects[0].Location == new Point(0, 0)
            && rects[12].Y == 0 && rects[13].Y == 30,
            "U33 stable rows preserved");
        Check(MainForm.TabBorderColorFor(true) == Color.Yellow
            && MainForm.TabBorderWidthFor(true) == 4,
            "yellow active border preserved");
        // Source invariant: strip opaque, never key color.
        string src = "";
        foreach (string cand in new[] {
            "src/LessRetardedPowershell/MainForm.cs",
            "../../src/LessRetardedPowershell/MainForm.cs",
            "../../../src/LessRetardedPowershell/MainForm.cs" })
            if (File.Exists(cand)) { src = File.ReadAllText(cand); break; }
        Check(src.Contains(
            "_tabStrip.BackColor = TerminalControl.WashColor"),
            "strip BackColor opaque WashColor");
        Check(!src.Contains("_tabStrip.BackColor = Color.Fuchsia"),
            "strip BackColor never TransparencyKey Fuchsia");
        Console.WriteLine(_fail == 0
            ? "ALL " + _checks + " CHECKS PASS"
            : _fail + " OF " + _checks + " CHECKS FAILED");
        return _fail == 0 ? 0 : 1;
    }
}

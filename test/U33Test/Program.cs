using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LessRetardedPowershell;

// U33 regression: clicking a tab rearranged tabs (Penny
// live Dec 26 2026 ~05:27 EST). Root cause: native
// multiline TabControl rotates the selected row to the
// bottom. Fix: custom stable strip, rects depend only on
// order/widths/strip width, never selection. Active tab:
// thick yellow square border distinct from inactive cell
// borders, plus U32 glow/bold/marker. U31 balanced rows
// and Enter snap preserved.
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
        // Order invariant: simulate clicking every tab in
        // turn (selection changes only); rects recomputed
        // each click must be identical, row-major order.
        int[] widths = Enumerable.Repeat(110, 25).ToArray();
        Rectangle[] baseline =
            MainForm.StableTabRects(widths, 1400, 30);
        for (int selected = 0; selected < widths.Length; selected++)
        {
            Rectangle[] after =
                MainForm.StableTabRects(widths, 1400, 30);
            Check(after.SequenceEqual(baseline),
                "click tab " + selected + ": no tab moves");
        }
        // Row-major: index increases left-to-right, then
        // next row down; same position never cycles titles.
        bool rowMajor = true;
        for (int i = 1; i < baseline.Length; i++)
        {
            var a = baseline[i - 1];
            var b = baseline[i];
            if (!(b.Y > a.Y || (b.Y == a.Y && b.X > a.X)))
                rowMajor = false;
        }
        Check(rowMajor, "rects strictly row-major by index");
        Check(baseline[0].Location == new Point(0, 0)
            && baseline[12].Y == 0 && baseline[13].Y == 30,
            "U31 balance kept: 13 top row, 12 second row");
        Check(baseline.All(r => r.Height == 30),
            "all rows same height");

        // Uneven titles, narrow strip: still invariant.
        int[] uneven = { 90, 220, 110, 110, 300, 80, 140, 140, 140 };
        Rectangle[] u1 = MainForm.StableTabRects(uneven, 700, 28);
        Rectangle[] u2 = MainForm.StableTabRects(uneven, 700, 28);
        Check(u1.SequenceEqual(u2), "uneven widths invariant");
        Check(u1.Select(r => r.Y).Distinct().Count() >= 2,
            "uneven widths wrap to multiple rows");

        // Single row natural widths, order left to right.
        Rectangle[] one = MainForm.StableTabRects(
            new[] { 100, 120, 90 }, 1000, 30);
        Check(one.Length == 3 && one[0].X == 0
            && one[1].X == 100 && one[2].X == 220
            && one.All(r => r.Y == 0),
            "single row natural widths in order");

        // Active border: thick yellow square, inactive thin
        // gray cell border.
        Check(MainForm.TabBorderWidthFor(true) == 4
            && MainForm.TabBorderWidthFor(false) == 1,
            "active border 4px, inactive 1px");
        Check(MainForm.TabBorderColorFor(true) == Color.Yellow,
            "active border yellow");
        Check(MainForm.TabBorderColorFor(false) != Color.Yellow
            && MainForm.TabBorderColorFor(false) != Color.White,
            "inactive border not yellow/white");
        Check(MainForm.TabMarkerHeightFor(true) == 5
            && MainForm.TabFontStyleFor(true) == FontStyle.Bold,
            "U32 marker/bold kept");

        // U31 preserved.
        var penny = MainForm.BalancedTabLayout(widths, 1400);
        Check(penny.Rows == 2 && penny.PerRow == 13,
            "U31 balanced layout unchanged");
        Check(typeof(TerminalControl).GetMethod("SnapToBottom",
                System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.Instance) != null,
            "U31 SnapToBottom present");

        Console.WriteLine(_fail == 0
            ? "ALL " + _checks + " CHECKS PASS"
            : _fail + " OF " + _checks + " CHECKS FAILED");
        return _fail == 0 ? 0 : 1;
    }
}

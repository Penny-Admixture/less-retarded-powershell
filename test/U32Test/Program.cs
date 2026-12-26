using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LessRetardedPowershell;

// U32 regression: obvious active tab (Penny Dec 26 2026
// ~05:23 EST). Many unrenamed PowerShell tabs; the U23 cue
// (full color vs 78 percent blend, 1px outline) was too
// subtle to match strip to terminal. Active tab now glows
// by luminance and shape: brightened fill vs hard-dimmed
// inactive, 3px white border plus dark inner line, glow
// insets, bold title, white bottom marker bar. Protan-safe:
// no cue is hue alone. U31 balanced rows and Enter scroll
// snap must survive untouched.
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

    private static double Lum(Color c) =>
        0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    [STAThread]
    private static int Main()
    {
        // Every palette color: active fill far brighter than
        // inactive fill of the SAME color, so identical
        // titles in identical colors still separate.
        foreach (var (name, hex) in TabColors.Palette)
        {
            Color tab = TabColors.Parse(hex);
            double active = Lum(MainForm.TabFillFor(tab, true));
            double inactive = Lum(MainForm.TabFillFor(tab, false));
            Check(active - inactive >= 60,
                name + ": active/inactive luminance gap "
                + (active - inactive).ToString("0")
                + " >= 60");
            // Text stays readable on both fills: TextOn picks
            // black or white with real contrast either way.
            foreach (bool sel in new[] { true, false })
            {
                Color fill = MainForm.TabFillFor(tab, sel);
                double gap = Math.Abs(
                    Lum(fill) - Lum(TabColors.TextOn(fill)));
                Check(gap >= 90,
                    name + " " + (sel ? "active" : "inactive")
                    + " text contrast gap "
                    + gap.ToString("0") + " >= 90");
            }
        }

        // Default/uncolored tab fill also separates.
        Color dflt = TabColors.Parse(null);
        Check(Lum(MainForm.TabFillFor(dflt, true))
                - Lum(MainForm.TabFillFor(dflt, false)) >= 40,
            "default tab active/inactive luminance gap >= 40");

        // Shape cues: thick border, marker bar, bold title
        // only on the active tab.
        Check(MainForm.TabBorderWidthFor(true) >= 3
            && MainForm.TabBorderWidthFor(false) == 1,
            "active border thick, inactive 1px");
        Check(MainForm.TabMarkerHeightFor(true) == 5
            && MainForm.TabMarkerHeightFor(false) == 0,
            "active marker bar 5px, inactive none");
        Check(MainForm.TabFontStyleFor(true) == FontStyle.Bold
            && MainForm.TabFontStyleFor(false) == FontStyle.Regular,
            "active title bold, inactive regular");

        // U31 preserved: balanced rows math unchanged.
        var penny = MainForm.BalancedTabLayout(
            Enumerable.Repeat(110, 25).ToArray(), 1400);
        Check(penny.Rows == 2 && penny.PerRow == 13
            && penny.PerRow * penny.FixedWidth <= 1400,
            "U31: 25 tabs still balance 13/12 over 2 rows");
        var one = MainForm.BalancedTabLayout(
            new[] { 100, 120, 90 }, 1000);
        Check(one.Rows == 1 && one.FixedWidth == 0,
            "U31: single row keeps natural widths");

        // U31 preserved: Enter scroll snap entry point exists
        // on the terminal control.
        Check(typeof(TerminalControl).GetMethod("SnapToBottom",
                System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.Instance) != null,
            "U31: SnapToBottom still present");

        Console.WriteLine(_fail == 0
            ? "ALL " + _checks + " CHECKS PASS"
            : _fail + " OF " + _checks + " CHECKS FAILED");
        return _fail == 0 ? 0 : 1;
    }
}

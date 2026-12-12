using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LessRetardedPowershell;

internal static class Program
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [STAThread]
    static void Main()
    {
        // Identity first, before any window exists. Full taskbar treatment
        // (icon, shortcut) is Unit 2.
        try
        {
            SetCurrentProcessExplicitAppUserModelID("PennyAdmixture.LessRetardedPowershell");
        }
        catch
        {
            // Identity is best-effort in Unit 1; the terminal must still open.
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

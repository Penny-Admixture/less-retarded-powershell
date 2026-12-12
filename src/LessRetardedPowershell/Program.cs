using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LessRetardedPowershell;

internal static class Program
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    private const uint SemFailCriticalErrors = 0x0001;
    private const uint SemNoGpfaultErrorBox = 0x8000;

    [STAThread]
    static void Main()
    {
        // Suppress Windows fault dialogs for this process and for the
        // ConPTY children it spawns (the error mode is inherited):
        // a faulting child must never pop a GUI error box on her
        // desktop. Set before anything else runs.
        try
        {
            SetErrorMode(SemFailCriticalErrors | SemNoGpfaultErrorBox);
        }
        catch
        {
            // Error-mode suppression is best-effort; the terminal
            // must still open.
        }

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

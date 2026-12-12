using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LessRetardedPowershell;

internal static class Program
{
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

        // Taskbar identity (U8), step 1: the process AppUserModelID,
        // set before any window exists, so the taskbar never sees a
        // window without an identity. Logs to identity.log.
        TaskbarIdentity.SetProcessAppUserModelId();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

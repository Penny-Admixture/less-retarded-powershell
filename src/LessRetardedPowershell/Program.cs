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
    static int Main(string[] args)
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

        // Break helper (U22): throwaway copy that sends Ctrl-C to
        // one tab shell console so the GUI never attaches and can
        // never be killed by its own break event. No UI, no identity.
        if (PipeSession.TryRunSendCtrlCArg(args, out int breakExit))
            return breakExit;

        // Self-update helper (U13): a copied exe, no UI, no identity.
        foreach (string arg in args)
        {
            if (arg == "--self-update")
                return SelfUpdate.RunFromArgs(args);
        }

        // Binary-release update helper (U30): same copied-exe
        // pattern, swaps a staged release build instead of
        // pulling and rebuilding.
        foreach (string arg in args)
        {
            if (arg == "--binary-update")
                return BinaryUpdate.RunApplyFromArgs(args);
        }

        // Taskbar identity (U8), step 1: the process AppUserModelID,
        // set before any window exists, so the taskbar never sees a
        // window without an identity. Logs to identity.log.
        TaskbarIdentity.SetProcessAppUserModelId();

        // Start-with-Windows CLI (U9): handled BEFORE any UI, so
        // staging can install/remove autostart without ever showing
        // a window. Exit 0 on success, 1 on failure; the result is
        // in identity.log.
        foreach (string arg in args)
        {
            if (arg == "--install-startup")
                return TaskbarIdentity.EnsureStartupShortcut() ? 0 : 1;
            if (arg == "--remove-startup")
                return TaskbarIdentity.RemoveStartupShortcut() ? 0 : 1;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }
}

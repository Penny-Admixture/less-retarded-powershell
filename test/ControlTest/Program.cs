using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using LessRetardedPowershell;

// Headless verification of the REAL TerminalControl (Unit 3b):
// Ctrl+A must select the WHOLE session (scrollback included, back to
// when the tab opened) and the copy must be the literal rendered grid
// text with the "PS C:\..." prompt prefix on every prompt line — the
// prompt prefix is directory context, not decoration (Penny, Dec 12
// 2026 ~10:11 EST).
//
// Runs the real control on a hidden form (never shown, never
// foregrounded) with a message loop, drives it through its real
// input path (InputChar + SubmitInputLine via reflection — the
// private methods are the key handlers' own path), then checks the
// PUBLIC copy surface: SelectAll() + GetSelectedText() +
// CopySelection() + Clipboard. Prints everything to stdout and to a
// log file next to the exe. Exit 0 = all checks pass, 1 = any fail.
// ASCII only.
internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    private const uint SemFailCriticalErrors = 0x0001;
    private const uint SemNoGpfaultErrorBox = 0x8000;

    private static TerminalControl? _control;
    private static System.Windows.Forms.Timer? _timer;
    private static StreamWriter? _log;
    private static int _step;
    private static DateTime _deadline;
    private static bool _finished;
    private static int _failures;

    private static void Log(string text)
    {
        Console.WriteLine(text);
        try
        {
            _log?.WriteLine(text);
            _log?.Flush();
        }
        catch
        {
        }
    }

    private static void Check(bool ok, string name)
    {
        Log((ok ? "PASS: " : "FAIL: ") + name);
        if (!ok)
            _failures++;
    }

    [STAThread]
    private static void Main()
    {
        // Suppress fault dialogs FIRST, before anything else runs:
        // a faulting child must never pop a GUI error box on her
        // desktop while she works in ACID.
        try
        {
            SetErrorMode(SemFailCriticalErrors | SemNoGpfaultErrorBox);
        }
        catch
        {
        }

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string logPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "control-test-" + stamp + ".log");
        try
        {
            _log = new StreamWriter(logPath, append: false, Encoding.UTF8);
            _log.AutoFlush = true;
        }
        catch
        {
            _log = null;
        }

        Log("CONTROL-TEST STARTED " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        Log("ControlTest: hidden form, real TerminalControl, pipe-mode shell.");

        var form = new Form();
        form.ShowInTaskbar = false;
        form.Opacity = 0;
        _control = new TerminalControl();
        _control.Size = new System.Drawing.Size(1280, 720);
        form.Controls.Add(_control);
        // Force handle creation WITHOUT showing the form: the session
        // starts in OnHandleCreated. The form is never shown, never
        // foregrounded, never visible.
        IntPtr formHandle = form.Handle;
        IntPtr controlHandle = _control.Handle;
        Log("handles created form=" + formHandle + " control=" + controlHandle);

        _timer = new System.Windows.Forms.Timer();
        _timer.Interval = 200;
        _timer.Tick += (s, e) => Step();
        _step = 0;
        _deadline = DateTime.UtcNow.AddSeconds(30);
        _timer.Start();
        Log("waiting for first prompt (30 s)...");
        Application.Run();
        Environment.Exit(_failures == 0 ? 0 : 1);
    }

    private static bool AtPrompt()
    {
        if (_control == null)
            return false;
        FieldInfo? field = typeof(TerminalControl).GetField(
            "_atPrompt", BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null)
            return false;
        object? value = field.GetValue(_control);
        return value is bool b && b;
    }

    private static bool Exited()
    {
        if (_control == null)
            return true;
        FieldInfo? field = typeof(TerminalControl).GetField(
            "_exited", BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null)
            return true;
        object? value = field.GetValue(_control);
        return value is bool b && b;
    }

    private static void TypeCommand(string command)
    {
        if (_control == null)
            return;
        MethodInfo? inputChar = typeof(TerminalControl).GetMethod(
            "InputChar", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo? submit = typeof(TerminalControl).GetMethod(
            "SubmitInputLine", BindingFlags.NonPublic | BindingFlags.Instance);
        if (inputChar == null || submit == null)
        {
            Log("FAIL: reflection could not find InputChar/SubmitInputLine");
            _failures++;
            Finish();
            return;
        }
        foreach (char c in command)
            inputChar.Invoke(_control, new object[] { c });
        submit.Invoke(_control, null);
        Log("typed+submitted: " + command);
    }

    private static void Step()
    {
        if (_finished || _control == null)
            return;
        if (Exited())
        {
            Log("FAIL: session exited before the test finished");
            _failures++;
            Finish();
            return;
        }
        switch (_step)
        {
            case 0:
                // Wait for the first prompt, then run the marker.
                if (AtPrompt())
                {
                    Log("first prompt seen");
                    TypeCommand("echo CTRL_A_FIRST_MARKER");
                    _step = 1;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no first prompt within 30 s");
                    _failures++;
                    Finish();
                }
                break;
            case 1:
                // Wait for the prompt back, then change directory so
                // the prompt prefix changes with it.
                if (AtPrompt())
                {
                    Log("prompt back after marker");
                    TypeCommand(@"cd C:\Users\llm_development");
                    _step = 2;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt after marker within 15 s");
                    _failures++;
                    Finish();
                }
                break;
            case 2:
                // Wait for the prompt back, then emit 200 lines (far
                // more than the ~45 visible rows, so most of them land
                // in scrollback).
                if (AtPrompt())
                {
                    Log("prompt back after cd");
                    TypeCommand("1..200 | ForEach-Object { \"LINE_$_\" }");
                    _step = 3;
                    _deadline = DateTime.UtcNow.AddSeconds(30);
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt after cd within 15 s");
                    _failures++;
                    Finish();
                }
                break;
            case 3:
                if (AtPrompt())
                {
                    Log("prompt back after 200 lines");
                    Verify();
                    Finish();
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt after 200 lines within 30 s");
                    _failures++;
                    Finish();
                }
                break;
        }
    }

    private static void Verify()
    {
        if (_control == null)
            return;
        _control.SelectAll();
        string selected = _control.GetSelectedText();
        string[] lines = selected.Split(
            new string[] { "\r\n" }, StringSplitOptions.None);
        Log("selected chars=" + selected.Length + " lines=" + lines.Length);
        if (lines.Length > 0)
        {
            Log("first line: " + lines[0]);
            Log("last line: " + lines[lines.Length - 1]);
        }

        int promptLines = 0;
        foreach (string line in lines)
        {
            if (line.StartsWith("PS ", StringComparison.Ordinal))
                promptLines++;
        }
        Log("prompt lines (start with 'PS '): " + promptLines);

        bool hasMarker = false;
        bool hasLine200 = false;
        bool hasNewDirPrompt = false;
        foreach (string line in lines)
        {
            if (line == "CTRL_A_FIRST_MARKER")
                hasMarker = true;
            if (line == "LINE_200")
                hasLine200 = true;
            if (line.StartsWith(@"PS C:\Users\llm_development>", StringComparison.Ordinal))
                hasNewDirPrompt = true;
        }

        // The copy path itself: Ctrl+C copies the same literal text.
        bool copied = _control.CopySelection();
        string clipboard = string.Empty;
        try
        {
            if (Clipboard.ContainsText())
                clipboard = Clipboard.GetText();
        }
        catch (Exception ex)
        {
            Log("clipboard read failed: " + ex.Message);
        }
        Log("CopySelection returned=" + copied
            + " clipboard chars=" + clipboard.Length
            + " clipboard==selected=" + (clipboard == selected));

        Check(lines.Length >= 200,
            "selection covers >= 200 lines (scrollback included; visible screen is ~45 rows)");
        Check(lines.Length > 0 && lines[0].StartsWith("PS ", StringComparison.Ordinal),
            "first line of the session is the prompt");
        // Prompt-line count: exactly 4 for this script. The bare
        // prompt after cd does NOT get its own row — the next command
        // is typed onto it, so it becomes the command row. The four
        // are: initial prompt + marker command, prompt + cd command,
        // prompt + 200-line command, final prompt.
        Check(promptLines == 4,
            "exactly 4 prompt lines in the selection");
        Check(hasMarker, "marker line CTRL_A_FIRST_MARKER present");
        Check(hasLine200, "LINE_200 present (last of the 200 emitted lines)");
        Check(hasNewDirPrompt,
            "post-cd prompt prefix 'PS C:\\Users\\llm_development>' present (directory context in the copy)");
        Check(lines.Length > 0 && lines[lines.Length - 1].StartsWith("PS ", StringComparison.Ordinal),
            "last line is the current prompt");
        Check(copied && clipboard == selected,
            "CopySelection puts the identical literal text on the clipboard");

        // Full selected text to the log file for the record.
        try
        {
            _log?.WriteLine("--- full selected text ---");
            _log?.WriteLine(selected);
            _log?.WriteLine("--- end selected text ---");
            _log?.Flush();
        }
        catch
        {
        }
        Log(_failures == 0
            ? "CONTROL-TEST VERDICT: PASS"
            : "CONTROL-TEST VERDICT: FAIL (" + _failures + " checks failed)");
    }

    private static void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        try
        {
            _timer?.Stop();
        }
        catch
        {
        }
        Log("CONTROL-TEST FINISHED failures=" + _failures);
        try
        {
            _log?.Flush();
            _log?.Dispose();
        }
        catch
        {
        }
        Application.Exit();
    }
}

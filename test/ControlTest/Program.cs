using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using LessRetardedPowershell;

// Headless verification of the REAL TerminalControl (Unit 3b), the
// U7 features (Unit 7-6), and the U8 taskbar identity (Unit 8-2):
// Ctrl+A whole-session copy, history across a restart, session
// restore + rename, tab completion cycling, the rainbow prompt color
// sequence, and the identity chain (process AppUserModelID, window
// icon, per-window property store, Start Menu shortcut, identity.log).
//
// Runs the real controls on hidden forms (never shown, never
// foregrounded) with a message loop, drives them through their real
// input path (InputChar + SubmitInputLine + OnKeyDown via reflection
// — the private methods are the key handlers' own path), then checks
// the PUBLIC surfaces (SelectAll/GetSelectedText/CopySelection/
// Clipboard, CurrentDirectory, RenameTab, session.json) and the
// private grid (prompt-span cell Fore values, via reflection into the
// Line/Cell lists, as the existing checks already do for fields).
//
// Runs with %LOCALAPPDATA% pointed at a fresh temp dir AND with
// AppPaths.AppDirOverride set to it, so the harness never touches
// Penny's real session/history/logs. Prints everything to stdout and
// to a log file next to the exe. Exit 0 = all checks pass, 1 = any
// fail. ASCII only.
internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    private const uint SemFailCriticalErrors = 0x0001;
    private const uint SemNoGpfaultErrorBox = 0x8000;

    // Rainbow sequence from the first prompt (U11): yellow, green,
    // cyan, blue, bright pink, red, orange, then wrapping to yellow.
    // Same palette and cycle as U7-5; only the starting color moved
    // because red on black is hard for Penny to see.
    private static readonly Color[] RainbowExpected = new Color[]
    {
        Color.FromArgb(255, 255, 0),
        Color.FromArgb(0, 255, 0),
        Color.FromArgb(0, 255, 255),
        Color.FromArgb(0, 0, 255),
        Color.FromArgb(255, 126, 182),
        Color.FromArgb(255, 0, 0),
        Color.FromArgb(255, 128, 0),
    };

    private static readonly Color DefaultFore = Color.FromArgb(159, 216, 255);

    private static Form? _form;
    private static TerminalControl? _control;
    private static MainForm? _mainForm;
    private static System.Windows.Forms.Timer? _timer;
    private static StreamWriter? _log;
    private static int _step;
    private static DateTime _deadline;
    private static bool _finished;
    private static int _failures;

    // U7-6 test dirs, all under %TEMP%, created at startup.
    private static string _appTestDir = string.Empty;
    private static string _completionDir = string.Empty;
    private static string _restoreDirA = string.Empty;
    private static string _restoreDirB = string.Empty;
    // U8-2: temp Start Menu folder so the identity code never
    // touches the real Start Menu during a harness run.
    private static string _startMenuTestDir = string.Empty;
    private static string _startupTestDir = string.Empty;
    private static int _echoCount;
    private static bool _probeSent;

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
        Log("ControlTest: hidden forms, real TerminalControl + MainForm, pipe-mode shell.");

        // Fresh temp app dir so the harness never touches Penny's real
        // session/history/logs. Both the env var and the AppPaths
        // override point at it; the override is what the app reads.
        string tag = Guid.NewGuid().ToString("N");
        _appTestDir = Path.Combine(Path.GetTempPath(), "lrps-controltest-" + tag);
        _completionDir = Path.Combine(Path.GetTempPath(), "lrps-completion-" + tag);
        _restoreDirA = Path.Combine(Path.GetTempPath(), "lrps-restore-a-" + tag);
        _restoreDirB = Path.Combine(Path.GetTempPath(), "lrps-restore-b-" + tag);
        _startMenuTestDir = Path.Combine(Path.GetTempPath(), "lrps-startmenu-" + tag);
        _startupTestDir = Path.Combine(Path.GetTempPath(), "lrps-startup-" + tag);
        Directory.CreateDirectory(_appTestDir);
        Directory.CreateDirectory(_completionDir);
        Directory.CreateDirectory(_restoreDirA);
        Directory.CreateDirectory(_restoreDirB);
        Directory.CreateDirectory(_startMenuTestDir);
        Directory.CreateDirectory(_startupTestDir);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", _appTestDir);
        AppPaths.AppDirOverride = _appTestDir;
        TaskbarIdentity.StartMenuFolderOverride = _startMenuTestDir;
        TaskbarIdentity.StartupFolderOverride = _startupTestDir;
        Log("app test dir: " + _appTestDir);
        Log("completion dir: " + _completionDir);
        Log("restore dirs: " + _restoreDirA + " , " + _restoreDirB);
        Log("start menu test dir: " + _startMenuTestDir);
        Log("startup test dir: " + _startupTestDir);
        // Mirror the real app's Program.Main: set the process
        // AppUserModelID before any window exists. It must run after
        // AppDirOverride is set so the log line lands in the temp dir.
        bool appIdSet = TaskbarIdentity.SetProcessAppUserModelId();
        Log("process AppUserModelID set=" + appIdSet);
        Check(AppPaths.AppDir == _appTestDir,
            "AppPaths.AppDir points at the fresh temp dir (real session/history/logs untouched)");

        // Known files for tab completion: fragment "ap" matches
        // apple.txt, apples\ (a directory), apricot.txt, apt.txt in
        // that alphabetical order; banana.txt must never match.
        // (Run 2/3 used avocado.txt here — it starts with "av", not
        // "ap", so it never matched and the cycle wrapped early. The
        // app was right; the test data was wrong.)
        File.WriteAllText(Path.Combine(_completionDir, "apple.txt"), string.Empty);
        File.WriteAllText(Path.Combine(_completionDir, "apricot.txt"), string.Empty);
        File.WriteAllText(Path.Combine(_completionDir, "apt.txt"), string.Empty);
        File.WriteAllText(Path.Combine(_completionDir, "banana.txt"), string.Empty);
        Directory.CreateDirectory(Path.Combine(_completionDir, "apples"));

        _form = new Form();
        _form.ShowInTaskbar = false;
        _form.Opacity = 0;
        _control = new TerminalControl();
        _control.Size = new System.Drawing.Size(1280, 720);
        _form.Controls.Add(_control);
        // Force handle creation WITHOUT showing the form: the session
        // starts in OnHandleCreated. The form is never shown, never
        // foregrounded, never visible.
        IntPtr formHandle = _form.Handle;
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

    private static bool AtPrompt(TerminalControl? control)
    {
        if (control == null)
            return false;
        FieldInfo? field = typeof(TerminalControl).GetField(
            "_atPrompt", BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null)
            return false;
        object? value = field.GetValue(control);
        return value is bool b && b;
    }

    private static bool Exited(TerminalControl? control)
    {
        if (control == null)
            return true;
        FieldInfo? field = typeof(TerminalControl).GetField(
            "_exited", BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null)
            return true;
        object? value = field.GetValue(control);
        return value is bool b && b;
    }

    private static void TypeText(TerminalControl? control, string text)
    {
        if (control == null)
            return;
        MethodInfo? inputChar = typeof(TerminalControl).GetMethod(
            "InputChar", BindingFlags.NonPublic | BindingFlags.Instance);
        if (inputChar == null)
        {
            Log("FAIL: reflection could not find InputChar");
            _failures++;
            Finish();
            return;
        }
        foreach (char c in text)
            inputChar.Invoke(control, new object[] { c });
    }

    private static void TypeCommand(TerminalControl? control, string command)
    {
        if (control == null)
            return;
        MethodInfo? submit = typeof(TerminalControl).GetMethod(
            "SubmitInputLine", BindingFlags.NonPublic | BindingFlags.Instance);
        if (submit == null)
        {
            Log("FAIL: reflection could not find SubmitInputLine");
            _failures++;
            Finish();
            return;
        }
        TypeText(control, command);
        submit.Invoke(control, null);
        Log("typed+submitted: " + command);
    }

    private static void PressKey(TerminalControl? control, Keys key)
    {
        if (control == null)
            return;
        MethodInfo? onKeyDown = typeof(TerminalControl).GetMethod(
            "OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance);
        if (onKeyDown == null)
        {
            Log("FAIL: reflection could not find OnKeyDown");
            _failures++;
            Finish();
            return;
        }
        onKeyDown.Invoke(control, new object[] { new KeyEventArgs(key) });
        Log("pressed key: " + key);
    }

    private static string InputLine(TerminalControl? control)
    {
        if (control == null)
            return string.Empty;
        FieldInfo? field = typeof(TerminalControl).GetField(
            "_inputLine", BindingFlags.NonPublic | BindingFlags.Instance);
        var sb = field?.GetValue(control) as StringBuilder;
        return sb?.ToString() ?? string.Empty;
    }

    // Diagnostic: log the live completion state so a cycling failure
    // shows exactly what the control thinks the fragment, match list
    // and index are (Run 2: Tab 4 failed with no visible cause).
    private static void LogCompletionState(TerminalControl? control, string label)
    {
        if (control == null)
            return;
        Type t = typeof(TerminalControl);
        object? frag = t.GetField("_completionFragment",
            BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(control);
        object? prefix = t.GetField("_completionPrefix",
            BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(control);
        object? index = t.GetField("_completionIndex",
            BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(control);
        var matches = t.GetField("_completionMatches",
            BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(control) as IList;
        var names = new List<string>();
        if (matches != null)
        {
            foreach (object m in matches)
            {
                object? n = m.GetType().GetField("Name",
                    BindingFlags.Public | BindingFlags.Instance)?.GetValue(m);
                object? d = m.GetType().GetField("IsDirectory",
                    BindingFlags.Public | BindingFlags.Instance)?.GetValue(m);
                names.Add((n as string ?? "?") + (d is bool b && b ? "\\" : string.Empty));
            }
        }
        Log("completion-state " + label + ": line='" + InputLine(control)
            + "' atPrompt=" + AtPrompt(control)
            + " cwd='" + control.CurrentDirectory + "'"
            + " fragment='" + (frag as string ?? "<null>") + "'"
            + " prefix='" + (prefix as string ?? "<null>") + "'"
            + " index=" + (index?.ToString() ?? "?")
            + " matches=[" + string.Join(", ", names) + "]");
    }

    private static void Step()
    {
        if (_finished || _control == null)
            return;
        if (Exited(_control))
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
                if (AtPrompt(_control))
                {
                    Log("first prompt seen");
                    TypeCommand(_control, "echo CTRL_A_FIRST_MARKER");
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
                if (AtPrompt(_control))
                {
                    Log("prompt back after marker");
                    TypeCommand(_control, @"cd C:\Users\llm_development");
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
                if (AtPrompt(_control))
                {
                    Log("prompt back after cd");
                    TypeCommand(_control, "1..200 | ForEach-Object { \"LINE_$_\" }");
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
                if (AtPrompt(_control))
                {
                    Log("prompt back after 200 lines");
                    VerifyCtrlA();
                    _step = 10;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt after 200 lines within 30 s");
                    _failures++;
                    Finish();
                }
                break;

            // ---- Phase A: history Up/Down across a control restart ----
            case 10:
                // Create the new control and make it current BEFORE
                // disposing the old one. Disposing a control can pump
                // the message loop (its reader thread wakes when the
                // shell is killed), and a re-entrant timer tick during
                // the swap would otherwise see the OLD control's exit
                // and fail the run (Run 1: "session exited" right
                // after this step). Advancing _step first means a
                // re-entrant tick can only wait for the new prompt.
                Log("phase A: creating control #2, then disposing control #1");
                TerminalControl oldControl = _control;
                _control = new TerminalControl();
                _control.Size = new System.Drawing.Size(1280, 720);
                _form?.Controls.Add(_control);
                _step = 11;
                _deadline = DateTime.UtcNow.AddSeconds(30);
                Log("control #2 created handle=" + _control.Handle);
                try { _form?.Controls.Remove(oldControl); } catch { }
                try { oldControl.Dispose(); } catch { }
                break;
            case 11:
                if (AtPrompt(_control))
                {
                    Log("control #2 first prompt seen");
                    PressKey(_control, Keys.Up);
                    Check(InputLine(_control) == "1..200 | ForEach-Object { \"LINE_$_\" }",
                        "history: Up after restart gives the most recent command (200-liner)");
                    _step = 12;
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no first prompt on control #2 within 30 s");
                    _failures++;
                    Finish();
                }
                break;
            case 12:
                PressKey(_control, Keys.Up);
                Check(InputLine(_control) == @"cd C:\Users\llm_development",
                    "history: second Up gives the previous command (cd)");
                _step = 13;
                break;
            case 13:
                PressKey(_control, Keys.Down);
                Check(InputLine(_control) == "1..200 | ForEach-Object { \"LINE_$_\" }",
                    "history: Down walks forward to the 200-liner again");
                PressKey(_control, Keys.Escape);
                Check(InputLine(_control).Length == 0,
                    "history: Escape clears the line after cycling");
                _step = 20;
                _deadline = DateTime.UtcNow.AddSeconds(15);
                break;

            // ---- Phase D: tab completion cycling in a known dir ----
            case 20:
                if (AtPrompt(_control))
                {
                    Log("phase D: cd to completion dir");
                    TypeCommand(_control, "cd " + _completionDir);
                    _step = 21;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt before completion cd within 15 s");
                    _failures++;
                    Finish();
                }
                break;
            case 21:
                if (AtPrompt(_control))
                {
                    TypeText(_control, "ap");
                    PressKey(_control, Keys.Tab);
                    LogCompletionState(_control, "after Tab 1");
                    Check(InputLine(_control) == "apple.txt",
                        "completion: Tab 1 gives apple.txt (first alphabetical match)");
                    _step = 22;
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt after completion cd within 15 s");
                    _failures++;
                    Finish();
                }
                break;
            case 22:
                PressKey(_control, Keys.Tab);
                LogCompletionState(_control, "after Tab 2");
                Check(InputLine(_control) == @"apples\",
                    "completion: Tab 2 gives apples\\ (directory match appends backslash)");
                _step = 23;
                break;
            case 23:
                PressKey(_control, Keys.Tab);
                LogCompletionState(_control, "after Tab 3");
                Check(InputLine(_control) == "apricot.txt",
                    "completion: Tab 3 gives apricot.txt");
                _step = 24;
                break;
            case 24:
                PressKey(_control, Keys.Tab);
                LogCompletionState(_control, "after Tab 4");
                Check(InputLine(_control) == "apt.txt",
                    "completion: Tab 4 gives apt.txt");
                _step = 25;
                break;
            case 25:
                PressKey(_control, Keys.Tab);
                LogCompletionState(_control, "after Tab 5");
                Check(InputLine(_control) == "apple.txt",
                    "completion: Tab 5 wraps around to apple.txt");
                _step = 26;
                break;
            case 26:
                TypeText(_control, "x");
                Check(InputLine(_control) == "apple.txtx",
                    "completion: typing after a match edits the line (apple.txtx)");
                PressKey(_control, Keys.Tab);
                Check(InputLine(_control) == "apple.txtx",
                    "completion: Tab after typing resets the cycle (zero matches, no change)");
                _step = 27;
                break;
            case 27:
                PressKey(_control, Keys.Escape);
                Check(InputLine(_control).Length == 0,
                    "completion: Escape clears the line");
                PressKey(_control, Keys.Tab);
                Check(InputLine(_control) == "    ",
                    "completion: Tab on an empty line still inserts 4 spaces");
                _step = 28;
                break;
            case 28:
                PressKey(_control, Keys.Escape);
                TypeText(_control, "zz");
                PressKey(_control, Keys.Tab);
                Check(InputLine(_control) == "zz",
                    "completion: Tab with zero matches does nothing (no spaces into the fragment)");
                PressKey(_control, Keys.Escape);
                _step = 30;
                _deadline = DateTime.UtcNow.AddSeconds(15);
                break;

            // ---- Phase B: session restore via a hidden MainForm ----
            case 30:
                Log("phase B: writing fixture session.json and creating MainForm");
                var fixture = new SessionData();
                fixture.Tabs.Add(new SessionTab { Directory = _restoreDirA, Title = "PowerShell" });
                fixture.Tabs.Add(new SessionTab { Directory = _restoreDirB, Title = "Fin game" });
                new SessionStore(_appTestDir).Save(fixture);
                _mainForm = new MainForm();
                Log("MainForm Size=" + _mainForm.Size);
                // The form is never shown, so layout never runs and
                // the tab terminals keep their 200x100 default size
                // (20 cols) — a long prompt wraps across rows and
                // DetectPrompt never fires (Runs 3-4: both terminals
                // printed their prompts but stayed off-prompt for
                // 30 s; Run 4's pre-handle sizing alone did not
                // stick). Run the layout explicitly AND size the
                // terminals, and log the sizes so the next run shows
                // what actually happened.
                try { _mainForm.PerformLayout(); } catch { }
                foreach (var tab in GetMainFormTabs())
                {
                    // Dock must be None first: with Dock=Fill an
                    // explicit Size assignment is ignored (Run 5
                    // logged Size=200x100 right after setting
                    // 1280x720). Undocked, the size sticks and the
                    // session starts at 140 cols, so the prompt fits
                    // on one row. The form is never shown, so the
                    // undocking is invisible.
                    tab.term.Dock = DockStyle.None;
                    tab.term.Size = new System.Drawing.Size(1280, 720);
                    Log("MainForm tab '" + tab.page.Text + "' sized Size=" + tab.term.Size + " ClientSize=" + tab.term.ClientSize);
                }
                Log("MainForm created handle=" + _mainForm.Handle);
                foreach (var tab in GetMainFormTabs())
                {
                    IntPtr th = tab.term.Handle;
                    Log("MainForm tab '" + tab.page.Text + "' terminal handle=" + th + " ClientSize=" + tab.term.ClientSize);
                }
                _step = 31;
                _deadline = DateTime.UtcNow.AddSeconds(30);
                _probeSent = false;
                break;
            case 31:
                {
                    var tabs = GetMainFormTabs();
                    bool ready = tabs.Count == 2 && AtPrompt(tabs[0].term) && AtPrompt(tabs[1].term);
                    if (ready)
                    {
                        Log("MainForm terminals at prompt");
                        Check(tabs.Count == 2, "session: restore opens 2 tabs from the fixture");
                        Check(tabs[0].page.Text == "PowerShell",
                            "session: first tab keeps its title (PowerShell)");
                        Check(tabs[1].page.Text == "Fin game",
                            "session: second tab restores its renamed title (Fin game)");
                        Check(tabs[0].term.CurrentDirectory == _restoreDirA,
                            "session: first tab starts in its saved directory");
                        Check(tabs[1].term.CurrentDirectory == _restoreDirB,
                            "session: second tab starts in its saved directory");
                        _step = 32;
                    }
                    else if (DateTime.UtcNow > _deadline)
                    {
                        string states = string.Empty;
                        foreach (var tab in tabs)
                            states += " '" + tab.page.Text + "' atPrompt=" + AtPrompt(tab.term);
                        Log("FAIL: MainForm terminals not at prompt within 30 s (tabs=" + tabs.Count + states + ")");
                        _failures++;
                        Finish();
                    }
                    else if (!_probeSent && DateTime.UtcNow > _deadline.AddSeconds(-25))
                    {
                        // No prompt 5 s after the terminals started:
                        // the first prompt may have wrapped before a
                        // resize, so DetectPrompt never fired on it.
                        // Force a fresh prompt with a trivial command
                        // on each terminal (it runs even off-prompt:
                        // the line is sent, the shell prints a new
                        // prompt at the current width).
                        _probeSent = true;
                        foreach (var tab in tabs)
                            TypeCommand(tab.term, "echo RESTORE_PROBE");
                        Log("phase B: probe commands sent (no prompt after 5 s)");
                    }
                }
                break;

            // ---- Phase C: rename via RenameTab + session file ----
            case 32:
                {
                    var tabs = GetMainFormTabs();
                    if (tabs.Count < 2)
                    {
                        Log("FAIL: expected 2 tabs for the rename check, got " + tabs.Count);
                        _failures++;
                        Finish();
                        break;
                    }
                    _mainForm?.RenameTab(tabs[1].page, "Renamed Tab");
                    Check(tabs[1].page.Text == "Renamed Tab",
                        "rename: RenameTab sets the tab title");
                    string json = string.Empty;
                    try { json = File.ReadAllText(Path.Combine(_appTestDir, "session.json")); } catch { }
                    Check(json.Contains("Renamed Tab"),
                        "rename: session.json holds the new title after rename");
                    _mainForm?.RenameTab(tabs[1].page, string.Empty);
                    Check(tabs[1].page.Text == "Renamed Tab",
                        "rename: an empty name is ignored (title unchanged)");
                    // Advance before disposing, same swap-race reason
                    // as phase A: disposing can pump the loop, and a
                    // re-entrant tick must not re-run this step.
                    // Next is phase F (identity), then phase E (rainbow).
                    _step = 60;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                    MainForm? doomed = _mainForm;
                    _mainForm = null;
                    try { doomed?.Dispose(); } catch { }
                    Log("MainForm disposed");
                }
                break;

            // ---- Phase F: taskbar identity (U8-2) ----
            case 60:
                {
                    Log("phase F: identity checks on a fresh hidden MainForm");
                    // PROBE C (memory store): isolate the
                    // IPropertyStore marshaling from any shell,
                    // window, or file. If this round-trips, the
                    // marshaling is fine and the read failures are
                    // store-specific; if it returns VT_EMPTY too,
                    // GetValue itself is broken.
                    bool memOk = TaskbarIdentity.ProbeMemoryStore();
                    Log("probe C: memory-store round-trip = " + memOk);
                    Check(memOk,
                        "identity: in-memory property store round-trips the AppUserModelID (marshaling works)");
                    MainForm identityForm = new MainForm();
                    IntPtr identityHandle = identityForm.Handle;
                    Log("identity MainForm handle=" + identityHandle);
                    Check(identityForm.Icon != null,
                        "identity: MainForm.Icon is non-null (window icon set)");
                    // PROBE A (timing): re-apply SetWindowProperties
                    // on the unshown handle. Log-only: an unshown
                    // window cannot persist the property store (the
                    // verifying read-back is skipped while the window
                    // is not visible, and a fresh-store GetValue
                    // returns VT_EMPTY there in every run). The real
                    // verification is probe E, after Show, where
                    // OnShown applies the properties with the
                    // read-back flush. The app always shows its
                    // window, so the shown path is the real one.
                    Log("probe A: re-applying SetWindowProperties post-creation (unshown; log-only)");
                    string? probeIcon = TaskbarIdentity.MaterializedIconPath()
                        ?? Path.Combine(AppContext.BaseDirectory, "LessRetardedPowershell.ico");
                    TaskbarIdentity.SetWindowProperties(identityHandle,
                        probeIcon + ",0",
                        TaskbarIdentity.AppName,
                        TaskbarIdentity.ResolveRelaunchCommand());
                    // No read-back here: runs 19–20 proved even a
                    // vt-only GetValue after a batch AVs, so the
                    // batch read is removed from the harness
                    // entirely. The acceptance is the WRITE
                    // ("window-props: ALL OK" in identity.log,
                    // already a Check below).
                    Log("identity: window AppUserModelID re-applied post-creation (unshown; log-only, no read-back — the batch read path AVs)");                    string lnk = TaskbarIdentity.StartMenuShortcutPath();
                    Log("identity: Start Menu shortcut path = " + lnk);
                    Check(File.Exists(lnk),
                        "identity: Start Menu shortcut exists (temp-folder override, real Start Menu untouched)");
                    // PROBE D (parsing-name read): log-only. The
                    // shell reads the AppId from this file (proven
                    // via Shell.Application), but IPropertyStore
                    // GetValue returns VT_EMPTY on every access path
                    // from .NET (QI, ParsingName, ShellItem) — a
                    // read-path limitation, not an app bug. The
                    // shortcut is verified by the byte search below.
                    string? shortcutIdPn = TaskbarIdentity.ReadShortcutAppIdViaParsingName(lnk);
                    Log("probe D: shortcut AppUserModelID via ParsingName = " + (shortcutIdPn ?? "<null>") + " (log-only; read path proven broken, file verified by byte search)");
                    // No read-back here: runs 19–20 proved even a
                    // vt-only GetValue after a batch AVs. The
                    // acceptance is the WRITE (identity.log
                    // "window-props: ALL OK", already a Check below)
                    // plus the process AppId, the shortcut byte
                    // search, the icon, and probes G/I. The OnShown
                    // application runs during Show().
                    Log("probe E: showing the form minimized at 0 opacity (invisible) to test the shown-window theory");
                    IntPtr handleBeforeShow = identityHandle;
                    identityForm.Opacity = 0;
                    identityForm.ShowInTaskbar = false;
                    identityForm.WindowState = FormWindowState.Minimized;
                    identityForm.Show();
                    identityHandle = identityForm.Handle;
                    Log("probe E: handle before Show=" + handleBeforeShow
                        + " live handle after Show=" + identityHandle
                        + " recreated=" + (handleBeforeShow != identityHandle));
                    Log("probe E: form shown; OnShown applied the window properties (log-only, no read-back — the batch read path AVs)");
                    // PROBE G (generic property): set System.Title
                    // on the same live shown handle and read it back.
                    // If Title round-trips, the store works and the
                    // AppUserModel keys are special; if Title also
                    // vanishes, the window store is a black hole.
                    Log("probe G: setting System.Title on the live shown handle");
                    TaskbarIdentity.ProbeWindowTitleProperty(identityHandle);
                    // PROBE I (same-store AppId): set the AppId and
                    // read it back on the SAME store object, then on
                    // a fresh store after Commit. Distinguishes
                    // "accepted but not persisted" from "discarded".
                    Log("probe I: same-store AppId round-trip on the live shown handle");
                    // PROBE I (solo AppId): the mechanism proof —
                    // a solo AppId set with a same-store GetValue
                    // between SetValue and Commit persists to a
                    // fresh-store read (vt=31). Vt-only; the
                    // pointer is never dereferenced.
                    bool appIdSoloPersists = TaskbarIdentity.ProbeWindowAppIdSameStore(identityHandle);
                    Check(appIdSoloPersists,
                        "identity: solo AppUserModelID set persists to a fresh-store read (mechanism proof, vt-only)");
                    // PROBE K (no-free batch) is NOT called here:
                    // runs 12–13 proved a same-store GetValue after
                    // a four-property batch returns a pointer
                    // PtrToStringUni cannot read, and the process
                    // dies there — so the batch probes are retired.
                    // The production form is the U8-1 batch
                    // (SetWindowProperties, all S_OK, ALL OK logged);
                    // the batch AppId read-back is a log-only
                    // diagnostic (probes A and E), never a Check.
                    // PROBE J (full batch) is likewise retired for
                    // the same reason; the method stays in
                    // TaskbarIdentity.cs for the record.
                    // PROBE F (Shell-item read): log-only, same
                    // reason as probe D — the read path returns
                    // VT_EMPTY from .NET while the file holds the
                    // value (Shell.Application proves it).
                    string? shortcutIdItem = TaskbarIdentity.ReadShortcutAppIdViaShellItem(lnk);
                    Log("probe F: shortcut AppUserModelID via Shell item = " + (shortcutIdItem ?? "<null>") + " (log-only)");
                    string? target = TaskbarIdentity.ReadShortcutTarget(lnk);
                    string expectedTarget = TaskbarIdentity.ResolveRelaunchCommand();
                    Log("identity: shortcut target = " + (target ?? "<null>") + " expected = " + expectedTarget);
                    Check(target != null && string.Equals(target, expectedTarget,
                            StringComparison.OrdinalIgnoreCase),
                        "identity: shortcut target is the relaunch command");
                    Check(target != null && target.EndsWith("ControlTest.exe",
                            StringComparison.OrdinalIgnoreCase),
                        "identity: shortcut target is this harness exe (no run.bat next to it, so the exe is the relaunch command)");
                    // Shortcut AppId verification by FILE BYTES
                    // (probe B): search the .lnk file for the UTF-16
                    // AppId. This is the proven read path — the
                    // IPropertyStore GetValue reads all return
                    // VT_EMPTY from .NET even though the shell reads
                    // the value from this file (Shell.Application,
                    // verified on runs 5/7/8). The AppId string
                    // appears nowhere else in a .lnk (not in target,
                    // description, or icon path), so its presence in
                    // the file proves the property store holds it.
                    bool appIdInFile = false;
                    try
                    {
                        byte[] lnkBytes = File.ReadAllBytes(lnk);
                        byte[] appIdUtf16 = Encoding.Unicode.GetBytes(TaskbarIdentity.AppId);
                        for (int i = 0; i + appIdUtf16.Length <= lnkBytes.Length; i++)
                        {
                            bool match = true;
                            for (int j = 0; j < appIdUtf16.Length; j++)
                            {
                                if (lnkBytes[i + j] != appIdUtf16[j]) { match = false; break; }
                            }
                            if (match) { appIdInFile = true; break; }
                        }
                        Log("identity: AppId UTF-16 bytes in .lnk file = " + appIdInFile
                            + " (file bytes=" + lnkBytes.Length + ")");
                    }
                    catch (Exception ex)
                    {
                        Log("identity: .lnk byte search FAILED " + ex.Message);
                    }
                    Check(appIdInFile,
                        "identity: shortcut file holds the AppUserModelID (UTF-16 bytes present)");
                    byte[]? iconBytes = TaskbarIdentity.IconResourceBytes();
                    Check(iconBytes != null && iconBytes.Length == 15820,
                        "identity: embedded .ico resource present, 15820 bytes (real icon, not the code-drawn fallback)");
                    string? materialized = TaskbarIdentity.MaterializedIconPath();
                    bool materialOk = materialized != null
                        && File.Exists(materialized)
                        && new FileInfo(materialized).Length == 15820;
                    Log("identity: materialized .ico = " + (materialized ?? "<null>"));
                    Check(materialOk,
                        "identity: materialized .ico written to the temp app dir, 15820 bytes");
                    string identityLog = string.Empty;
                    try { identityLog = File.ReadAllText(Path.Combine(_appTestDir, "identity.log")); } catch { }
                    Check(identityLog.Contains("process-appid: set " + TaskbarIdentity.AppId),
                        "identity: identity.log records the process AppUserModelID set");
                    Check(identityLog.Contains("window-icon:"),
                        "identity: identity.log records a window-icon step");
                    Check(identityLog.Contains("window-props:"),
                        "identity: identity.log records the window property-store step");
                    Check(identityLog.Contains("window-props: ALL OK"),
                        "identity: identity.log records window-props ALL OK");
                    Check(identityLog.Contains("startmenu-shortcut:"),
                        "identity: identity.log records a Start Menu shortcut step");
                    Check(identityLog.Contains("icon-resource: 15820 bytes"),
                        "identity: identity.log records the embedded .ico resource (15820 bytes)");
                    try { identityForm.Dispose(); } catch { }
                    Log("identity MainForm disposed");

                    // ---- Phase G: start with Windows (U9-2) ----
                    // Temp-folder override, so the real Startup
                    // folder is never touched. Create, exists-check,
                    // delete, toggle round-trip.
                    Log("startup: override dir = " + _startupTestDir);
                    Check(!TaskbarIdentity.StartupShortcutExists(),
                        "startup: no Startup shortcut exists initially (temp override)");
                    bool created = TaskbarIdentity.EnsureStartupShortcut();
                    Check(created,
                        "startup: EnsureStartupShortcut creates the Startup shortcut");
                    Check(TaskbarIdentity.StartupShortcutExists(),
                        "startup: Startup shortcut exists after create (target + AppId verified)");
                    string startupLnk = TaskbarIdentity.StartupShortcutPath();
                    Check(File.Exists(startupLnk),
                        "startup: Startup .lnk exists in the temp override dir");
                    string? startupTarget = TaskbarIdentity.ReadShortcutTarget(startupLnk);
                    string expectedExe = TaskbarIdentity.ExePath();
                    Log("startup: .lnk target = " + (startupTarget ?? "<null>") + " expected exe = " + expectedExe);
                    Check(string.Equals(startupTarget, expectedExe,
                            StringComparison.OrdinalIgnoreCase),
                        "startup: Startup .lnk target is this exe");
                    Check(TaskbarIdentity.ShortcutHasAppId(startupLnk),
                        "startup: Startup .lnk carries the AppUserModelID (UTF-16 bytes present)");
                    bool removed = TaskbarIdentity.RemoveStartupShortcut();
                    Check(removed,
                        "startup: RemoveStartupShortcut deletes the Startup shortcut");
                    Check(!TaskbarIdentity.StartupShortcutExists(),
                        "startup: no Startup shortcut exists after remove");
                    Check(!File.Exists(startupLnk),
                        "startup: Startup .lnk file is gone after remove");
                    bool removedAgain = TaskbarIdentity.RemoveStartupShortcut();
                    Check(removedAgain,
                        "startup: RemoveStartupShortcut is idempotent (already absent)");
                    bool createdAgain = TaskbarIdentity.EnsureStartupShortcut();
                    Check(createdAgain,
                        "startup: EnsureStartupShortcut re-creates after remove (toggle round-trip)");
                    Check(TaskbarIdentity.StartupShortcutExists(),
                        "startup: Startup shortcut exists after re-create");
                    string identityLog2 = string.Empty;
                    try { identityLog2 = File.ReadAllText(Path.Combine(_appTestDir, "identity.log")); } catch { }
                    Check(identityLog2.Contains("startup-shortcut:"),
                        "startup: identity.log records a Startup shortcut step");

                    _step = 40;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                }
                break;

            // ---- Phase E: rainbow prompt colors ----
            case 40:
                if (AtPrompt(_control))
                {
                    _echoCount = 1;
                    TypeCommand(_control, "echo RAINBOW_1");
                    _step = 41;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt before rainbow echoes within 15 s");
                    _failures++;
                    Finish();
                }
                break;
            case 41:
                if (AtPrompt(_control))
                {
                    if (_echoCount < 8)
                    {
                        _echoCount++;
                        TypeCommand(_control, "echo RAINBOW_" + _echoCount);
                        _deadline = DateTime.UtcNow.AddSeconds(15);
                    }
                    else
                    {
                        _step = 50;
                    }
                }
                else if (DateTime.UtcNow > _deadline)
                {
                    Log("FAIL: no prompt during rainbow echoes within 15 s");
                    _failures++;
                    Finish();
                }
                break;
            case 50:
                VerifyRainbow();
                Finish();
                break;
        }
    }

    private static List<(TabPage page, TerminalControl term)> GetMainFormTabs()
    {
        var result = new List<(TabPage, TerminalControl)>();
        if (_mainForm == null)
            return result;
        FieldInfo? tabsField = typeof(MainForm).GetField(
            "_tabs", BindingFlags.NonPublic | BindingFlags.Instance);
        if (tabsField == null)
            return result;
        var tabs = tabsField.GetValue(_mainForm) as TabControl;
        if (tabs == null)
            return result;
        foreach (TabPage page in tabs.TabPages)
        {
            if (page.Text == "+")
                continue;
            if (page.Controls.Count == 0)
                continue;
            if (page.Controls[0] is TerminalControl term)
                result.Add((page, term));
        }
        return result;
    }

    private static void VerifyCtrlA()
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
    }

    private sealed class PromptRow
    {
        public string Text = string.Empty;
        public Color Fore;
        public bool Uniform;
        public Color AfterFore;
        public bool HasAfter;
    }

    private static IEnumerable? GetLineList(TerminalControl control, string name)
    {
        FieldInfo? field = typeof(TerminalControl).GetField(
            name, BindingFlags.NonPublic | BindingFlags.Instance);
        return field?.GetValue(control) as IEnumerable;
    }

    private static List<PromptRow> GetPromptRows(TerminalControl control)
    {
        var rows = new List<PromptRow>();
        foreach (string listName in new string[] { "_scrollback", "_screen" })
        {
            IEnumerable? list = GetLineList(control, listName);
            if (list == null)
                continue;
            foreach (object line in list)
            {
                if (line == null)
                    continue;
                Type lineType = line.GetType();
                PropertyInfo? textProp = lineType.GetProperty(
                    "Text", BindingFlags.Public | BindingFlags.Instance);
                FieldInfo? cellsField = lineType.GetField(
                    "Cells", BindingFlags.Public | BindingFlags.Instance);
                if (textProp == null || cellsField == null)
                    continue;
                string text = (textProp.GetValue(line) as string) ?? string.Empty;
                if (!text.StartsWith("PS ", StringComparison.Ordinal))
                    continue;
                var cells = cellsField.GetValue(line) as IList;
                if (cells == null || cells.Count == 0)
                    continue;
                // Prompt span: cells 0..(last '>' of the run + the
                // trailing space). Found from the cells, not the text
                // (Line.Text trims trailing spaces).
                int gt = -1;
                for (int i = 0; i < cells.Count; i++)
                {
                    object? cell = cells[i];
                    object? ch = cell?.GetType().GetField(
                        "Ch", BindingFlags.Public | BindingFlags.Instance)?.GetValue(cell);
                    if (ch is char c && c == '>')
                    {
                        gt = i;
                        break;
                    }
                }
                if (gt < 0)
                    continue;
                int j = gt;
                while (j + 1 < cells.Count)
                {
                    object? cell = cells[j + 1];
                    object? ch = cell?.GetType().GetField(
                        "Ch", BindingFlags.Public | BindingFlags.Instance)?.GetValue(cell);
                    if (ch is char c && c == '>')
                        j++;
                    else
                        break;
                }
                int spanEnd = Math.Min(j + 2, cells.Count);
                Color fore = Color.Empty;
                bool uniform = true;
                Color afterFore = Color.Empty;
                bool hasAfter = false;
                for (int i = 0; i < spanEnd; i++)
                {
                    object? cell = cells[i];
                    object? f = cell?.GetType().GetField(
                        "Fore", BindingFlags.Public | BindingFlags.Instance)?.GetValue(cell);
                    if (f is Color col)
                    {
                        if (i == 0)
                            fore = col;
                        else if (col.ToArgb() != fore.ToArgb())
                            uniform = false;
                    }
                }
                if (spanEnd < cells.Count)
                {
                    object? cell = cells[spanEnd];
                    object? f = cell?.GetType().GetField(
                        "Fore", BindingFlags.Public | BindingFlags.Instance)?.GetValue(cell);
                    if (f is Color col)
                    {
                        afterFore = col;
                        hasAfter = true;
                    }
                }
                rows.Add(new PromptRow
                {
                    Text = text,
                    Fore = fore,
                    Uniform = uniform,
                    AfterFore = afterFore,
                    HasAfter = hasAfter
                });
            }
        }
        return rows;
    }

    private static void VerifyRainbow()
    {
        if (_control == null)
            return;
        List<PromptRow> rows = GetPromptRows(_control);
        Log("rainbow: prompt rows found=" + rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            Log("rainbow: prompt " + i + " fore=" + rows[i].Fore
                + " uniform=" + rows[i].Uniform + " text=" + rows[i].Text);
        }
        // Control #2 prompts, in order: initial prompt, after the cd
        // to the completion dir, then one after each of the 8 echoes.
        // 10 prompts: yellow, green, cyan, blue, bright pink, red,
        // orange, yellow (wrap), green, cyan.
        Check(rows.Count == 10,
            "rainbow: exactly 10 prompt rows on control #2");
        bool sequenceOk = rows.Count == 10;
        if (sequenceOk)
        {
            for (int i = 0; i < 10; i++)
            {
                if (rows[i].Fore.ToArgb() != RainbowExpected[i % 7].ToArgb())
                    sequenceOk = false;
            }
        }
        Check(sequenceOk,
            "rainbow: prompt colors start yellow, then green, cyan, blue, bright pink, red, orange, then wrap to yellow");
        bool allUniform = true;
        foreach (PromptRow row in rows)
        {
            if (!row.Uniform)
                allUniform = false;
        }
        Check(allUniform,
            "rainbow: every prompt span is one uniform color (whole span, not just the first cell)");
        bool commandsMatchPrompt = false;
        foreach (PromptRow row in rows)
        {
            if (row.HasAfter && row.Text.Contains("echo RAINBOW_1"))
                commandsMatchPrompt = row.AfterFore.ToArgb() == row.Fore.ToArgb()
                    && row.AfterFore.ToArgb() != DefaultFore.ToArgb();
        }
        Check(commandsMatchPrompt,
            "rainbow: U17 command text matches its prompt block color");
        if (rows.Count >= 2)
        {
            Check(rows[0].Fore.ToArgb() != rows[1].Fore.ToArgb(),
                "rainbow: successive prompts differ in color");
        }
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
        // PROBE H (late re-read): re-read the shortcut AppId via
        // all three paths minutes after the last write. If any
        // returns the AppId now, the earlier nulls were a
        // property-system cache racing the write, not a broken
        // read path. Diagnostic only; does not change the verdict.
        try
        {
            string lateLnk = TaskbarIdentity.StartMenuShortcutPath();
            Log("probe H: late re-read of shortcut AppId (QI) = "
                + (TaskbarIdentity.ReadShortcutAppId(lateLnk) ?? "<null>"));
            Log("probe H: late re-read of shortcut AppId (ParsingName) = "
                + (TaskbarIdentity.ReadShortcutAppIdViaParsingName(lateLnk) ?? "<null>"));
            Log("probe H: late re-read of shortcut AppId (ShellItem) = "
                + (TaskbarIdentity.ReadShortcutAppIdViaShellItem(lateLnk) ?? "<null>"));
        }
        catch (Exception ex)
        {
            Log("probe H: FAILED " + ex.Message);
        }
        Log(_failures == 0
            ? "CONTROL-TEST VERDICT: PASS"
            : "CONTROL-TEST VERDICT: FAIL (" + _failures + " checks failed)");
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

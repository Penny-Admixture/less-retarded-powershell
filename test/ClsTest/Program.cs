using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using LessRetardedPowershell;

// U12 headless verification: cls / clear in pipe mode.
//
// Runs the REAL TerminalControl on a hidden form (never shown) with
// the real pipe-mode pwsh, types real commands through the real
// input path, and checks:
//   - cls leaves a blank visible screen with the new prompt at the
//     top row, view following the bottom;
//   - the cleared history is NOT destroyed: Ctrl+A (SelectAll +
//     GetSelectedText) still contains the pre-clear marker, the
//     numbered lines, and the cls command itself;
//   - the per-tab log on disk contains the pre-clear marker;
//   - commands still run after a clear, and clear works again.
// AppPaths points at a fresh temp dir, so Penny's real
// session/history/logs are never touched. Clipboard is never
// touched. Exit 0 = all checks pass, 1 = any fail. ASCII only.
internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    private static Form? _form;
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
        try
        {
            SetErrorMode(0x0001 | 0x8000);
        }
        catch
        {
        }

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        try
        {
            _log = new StreamWriter(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "cls-test-" + stamp + ".log"), append: false, Encoding.UTF8);
            _log.AutoFlush = true;
        }
        catch
        {
            _log = null;
        }

        Log("CLS-TEST STARTED " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        string testDir = Path.Combine(Path.GetTempPath(),
            "lrps-clstest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testDir);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", testDir);
        AppPaths.AppDirOverride = testDir;
        Log("app test dir: " + testDir);

        _form = new Form();
        _form.ShowInTaskbar = false;
        _form.Opacity = 0;
        _control = new TerminalControl();
        _control.Dock = DockStyle.None;
        _control.Size = new System.Drawing.Size(1280, 720);
        _form.Controls.Add(_control);
        IntPtr formHandle = _form.Handle;
        IntPtr controlHandle = _control.Handle;
        Log("handles created form=" + formHandle + " control=" + controlHandle);
        Log("shell command: " + _control.CommandLine);
        Check(_control.CommandLine.Contains("function Clear-Host"),
            "shell command carries the Clear-Host override");

        _timer = new System.Windows.Forms.Timer();
        _timer.Interval = 200;
        _timer.Tick += (s, e) => Step();
        _step = 0;
        _deadline = DateTime.UtcNow.AddSeconds(30);
        _timer.Start();
        Application.Run();
        Environment.Exit(_failures == 0 ? 0 : 1);
    }

    private static object? Field(string name)
    {
        return typeof(TerminalControl)
            .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(_control);
    }

    private static bool AtPrompt()
    {
        return Field("_atPrompt") is bool b && b;
    }

    private static List<string> Lines(string fieldName)
    {
        var result = new List<string>();
        if (Field(fieldName) is IList lines)
        {
            foreach (object? line in lines)
            {
                object? text = line?.GetType()
                    .GetProperty("Text", BindingFlags.Public | BindingFlags.Instance)
                    ?.GetValue(line);
                result.Add(text as string ?? string.Empty);
            }
        }
        return result;
    }

    private static void TypeCommand(string command)
    {
        MethodInfo? inputChar = typeof(TerminalControl).GetMethod(
            "InputChar", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo? submit = typeof(TerminalControl).GetMethod(
            "SubmitInputLine", BindingFlags.NonPublic | BindingFlags.Instance);
        if (inputChar == null || submit == null || _control == null)
        {
            Check(false, "reflection found the real input path");
            Finish();
            return;
        }
        foreach (char c in command)
            inputChar.Invoke(_control, new object[] { c });
        submit.Invoke(_control, null);
        Log("typed+submitted: " + command);
    }

    private static void VerifyCleanScreen(string label)
    {
        if (_control == null)
            return;
        List<string> screen = Lines("_screen");
        List<string> scrollback = Lines("_scrollback");
        int nonEmpty = 0;
        foreach (string line in screen)
        {
            if (line.Length > 0)
                nonEmpty++;
        }
        Log(label + ": screen rows=" + screen.Count
            + " non-empty=" + nonEmpty
            + " scrollback=" + scrollback.Count
            + " row0='" + (screen.Count > 0 ? screen[0] : string.Empty) + "'"
            + " cursorRow=" + Field("_cursorRow")
            + " scrollOffset=" + Field("_scrollOffset"));
        Check(screen.Count > 0 && screen[0].StartsWith("PS ", StringComparison.Ordinal),
            label + ": new prompt is at the top row");
        Check(nonEmpty == 1,
            label + ": visible screen holds only the prompt");
        Check(Field("_cursorRow") is int row && row == 0,
            label + ": cursor is home");
        Check(Field("_scrollOffset") is int offset && offset == scrollback.Count,
            label + ": view follows the clean screen");
    }

    private static void VerifyHistoryKept(string label, string mustContain)
    {
        if (_control == null)
            return;
        _control.SelectAll();
        string selected = _control.GetSelectedText();
        _control.ClearSelection();
        Log(label + ": Ctrl+A chars=" + selected.Length);
        Check(selected.Contains("CLS_BEFORE_MARKER"),
            label + ": Ctrl+A still has the pre-clear marker");
        Check(selected.Contains("CLS_LINE_80"),
            label + ": Ctrl+A still has the numbered output");
        Check(selected.Contains(mustContain),
            label + ": Ctrl+A still has " + mustContain);
        string logText = string.Empty;
        try
        {
            using (var stream = new FileStream(_control.LogPath,
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                logText = reader.ReadToEnd();
            }
        }
        catch (Exception ex)
        {
            Log(label + ": log read failed: " + ex.Message);
        }
        Check(logText.Contains("CLS_BEFORE_MARKER"),
            label + ": on-disk log keeps the pre-clear marker");
    }

    private static void Step()
    {
        if (_finished || _control == null)
            return;
        if (_control.IsExited)
        {
            Check(false, "session stayed alive");
            Finish();
            return;
        }
        if (!AtPrompt())
        {
            if (DateTime.UtcNow > _deadline)
            {
                Check(false, "prompt returned in time at step " + _step);
                Finish();
            }
            return;
        }
        switch (_step)
        {
            case 0:
                TypeCommand("echo CLS_BEFORE_MARKER; 1..80 | ForEach-Object { \"CLS_LINE_$_\" }");
                _step = 1;
                _deadline = DateTime.UtcNow.AddSeconds(30);
                break;
            case 1:
                Log("output done, screen non-empty before cls");
                TypeCommand("cls");
                _step = 2;
                _deadline = DateTime.UtcNow.AddSeconds(15);
                break;
            case 2:
                VerifyCleanScreen("after cls");
                VerifyHistoryKept("after cls", "cls");
                TypeCommand("echo CLS_AFTER_MARKER");
                _step = 3;
                _deadline = DateTime.UtcNow.AddSeconds(15);
                break;
            case 3:
            {
                List<string> screen = Lines("_screen");
                Check(screen.Exists(l => l.Contains("CLS_AFTER_MARKER")),
                    "commands still run and render after cls");
                TypeCommand("clear");
                _step = 4;
                _deadline = DateTime.UtcNow.AddSeconds(15);
                break;
            }
            case 4:
                VerifyCleanScreen("after clear");
                VerifyHistoryKept("after clear", "CLS_AFTER_MARKER");
                Finish();
                break;
        }
    }

    private static void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        _timer?.Stop();
        Log(_failures == 0
            ? "CLS-TEST VERDICT: PASS"
            : "CLS-TEST VERDICT: FAIL (" + _failures + " checks failed)");
        try
        {
            _control?.Dispose();
            _form?.Dispose();
        }
        catch
        {
        }
        Application.Exit();
    }
}

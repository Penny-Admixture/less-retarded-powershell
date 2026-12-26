using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace LessRetardedPowershell;

/// <summary>
/// A terminal grid control: renders pipe-mode shell output, keeps an
/// unbounded scrollback, logs the full transcript, and implements
/// Penny's selection and mouse rules. All screen state lives on the UI
/// thread; the reader thread only marshals decoded text in via
/// BeginInvoke.
///
/// Look (Penny, Dec 12 2026): the ghost / clear-electronics house style.
/// The terminal text area paints a dark wash so text stays readable over
/// any wallpaper; the shell around it is transparent; outlines are
/// ghostly white hairlines; selection is a soft light wash.
/// </summary>
public sealed class TerminalControl : Control
{
    private sealed class Cell
    {
        public char Ch = ' ';
        public Color Fore;
        public Color Back;
        public bool Bold;
        // U18: -1 is the solid Fore color; 0..14 select a
        // cell-local glyph pattern. Fore stays a representative
        // bright color for cursor fallback and diagnostics.
        public int Pattern = -1;
    }

    private sealed class Line
    {
        public List<Cell> Cells = new List<Cell>();
        public bool Touched;

        public string Text
        {
            get
            {
                if (Cells.Count == 0)
                    return string.Empty;
                var sb = new StringBuilder(Cells.Count);
                foreach (Cell c in Cells)
                    sb.Append(c.Ch);
                return sb.ToString().TrimEnd(' ');
            }
        }
    }

    // U17 (Penny, Dec 14 2026): unattached text is sky blue, not
    // plain gray. #9FD8FF has 12.65:1 WCAG contrast on the
    // #0A0E14 wash, slightly above the old gray at 12.04:1.
    private static readonly Color DefaultFore = Color.FromArgb(159, 216, 255);
    private static readonly Color DefaultBack = Color.Black;

    // Ghost look: the wash the text sits on, and the hairline outline.
    public static readonly Color WashColor = Color.FromArgb(10, 14, 20);
    private static readonly Color GhostOutline = Color.FromArgb(150, 150, 150);
    private static readonly Color SelectionWash = Color.FromArgb(70, 255, 255, 255);

    private static readonly Color[] Palette = new Color[]
    {
        Color.FromArgb(0, 0, 0),       // 0 black
        Color.FromArgb(128, 0, 0),     // 1 maroon
        Color.FromArgb(0, 128, 0),     // 2 green
        Color.FromArgb(128, 128, 0),   // 3 olive
        Color.FromArgb(0, 0, 128),     // 4 navy
        Color.FromArgb(128, 0, 128),   // 5 purple
        Color.FromArgb(0, 128, 128),   // 6 teal
        Color.FromArgb(192, 192, 192), // 7 silver
        Color.FromArgb(128, 128, 128), // 8 gray
        Color.FromArgb(255, 0, 0),     // 9 red
        Color.FromArgb(0, 255, 0),     // 10 lime
        Color.FromArgb(255, 255, 0),   // 11 yellow
        Color.FromArgb(0, 0, 255),     // 12 blue
        Color.FromArgb(255, 0, 255),   // 13 fuchsia
        Color.FromArgb(0, 255, 255),   // 14 aqua
        Color.FromArgb(255, 255, 255), // 15 white
    };

    // Shell selection: PowerShell 7 (pwsh.exe) is the default. The inbox
    // PowerShell 5.1 path is broken under ConPTY on Windows 11 26H2
    // (0xc0000142 at child startup / zero bytes from the child), while
    // Pipe mode (Unit 3): the shell is spawned with stdin/stdout/stderr
    // on anonymous pipes (PipeSession) — ConPTY is dead on this PC for
    // every shell and every host. The shell prints its own prompt with
    // the cwd and echoes input lines, so the app must NOT print its own
    // prompt or echo on top of the shell's. pwsh.exe first (WezTerm
    // proves the path works); fall back to 5.1 only when pwsh is absent.
    // Prompt: force ANSI rendering and pin the prompt format so the app
    // can recognise it ("PS <path>> ").
    private static readonly string ShellCommand = ResolveShellCommand();

    private static string ResolveShellCommand()
    {
        // U12 (Penny, Dec 14 2026): cls did nothing in pipe mode.
        // Proven on her PC: stock Clear-Host emits zero bytes to the
        // redirected stdout pipe (it acts on the hidden console, if
        // anything), so the grid never hears about it. Override
        // Clear-Host in this session only to write the standard VT
        // erase-display + cursor-home sequence to the pipe. The cls
        // and clear aliases both resolve to Clear-Host, so all three
        // names work. EraseDisplay archives the cleared screen into
        // scrollback and the log, so Ctrl+A still gets the whole
        // session.
        const string args = " -NoLogo -NoExit -Command \"chcp 65001 | Out-Null; $PSStyle.OutputRendering = 'Ansi'; function Clear-Host { [Console]::Write([char]27 + '[2J' + [char]27 + '[H'); [Console]::Out.Flush() }; function prompt { 'PS ' + $executionContext.SessionState.Path.CurrentLocation + ('>' * ($nestedPromptLevel + 1)) + ' ' }\"";
        if (FindOnPath("pwsh.exe") != null)
            return "pwsh.exe" + args;
        return "powershell.exe" + args;
    }

    private static string? FindOnPath(string fileName)
    {
        // Standard PowerShell 7 install folder first, then PATH.
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string standard = Path.Combine(programFiles, "PowerShell", "7", fileName);
        if (File.Exists(standard))
            return standard;
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (path == null)
            return null;
        foreach (string dir in path.Split(';'))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // A bad PATH entry must not kill the terminal.
            }
        }
        return null;
    }
    private const int ScrollbarWidth = 12;

    private readonly PipeSession _session = new PipeSession();
    private readonly List<Line> _scrollback = new List<Line>();
    private readonly List<Line> _screen = new List<Line>();
    private readonly ContextMenuStrip _menu = new ContextMenuStrip();
    private readonly Font _font;
    private readonly StreamWriter? _logWriter;
    private StreamWriter? _diagWriter;

    private Thread? _readerThread;
    private int _rows = 24;
    private int _cols = 80;
    private int _charWidth = 8;
    private int _lineHeight = 16;
    private int _cursorRow;
    private int _cursorCol;
    private bool _cursorVisible = true;
    private bool _sessionStarted;
    private bool _exited;
    private int _exitCode;
    private volatile bool _readerActive;
    private string? _restartDirectory;
    private bool _firstOutputLogged;

    // Input line the user is composing. The shell does NOT edit the
    // line in pipe mode (its reader takes every byte literally — the
    // probe proved backspace and Up arrow arrive as literal bytes),
    // so the app buffers the line, echoes it locally, and sends the
    // completed line on Enter.
    private readonly StringBuilder _inputLine = new StringBuilder();
    private int _inputCursor;
    private int _inputStartDocRow;
    private int _inputStartCol;
    private bool _atPrompt;
    private bool _inputActive;
    private readonly List<string> _history = new List<string>();
    private int _historyIndex = -1;
    private string _historySaved = string.Empty;

    // U19 persistent per-tab history: seeded only from this tab
    // GUID file at construction, appended live on every submit.
    // List, index, and saved partial line are all per-control, so
    // another tab cannot change this tab list or cursor.
    private readonly HistoryStore _historyStore;

    // Current directory, parsed from the shell prompt ("PS <path>> ")
    // in DetectPrompt. MainForm uses DirectoryChanged to save the
    // session live; tab completion (U7-4) lists this directory.
    private string _currentDirectory = string.Empty;

    // Tab completion (U7-4): file and directory name completion only
    // — command-name completion is NOT implemented. The listing of
    // the current directory is cached from the app side (filesystem
    // calls only, never injected into the shell) and refreshed when a
    // new prompt arrives (directory change or command completed).
    // Staleness is a non-issue per Penny. Repeated Tab cycles the
    // matches one per press, alphabetical, wrapping.
    private sealed class CompletionEntry
    {
        public string Name = string.Empty;
        public bool IsDirectory;
    }

    private readonly List<CompletionEntry> _completionCache = new List<CompletionEntry>();
    private string? _completionFragment;
    private string _completionPrefix = string.Empty;
    private List<CompletionEntry> _completionMatches = new List<CompletionEntry>();
    private int _completionIndex = -1;

    // Command-block cycle (U7-5, U11, U17, U18). Seven solid
    // colors come first, in the exact order Penny sees them, then
    // fifteen patterned glyph styles, then the cycle repeats: 22
    // prompts before a repeat. U18 replaces cyan #00FFFF, which
    // Penny saw as gray, with periwinkle #8FA8FF. It has 8.48:1
    // contrast on the #0A0E14 wash versus pure blue at 2.25:1, so
    // lightness alone separates those neighboring steps. Her eyes
    // remain the final test. Green #00FF00, which she loves, and
    // bright pink #FF7EB6 are untouched.
    private static readonly Color[] RainbowColors = new Color[]
    {
        Color.FromArgb(255, 255, 0),   // yellow #FFFF00
        Color.FromArgb(0, 255, 0),     // green #00FF00
        Color.FromArgb(143, 168, 255), // periwinkle #8FA8FF
        Color.FromArgb(0, 0, 255),     // blue #0000FF
        Color.FromArgb(255, 126, 182), // bright pink #FF7EB6
        Color.FromArgb(255, 0, 0),     // red #FF0000
        Color.FromArgb(255, 128, 0),   // orange #FF8000
    };

    // Pattern order deliberately interleaves geometry, so
    // neighboring prompts differ by shape and lightness, not hue
    // alone. Ingredients are all bright on the dark wash. Bands
    // are wider than Penny's speculative two pixels where actual
    // 12-point glyph stems need the help.
    private static readonly string[] PatternNames = new string[]
    {
        "candy diagonal pink and white",
        "horizontal orange and white stripes",
        "3x3 checker green and white",
        "top and bottom white and pink split",
        "reverse diagonal green and white",
        "vertical periwinkle and white stripes",
        "3x3 all over the map",
        "left and right green and white split",
        "pink dots on white",
        "top to bottom white to pink gradient",
        "3x3 inverted checker yellow and periwinkle",
        "white crosshatch on green",
        "left to right yellow to green gradient",
        "3x3 center jewel",
        "yellow border and pink core",
    };

    private static readonly Color[] PatternRepresentatives = new Color[]
    {
        Color.FromArgb(255, 126, 182), Color.FromArgb(255, 159, 28),
        Color.FromArgb(0, 230, 118), Color.FromArgb(255, 126, 182),
        Color.FromArgb(0, 230, 118), Color.FromArgb(143, 168, 255),
        Color.FromArgb(255, 209, 102), Color.FromArgb(0, 230, 118),
        Color.White, Color.FromArgb(255, 174, 204),
        Color.FromArgb(255, 230, 0), Color.FromArgb(0, 230, 118),
        Color.FromArgb(195, 245, 132), Color.FromArgb(255, 126, 182),
        Color.FromArgb(255, 230, 0),
    };

    private int _cycleIndex = -1;

    // U17/U18 command-block style. Null fore before the first
    // prompt and after a shell exit or restart, so startup and
    // other unattached text use DefaultFore. A detected prompt
    // sets the solid color or pattern. It deliberately stays set
    // through submit, wrapping, multiline output, blank Enter,
    // and cls; output in a chunk therefore keeps the submitting
    // prompt's style, then DetectPrompt restyles the next prompt
    // span and starts the next block. Explicit SGR foreground
    // colors still win. This is per-control state, so tabs cannot
    // bleed styles into one another. Cells carry their final
    // style into scrollback; selection and logs read characters
    // only, so no style codes enter plain text.
    private Color? _blockFore;
    private int _blockPattern = -1;

    // Patterned glyphs are cached by pattern, character, and cell
    // size. Repainting scrollback is then bitmap draws, not mask
    // rebuilding, and cell-local coordinates cannot crawl.
    private readonly Dictionary<string, Bitmap> _patternGlyphCache =
        new Dictionary<string, Bitmap>();

    // Echo suppression. The shell echoes exactly what was sent (probe
    // proved per-byte echo), so the app strips the exact sent bytes
    // from the front of the incoming stream — otherwise every
    // submitted line would print twice (local echo + shell echo).
    private string _echoExpected = string.Empty;
    private int _echoMatched;

    // Break escalation. The Ctrl-C console event was PROVEN to be sent
    // but unproven to interrupt (probe: no new prompt in 4 s). If no
    // output arrives within 2.5 s of the event, the app escalates to
    // kill-and-respawn and says so on screen.
    private bool _breakPending;
    private DateTime _lastBreakUtc = DateTime.MinValue;
    private readonly System.Windows.Forms.Timer _breakTimer;

    // SGR state.
    private int _fgIndex = -1;
    private int _bgIndex = -1;
    private Color? _fgRgb;
    private Color? _bgRgb;
    private bool _bold;

    // VT parser state.
    private enum ParseState { Ground, Escape, Csi, Osc, Charset }
    private ParseState _state = ParseState.Ground;
    private readonly StringBuilder _csiParams = new StringBuilder();
    private readonly StringBuilder _csiIntermediates = new StringBuilder();
    private bool _oscEsc;

    // Saved cursor.
    private int _savedRow;
    private int _savedCol;

    // Scrolling. _scrollOffset is the first visible document row.
    // Document rows = _scrollback.Count + _screen.Count.
    private int _scrollOffset;
    private bool _followBottom = true;

    // Custom ghost scrollbar drag state.
    private bool _scrollDragging;
    private int _scrollDragStartY;
    private int _scrollDragStartOffset;

    // Selection, in document coordinates (row, col).
    private bool _hasSelection;
    private int _selAnchorRow;
    private int _selAnchorCol;
    private int _selActiveRow;
    private int _selActiveCol;
    private bool _selecting;

    public string CommandLine { get; } = ShellCommand;

    public string LogPath { get; }

    /// <summary>Directory the shell is currently in, from its prompt. Empty until the first prompt arrives.</summary>
    public string CurrentDirectory => _currentDirectory;

    /// <summary>Raised on the UI thread when the parsed current directory changes.</summary>
    public event EventHandler? DirectoryChanged;

    /// <summary>U23: raised after a command is appended to this
    /// tab persistent history, so MainForm can re-save session
    /// identity immediately.</summary>
    public event EventHandler? HistoryChanged;

    /// <summary>
    /// Directory the new shell starts in. Set before the handle is
    /// created (MainForm sets it before adding the control to a tab);
    /// after the handle exists the session is already running.
    /// </summary>
    public string? StartingDirectory { get; set; }

    public bool IsExited => _exited;

    public int CharWidth => _charWidth;

    public int LineHeight => _lineHeight;

    public event EventHandler? ProcessExited;

    /// <summary>Raised after an exited shell is manually restarted.</summary>
    public event EventHandler? ProcessRestarted;

    public string TabId => _historyStore.TabId;

    internal List<string> HistorySnapshot() => new List<string>(_history);

    public TerminalControl() : this(Guid.NewGuid().ToString("D"))
    {
    }

    public TerminalControl(string tabId)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = WashColor;
        ForeColor = DefaultFore;

        _font = PickMonoFont();
        GhostMenus.Apply(_menu);

        // Break escalation timer: if the shell produces no output within
        // 2.5 s of a Ctrl-C event, the event did not interrupt it and
        // the app escalates to kill-and-respawn.
        _breakTimer = new System.Windows.Forms.Timer();
        _breakTimer.Interval = 1200;
        _breakTimer.Tick += (s, e) => OnBreakTimeout();

        // Per-tab log: one file per session, named with the session start
        // date-time. The app never deletes or rotates these logs. The
        // folder comes from AppPaths, so the harness can point it at a
        // temp dir with AppDirOverride.
        string logsDir = AppPaths.LogsDir(AppPaths.AppDir);
        Directory.CreateDirectory(logsDir);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        string path = Path.Combine(logsDir, stamp + ".log");
        int n = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(logsDir, stamp + "-" + n + ".log");
            n++;
        }
        LogPath = path;
        try
        {
            _logWriter = new StreamWriter(LogPath, append: false, Encoding.UTF8);
            _logWriter.AutoFlush = true;
            _logWriter.WriteLine("Less Retarded Powershell session log - started "
                + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                + " - shell: " + ShellCommand);
        }
        catch
        {
            _logWriter = null;
        }

        // Persistent history for this stable tab identity only.
        // A new GUID has no file and therefore starts clean. The
        // legacy shared history.txt is never consulted.
        _historyStore = new HistoryStore(AppPaths.AppDir, tabId);
        _history.AddRange(_historyStore.Load());

        for (int i = 0; i < _rows; i++)
            _screen.Add(new Line());
    }

    private static Font PickMonoFont()
    {
        foreach (FontFamily family in FontFamily.Families)
        {
            if (family.Name == "Consolas")
                return new Font(family, 12f);
        }
        foreach (FontFamily family in FontFamily.Families)
        {
            if (family.Name == "Courier New")
                return new Font(family, 12f);
        }
        return new Font(FontFamily.GenericMonospace, 12f);
    }

    // Diagnostics go to a separate file next to the log
    // (<log>.diag) so the transcript stays clean. They exist so a
    // no-output failure can be proven from disk instead of guessed at.
    private void LogDiag(string message)
    {
        try
        {
            if (_diagWriter == null)
            {
                _diagWriter = new StreamWriter(LogPath + ".diag", append: false, Encoding.UTF8);
                _diagWriter.AutoFlush = true;
            }
            _diagWriter.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                + " " + message);
        }
        catch
        {
        }
    }

    private int MaxOffset()
    {
        return _scrollback.Count;
    }

    private int TotalRows()
    {
        return _scrollback.Count + _screen.Count;
    }

    private Line GetLine(int docRow)
    {
        if (docRow < _scrollback.Count)
            return _scrollback[docRow];
        return _screen[docRow - _scrollback.Count];
    }

    private void LogLine(Line line)
    {
        if (_logWriter == null || !line.Touched)
            return;
        try
        {
            _logWriter.WriteLine(line.Text);
        }
        catch
        {
            // Logging must never break the terminal.
        }
    }

    // ---------- session ----------

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!_sessionStarted)
        {
            _sessionStarted = true;
            StartSession();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
            return;
        // The handle can be created before layout finishes, which starts
        // the ConPTY at a small pre-layout size. When the control becomes
        // visible it has its laid-out size: sync the session to it.
        if (!_sessionStarted)
        {
            _sessionStarted = true;
            StartSession();
            return;
        }
        int oldRows = _rows;
        int oldCols = _cols;
        ComputeGridSize();
        if (_rows != oldRows || _cols != oldCols)
        {
            ResizeScreen(_rows, _cols);
            _session.Resize((short)_cols, (short)_rows);
            LogDiag("visible-resize cols=" + _cols + " rows=" + _rows);
        }
        UpdateScrollbar();
        Invalidate();
    }

    private void StartSession()
    {
        ComputeGridSize();
        LogDiag("session-start cols=" + _cols + " rows=" + _rows
            + " client=" + ClientSize.Width + "x" + ClientSize.Height
            + " session-kind=" + PipeSession.SessionKind);
        try
        {
            _session.Start(ShellCommand, (short)_cols, (short)_rows,
                workingDirectory: StartingDirectory);
        }
        catch (Exception ex)
        {
            LogDiag("session-start-failed: " + ex.Message);
            AppendNote("Could not start PowerShell: " + ex.Message);
            return;
        }
        LogDiag("session-started");
        StartReaderIfNeeded();
    }

    private void StartReaderIfNeeded()
    {
        if (_readerActive)
            return;
        _readerActive = true;
        _readerThread = new Thread(ReaderLoop);
        _readerThread.IsBackground = true;
        _readerThread.Start();
    }

    private void ReaderLoop()
    {
        LogDiag("reader-started");
        var buffer = new byte[4096];
        var chars = new char[4096];
        while (true)
        {
            PipeSession session = _session;
            int generation = session.Generation;
            var decoder = Encoding.UTF8.GetDecoder();
            try
            {
                while (true)
                {
                    int read = session.OutputStream.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        LogDiag("reader-pipe-closed read=" + read);
                        break;
                    }
                    int count = decoder.GetChars(buffer, 0, read, chars, 0, false);
                    if (count <= 0)
                        continue;
                    string text = new string(chars, 0, count);
                    if (IsDisposed || !IsHandleCreated)
                    {
                        LogDiag("reader-abort disposed-or-no-handle");
                        _readerActive = false;
                        return;
                    }
                    try
                    {
                        BeginInvoke(new Action<string>(AppendText), text);
                    }
                    catch (Exception ex)
                    {
                        LogDiag("reader-begininvoke-failed: " + ex.Message);
                        _readerActive = false;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                LogDiag("reader-exception: " + ex.GetType().Name + " " + ex.Message);
            }

            // The stream ended. If the session respawned (a new
            // generation), the shell was restarted after a break and the
            // reader keeps reading from the new stream. Otherwise the
            // process really exited.
            if (session.Generation != generation || _session != session)
            {
                LogDiag("reader-respawned generation=" + _session.Generation);
                continue;
            }
            break;
        }
        LogDiag("reader-exiting");
        // Clear this before the UI hears about the exit. The old
        // thread may still be unwinding when Enter is pressed, and
        // restart must know it needs a fresh reader.
        _readerActive = false;
        if (!IsDisposed && IsHandleCreated)
        {
            try
            {
                BeginInvoke(new Action(OnProcessExited));
            }
            catch (Exception ex)
            {
                LogDiag("reader-exit-begininvoke-failed: " + ex.Message);
            }
        }
    }

    private string? BestRestartDirectory()
    {
        // _currentDirectory is parsed from the shell's own prompt,
        // so it is the last reliably known directory. If it was
        // deleted, use the tab's starting directory when that still
        // exists; otherwise null means the app default.
        if (_currentDirectory.Length > 0 && Directory.Exists(_currentDirectory))
            return _currentDirectory;
        if (!string.IsNullOrEmpty(StartingDirectory) && Directory.Exists(StartingDirectory))
            return StartingDirectory;
        return null;
    }

    private static string DirectoryWords(string? directory)
    {
        return string.IsNullOrEmpty(directory) ? "the default directory" : directory;
    }

    private void OnProcessExited()
    {
        if (_exited)
            return;
        _exited = true;
        _exitCode = _session.GetExitCode();
        _restartDirectory = BestRestartDirectory();
        _breakPending = false;
        _breakTimer.Stop();
        _inputLine.Clear();
        _inputCursor = 0;
        _inputActive = false;
        _atPrompt = false;
        _echoExpected = string.Empty;
        _echoMatched = 0;
        ResetSgr();
        _blockFore = null;
        _blockPattern = -1;
        LogDiag("process-exited code=" + _exitCode
            + " restart-directory=" + DirectoryWords(_restartDirectory));
        AppendNote("[shell exited, code " + _exitCode
            + " (0x" + unchecked((uint)_exitCode).ToString("X8", CultureInfo.InvariantCulture)
            + "). Press Enter to restart in " + DirectoryWords(_restartDirectory) + ".]");
        ProcessExited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// U16: manually restart an exited shell in the same tab.
    /// Scrollback, selection, history, and the per-tab log stay.
    /// This is only called from Enter or Ctrl+Shift+C on a dead tab,
    /// never from the exit path, so a shell that dies repeatedly
    /// cannot auto-respawn in a loop.
    /// </summary>
    public bool RestartExitedShell()
    {
        if (!_exited)
            return false;
        string? directory = _restartDirectory;
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            directory = BestRestartDirectory();
        _exited = false;
        if (!RespawnSession(directory))
        {
            _exited = true;
            AppendNote("[shell is still exited. Press Enter to try restarting in "
                + DirectoryWords(directory) + ".]");
            return false;
        }
        _restartDirectory = null;
        AppendNote("[shell restarting in " + DirectoryWords(directory) + "]");
        ProcessRestarted?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void AppendNote(string text)
    {
        // Notes own whole lines. LineFeed alone keeps the column,
        // which indented the restarted shell's prompt so far that
        // DetectPrompt could not recognise it.
        if (_cursorCol > 0)
            LineFeed();
        _cursorCol = 0;
        foreach (char c in text)
            PutChar(c);
        LineFeed();
        _cursorCol = 0;
        AfterOutputChanged();
    }

    /// <summary>
    /// Write a note to the per-tab log and show it on screen. Used
    /// for session-restore fallbacks (a saved directory that no
    /// longer exists), so the user sees why the tab opened elsewhere.
    /// </summary>
    public void AppendSessionNote(string text)
    {
        LogDiag(text);
        AppendNote(text);
    }

    // ---------- grid sizing ----------

    private void ComputeGridSize()
    {
        using (Graphics g = CreateGraphics())
        {
            Size charSize = TextRenderer.MeasureText(g, "M", _font,
                new Size(1000, 1000), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            _charWidth = Math.Max(4, charSize.Width);
            _lineHeight = Math.Max(8, _font.Height);
        }
        int gridWidth = Math.Max(1, ClientSize.Width - ScrollbarWidth);
        int gridHeight = Math.Max(1, ClientSize.Height);
        _cols = Math.Max(10, gridWidth / _charWidth);
        _rows = Math.Max(5, gridHeight / _lineHeight);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!_sessionStarted)
            return;
        int oldRows = _rows;
        int oldCols = _cols;
        ComputeGridSize();
        if (_rows != oldRows || _cols != oldCols)
        {
            ResizeScreen(_rows, _cols);
            _session.Resize((short)_cols, (short)_rows);
        }
        UpdateScrollbar();
        Invalidate();
    }

    private void ResizeScreen(int newRows, int newCols)
    {
        // Shrinking rows pushes the oldest screen lines into scrollback
        // (and the log) so no history is lost.
        while (_screen.Count > newRows)
        {
            Line top = _screen[0];
            _screen.RemoveAt(0);
            _scrollback.Add(top);
            LogLine(top);
        }
        while (_screen.Count < newRows)
            _screen.Add(new Line());
        // Shrinking columns truncates cells; growing just leaves room.
        if (newCols < _cols)
        {
            foreach (Line line in _screen)
            {
                if (line.Cells.Count > newCols)
                    line.Cells.RemoveRange(newCols, line.Cells.Count - newCols);
            }
            foreach (Line line in _scrollback)
            {
                if (line.Cells.Count > newCols)
                    line.Cells.RemoveRange(newCols, line.Cells.Count - newCols);
            }
        }
        _cursorRow = Math.Min(_cursorRow, _screen.Count - 1);
        _cursorCol = Math.Min(_cursorCol, Math.Max(0, newCols - 1));
    }

    private void UpdateScrollbar()
    {
        int max = MaxOffset();
        if (_followBottom)
            _scrollOffset = max;
        _scrollOffset = Math.Max(0, Math.Min(_scrollOffset, max));
        Invalidate();
    }

    // ---------- VT parser ----------

    private void AppendText(string text)
    {
        // Echo suppression: the shell echoes exactly what was sent, so
        // strip the expected echo from the front of the incoming stream
        // before rendering. If the incoming text does not match the
        // expected echo, StripEcho gives up and returns the text whole —
        // output must never be lost because the echo did not match.
        if (_echoExpected.Length > _echoMatched)
        {
            text = StripEcho(text);
            if (text.Length == 0)
                return;
        }

        if (!_firstOutputLogged)
        {
            _firstOutputLogged = true;
            string preview = text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\x1b", "\\e");
            if (preview.Length > 120)
                preview = preview.Substring(0, 120);
            LogDiag("first-output chars=" + text.Length + " preview=" + preview);
        }
        foreach (char c in text)
            FeedChar(c);

        DetectPrompt();

        // U25: only the shell prompt coming back cancels the
        // kill escalation. The old rule - any output cancels -
        // meant a chatty program (build logs, servers) that
        // ignored Ctrl-C cancelled its own kill forever:
        // "[break sent]" and nothing ever closed.
        if (_breakPending && _atPrompt)
        {
            _breakPending = false;
            _breakTimer.Stop();
        }
        AfterOutputChanged();
    }

    /// <summary>
    /// Strip the expected shell echo from the front of incoming text.
    /// Returns the remaining text (possibly empty if the whole chunk
    /// was echo). On a mismatch, clears the expectation and returns the
    /// text unchanged.
    /// </summary>
    private string StripEcho(string text)
    {
        int n = 0;
        while (n < text.Length && _echoMatched + n < _echoExpected.Length
            && text[n] == _echoExpected[_echoMatched + n])
        {
            n++;
        }
        if (n == 0)
        {
            _echoExpected = string.Empty;
            _echoMatched = 0;
            return text;
        }
        _echoMatched += n;
        if (_echoMatched >= _echoExpected.Length)
        {
            _echoExpected = string.Empty;
            _echoMatched = 0;
        }
        return text.Substring(n);
    }

    /// <summary>
    /// Detect the shell prompt ("PS &lt;path&gt;&gt; ") at the end of the
    /// current line and record where an input line starts. Only when
    /// no input is in progress — while the user is typing, output that
    /// arrives must not move the recorded start.
    /// </summary>
    private void DetectPrompt()
    {
        if (_inputActive || _cursorRow < 0 || _cursorRow >= _screen.Count)
            return;
        Line line = _screen[_cursorRow];
        if (line.Cells.Count < 2)
            return;
        if (line.Cells[line.Cells.Count - 2].Ch != '>')
            return;
        if (line.Cells[line.Cells.Count - 1].Ch != ' ')
            return;
        // U23 wrapped prompt: with the note panel taking about
        // 40% of the window, a long directory prompt wraps and
        // the cursor line no longer starts with "PS ". The old
        // check then never set _atPrompt, so typed input and Up
        // history were buffered invisibly and looked lost.
        // Reconstruct the prompt from up to four screen rows.
        string promptText = string.Empty;
        for (int row = _cursorRow; row >= Math.Max(0, _cursorRow - 3); row--)
        {
            string text = _screen[row].Text;
            promptText = row == _cursorRow ? text : text + promptText;
            if (text.StartsWith("PS ", StringComparison.Ordinal))
                break;
            if (row == Math.Max(0, _cursorRow - 3))
                return;
        }
        if (!promptText.StartsWith("PS ", StringComparison.Ordinal))
            return;
        bool wasAtPrompt = _atPrompt;
        int prevStartRow = _inputStartDocRow;
        _atPrompt = true;
        _inputStartDocRow = _scrollback.Count + _cursorRow;
        _inputStartCol = _cursorCol;
        // Parse the current directory out of the prompt ("PS <path>> "):
        // the path runs from after "PS " to the first '>' — a Windows
        // path cannot contain '>', so the first one ends the path even
        // for nested prompts ("PS C:\dir>> ").
        int gt = promptText.IndexOf('>', 3);
        if (gt > 3)
        {
            string dir = promptText.Substring(3, gt - 3);
            if (dir.Length > 0 && dir != _currentDirectory)
            {
                _currentDirectory = dir;
                DirectoryChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        if (!wasAtPrompt || _inputStartDocRow != prevStartRow)
        {
            RefreshCompletionCache();
            ResetCompletion();
            AdvanceRainbowPrompt();
            // U31: a fresh prompt appearing snaps the view
            // to the bottom (see SnapToBottom).
            SnapToBottom();
        }
        if (_inputLine.Length > 0)
            EchoBufferedInput();
    }

    // ---------- tab completion (file/dir names only) ----------

    private void RefreshCompletionCache()
    {
        _completionCache.Clear();
        if (_currentDirectory.Length == 0)
            return;
        try
        {
            foreach (string entry in Directory.GetFileSystemEntries(_currentDirectory))
            {
                string name = Path.GetFileName(entry);
                if (name.Length == 0)
                    continue;
                bool isDir = (File.GetAttributes(entry) & FileAttributes.Directory) != 0;
                _completionCache.Add(new CompletionEntry { Name = name, IsDirectory = isDir });
            }
            _completionCache.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            _completionCache.Clear();
        }
    }

    private void ResetCompletion()
    {
        _completionFragment = null;
        _completionPrefix = string.Empty;
        _completionMatches = new List<CompletionEntry>();
        _completionIndex = -1;
    }

    /// <summary>
    /// Advance the fixed 22-step cycle, restyle this prompt span,
    /// and make it the current command-block style. Resetting SGR
    /// here stops a program that left an explicit color active
    /// from coloring the next typed command; explicit colors
    /// emitted inside the new block still win.
    /// </summary>
    private void AdvanceRainbowPrompt()
    {
        int total = RainbowColors.Length + PatternNames.Length;
        _cycleIndex = (_cycleIndex + 1) % total;
        ResetSgr();
        if (_cycleIndex < RainbowColors.Length)
        {
            _blockFore = RainbowColors[_cycleIndex];
            _blockPattern = -1;
        }
        else
        {
            _blockPattern = _cycleIndex - RainbowColors.Length;
            _blockFore = PatternRepresentatives[_blockPattern];
        }
        if (_cursorRow < 0 || _cursorRow >= _screen.Count)
            return;
        Line line = _screen[_cursorRow];
        for (int i = 0; i < _inputStartCol && i < line.Cells.Count; i++)
        {
            line.Cells[i].Fore = _blockFore.Value;
            line.Cells[i].Pattern = _blockPattern;
        }
    }

    /// <summary>
    /// Tab completion. Returns true when Tab was handled: a match was
    /// inserted, the cycle advanced, or a fragment was present with
    /// zero matches (Tab then does nothing — no spaces are inserted
    /// into the fragment). Returns false only when there is no word
    /// fragment to complete (empty or whitespace-only line), so the
    /// caller falls back to inserting 4 spaces. Only runs at a prompt.
    /// </summary>
    private bool HandleTabCompletion()
    {
        if (!_atPrompt)
            return false;
        int fragStart = _inputCursor;
        while (fragStart > 0 && !char.IsWhiteSpace(_inputLine[fragStart - 1]))
            fragStart--;
        if (fragStart >= _inputCursor)
            return false;
        string fragment = _inputLine.ToString(fragStart, _inputCursor - fragStart);

        // Still cycling the same fragment: walk the matches one per
        // press, alphabetical, wrapping. The line still showing the
        // last inserted match also counts — the user has not edited
        // since we inserted it.
        if (_completionFragment != null)
        {
            if (fragment == _completionFragment)
            {
                CycleCompletion(fragStart);
                return true;
            }
            if (_completionMatches.Count > 0 && _completionIndex >= 0)
            {
                CompletionEntry current = _completionMatches[_completionIndex];
                string shown = _completionPrefix + current.Name
                    + (current.IsDirectory ? "\\" : string.Empty);
                if (fragment == shown)
                {
                    CycleCompletion(fragStart);
                    return true;
                }
            }
        }

        // New fragment: split off any path part. A fragment containing
        // a separator completes within that subdir (relative to the
        // current directory, or absolute when the fragment is rooted);
        // a fragment ending in a separator completes within that dir
        // with an empty name part (every entry matches).
        int sep = fragment.LastIndexOfAny(new char[] { '\\', '/' });
        string prefix = sep >= 0 ? fragment.Substring(0, sep + 1) : string.Empty;
        string namePart = sep >= 0 ? fragment.Substring(sep + 1) : fragment;
        string baseDir = ResolveCompletionDir(prefix);
        List<CompletionEntry> matches = ListCompletionEntries(baseDir, namePart);
        _completionFragment = fragment;
        _completionPrefix = prefix;
        _completionMatches = matches;
        _completionIndex = -1;
        if (matches.Count == 0)
            return true;
        _completionIndex = 0;
        ReplaceFragment(fragStart, prefix + matches[0].Name
            + (matches[0].IsDirectory ? "\\" : string.Empty));
        return true;
    }

    private void CycleCompletion(int fragStart)
    {
        if (_completionMatches.Count == 0)
            return;
        _completionIndex = (_completionIndex + 1) % _completionMatches.Count;
        CompletionEntry match = _completionMatches[_completionIndex];
        ReplaceFragment(fragStart, _completionPrefix + match.Name
            + (match.IsDirectory ? "\\" : string.Empty));
    }

    private string ResolveCompletionDir(string prefix)
    {
        if (prefix.Length == 0)
            return _currentDirectory;
        string dir = prefix.TrimEnd('\\', '/');
        if (dir.Length == 0)
            return _currentDirectory;
        if (Path.IsPathRooted(dir))
            return dir;
        if (_currentDirectory.Length == 0)
            return string.Empty;
        return Path.Combine(_currentDirectory, dir);
    }

    private List<CompletionEntry> ListCompletionEntries(string baseDir, string namePart)
    {
        var matches = new List<CompletionEntry>();
        if (baseDir.Length == 0)
            return matches;
        List<CompletionEntry> entries;
        if (string.Equals(baseDir, _currentDirectory, StringComparison.OrdinalIgnoreCase))
        {
            entries = _completionCache;
        }
        else
        {
            entries = new List<CompletionEntry>();
            try
            {
                foreach (string entry in Directory.GetFileSystemEntries(baseDir))
                {
                    string name = Path.GetFileName(entry);
                    if (name.Length == 0)
                        continue;
                    bool isDir = (File.GetAttributes(entry) & FileAttributes.Directory) != 0;
                    entries.Add(new CompletionEntry { Name = name, IsDirectory = isDir });
                }
                entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return matches;
            }
        }
        foreach (CompletionEntry entry in entries)
        {
            if (entry.Name.StartsWith(namePart, StringComparison.OrdinalIgnoreCase))
                matches.Add(entry);
        }
        return matches;
    }

    /// <summary>
    /// Replace the input fragment [fragStart, cursor) with new text,
    /// re-echo the whole line, and leave the visible cursor right
    /// after the replacement. The completion cycle is NOT reset —
    /// this is how Tab inserts a match.
    /// </summary>
    private void ReplaceFragment(int fragStart, string replacement)
    {
        string before = _inputLine.ToString(0, fragStart);
        string after = _inputLine.ToString(_inputCursor, _inputLine.Length - _inputCursor);
        string newLine = before + replacement + after;
        int newCursor = fragStart + replacement.Length;
        if (_atPrompt)
            EraseInputEcho();
        _inputLine.Clear();
        _inputLine.Append(newLine);
        _inputCursor = 0;
        if (!_atPrompt)
        {
            _inputCursor = newCursor;
            return;
        }
        _inputActive = true;
        for (int i = 0; i < _inputLine.Length; i++)
        {
            EchoCharAtCursor(_inputLine[i]);
            _inputCursor++;
        }
        _inputCursor = newCursor;
        MoveCursorToInput();
        AfterOutputChanged();
    }

    // ---------- input line (pipe mode local editing) ----------

    // The input line lives in document coordinates so scrolling does
    // not move it. Single-row assumption: echo, erase and edit operate
    // on the input start's row only. The window is ~400 columns wide,
    // so a wrapped input line is an edge case — a wrapped line is
    // still sent correctly, only its on-screen edit is imperfect.

    private int InputScreenRow()
    {
        return _inputStartDocRow - _scrollback.Count;
    }

    private bool MoveCursorToInput()
    {
        int screenRow = InputScreenRow();
        if (screenRow < 0)
            return false;
        int row = screenRow + (_inputStartCol + _inputCursor) / _cols;
        int col = (_inputStartCol + _inputCursor) % _cols;
        while (row >= _screen.Count)
        {
            _cursorRow = _screen.Count - 1;
            _cursorCol = 0;
            LineFeed();
            screenRow = InputScreenRow();
            row = screenRow + (_inputStartCol + _inputCursor) / _cols;
        }
        _cursorRow = row;
        _cursorCol = col;
        return true;
    }

    private void EchoCharAtCursor(char c)
    {
        if (!_atPrompt)
            return;
        if (!MoveCursorToInput())
            return;
        InsertBlanks(1);
        PutChar(c);
    }

    private void InputChar(char c)
    {
        ResetCompletion();
        if (!_atPrompt)
        {
            _inputLine.Insert(_inputCursor, c);
            _inputCursor++;
            return;
        }
        if (!_inputActive)
            _inputActive = true;
        _inputLine.Insert(_inputCursor, c);
        EchoCharAtCursor(c);
        _inputCursor++;
        // U14: the cells were always echoed locally, but nothing
        // invalidated the paint, so typed characters stayed
        // invisible until Enter or some other refresh. Typing also
        // returns the view to the prompt and drops any selection.
        _hasSelection = false;
        _followBottom = true;
        AfterOutputChanged();
    }

    private void EchoBufferedInput()
    {
        if (_inputLine.Length == 0)
            return;
        _inputActive = true;
        _inputCursor = 0;
        for (int i = 0; i < _inputLine.Length; i++)
        {
            EchoCharAtCursor(_inputLine[i]);
            _inputCursor++;
        }
        AfterOutputChanged();
    }

    private void EraseInputEcho()
    {
        if (!_inputActive)
            return;
        int screenRow = InputScreenRow();
        if (screenRow < 0)
            return;
        _cursorRow = screenRow;
        _cursorCol = _inputStartCol;
        EraseChars(_inputLine.Length);
        _cursorRow = screenRow;
        _cursorCol = _inputStartCol;
    }

    private void ArmEcho(string text)
    {
        _echoExpected += text;
        if (_echoExpected.Length > 65536)
        {
            _echoExpected = string.Empty;
            _echoMatched = 0;
        }
    }

    private void SubmitInputLine()
    {
        ResetCompletion();
        string line = _inputLine.ToString();
        if (line.Length > 0)
        {
            if (_history.Count == 0 || _history[_history.Count - 1] != line)
            {
                _history.Add(line);
                _historyStore.Append(line);
                HistoryChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        _historyIndex = -1;
        _historySaved = string.Empty;
        // Send the completed line with CRLF. Arm the echo suppression
        // ONLY when the line was echoed locally: if it was buffered
        // silently (type-ahead / paste while a command runs), the
        // shell's own echo is the only on-screen record of it, so it
        // must be let through.
        string send = line + "\r\n";
        if (_inputActive)
            SendText(send);
        else
            SendTextRaw(send);
        _inputLine.Clear();
        _inputCursor = 0;
        _inputActive = false;
        _atPrompt = false;
        // Move the grid cursor to a fresh line so the command output
        // starts below the submitted line.
        LineFeed();
        _cursorCol = 0;
        // U31: Enter snaps to the bottom even if she was
        // scrolled way up reading history.
        SnapToBottom();
    }

    /// <summary>
    /// U15: PowerShell command that changes to one literal folder.
    /// Single quotes stop variable and subexpression expansion, a
    /// doubled single quote is PowerShell's escape inside them, and
    /// -LiteralPath stops wildcard characters such as [ ] in a real
    /// folder name from being treated as a pattern.
    /// </summary>
    public static string BuildChangeDirectoryCommand(string path)
    {
        return "Set-Location -LiteralPath '" + path.Replace("'", "''") + "'";
    }

    /// <summary>
    /// U15 folder picker core. Only an idle prompt with an empty
    /// input line may receive the command: injecting it while a
    /// command runs would feed another program's stdin, and
    /// replacing a partly typed line would destroy her work. The
    /// caller shows the refusal reason. On success the command is
    /// echoed and submitted exactly like typed input, so history,
    /// the per-tab log, prompt parsing, DirectoryChanged, and the
    /// saved session all follow the normal path.
    /// </summary>
    public bool TryChangeDirectory(string path, out string error)
    {
        error = string.Empty;
        if (_exited)
        {
            error = "This tab's shell has exited. Press Enter in the tab to restart it.";
            return false;
        }
        if (!_atPrompt)
        {
            error = "A command is running in this tab. Pick the folder again when the prompt is back.";
            return false;
        }
        if (_inputLine.Length > 0)
        {
            error = "There is an unfinished command on the prompt line. Run it or clear it first.";
            return false;
        }
        if (path.Length == 0 || !Directory.Exists(path))
        {
            error = "That folder does not exist: " + path;
            return false;
        }
        return TryRunCommand(BuildChangeDirectoryCommand(path), out error);
    }

    /// <summary>
    /// U28 Pull/Run cluster buttons core. Same safety contract
    /// as the U15 folder picker: only an idle prompt with an
    /// empty input line receives the command. Injecting while
    /// a command runs would feed that program's stdin (a pager,
    /// a password prompt, run.bat itself), and replacing a
    /// partly typed line would destroy her work, so both are
    /// refused with a reason the caller shows. On success the
    /// command is echoed and submitted exactly like typed
    /// input plus Enter - it runs immediately, it is not just
    /// populated on the prompt line - so history, the per-tab
    /// log, and prompt parsing follow the normal path.
    /// </summary>
    public bool TryRunCommand(string command, out string error)
    {
        error = string.Empty;
        if (_exited)
        {
            error = "This tab's shell has exited. Press Enter in the tab to restart it.";
            return false;
        }
        if (!_atPrompt)
        {
            error = "A command is running in this tab. Try again when the prompt is back.";
            return false;
        }
        if (_inputLine.Length > 0)
        {
            error = "There is an unfinished command on the prompt line. Run it or clear it first.";
            return false;
        }
        if (command.Length == 0)
        {
            error = "No command to run.";
            return false;
        }
        foreach (char c in command)
            InputChar(c);
        SubmitInputLine();
        return true;
    }

    private void BackspaceInput()
    {
        ResetCompletion();
        if (_inputCursor <= 0)
            return;
        _inputLine.Remove(_inputCursor - 1, 1);
        _inputCursor--;
        if (!_inputActive)
            return;
        if (!MoveCursorToInput())
            return;
        DeleteChars(1);
        AfterOutputChanged();
    }

    private void DeleteInputChar()
    {
        ResetCompletion();
        if (_inputCursor >= _inputLine.Length)
            return;
        _inputLine.Remove(_inputCursor, 1);
        if (!_inputActive)
            return;
        if (!MoveCursorToInput())
            return;
        DeleteChars(1);
        AfterOutputChanged();
    }

    private void MoveInputCursor(int delta)
    {
        int next = _inputCursor + delta;
        if (next < 0 || next > _inputLine.Length)
            return;
        _inputCursor = next;
        if (!_inputActive)
            return;
        MoveCursorToInput();
        AfterOutputChanged();
    }

    private void HomeInput()
    {
        ResetCompletion();
        _inputCursor = 0;
        if (!_inputActive)
            return;
        MoveCursorToInput();
        AfterOutputChanged();
    }

    private void EndInput()
    {
        ResetCompletion();
        _inputCursor = _inputLine.Length;
        if (!_inputActive)
            return;
        MoveCursorToInput();
        AfterOutputChanged();
    }

    private void ClearInputLine()
    {
        ResetCompletion();
        EraseInputEcho();
        _inputLine.Clear();
        _inputCursor = 0;
        AfterOutputChanged();
    }

    private void HistoryPrev()
    {
        ResetCompletion();
        if (_history.Count == 0)
            return;
        if (_historyIndex == -1)
        {
            _historySaved = _inputLine.ToString();
            _historyIndex = _history.Count - 1;
        }
        else if (_historyIndex > 0)
        {
            _historyIndex--;
        }
        else
        {
            return;
        }
        ReplaceInputLine(_history[_historyIndex]);
    }

    private void HistoryNext()
    {
        ResetCompletion();
        if (_historyIndex == -1)
            return;
        if (_historyIndex < _history.Count - 1)
        {
            _historyIndex++;
            ReplaceInputLine(_history[_historyIndex]);
        }
        else
        {
            _historyIndex = -1;
            ReplaceInputLine(_historySaved);
        }
    }

    private void ReplaceInputLine(string text)
    {
        if (_atPrompt)
            EraseInputEcho();
        _inputLine.Clear();
        _inputLine.Append(text);
        _inputCursor = 0;
        if (!_atPrompt)
            return;
        _inputActive = true;
        for (int i = 0; i < _inputLine.Length; i++)
        {
            EchoCharAtCursor(_inputLine[i]);
            _inputCursor++;
        }
        AfterOutputChanged();
    }

    private void DoBreak()
    {
        if (_exited)
        {
            RestartExitedShell();
            return;
        }
        // U25: a second Ctrl+Shift+C while a break is pending
        // (or within a few seconds of the last one, in case
        // prompt detection thought we were idle) skips the
        // grace wait and force-kills the process tree now.
        bool secondPress = _breakPending
            || (DateTime.UtcNow - _lastBreakUtc).TotalSeconds < 4;
        _lastBreakUtc = DateTime.UtcNow;
        if (secondPress && !_atPrompt)
        {
            _breakPending = false;
            _breakTimer.Stop();
            AppendNote("[break: forcing kill of process tree, restarting shell]");
            RespawnSession();
            return;
        }
        // U25 latency: say so immediately, before the helper
        // round-trip, so the press never looks ignored.
        AppendNote("[break sent - waiting up to 1.2s, press again to force kill]");
        Refresh();
        PipeBreakResult result = _session.Break();
        if (result == PipeBreakResult.CtrlCEventSent)
        {
            // U22: at an idle prompt there is nothing to interrupt
            // and pwsh may print nothing back; do not let the
            // no-response timer respawn a healthy shell and lose
            // its state. Escalation is only for a running command.
            if (!_atPrompt)
            {
                _breakPending = true;
                _breakTimer.Start();
            }
        }
        else if (result == PipeBreakResult.Killed)
        {
            AppendNote("[break: shell did not stop, restarting]");
            RespawnSession();
        }
        else
        {
            AppendNote("[break failed]");
        }
    }

    private void OnBreakTimeout()
    {
        _breakTimer.Stop();
        if (!_breakPending)
            return;
        _breakPending = false;
        AppendNote("[break: no response, killing process tree, restarting shell]");
        RespawnSession();
    }

    private bool RespawnSession(string? directory = null)
    {
        // Break restarts also keep the last prompt directory when
        // it is known, instead of silently returning to the tab's
        // original directory.
        directory ??= BestRestartDirectory();
        try
        {
            _session.Respawn(directory, replaceWorkingDirectory: true);
        }
        catch (Exception ex)
        {
            LogDiag("respawn-failed: " + ex.Message);
            AppendNote("[shell restart failed: " + ex.Message + "]");
            return false;
        }
        _inputLine.Clear();
        _inputCursor = 0;
        _inputActive = false;
        _atPrompt = false;
        _echoExpected = string.Empty;
        _echoMatched = 0;
        _breakPending = false;
        _breakTimer.Stop();
        ResetSgr();
        _blockFore = null;
        _blockPattern = -1;
        StartReaderIfNeeded();
        LogDiag("session-respawned generation=" + _session.Generation
            + " directory=" + DirectoryWords(directory));
        return true;
    }

    private void AfterOutputChanged()
    {
        if (_followBottom)
            _scrollOffset = MaxOffset();
        UpdateScrollbar();
        Invalidate();
    }

    // U31 scroll snap (Penny Dec 26 2026): scrolled way up,
    // hit Enter, new lines land at the bottom but the view
    // stayed up in history. Enter submission and a fresh
    // prompt snap to the bottom and re-arm follow. Plain
    // output streaming does NOT call this, so scrolling up
    // to read while output streams is never yanked down
    // line by line - only Enter / new prompt triggers it.
    internal void SnapToBottom()
    {
        _followBottom = true;
        _scrollOffset = MaxOffset();
        UpdateScrollbar();
        Invalidate();
    }

    private void FeedChar(char c)
    {
        switch (_state)
        {
            case ParseState.Ground:
                FeedGround(c);
                break;
            case ParseState.Escape:
                FeedEscape(c);
                break;
            case ParseState.Csi:
                FeedCsi(c);
                break;
            case ParseState.Osc:
                FeedOsc(c);
                break;
            case ParseState.Charset:
                _state = ParseState.Ground;
                break;
        }
    }

    private void FeedGround(char c)
    {
        switch (c)
        {
            case '\x1b':
                _state = ParseState.Escape;
                break;
            case '\r':
                _cursorCol = 0;
                break;
            case '\n':
                // U20 (Penny, Dec 15 2026): pipe programs such as
                // git can end output with a bare LF. In this pipe
                // terminal that is a whole new line, so return to
                // column zero too; otherwise the next prompt starts
                // where the output ended, offset for one turn.
                // CR alone still only returns the column, and VT
                // index/scroll still call LineFeed directly and keep
                // their column.
                _cursorCol = 0;
                LineFeed();
                break;
            case '\b':
                if (_cursorCol > 0)
                    _cursorCol--;
                break;
            case '\t':
                int next = ((_cursorCol / 8) + 1) * 8;
                if (next >= _cols)
                {
                    _cursorCol = 0;
                    LineFeed();
                }
                else
                {
                    _cursorCol = next;
                }
                break;
            case '\x07':
            case '\x00':
                break;
            default:
                if (c >= ' ')
                    PutChar(c);
                break;
        }
    }

    private void FeedEscape(char c)
    {
        switch (c)
        {
            case '[':
                _csiParams.Clear();
                _csiIntermediates.Clear();
                _state = ParseState.Csi;
                break;
            case ']':
                _oscEsc = false;
                _state = ParseState.Osc;
                break;
            case '(':
            case ')':
                _state = ParseState.Charset;
                break;
            case '7':
                _savedRow = _cursorRow;
                _savedCol = _cursorCol;
                _state = ParseState.Ground;
                break;
            case '8':
                _cursorRow = Math.Max(0, Math.Min(_savedRow, _screen.Count - 1));
                _cursorCol = Math.Max(0, Math.Min(_savedCol, _cols - 1));
                TouchCurrentLine();
                _state = ParseState.Ground;
                break;
            case 'M':
                ReverseLineFeed();
                _state = ParseState.Ground;
                break;
            case 'D':
                LineFeed();
                _state = ParseState.Ground;
                break;
            case 'E':
                _cursorCol = 0;
                LineFeed();
                _state = ParseState.Ground;
                break;
            case 'c':
                EraseDisplay(2);
                _cursorRow = 0;
                _cursorCol = 0;
                TouchCurrentLine();
                _state = ParseState.Ground;
                break;
            default:
                _state = ParseState.Ground;
                break;
        }
    }

    private void FeedCsi(char c)
    {
        if (c >= 0x30 && c <= 0x3f)
        {
            _csiParams.Append(c);
            return;
        }
        if (c >= 0x20 && c <= 0x2f)
        {
            _csiIntermediates.Append(c);
            return;
        }
        if (c >= 0x40 && c <= 0x7e)
        {
            DispatchCsi(c);
            _state = ParseState.Ground;
            return;
        }
        _state = ParseState.Ground;
    }

    private void FeedOsc(char c)
    {
        if (c == '\x07')
        {
            _state = ParseState.Ground;
            return;
        }
        if (c == '\x1b')
        {
            _oscEsc = true;
            return;
        }
        if (_oscEsc && c == '\\')
        {
            _state = ParseState.Ground;
            return;
        }
        _oscEsc = false;
    }

    private int CsiParam(int index, int defaultValue)
    {
        string[] parts = _csiParams.ToString().Split(';');
        if (index < parts.Length && int.TryParse(parts[index], out int value))
            return value;
        return defaultValue;
    }

    private string CsiParamText()
    {
        return _csiParams.ToString();
    }

    private void DispatchCsi(char final)
    {
        switch (final)
        {
            case 'm':
                ApplySgr();
                break;
            case 'A':
                _cursorRow = Math.Max(0, _cursorRow - Math.Max(1, CsiParam(0, 1)));
                TouchCurrentLine();
                break;
            case 'B':
                _cursorRow = Math.Min(_screen.Count - 1, _cursorRow + Math.Max(1, CsiParam(0, 1)));
                TouchCurrentLine();
                break;
            case 'C':
                _cursorCol = Math.Min(_cols - 1, _cursorCol + Math.Max(1, CsiParam(0, 1)));
                break;
            case 'D':
                _cursorCol = Math.Max(0, _cursorCol - Math.Max(1, CsiParam(0, 1)));
                break;
            case 'E':
                _cursorRow = Math.Min(_screen.Count - 1, _cursorRow + Math.Max(1, CsiParam(0, 1)));
                _cursorCol = 0;
                TouchCurrentLine();
                break;
            case 'F':
                _cursorRow = Math.Max(0, _cursorRow - Math.Max(1, CsiParam(0, 1)));
                _cursorCol = 0;
                TouchCurrentLine();
                break;
            case 'G':
                _cursorCol = Math.Max(0, Math.Min(_cols - 1, CsiParam(0, 1) - 1));
                break;
            case 'H':
            case 'f':
                _cursorRow = Math.Max(0, Math.Min(_screen.Count - 1, CsiParam(0, 1) - 1));
                _cursorCol = Math.Max(0, Math.Min(_cols - 1, CsiParam(1, 1) - 1));
                TouchCurrentLine();
                break;
            case 'J':
                EraseDisplay(CsiParam(0, 0));
                break;
            case 'K':
                EraseLine(CsiParam(0, 0));
                break;
            case 'S':
                ScrollUp(Math.Max(1, CsiParam(0, 1)));
                break;
            case 'T':
                ScrollDown(Math.Max(1, CsiParam(0, 1)));
                break;
            case 's':
                _savedRow = _cursorRow;
                _savedCol = _cursorCol;
                break;
            case 'u':
                _cursorRow = Math.Max(0, Math.Min(_savedRow, _screen.Count - 1));
                _cursorCol = Math.Max(0, Math.Min(_savedCol, _cols - 1));
                TouchCurrentLine();
                break;
            case 'X':
                EraseChars(Math.Max(1, CsiParam(0, 1)));
                break;
            case 'P':
                DeleteChars(Math.Max(1, CsiParam(0, 1)));
                break;
            case '@':
                InsertBlanks(Math.Max(1, CsiParam(0, 1)));
                break;
            case 'd':
                _cursorRow = Math.Max(0, Math.Min(_screen.Count - 1, CsiParam(0, 1) - 1));
                TouchCurrentLine();
                break;
            case 'h':
                if (CsiParamText().StartsWith("?25", StringComparison.Ordinal))
                    _cursorVisible = true;
                break;
            case 'l':
                if (CsiParamText().StartsWith("?25", StringComparison.Ordinal))
                    _cursorVisible = false;
                break;
            default:
                break;
        }
    }

    private void ApplySgr()
    {
        string text = CsiParamText();
        if (text.Length == 0)
        {
            ResetSgr();
            return;
        }
        string[] parts = text.Split(';');
        int i = 0;
        while (i < parts.Length)
        {
            if (!int.TryParse(parts[i], out int code))
            {
                i++;
                continue;
            }
            if (code == 0)
            {
                ResetSgr();
            }
            else if (code == 1)
            {
                _bold = true;
            }
            else if (code == 22)
            {
                _bold = false;
            }
            else if (code >= 30 && code <= 37)
            {
                _fgIndex = code - 30;
                _fgRgb = null;
            }
            else if (code >= 90 && code <= 97)
            {
                _fgIndex = code - 90 + 8;
                _fgRgb = null;
            }
            else if (code == 39)
            {
                _fgIndex = -1;
                _fgRgb = null;
            }
            else if (code >= 40 && code <= 47)
            {
                _bgIndex = code - 40;
                _bgRgb = null;
            }
            else if (code >= 100 && code <= 107)
            {
                _bgIndex = code - 100 + 8;
                _bgRgb = null;
            }
            else if (code == 49)
            {
                _bgIndex = -1;
                _bgRgb = null;
            }
            else if ((code == 38 || code == 48) && i + 2 < parts.Length
                && parts[i + 1] == "5"
                && int.TryParse(parts[i + 2], out int n256))
            {
                Color c = ColorFrom256(n256);
                if (code == 38)
                {
                    _fgIndex = -1;
                    _fgRgb = c;
                }
                else
                {
                    _bgIndex = -1;
                    _bgRgb = c;
                }
                i += 2;
            }
            else if ((code == 38 || code == 48) && i + 4 < parts.Length
                && parts[i + 1] == "2"
                && int.TryParse(parts[i + 2], out int r)
                && int.TryParse(parts[i + 3], out int g)
                && int.TryParse(parts[i + 4], out int b))
            {
                Color c = Color.FromArgb(ClampByte(r), ClampByte(g), ClampByte(b));
                if (code == 38)
                {
                    _fgIndex = -1;
                    _fgRgb = c;
                }
                else
                {
                    _bgIndex = -1;
                    _bgRgb = c;
                }
                i += 4;
            }
            i++;
        }
    }

    private static int ClampByte(int v)
    {
        return Math.Max(0, Math.Min(255, v));
    }

    private static Color ColorFrom256(int n)
    {
        if (n < 0)
            return Color.Black;
        if (n < 16)
            return Palette[n];
        if (n < 232)
        {
            int v = n - 16;
            int r = v / 36;
            int g = (v / 6) % 6;
            int b = v % 6;
            int[] steps = { 0, 95, 135, 175, 215, 255 };
            return Color.FromArgb(steps[r], steps[g], steps[b]);
        }
        int gray = 8 + (n - 232) * 10;
        return Color.FromArgb(gray, gray, gray);
    }

    private void ResetSgr()
    {
        _fgIndex = -1;
        _bgIndex = -1;
        _fgRgb = null;
        _bgRgb = null;
        _bold = false;
    }

    private Color EffectiveFore()
    {
        if (_fgRgb.HasValue)
            return _fgRgb.Value;
        if (_fgIndex < 0)
            return _blockFore ?? DefaultFore;
        if (_bold && _fgIndex < 8)
            return Palette[_fgIndex + 8];
        return Palette[_fgIndex];
    }

    private int EffectivePattern()
    {
        // An explicit ANSI foreground is always solid. Resetting
        // SGR clears both fields and returns to the block pattern.
        return _fgRgb.HasValue || _fgIndex >= 0 ? -1 : _blockPattern;
    }

    private Color EffectiveBack()
    {
        if (_bgRgb.HasValue)
            return _bgRgb.Value;
        if (_bgIndex < 0)
            return WashColor;
        return Palette[_bgIndex];
    }

    private void PutChar(char c)
    {
        if (_cursorCol >= _cols)
        {
            _cursorCol = 0;
            LineFeed();
        }
        Line line = _screen[_cursorRow];
        while (line.Cells.Count <= _cursorCol)
            line.Cells.Add(new Cell { Fore = DefaultFore, Back = WashColor });
        Cell cell = line.Cells[_cursorCol];
        cell.Ch = c;
        cell.Fore = EffectiveFore();
        cell.Back = EffectiveBack();
        cell.Bold = _bold;
        cell.Pattern = EffectivePattern();
        line.Touched = true;
        _cursorCol++;
    }

    private void TouchCurrentLine()
    {
        if (_cursorRow >= 0 && _cursorRow < _screen.Count)
            _screen[_cursorRow].Touched = true;
    }

    private void LineFeed()
    {
        if (_cursorRow >= _screen.Count - 1)
        {
            Line top = _screen[0];
            _screen.RemoveAt(0);
            _scrollback.Add(top);
            LogLine(top);
            _screen.Add(new Line());
        }
        else
        {
            _cursorRow++;
        }
        TouchCurrentLine();
    }

    private void ReverseLineFeed()
    {
        if (_cursorRow <= 0)
        {
            _screen.Insert(0, new Line());
            Line bottom = _screen[_screen.Count - 1];
            _screen.RemoveAt(_screen.Count - 1);
            _scrollback.Add(bottom);
            LogLine(bottom);
        }
        else
        {
            _cursorRow--;
        }
        TouchCurrentLine();
    }

    private void ScrollUp(int count)
    {
        for (int i = 0; i < count; i++)
            LineFeed();
    }

    private void ScrollDown(int count)
    {
        for (int i = 0; i < count; i++)
        {
            _screen.Insert(0, new Line());
            _screen.RemoveAt(_screen.Count - 1);
        }
        TouchCurrentLine();
    }

    private void EraseDisplay(int mode)
    {
        if (mode == 2 || mode == 3)
        {
            // The program erased the whole screen (cls / clear /
            // Clear-Host, U12). The visible tab goes blank, but the
            // history is Penny's whole point: archive the cleared
            // screen lines into scrollback and log each one exactly
            // once, so Ctrl+A still selects the entire session back
            // to when the tab opened and the on-disk log keeps the
            // full transcript. Mode 3 gets the same treatment on
            // purpose - no VT sequence destroys her scrollback.
            // Blank rows below the last text are not archived.
            int rows = _screen.Count;
            int last = rows - 1;
            while (last >= 0 && _screen[last].Text.Length == 0)
                last--;
            for (int i = 0; i <= last; i++)
            {
                LogLine(_screen[i]);
                _scrollback.Add(_screen[i]);
            }
            _screen.Clear();
            for (int i = 0; i < rows; i++)
                _screen.Add(new Line());
            _cursorRow = Math.Min(_cursorRow, _screen.Count - 1);
            _hasSelection = false;
            _selecting = false;
            // A clear shows the clean screen even if she had
            // scrolled up into history.
            _followBottom = true;
            _scrollOffset = MaxOffset();
        }
        else if (mode == 0)
        {
            EraseLine(0);
            for (int r = _cursorRow + 1; r < _screen.Count; r++)
            {
                _screen[r].Cells.Clear();
                _screen[r].Touched = false;
            }
        }
        else if (mode == 1)
        {
            for (int r = 0; r < _cursorRow; r++)
            {
                _screen[r].Cells.Clear();
                _screen[r].Touched = false;
            }
            EraseLine(1);
        }
    }

    private void EraseLine(int mode)
    {
        Line line = _screen[_cursorRow];
        if (mode == 2)
        {
            line.Cells.Clear();
        }
        else if (mode == 0)
        {
            if (line.Cells.Count > _cursorCol)
                line.Cells.RemoveRange(_cursorCol, line.Cells.Count - _cursorCol);
        }
        else if (mode == 1)
        {
            int end = Math.Min(_cursorCol + 1, line.Cells.Count);
            for (int i = 0; i < end; i++)
            {
                line.Cells[i].Ch = ' ';
                line.Cells[i].Fore = EffectiveFore();
                line.Cells[i].Back = EffectiveBack();
                line.Cells[i].Pattern = EffectivePattern();
            }
        }
    }

    private void EraseChars(int count)
    {
        Line line = _screen[_cursorRow];
        int end = Math.Min(_cursorCol + count, line.Cells.Count);
        for (int i = _cursorCol; i < end; i++)
        {
            line.Cells[i].Ch = ' ';
            line.Cells[i].Fore = EffectiveFore();
            line.Cells[i].Back = EffectiveBack();
        }
    }

    private void DeleteChars(int count)
    {
        Line line = _screen[_cursorRow];
        if (_cursorCol >= line.Cells.Count)
            return;
        int remove = Math.Min(count, line.Cells.Count - _cursorCol);
        line.Cells.RemoveRange(_cursorCol, remove);
    }

    private void InsertBlanks(int count)
    {
        Line line = _screen[_cursorRow];
        while (line.Cells.Count < _cursorCol)
            line.Cells.Add(new Cell { Fore = DefaultFore, Back = WashColor });
        for (int i = 0; i < count && line.Cells.Count < _cols; i++)
            line.Cells.Insert(_cursorCol, new Cell { Fore = EffectiveFore(), Back = EffectiveBack(), Pattern = EffectivePattern() });
    }

    // ---------- painting ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        using (Brush wash = new SolidBrush(WashColor))
            g.FillRectangle(wash, ClientRectangle);

        int visibleRows = Math.Max(0, Math.Min(_rows, TotalRows() - _scrollOffset));
        for (int i = 0; i < visibleRows; i++)
        {
            int docRow = _scrollOffset + i;
            Line line = GetLine(docRow);
            int y = i * _lineHeight;
            DrawLine(g, line, y, docRow);
        }

        DrawScrollbar(g);

        // Ghostly hairline around the terminal panel.
        using (Pen outline = new Pen(GhostOutline))
            g.DrawRectangle(outline, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

        // Cursor: reverse video on the cursor cell, when the session is
        // alive and the control has focus.
        if (_cursorVisible && !_exited && Focused)
        {
            int cursorDocRow = _scrollback.Count + _cursorRow;
            if (cursorDocRow >= _scrollOffset && cursorDocRow < _scrollOffset + visibleRows)
            {
                int y = (cursorDocRow - _scrollOffset) * _lineHeight;
                int x = _cursorCol * _charWidth;
                int cursorPattern = EffectivePattern();
                if (cursorPattern >= 0)
                    g.DrawImageUnscaled(GetPatternGlyph(cursorPattern, '\0'), x, y);
                else
                    using (Brush b = new SolidBrush(EffectiveFore()))
                        g.FillRectangle(b, x, y, _charWidth, _lineHeight);
                Line line = _screen[_cursorRow];
                char ch = _cursorCol < line.Cells.Count ? line.Cells[_cursorCol].Ch : ' ';
                TextRenderer.DrawText(g, ch.ToString(), _font,
                    new Point(x, y), EffectiveBack(),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }
    }

    private static readonly Color[] PatternMapColors = new Color[]
    {
        Color.FromArgb(255, 230, 0), Color.White, Color.FromArgb(255, 126, 182),
        Color.FromArgb(143, 168, 255), Color.FromArgb(0, 230, 118), Color.FromArgb(255, 159, 28),
        Color.White, Color.FromArgb(255, 126, 182), Color.FromArgb(195, 245, 132),
    };

    private static Color Blend(Color a, Color b, double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return Color.FromArgb(
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    private static int PositiveMod(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    // All coordinates are local to one glyph cell. That is the
    // point: a 3x3 preset really subdivides each glyph-sized
    // rectangle, stripes restart predictably, and scrolling or
    // repainting can never make a pattern crawl.
    private static Color PatternColor(int pattern, int x, int y, int w, int h)
    {
        Color white = Color.White;
        Color pink = Color.FromArgb(255, 126, 182);
        Color green = Color.FromArgb(0, 230, 118);
        Color yellow = Color.FromArgb(255, 230, 0);
        Color orange = Color.FromArgb(255, 159, 28);
        Color periwinkle = Color.FromArgb(143, 168, 255);
        int bx = Math.Min(2, x * 3 / Math.Max(1, w));
        int by = Math.Min(2, y * 3 / Math.Max(1, h));
        switch (pattern)
        {
            case 0: return ((x + y) / 4) % 2 == 0 ? pink : white;
            case 1: return (y / 4) % 2 == 0 ? orange : white;
            case 2: return (bx + by) % 2 == 0 ? green : white;
            case 3: return y < h / 2 ? white : pink;
            case 4: return PositiveMod(x - y, 8) < 4 ? green : white;
            case 5: return (x / 3) % 2 == 0 ? periwinkle : white;
            case 6: return PatternMapColors[by * 3 + bx];
            case 7: return x < w / 2 ? green : white;
            case 8:
                double radius = Math.Max(2.4, w * 0.30);
                for (int cy = 0; cy < 2; cy++)
                    for (int cx = 0; cx < 2; cx++)
                    {
                        double dx = x - (cx == 0 ? w * 0.25 : w * 0.75);
                        double dy = y - (cy == 0 ? h * 0.25 : h * 0.75);
                        if (dx * dx + dy * dy <= radius * radius)
                            return pink;
                    }
                return white;
            case 9: return Blend(white, pink, h <= 1 ? 0 : (double)y / (h - 1));
            case 10: return (bx + by) % 2 == 0 ? periwinkle : yellow;
            case 11:
                return PositiveMod(x + y, 7) < 2 || PositiveMod(x - y, 7) < 2
                    ? white : green;
            case 12: return Blend(yellow, green, w <= 1 ? 0 : (double)x / (w - 1));
            case 13:
                if (bx == 1 && by == 1) return pink;
                if (bx != 1 && by != 1) return yellow;
                return white;
            default:
                return x < 2 || x >= w - 2 || y < 2 || y >= h - 2 ? yellow : pink;
        }
    }

    // TextRenderer only accepts a solid color, so render white on
    // black once, use the brightest channel as glyph alpha, and
    // composite the preset through that mask. Character zero is
    // the full-cell cursor tile. Cached bitmaps make ordinary
    // repainting a draw, not repeated text rasterization.
    private Bitmap GetPatternGlyph(int pattern, char ch)
    {
        int w = Math.Max(1, _charWidth);
        int h = Math.Max(1, _lineHeight);
        string key = pattern + ":" + (int)ch + ":" + w + "x" + h;
        if (_patternGlyphCache.TryGetValue(key, out Bitmap? cached))
            return cached;

        byte[] alpha = new byte[w * h];
        if (ch == '\0')
        {
            for (int i = 0; i < alpha.Length; i++) alpha[i] = 255;
        }
        else
        {
            using var mask = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics mg = Graphics.FromImage(mask))
            {
                mg.Clear(Color.Black);
                TextRenderer.DrawText(mg, ch.ToString(), _font, new Point(0, 0),
                    Color.White, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            BitmapData data = mask.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                byte[] bytes = new byte[Math.Abs(data.Stride) * h];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * Math.Abs(data.Stride) + x * 4;
                        alpha[y * w + x] = Math.Max(bytes[i],
                            Math.Max(bytes[i + 1], bytes[i + 2]));
                    }
            }
            finally { mask.UnlockBits(data); }
        }

        var result = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        BitmapData outData = result.LockBits(new Rectangle(0, 0, w, h),
            ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] bytes = new byte[Math.Abs(outData.Stride) * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color c = PatternColor(pattern, x, y, w, h);
                    int i = y * Math.Abs(outData.Stride) + x * 4;
                    bytes[i] = c.B;
                    bytes[i + 1] = c.G;
                    bytes[i + 2] = c.R;
                    bytes[i + 3] = alpha[y * w + x];
                }
            Marshal.Copy(bytes, 0, outData.Scan0, bytes.Length);
        }
        finally { result.UnlockBits(outData); }
        _patternGlyphCache[key] = result;
        return result;
    }

    private void DrawLine(Graphics g, Line line, int y, int docRow)
    {
        // Group consecutive solid cells into runs. Patterned
        // cells draw individually from the glyph cache because
        // each glyph-sized rectangle owns its pattern.
        int col = 0;
        while (col < line.Cells.Count && col < _cols)
        {
            Cell first = line.Cells[col];
            int x = col * _charWidth;
            if (first.Pattern >= 0)
            {
                if (first.Back != WashColor && first.Back != DefaultBack)
                    using (Brush b = new SolidBrush(first.Back))
                        g.FillRectangle(b, x, y, _charWidth, _lineHeight);
                if (first.Ch != ' ')
                    g.DrawImageUnscaled(GetPatternGlyph(first.Pattern, first.Ch), x, y);
                col++;
                continue;
            }
            int runEnd = col + 1;
            while (runEnd < line.Cells.Count && runEnd < _cols)
            {
                Cell next = line.Cells[runEnd];
                if (next.Pattern >= 0 || next.Fore != first.Fore || next.Back != first.Back)
                    break;
                runEnd++;
            }
            int runWidth = (runEnd - col) * _charWidth;
            if (first.Back != WashColor && first.Back != DefaultBack)
            {
                using (Brush b = new SolidBrush(first.Back))
                    g.FillRectangle(b, x, y, runWidth, _lineHeight);
            }
            var sb = new StringBuilder(runEnd - col);
            for (int i = col; i < runEnd; i++)
                sb.Append(line.Cells[i].Ch);
            TextRenderer.DrawText(g, sb.ToString(), _font,
                new Point(x, y), first.Fore,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            col = runEnd;
        }

        // Selection highlight on this row: a soft light wash, not a
        // solid fill. The selected text stays white on top of it.
        if (_hasSelection)
        {
            (int startRow, int startCol, int endRow, int endCol) = NormalizedSelection();
            if (docRow >= startRow && docRow <= endRow)
            {
                int selStart = docRow == startRow ? startCol : 0;
                int selEnd = docRow == endRow ? endCol : Math.Max(line.Cells.Count, _cols);
                selEnd = Math.Min(selEnd, _cols);
                if (selEnd > selStart)
                {
                    int x = selStart * _charWidth;
                    int w = (selEnd - selStart) * _charWidth;
                    using (Brush b = new SolidBrush(SelectionWash))
                        g.FillRectangle(b, x, y, w, _lineHeight);
                    string text = LineTextRange(line, selStart, selEnd);
                    if (text.Length > 0)
                    {
                        TextRenderer.DrawText(g, text, _font,
                            new Point(x, y), Color.White,
                            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    }
                }
            }
        }
    }

    private static string LineTextRange(Line line, int startCol, int endCol)
    {
        if (startCol >= line.Cells.Count)
            return string.Empty;
        endCol = Math.Min(endCol, line.Cells.Count);
        if (endCol <= startCol)
            return string.Empty;
        var sb = new StringBuilder(endCol - startCol);
        for (int i = startCol; i < endCol; i++)
            sb.Append(line.Cells[i].Ch);
        return sb.ToString();
    }

    // ---------- ghost scrollbar ----------

    private Rectangle ScrollbarTrack()
    {
        return new Rectangle(ClientSize.Width - ScrollbarWidth, 0,
            ScrollbarWidth, Math.Max(0, ClientSize.Height));
    }

    private Rectangle ScrollbarThumb()
    {
        Rectangle track = ScrollbarTrack();
        int max = MaxOffset();
        if (max <= 0 || track.Height <= 0)
            return track;
        int thumbHeight = Math.Max(20, track.Height * _rows / Math.Max(1, TotalRows()));
        thumbHeight = Math.Min(thumbHeight, track.Height);
        int travel = track.Height - thumbHeight;
        int thumbY = travel * _scrollOffset / max;
        return new Rectangle(track.X, thumbY, track.Width, thumbHeight);
    }

    private void DrawScrollbar(Graphics g)
    {
        Rectangle track = ScrollbarTrack();
        if (track.Width <= 0 || track.Height <= 0)
            return;
        // Faint hairline on the track's left edge; the track itself is
        // the wash showing through.
        using (Pen outline = new Pen(GhostOutline))
            g.DrawLine(outline, track.X, 0, track.X, track.Height);
        Rectangle thumb = ScrollbarThumb();
        using (Brush b = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
            g.FillRectangle(b, thumb);
        using (Pen outline = new Pen(GhostOutline))
            g.DrawRectangle(outline, thumb.X, thumb.Y, thumb.Width - 1, thumb.Height - 1);
    }

    private void ScrollbarMouseDown(Point p)
    {
        Rectangle thumb = ScrollbarThumb();
        if (thumb.Contains(p))
        {
            _scrollDragging = true;
            _scrollDragStartY = p.Y;
            _scrollDragStartOffset = _scrollOffset;
            Capture = true;
            return;
        }
        // Click on the track pages up or down.
        if (p.Y < thumb.Y)
        {
            _scrollOffset = Math.Max(0, _scrollOffset - _rows);
        }
        else
        {
            _scrollOffset = Math.Min(MaxOffset(), _scrollOffset + _rows);
        }
        _followBottom = _scrollOffset >= MaxOffset();
        UpdateScrollbar();
        Invalidate();
    }

    private void ScrollbarMouseMove(Point p)
    {
        if (!_scrollDragging)
            return;
        Rectangle track = ScrollbarTrack();
        Rectangle thumb = ScrollbarThumb();
        int travel = Math.Max(1, track.Height - thumb.Height);
        int max = MaxOffset();
        if (max <= 0)
            return;
        int delta = (p.Y - _scrollDragStartY) * max / travel;
        _scrollOffset = Math.Max(0, Math.Min(_scrollDragStartOffset + delta, max));
        _followBottom = _scrollOffset >= max;
        UpdateScrollbar();
        Invalidate();
    }

    // ---------- selection ----------

    private (int startRow, int startCol, int endRow, int endCol) NormalizedSelection()
    {
        if (_selAnchorRow < _selActiveRow
            || (_selAnchorRow == _selActiveRow && _selAnchorCol <= _selActiveCol))
        {
            return (_selAnchorRow, _selAnchorCol, _selActiveRow, _selActiveCol);
        }
        return (_selActiveRow, _selActiveCol, _selAnchorRow, _selAnchorCol);
    }

    public bool HasSelection
    {
        get
        {
            if (!_hasSelection)
                return false;
            (int sr, int sc, int er, int ec) = NormalizedSelection();
            return sr != er || sc != ec;
        }
    }

    private bool IsPointInSelection(int docRow, int col)
    {
        if (!HasSelection)
            return false;
        (int sr, int sc, int er, int ec) = NormalizedSelection();
        if (docRow < sr || docRow > er)
            return false;
        if (docRow == sr && col < sc)
            return false;
        if (docRow == er && col >= ec)
            return false;
        return true;
    }

    public void SelectAll()
    {
        int lastRow = TotalRows() - 1;
        int lastCol = GetLine(lastRow).Text.Length;
        _selAnchorRow = 0;
        _selAnchorCol = 0;
        _selActiveRow = lastRow;
        _selActiveCol = lastCol;
        _hasSelection = true;
        Invalidate();
    }

    public void ClearSelection()
    {
        _hasSelection = false;
        Invalidate();
    }

    public string GetSelectedText()
    {
        if (!HasSelection)
            return string.Empty;
        (int sr, int sc, int er, int ec) = NormalizedSelection();
        var sb = new StringBuilder();
        for (int row = sr; row <= er; row++)
        {
            Line line = GetLine(row);
            int start = row == sr ? sc : 0;
            int end = row == er ? ec : line.Cells.Count;
            string text = LineTextRange(line, start, end).TrimEnd(' ');
            sb.Append(text);
            if (row < er)
                sb.Append("\r\n");
        }
        return sb.ToString();
    }

    public bool CopySelection()
    {
        if (!HasSelection)
            return false;
        try
        {
            Clipboard.SetText(GetSelectedText(), TextDataFormat.UnicodeText);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void PasteFromClipboard()
    {
        if (_exited)
            return;
        string text;
        try
        {
            if (!Clipboard.ContainsText())
                return;
            text = Clipboard.GetText(TextDataFormat.UnicodeText);
        }
        catch
        {
            return;
        }
        PasteText(text);
    }

    private void PasteText(string text)
    {
        if (_exited || text.Length == 0)
            return;
        // Normalise line breaks, then walk the lines. A line followed
        // by a break is submitted (echoed locally first, then sent);
        // the trailing partial line is left as the current input so the
        // user can edit it before Enter. A paste of one line with no
        // break is left as input, not submitted.
        text = text.Replace("\r\n", "\n").Replace("\r", "\n");
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            bool last = i == lines.Length - 1;
            string line = lines[i];
            if (!last)
            {
                for (int j = 0; j < line.Length; j++)
                    InputChar(line[j]);
                SubmitInputLine();
            }
            else
            {
                for (int j = 0; j < line.Length; j++)
                    InputChar(line[j]);
            }
        }
        AfterOutputChanged();
    }

    // ---------- mouse ----------

    private (int docRow, int col) PointToCell(Point p)
    {
        int col = p.X / _charWidth;
        col = Math.Max(0, Math.Min(col, _cols));
        int row = p.Y / _lineHeight;
        int docRow = _scrollOffset + row;
        docRow = Math.Max(0, Math.Min(docRow, TotalRows() - 1));
        return (docRow, col);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Right)
        {
            ShowContextMenu(e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;
        if (e.X >= ClientSize.Width - ScrollbarWidth)
        {
            ScrollbarMouseDown(e.Location);
            return;
        }
        (int docRow, int col) = PointToCell(e.Location);
        if (e.Clicks == 2)
        {
            SelectWord(docRow, col);
        }
        else if (e.Clicks >= 3)
        {
            SelectLine(docRow);
        }
        else
        {
            _selAnchorRow = docRow;
            _selAnchorCol = col;
            _selActiveRow = docRow;
            _selActiveCol = col;
            _hasSelection = true;
            _selecting = true;
            Capture = true;
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_scrollDragging)
        {
            ScrollbarMouseMove(e.Location);
            return;
        }
        if (!_selecting)
            return;
        (int docRow, int col) = PointToCell(e.Location);
        _selActiveRow = docRow;
        _selActiveCol = col;
        // Drag near the edge scrolls the view.
        if (e.Y < 0 && _scrollOffset > 0)
        {
            _scrollOffset--;
            _followBottom = false;
            UpdateScrollbar();
        }
        else if (e.Y > ClientSize.Height && _scrollOffset < MaxOffset())
        {
            _scrollOffset++;
            _followBottom = _scrollOffset >= MaxOffset();
            UpdateScrollbar();
        }
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            _scrollDragging = false;
            _selecting = false;
            Capture = false;
            // A bare click clears the selection.
            if (_hasSelection && _selAnchorRow == _selActiveRow && _selAnchorCol == _selActiveCol)
                _hasSelection = false;
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int lines = SystemInformation.MouseWheelScrollLines;
        if (lines <= 0)
            lines = 3;
        int delta = e.Delta > 0 ? -lines : lines;
        _scrollOffset = Math.Max(0, Math.Min(_scrollOffset + delta, MaxOffset()));
        _followBottom = _scrollOffset >= MaxOffset();
        UpdateScrollbar();
        Invalidate();
    }

    private static bool IsWordChar(char c)
    {
        return char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.';
    }

    private void SelectWord(int docRow, int col)
    {
        Line line = GetLine(docRow);
        string text = line.Text;
        if (text.Length == 0)
        {
            _hasSelection = false;
            return;
        }
        col = Math.Min(col, text.Length - 1);
        if (!IsWordChar(text[col]))
        {
            _selAnchorRow = docRow;
            _selAnchorCol = col;
            _selActiveRow = docRow;
            _selActiveCol = col + 1;
            _hasSelection = true;
            return;
        }
        int start = col;
        while (start > 0 && IsWordChar(text[start - 1]))
            start--;
        int end = col;
        while (end < text.Length && IsWordChar(text[end]))
            end++;
        _selAnchorRow = docRow;
        _selAnchorCol = start;
        _selActiveRow = docRow;
        _selActiveCol = end;
        _hasSelection = true;
    }

    private void SelectLine(int docRow)
    {
        Line line = GetLine(docRow);
        _selAnchorRow = docRow;
        _selAnchorCol = 0;
        _selActiveRow = docRow;
        _selActiveCol = line.Text.Length;
        _hasSelection = true;
    }

    private void ShowContextMenu(Point location)
    {
        _menu.Items.Clear();
        (int docRow, int col) = PointToCell(location);
        if (HasSelection && IsPointInSelection(docRow, col))
        {
            // Right-click ON selected text: Copy and Select All only.
            // No Cut anywhere: you cannot cut the past out of a shell.
            var copy = new ToolStripMenuItem("Copy");
            copy.ForeColor = Color.White;
            copy.Click += (s, e) => CopySelection();
            _menu.Items.Add(copy);
        }
        else
        {
            // Right-click with no selection (for example at the prompt):
            // Paste and Select All. Right-click itself never pastes.
            var paste = new ToolStripMenuItem("Paste");
            paste.ForeColor = Color.White;
            paste.Enabled = !_exited && Clipboard.ContainsText();
            paste.Click += (s, e) => PasteFromClipboard();
            _menu.Items.Add(paste);
        }
        var selectAll = new ToolStripMenuItem("Select All");
        selectAll.ForeColor = Color.White;
        selectAll.Click += (s, e) => SelectAll();
        _menu.Items.Add(selectAll);
        _menu.Show(this, location);
    }

    // ---------- keyboard ----------

    protected override void OnPreviewKeyDown(PreviewKeyDownEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Tab:
            case Keys.Return:
            case Keys.Escape:
            case Keys.Up:
            case Keys.Down:
            case Keys.Left:
            case Keys.Right:
            case Keys.Home:
            case Keys.End:
            case Keys.PageUp:
            case Keys.PageDown:
            case Keys.Delete:
                e.IsInputKey = true;
                break;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Control && !e.Shift && e.KeyCode == Keys.C)
        {
            // Ctrl+C is COPY, always (Penny, Dec 12 2026). Break moved
            // to Ctrl+Shift+C / Alt+C. She copies more than she breaks.
            CopySelection();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if ((e.Control && e.Shift && e.KeyCode == Keys.C)
            || (e.Alt && e.KeyCode == Keys.C))
        {
            DoBreak();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.V)
        {
            PasteFromClipboard();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.A)
        {
            SelectAll();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.Insert)
        {
            CopySelection();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Shift && e.KeyCode == Keys.Insert)
        {
            PasteFromClipboard();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Control || e.Alt)
            return;
        if (_exited)
        {
            // A dead tab is readable and copyable, not an input
            // corpse. Enter restarts; paging still works; editing
            // keys do not buffer commands for a shell that is gone.
            if (e.KeyCode == Keys.Return)
                RestartExitedShell();
            else if (e.KeyCode == Keys.PageUp)
            {
                _scrollOffset = Math.Max(0, _scrollOffset - _rows);
                _followBottom = _scrollOffset >= MaxOffset();
                UpdateScrollbar();
                Invalidate();
            }
            else if (e.KeyCode == Keys.PageDown)
            {
                _scrollOffset = Math.Min(MaxOffset(), _scrollOffset + _rows);
                _followBottom = _scrollOffset >= MaxOffset();
                UpdateScrollbar();
                Invalidate();
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        // Pipe mode: the shell takes every byte literally, so all
        // editing happens in the app's local input line. Nothing here
        // is sent to the shell except the completed line on Enter.
        switch (e.KeyCode)
        {
            case Keys.Return:
                SubmitInputLine();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Back:
                BackspaceInput();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Tab:
                // File/dir completion when there is a word fragment
                // to complete; 4 spaces when the line is empty or
                // only whitespace. Zero matches: Tab does nothing.
                if (!HandleTabCompletion())
                {
                    for (int i = 0; i < 4; i++)
                        InputChar(' ');
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Escape:
                ClearInputLine();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Delete:
                DeleteInputChar();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Home:
                HomeInput();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.End:
                EndInput();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Up:
                HistoryPrev();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Down:
                HistoryNext();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Right:
                ResetCompletion();
                MoveInputCursor(1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Left:
                ResetCompletion();
                MoveInputCursor(-1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.PageUp:
                _scrollOffset = Math.Max(0, _scrollOffset - _rows);
                _followBottom = _scrollOffset >= MaxOffset();
                UpdateScrollbar();
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.PageDown:
                _scrollOffset = Math.Min(MaxOffset(), _scrollOffset + _rows);
                _followBottom = _scrollOffset >= MaxOffset();
                UpdateScrollbar();
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
        }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (_exited)
        {
            e.Handled = true;
            return;
        }
        if (e.KeyChar >= ' ' && (ModifierKeys & (Keys.Control | Keys.Alt)) == Keys.None)
        {
            InputChar(e.KeyChar);
            e.Handled = true;
        }
    }

    private void SendText(string text)
    {
        if (_exited)
            return;
        ArmEcho(text);
        _session.WriteText(text);
    }

    private void SendTextRaw(string text)
    {
        if (_exited)
            return;
        _session.WriteText(text);
    }

    // ---------- cleanup ----------

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try
            {
                _session.Dispose();
            }
            catch
            {
            }
            if (_logWriter != null)
            {
                try
                {
                    // Flush the remaining screen lines, then close. The
                    // log is never deleted or rotated by the app.
                    int last = _screen.Count - 1;
                    while (last >= 0 && _screen[last].Text.Length == 0)
                        last--;
                    for (int i = 0; i <= last; i++)
                        LogLine(_screen[i]);
                    _logWriter.WriteLine("Session ended "
                        + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    _logWriter.Flush();
                    _logWriter.Dispose();
                }
                catch
                {
                }
            }
            try
            {
                _diagWriter?.Flush();
                _diagWriter?.Dispose();
            }
            catch
            {
            }
            foreach (Bitmap bitmap in _patternGlyphCache.Values)
                bitmap.Dispose();
            _patternGlyphCache.Clear();
            _font.Dispose();
        }
        base.Dispose(disposing);
    }
}

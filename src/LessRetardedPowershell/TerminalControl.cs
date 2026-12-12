using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace LessRetardedPowershell;

/// <summary>
/// A terminal grid control: renders ConPTY output, keeps an unbounded
/// scrollback, logs the full transcript, and implements Penny's selection
/// and mouse rules. All screen state lives on the UI thread; the ConPTY
/// reader thread only marshals decoded text in via BeginInvoke.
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

    private static readonly Color DefaultFore = Color.FromArgb(204, 204, 204);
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
    // pwsh.exe under ConPTY works (WezTerm proves the path). Fall back
    // to 5.1 only when pwsh.exe is not on the machine.
    private static readonly string ShellCommand = ResolveShellCommand();

    private static string ResolveShellCommand()
    {
        const string args = " -NoLogo -NoExit -Command \"chcp 65001 | Out-Null\"";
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

    private readonly ConPtySession _session = new ConPtySession();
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
    private bool _firstOutputLogged;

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

    public bool IsExited => _exited;

    public int CharWidth => _charWidth;

    public int LineHeight => _lineHeight;

    public event EventHandler? ProcessExited;

    public TerminalControl()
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

        // Per-tab log: one file per session, named with the session start
        // date-time. The app never deletes or rotates these logs.
        string logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LessRetardedPowershell", "logs");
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
            + " conpty-host=" + ConPtySession.ConPtyHost);
        try
        {
            _session.Start(ShellCommand, (short)_cols, (short)_rows);
        }
        catch (Exception ex)
        {
            LogDiag("session-start-failed: " + ex.Message);
            AppendNote("Could not start PowerShell: " + ex.Message);
            return;
        }
        LogDiag("session-started");
        _readerThread = new Thread(ReaderLoop);
        _readerThread.IsBackground = true;
        _readerThread.Start();
    }

    private void ReaderLoop()
    {
        LogDiag("reader-started");
        var buffer = new byte[4096];
        var decoder = Encoding.UTF8.GetDecoder();
        var chars = new char[4096];
        try
        {
            while (true)
            {
                int read = _session.OutputStream.Read(buffer, 0, buffer.Length);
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
                    return;
                }
                try
                {
                    BeginInvoke(new Action<string>(AppendText), text);
                }
                catch (Exception ex)
                {
                    LogDiag("reader-begininvoke-failed: " + ex.Message);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            LogDiag("reader-exception: " + ex.GetType().Name + " " + ex.Message);
        }
        finally
        {
            LogDiag("reader-exiting");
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
    }

    private void OnProcessExited()
    {
        if (_exited)
            return;
        _exited = true;
        _exitCode = _session.GetExitCode();
        LogDiag("process-exited code=" + _exitCode);
        AppendNote("[process exited, code " + _exitCode + "]");
        ProcessExited?.Invoke(this, EventArgs.Empty);
    }

    private void AppendNote(string text)
    {
        foreach (char c in text)
            PutChar(c);
        LineFeed();
        AfterOutputChanged();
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
        AfterOutputChanged();
    }

    private void AfterOutputChanged()
    {
        if (_followBottom)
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
            return DefaultFore;
        if (_bold && _fgIndex < 8)
            return Palette[_fgIndex + 8];
        return Palette[_fgIndex];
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
            // The program erased the whole screen. Log the visible output
            // first, so nothing is ever lost from the transcript.
            foreach (Line line in _screen)
            {
                if (line.Text.Length > 0)
                    LogLine(line);
            }
            foreach (Line line in _screen)
            {
                line.Cells.Clear();
                line.Touched = false;
            }
            if (mode == 3)
                _scrollback.Clear();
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
            line.Cells.Insert(_cursorCol, new Cell { Fore = EffectiveFore(), Back = EffectiveBack() });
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

    private void DrawLine(Graphics g, Line line, int y, int docRow)
    {
        // Group consecutive cells with the same colors into runs.
        int col = 0;
        while (col < line.Cells.Count && col < _cols)
        {
            Cell first = line.Cells[col];
            int runEnd = col + 1;
            while (runEnd < line.Cells.Count && runEnd < _cols)
            {
                Cell next = line.Cells[runEnd];
                if (next.Fore != first.Fore || next.Back != first.Back)
                    break;
                runEnd++;
            }
            int runWidth = (runEnd - col) * _charWidth;
            int x = col * _charWidth;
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
        try
        {
            if (!Clipboard.ContainsText())
                return;
            string text = Clipboard.GetText(TextDataFormat.UnicodeText);
            text = text.Replace("\r\n", "\r").Replace("\n", "\r");
            _session.WriteText(text);
        }
        catch
        {
        }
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
            paste.Enabled = Clipboard.ContainsText();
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
        if (e.Control && e.KeyCode == Keys.C)
        {
            // Copy when there is a selection; interrupt when there is not.
            if (!CopySelection())
                SendByte(0x03);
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
        switch (e.KeyCode)
        {
            case Keys.Return:
                SendByte((byte)'\r');
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Back:
                SendByte(0x7f);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Tab:
                SendByte((byte)'\t');
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Escape:
                SendByte(0x1b);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Delete:
                SendText("\x1b[3~");
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Home:
                SendText("\x1b[H");
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.End:
                SendText("\x1b[F");
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Up:
                SendText("\x1b[A");
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Down:
                SendText("\x1b[B");
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Right:
                SendText("\x1b[C");
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Left:
                SendText("\x1b[D");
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
        if (e.KeyChar >= ' ' && (ModifierKeys & (Keys.Control | Keys.Alt)) == Keys.None)
        {
            SendText(e.KeyChar.ToString());
            e.Handled = true;
        }
    }

    private void SendByte(byte b)
    {
        if (_exited)
            return;
        _session.Write(new byte[] { b });
    }

    private void SendText(string text)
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
            _font.Dispose();
        }
        base.Dispose(disposing);
    }
}

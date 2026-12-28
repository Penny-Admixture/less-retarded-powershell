using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LessRetardedPowershell;

/// <summary>
/// Ghost menu styling: dark wash, white text, ghostly hairline outlines,
/// and a layered alpha so the menu is translucent like the rest of the app.
/// </summary>
internal static class GhostMenus
{
    private const int GwlExStyle = -20;
    private const int WsExLayered = 0x00080000;
    private const int LwaAlpha = 0x00000002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

    private sealed class GhostColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => TerminalControl.WashColor;
        public override Color MenuBorder => Color.FromArgb(150, 150, 150);
        public override Color MenuItemBorder => Color.FromArgb(150, 150, 150);
        public override Color MenuItemSelected => Color.FromArgb(42, 52, 68);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(42, 52, 68);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(42, 52, 68);
        public override Color MenuItemPressedGradientBegin => Color.FromArgb(58, 70, 90);
        public override Color MenuItemPressedGradientEnd => Color.FromArgb(58, 70, 90);
        public override Color ImageMarginGradientBegin => TerminalControl.WashColor;
        public override Color ImageMarginGradientMiddle => TerminalControl.WashColor;
        public override Color ImageMarginGradientEnd => TerminalControl.WashColor;
        public override Color SeparatorDark => Color.FromArgb(150, 150, 150);
        public override Color SeparatorLight => TerminalControl.WashColor;
    }

    // U26 separator geometry (Penny Dec 23 2026): she likes the
    // separator lines not running the full menu width, with a
    // blank gap on the left; the right side gets the same blank
    // gap, so the line spans exactly the longest menu text
    // ("Start with Windows" in the tab menu), centered. Pure
    // function so the test harness can pin the symmetry.
    internal static (int Left, int Right) SeparatorLine(
        int itemWidth, int textWidth)
    {
        int lineWidth = Math.Max(0, Math.Min(itemWidth, textWidth));
        int left = (itemWidth - lineWidth) / 2;
        return (left, left + lineWidth);
    }

    // Width of the menu image/check gutter, which is also the
    // menu text left edge. Internal WinForms property, read by
    // reflection with a measured fallback (33 px at Penny DPI,
    // PC-verified Dec 23 2026: swatch host laid out at X=33).
    internal static int ImageMarginWidth(ContextMenuStrip menu)
    {
        try
        {
            object? bounds = typeof(ToolStripDropDownMenu)
                .GetProperty("ImageMarginBounds",
                    System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance)
                ?.GetValue(menu);
            if (bounds is Rectangle rect && rect.Width > 0)
                return rect.Width;
        }
        catch
        {
            // Fall through to the measured default.
        }
        return 33;
    }

    private sealed class GhostRenderer : ToolStripProfessionalRenderer
    {
        public GhostRenderer() : base(new GhostColorTable()) { }

        protected override void OnRenderSeparator(
            ToolStripSeparatorRenderEventArgs e)
        {
            if (e.Vertical)
            {
                base.OnRenderSeparator(e);
                return;
            }
            // Line length = longest item text in this menu, so
            // in the tab menu it ends where "Start with Windows"
            // text ends, with equal blank space both sides.
            int textWidth = 0;
            if (e.Item.Owner != null)
            {
                foreach (ToolStripItem item in e.Item.Owner.Items)
                {
                    if (string.IsNullOrEmpty(item.Text))
                        continue;
                    int w = TextRenderer.MeasureText(
                        item.Text, e.Item.Owner.Font).Width;
                    if (w > textWidth)
                        textWidth = w;
                }
            }
            (int left, int right) = SeparatorLine(
                e.Item.Size.Width, textWidth);
            int y = e.Item.Size.Height / 2;
            using (Pen pen = new Pen(Color.FromArgb(150, 150, 150)))
                e.Graphics.DrawLine(pen, left, y, right, y);
        }
    }

    public static void Apply(ContextMenuStrip menu)
    {
        menu.BackColor = TerminalControl.WashColor;
        menu.ForeColor = Color.White;
        menu.Renderer = new GhostRenderer();
        menu.Opened += (s, e) =>
        {
            try
            {
                IntPtr handle = menu.Handle;
                int style = GetWindowLong(handle, GwlExStyle);
                SetWindowLong(handle, GwlExStyle, style | WsExLayered);
                SetLayeredWindowAttributes(handle, 0, 235, LwaAlpha);
            }
            catch
            {
                // A solid dark menu is an acceptable fallback.
            }
        };
    }
}

/// <summary>
/// Main window: a tab control with one PowerShell tab per page, plus a
/// "+" tab that opens a new tab. Tab shortcuts live here (KeyPreview):
/// Ctrl+T new tab, Ctrl+W close tab, Ctrl+Tab / Ctrl+Shift+Tab switch.
/// Right-clicking a tab name shows the tab menu.
///
/// Look: the ghost / clear-electronics house style. The window shell is
/// fully transparent (TransparencyKey), the whole window runs at ~0.88
/// opacity, the terminal area is a dark wash, tabs are owner-drawn with
/// ghostly hairline outlines, and the title bar is darkened via DWM.
/// Size: her WezTerm initial_cols/initial_rows when the config has them,
/// otherwise ~85% of the primary screen.
/// </summary>
public sealed class MainForm : Form
{
    // Kept in sync with TerminalControl.ResolveShellCommand (U12:
    // Clear-Host override so cls reaches the grid in pipe mode).
    private const string ShellCommand = "pwsh.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null; $PSStyle.OutputRendering = 'Ansi'; function Clear-Host { [Console]::Write([char]27 + '[2J' + [char]27 + '[H'); [Console]::Out.Flush() }; function prompt { 'PS ' + $executionContext.SessionState.Path.CurrentLocation + ('>' * ($nestedPromptLevel + 1)) + ' ' }\"";

    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hWnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    private readonly TabControl _tabs = new TabControl();
    // U33: custom-drawn stable tab strip. Native multiline
    // TabControl rotates the selected ROW to the bottom on
    // every click, so tabs visibly rearranged and the same
    // screen position cycled titles (Penny live Dec 26
    // ~05:27 EST). _tabs is now a hidden model only
    // (TabPages + SelectedIndex); _tabStrip paints rects
    // computed purely from tab order/widths, never from
    // selection, so clicking can never move a tab.
    private readonly Panel _tabStrip = new Panel();
    private Rectangle[] _tabRects = Array.Empty<Rectangle>();
    private int _tabRows = 1;
    // U29: _tabs is the STRIP ONLY. Its width is the actual
    // available tab width - window minus the live notes pane
    // minus the + Pull Run Note CD U cluster - so native
    // Multiline wraps at the right threshold, unlimited rows.
    // Terminals live in _terminalHost below the strip at full
    // terminal width (under the cluster too); TabPages are
    // empty labels, page -> terminal in _terminals. Before
    // U29 the strip spanned the whole terminal width and the
    // cluster merely overlaid it, so tabs slid under the
    // cluster (and the notes pane edge) and only wrapped
    // after a fuck ton of tabs (Penny live, Dec 23 2026).
    private readonly Panel _terminalHost = new Panel();
    private readonly Panel _clusterPanel = new Panel();
    private static readonly Dictionary<TabPage, TerminalControl> _terminals =
        new Dictionary<TabPage, TerminalControl>();

    // Harness access (U29): terminals no longer live in
    // TabPage.Controls, they live in the host panel.
    internal static TerminalControl? TerminalFor(TabPage page) =>
        _terminals.TryGetValue(page, out TerminalControl? term) ? term : null;
    // U24: pinned new-tab button in the top cluster. U28:
    // the old "+" tab page next to the tabs is gone
    // (superfluous - Penny); this cluster plus is the one
    // and only plus, always visible.
    private readonly Button _plusButton = new Button();
    // U28: Pull/Run buttons between + and Note. One click
    // types the command into the active tab and hits Enter.
    internal const string PullCommand = "git pull";
    internal const string RunCommand = @".\run.bat";
    private readonly Button _pullButton = new Button();
    private readonly Button _runButton = new Button();
    private int _wheelRemainder;
    private readonly Button _updateButton = new Button();
    private readonly Button _folderButton = new Button();
    private readonly ToolTip _updateToolTip = new ToolTip();
    private TabPage? _tabMenuTarget;
    private bool _balancingTabs;
    private readonly SessionStore _sessionStore;
    private bool _restoringSession;

    // U21 per-tab sidecar note. One plain editor on the right;
    // switching tabs swaps in that tab GUID note file. Cursor,
    // selection, and first visible line are remembered per tab for
    // the life of the window. Text autosaves debounced and is
    // flushed on tab switch, tab close, update, and window close.
    private readonly Panel _notePanel = new Panel();
    private readonly Panel _noteSplitter = new Panel();
    private readonly Label _noteTitle = new Label();
    private readonly TextBox _noteBox = new TextBox();
    private readonly CheckBox _noteToggle = new CheckBox();
    private readonly System.Windows.Forms.Timer _noteSaveTimer =
        new System.Windows.Forms.Timer();
    private readonly Dictionary<string, (int Start, int Length, int Line)>
        _noteViews = new Dictionary<string, (int, int, int)>();
    private bool _noteVisible = true;
    private int _noteWidth = 420;
    // U23 divider ratio: terminal about 60%, note about 40% by
    // default (Penny screenshot), persisted across restart and
    // update, and maintained when the window resizes.
    private double _noteWidthRatio = 0.40;
    private bool _noteRatioPendingMigration;
    private string? _noteTabId;
    private bool _noteLoading;
    private bool _noteDirty;
    private bool _noteDragging;
    private bool _noteToggleLoading;

    private const int EmGetFirstVisibleLine = 0x00CE;
    private const int EmLineScroll = 0x00B6;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg,
        IntPtr wParam, IntPtr lParam);

    public MainForm()
    {
        Text = "Less Retarded Powershell " + BinaryUpdate.CurrentVersion;
        StartPosition = FormStartPosition.CenterScreen;

        // Ghost shell: the form background is the transparency key
        // (fully see-through); everything else runs at 0.88 opacity.
        TransparencyKey = Color.Fuchsia;
        BackColor = Color.Fuchsia;
        Opacity = 0.88;

        Size = DefaultWindowSize();

        _tabs.BackColor = Color.Fuchsia;
        _tabs.ForeColor = Color.White;
        // U27: dynamic tab rows (Penny Dec 23 2026: keep more
        // tabs open than one row holds). Multiline wraps the
        // strip to a second row only when tabs overflow the
        // width - one row while they fit, no permanently
        // allocated empty row, and further rows if she keeps
        // going. Native wrap keeps owner-draw colors, the
        // right-click menu, and click/wheel selection working
        // on every row; the page area shrinks by the extra
        // row height automatically.
        _tabs.Multiline = true;
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.Visible = false;
        // U34: strip MUST be opaque. U33 set BackColor to
        // Fuchsia, which is the form TransparencyKey, so the
        // whole custom strip surface was click-through in
        // the layered window and tab clicks never landed
        // (Penny live Dec 27 ~21:55 EST: cannot select a
        // tab at all). Native TabControl handled its own
        // hit testing; a painted Panel does not. WashColor
        // is the opaque house wash, same as cluster/note.
        _tabStrip.BackColor = TerminalControl.WashColor;
        _tabStrip.Cursor = Cursors.Hand;
        _tabStrip.Paint += TabStrip_Paint;
        _tabStrip.MouseDown += Tabs_MouseDown;
        _tabStrip.MouseWheel += Tabs_MouseWheel;
        // U24: mouse wheel over the tab strip scrolls through
        // tabs, browser style. Wheel down moves right (next
        // tab), wheel up moves left (previous tab). Selecting
        // the tab makes the native strip scroll it into view,
        // which is how overflow tabs become reachable at all.
        _terminalHost.BackColor = Color.Fuchsia;
        Controls.Add(_terminalHost);
        _clusterPanel.BackColor = TerminalControl.WashColor;
        Controls.Add(_clusterPanel);
        Controls.Add(_tabs);
        Controls.Add(_tabStrip);

        // U24 pinned plus: same tiny plus-sized button as CD/U,
        // fixed at the left of the cluster in PlaceCluster
        // so it is always visible no matter how many tabs there
        // are. U28: the only plus - no "+" tab page.
        _plusButton.Text = "+";
        _plusButton.FlatStyle = FlatStyle.Flat;
        _plusButton.BackColor = TerminalControl.WashColor;
        _plusButton.ForeColor = Color.White;
        _plusButton.FlatAppearance.BorderColor = Color.FromArgb(150, 150, 150);
        _plusButton.TabStop = false;
        _updateToolTip.SetToolTip(_plusButton, "New tab.");
        _plusButton.Click += (s, e) => NewTab();
        _plusButton.MouseWheel += Tabs_MouseWheel;
        Controls.Add(_plusButton);
        _plusButton.BringToFront();

        // U28 Pull/Run (Penny Dec 23 2026, cheerfully lazy):
        // between + and Note, text labels so there is no
        // guessing. Click runs the command in the active tab
        // immediately - typed plus Enter, not just populated.
        // Busy shell or half-typed line: refused with a
        // message, never injected into a running program.
        _pullButton.Text = "Pull";
        _pullButton.FlatStyle = FlatStyle.Flat;
        _pullButton.BackColor = TerminalControl.WashColor;
        _pullButton.ForeColor = Color.White;
        _pullButton.FlatAppearance.BorderColor = Color.FromArgb(150, 150, 150);
        _pullButton.TabStop = false;
        _updateToolTip.SetToolTip(_pullButton,
            "Run git pull in this tab now.");
        _pullButton.Click += (s, e) => RunClusterCommand(PullCommand);
        _pullButton.MouseWheel += Tabs_MouseWheel;
        Controls.Add(_pullButton);
        _pullButton.BringToFront();

        _runButton.Text = "Run";
        _runButton.FlatStyle = FlatStyle.Flat;
        _runButton.BackColor = TerminalControl.WashColor;
        _runButton.ForeColor = Color.White;
        _runButton.FlatAppearance.BorderColor = Color.FromArgb(150, 150, 150);
        _runButton.TabStop = false;
        _updateToolTip.SetToolTip(_runButton,
            "Run .\\run.bat in this tab now.");
        _runButton.Click += (s, e) => RunClusterCommand(RunCommand);
        _runButton.MouseWheel += Tabs_MouseWheel;
        Controls.Add(_runButton);
        _runButton.BringToFront();

        // Self-update (U13): one tiny plus-sized button at the right
        // end of the tab strip. Click saves the session, starts the
        // detached updater copy, and closes; the helper pulls,
        // rebuilds, swaps only on success, and relaunches either way.
        _updateButton.Text = "U";
        _updateButton.FlatStyle = FlatStyle.Flat;
        _updateButton.BackColor = TerminalControl.WashColor;
        _updateButton.ForeColor = Color.White;
        _updateButton.FlatAppearance.BorderColor = Color.FromArgb(150, 150, 150);
        _updateButton.TabStop = false;
        _updateToolTip.SetToolTip(_updateButton,
            "Update to the newest version and restart. Tabs, notes, and logs are kept.");
        _updateButton.Click += (s, e) => StartSelfUpdate();
        Controls.Add(_updateButton);
        _updateButton.BringToFront();

        // Folder picker (U15): a second tiny plus-sized button just
        // left of U. Native Windows folder dialog rooted at This PC,
        // so drives and the usual Explorer geography are all there;
        // OK changes the current tab to the picked folder.
        _folderButton.Text = "CD";
        _folderButton.FlatStyle = FlatStyle.Flat;
        _folderButton.BackColor = TerminalControl.WashColor;
        _folderButton.ForeColor = Color.White;
        _folderButton.FlatAppearance.BorderColor = Color.FromArgb(150, 150, 150);
        _folderButton.TabStop = false;
        _updateToolTip.SetToolTip(_folderButton,
            "Pick a folder and cd this tab there.");
        _folderButton.Click += (s, e) => PickFolder();
        Controls.Add(_folderButton);
        _folderButton.BringToFront();
        // U24: the whole top-right cluster sits on the tab
        // strip, so wheel over any of it scrolls tabs too.
        _updateButton.MouseWheel += Tabs_MouseWheel;
        _folderButton.MouseWheel += Tabs_MouseWheel;
        Resize += (s, e) => LayoutMain();
        _tabStrip.HandleCreated += (s, e) => LayoutMain();

        BuildNotePanel();

        KeyDown += MainForm_KeyDown;

        // Session restore: reopen the tabs that were open when the
        // window last closed, in order, with their names. A missing
        // or corrupt session file just opens one default tab.
        _sessionStore = new SessionStore(AppPaths.AppDir);
        SessionData? saved = _sessionStore.Load();
        if (saved != null)
        {
            _noteVisible = saved.NoteVisible;
            _noteWidth = Math.Max(240, saved.NoteWidth);
            if (saved.NoteWidthRatio >= 0.15 && saved.NoteWidthRatio <= 0.60)
                _noteWidthRatio = saved.NoteWidthRatio;
            else if (saved.NoteWidth > 0)
                // Pre-U23 migration deferred to OnShown: client
                // size in the constructor is not the real shown
                // size at Penny DPI, so dividing there gave a
                // bogus ratio. Her dragged absolute width (1326
                // on her big window) becomes its ratio once the
                // window is actually shown.
                _noteRatioPendingMigration = true;
        }
        // No SaveSession yet: tabs are not restored, and saving
        // now would overwrite the real session with zero tabs.
        _noteToggleLoading = true;
        _noteToggle.Checked = _noteVisible;
        _noteToggleLoading = false;
        if (saved != null && saved.Tabs.Count > 0)
            RestoreSession(saved);
        else
            NewTab();

        // Attach the selection handler AFTER the first tab exists. The
        // handler calls NewTab() when the "+" tab is selected, and adding
        // the "+" tab fires the event: attaching it earlier opened a
        // second PowerShell tab on startup (two pipe sessions).
        _tabs.SelectedIndexChanged += Tabs_SelectedIndexChanged;
        LayoutMain();
        ShowNoteForSelected();

        // U30: one-time plain-English result from the binary
        // updater helper, shown once after the restart it did.
        string? updateStatus = BinaryUpdate.TakeStatus(AppPaths.AppDir);
        if (updateStatus != null)
        {
            Shown += (sender, e) => MessageBox.Show(updateStatus,
                "Less Retarded Powershell",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Darken the title bar to match the wash. The client area is
        // the transparent part; a custom-drawn title bar is a follow-up.
        try
        {
            int caption = 0x00140E0A;
            DwmSetWindowAttribute(Handle, DwmwaCaptionColor, ref caption, 4);
            int text = 0x00FFFFFF;
            DwmSetWindowAttribute(Handle, DwmwaTextColor, ref text, 4);
        }
        catch
        {
        }
        // Taskbar identity (U8): window icon here (safe at
        // creation), per-window property store on first Show (the
        // store only persists for a shown window — see
        // TaskbarIdentity.ApplyWindowProperties), then the Start
        // Menu shortcut (created when missing or stale).
        // Best-effort, never throws; every step logs to identity.log.
        TaskbarIdentity.ApplyWindowIcon(this);
        TaskbarIdentity.EnsureStartMenuShortcut();
    }

    private bool _taskbarPropsApplied;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        LayoutMain();
        // Per-window property store, once, on first Show. Runs here
        // (not OnHandleCreated) because the shell only persists the
        // store for a shown window, and the verifying read-back is
        // only safe once the window is visible (run 15 died doing it
        // during handle creation).
        if (!_taskbarPropsApplied)
        {
            _taskbarPropsApplied = true;
            TaskbarIdentity.ApplyWindowProperties(this);
        }
        if (_noteRatioPendingMigration && ClientSize.Width > 0)
        {
            _noteRatioPendingMigration = false;
            _noteWidthRatio = Math.Max(0.20, Math.Min(0.50,
                (double)_noteWidth / ClientSize.Width));
            SaveSession();
        }
        // Tab strip real height exists only once shown; lay out
        // again so note title height matches the top bar.
        LayoutMain();
        // U23: keyboard starts in the selected terminal, so Up
        // is history immediately after an update restart instead
        // of going to the tab strip or note box.
        FocusSelectedTerminal();
    }

    private Size DefaultWindowSize()
    {
        // Her WezTerm config wins when it names a size.
        if (TryReadWezTermSize(out int cols, out int rows))
        {
            using (var font = new Font("Consolas", 12f))
            using (Graphics g = CreateGraphics())
            {
                Size charSize = TextRenderer.MeasureText(g, "M", font,
                    new Size(1000, 1000), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                int charWidth = Math.Max(4, charSize.Width);
                int lineHeight = Math.Max(8, font.Height);
                int width = cols * charWidth + 12 + 24;
                int height = rows * lineHeight + 28 + 40;
                return new Size(width, height);
            }
        }
        // No size in the config: ~85% of the primary screen. On her
        // 3840x2160 display that is 3264x1836.
        Screen? primary = Screen.PrimaryScreen;
        Rectangle bounds = primary != null
            ? primary.Bounds
            : Screen.AllScreens[0].Bounds;
        return new Size((int)(bounds.Width * 0.85), (int)(bounds.Height * 0.85));
    }

    private static bool TryReadWezTermSize(out int cols, out int rows)
    {
        cols = 0;
        rows = 0;
        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wezterm.lua"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "wezterm", "wezterm.lua"),
        };
        foreach (string path in candidates)
        {
            try
            {
                if (!File.Exists(path))
                    continue;
                foreach (string rawLine in File.ReadLines(path))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith("--", StringComparison.Ordinal))
                        continue;
                    if (TryReadInt(line, "initial_cols", out int c))
                        cols = c;
                    if (TryReadInt(line, "initial_rows", out int r))
                        rows = r;
                }
                if (cols > 0 && rows > 0)
                    return true;
            }
            catch
            {
            }
        }
        return false;
    }

    private static bool TryReadInt(string line, string key, out int value)
    {
        value = 0;
        int at = line.IndexOf(key, StringComparison.Ordinal);
        if (at < 0)
            return false;
        int eq = line.IndexOf('=', at + key.Length);
        if (eq < 0)
            return false;
        string rest = line.Substring(eq + 1).Trim();
        var digits = new System.Text.StringBuilder();
        foreach (char ch in rest)
        {
            if (char.IsDigit(ch))
                digits.Append(ch);
            else
                break;
        }
        return digits.Length > 0 && int.TryParse(digits.ToString(), out value);
    }

    private TerminalControl? TabTerminal(TabPage page)
    {
        return _terminals.TryGetValue(page, out TerminalControl? term)
            ? term : null;
    }

    // U29: only the selected tab terminal is visible in the
    // host; the rest stay alive (shells keep running) hidden.
    private void SyncTerminalVisibility()
    {
        TabPage? selected = _tabs.SelectedTab;
        foreach (KeyValuePair<TabPage, TerminalControl> kv in _terminals)
        {
            bool show = kv.Key == selected;
            kv.Value.Visible = show;
            if (show)
                kv.Value.BringToFront();
        }
    }

    private void NewTab()
    {
        NewTab(null, "PowerShell", Guid.NewGuid().ToString("D"));
    }

    private TabPage NewTab(string? directory, string title, string tabId,
        string? color = null)
    {
        var page = new TabPage(title);
        // U23: restored tabs keep their saved color; a new,
        // duplicate, or pre-U23 tab gets a random unused color
        // (whole palette only once every color is in use).
        page.Tag = TabColors.IsPaletteColor(color)
            ? color!.ToUpperInvariant()
            : TabColors.PickUnused(UsedTabColors());
        page.BackColor = Color.Fuchsia;
        var term = new TerminalControl(tabId);
        if (directory != null)
            term.StartingDirectory = directory;
        term.Dock = DockStyle.Fill;
        term.ProcessExited += (s, e) =>
        {
            if (!IsDisposed)
                page.Text = SessionStore.StripExitedSuffix(page.Text) + " (exited)"; LayoutMain();
        };
        term.ProcessRestarted += (s, e) =>
        {
            if (!IsDisposed)
            {
                page.Text = SessionStore.StripExitedSuffix(page.Text);
                LayoutMain();
            }
        };
        term.DirectoryChanged += (s, e) => SaveSession();
        // U23: a submitted command also re-saves the session, so
        // tab identity/color/directory on disk can never lag the
        // history file if the window dies between other saves.
        term.HistoryChanged += (s, e) => SaveSession();
        _terminals[page] = term;
        _terminalHost.Controls.Add(term);
        _tabs.TabPages.Add(page);
        _tabs.SelectedTab = page;
        SyncTerminalVisibility();
        // A new tab can add a row: strip height and terminal
        // host top move with it, immediately.
        LayoutMain();
        if (!_restoringSession)
        {
            SaveSession();
            ShowNoteForSelected();
        }
        return page;
    }

    /// <summary>
    /// Reopen the saved tabs, in order. A tab whose directory no
    /// longer exists still opens — in the default directory, with a
    /// note on screen and in the per-tab log. Never crash, never
    /// drop a tab.
    /// </summary>
    private void RestoreSession(SessionData saved)
    {
        _restoringSession = true;
        try
        {
            foreach (SessionTab tab in saved.Tabs)
            {
                string title = tab.Title.Length > 0 ? tab.Title : "PowerShell";
                if (tab.Directory.Length > 0 && Directory.Exists(tab.Directory))
                {
                    NewTab(tab.Directory, title, tab.Id, tab.Color);
                    continue;
                }
                TabPage page = NewTab(null, title, tab.Id, tab.Color);
                if (tab.Directory.Length == 0)
                    continue;
                TerminalControl? term = TabTerminal(page);
                term?.AppendSessionNote("[session restore: directory not found, started in the default directory: " + tab.Directory + "]");
            }
        }
        finally
        {
            _restoringSession = false;
        }
        // One complete save, never a partial session during restore.
        // This also persists GUIDs assigned to a pre-U19 session.
        SaveSession();
    }

    /// <summary>
    /// Write the open tabs (directory + title each) to session.json.
    /// The directory is the live current directory when the shell has
    /// printed a prompt, else the directory the tab was opened with,
    /// else empty (default directory on restore). A trailing
    /// " (exited)" is stripped so a dead tab never restores with it.
    /// </summary>
    private void SaveSession()
    {
        // U23: never write a partial session mid-restore. Shell
        // prompts fire DirectoryChanged while later tabs do not
        // exist yet; the old code overwrote session.json with
        // only the tabs restored so far.
        if (_restoringSession)
            return;
        var data = new SessionData
        {
            NoteVisible = _noteVisible,
            NoteWidth = _noteWidth,
            NoteWidthRatio = _noteWidthRatio
        };
        foreach (TabPage page in _tabs.TabPages)
        {
            TerminalControl? term = TabTerminal(page);
            string dir = term != null ? term.CurrentDirectory : string.Empty;
            if (dir.Length == 0 && term != null)
                dir = term.StartingDirectory ?? string.Empty;
            data.Tabs.Add(new SessionTab
            {
                Id = term != null ? term.TabId : Guid.NewGuid().ToString("D"),
                Directory = dir,
                Title = SessionStore.StripExitedSuffix(page.Text),
                Color = page.Tag as string ?? string.Empty
            });
        }
        _sessionStore.Save(data);
    }

    private IEnumerable<string> UsedTabColors()
    {
        foreach (TabPage page in _tabs.TabPages)
            if (page.Tag is string hex)
                yield return hex;
    }

    private static string TabColorHex(TabPage page) =>
        page.Tag as string ?? string.Empty;

    private void FocusSelectedTerminal()
    {
        TabPage? page = _tabs.SelectedTab;
        TerminalControl? term = page == null
            ? null : TabTerminal(page);
        if (term != null && IsHandleCreated && !IsDisposed)
            BeginInvoke(new Action(() => { if (!term.IsDisposed) term.Focus(); }));
    }

    // U23: one top-bar height across the whole window. The tab
    // strip, Note/CD/U buttons, and note title all share it, so
    // the note title text can never clip vertically again.
    private int TopBarHeight() =>
        Math.Max(30, _tabRows * ClusterButtonHeight() + 2);

    private void ApplyNoteTitle(TabPage page)
    {
        _noteTitle.Text = "Note - " + SessionStore.StripExitedSuffix(page.Text);
        Color fill = TabColors.Parse(TabColorHex(page));
        _noteTitle.BackColor = fill;
        _noteTitle.ForeColor = TabColors.TextOn(fill);
        _noteTitle.Height = NoteTitleHeight();
    }

    // U25: Note title bar matches the CD/U buttons exactly -
    // same height, same top offset - so its text sits on the
    // same baseline band as the tab strip cluster and
    // descenders (g, y, p in "Note - finn-game") never clip.
    private int NoteTitleHeight()
    {
        int h = _updateButton.Height;
        return h > 0 ? h : TopBarHeight();
    }

    // U29 cluster sizing, decoupled from tab rect width.
    // U28 read the first tab rect, but with the "+" page gone
    // that is a full PowerShell tab, so the cluster ballooned
    // to ~96px buttons eating tab room. Buttons are square
    // at tab-row height; Pull/Run/Note get +28 for their text.
    private int ClusterButtonHeight() =>
        Math.Max(24, Font.Height + 10);

    private int ClusterButtonWidth() =>
        Math.Max(28, Math.Min(ClusterButtonHeight(), 56));

    // + Pull Run Note CD U, 2px gaps, 2px right margin.
    // Pure, harness-tested (U29Test).
    internal static int ClusterWidthFor(int buttonWidth)
    {
        int actionWidth = buttonWidth + 28;
        return buttonWidth + actionWidth + actionWidth + actionWidth
            + buttonWidth + buttonWidth + 12;
    }

    // Actual tab strip width: terminal width (window minus
    // live notes pane and splitter) minus the cluster.
    // Pure, harness-tested (U29Test).
    internal static int TabStripWidthFor(int hostWidth, int clusterWidth) =>
        Math.Max(120, hostWidth - clusterWidth - 4);

    // U31 balanced tab rows (Penny screenshot Dec 26 2026:
    // first row ends short, second row long). Native
    // Multiline wrap is greedy: fill row one, remainder
    // spills, and the selected row renders at the bottom
    // so the stubby remainder sits on top. Fix: when tabs
    // overflow one row, switch to a fixed tab width sized
    // so ceil(count/rows) tabs fit per row and every row
    // carries about the same count. One row keeps natural
    // per-title widths. Pure, harness-tested (U31Test).
    // Returns (rows, perRow, fixedWidth); fixedWidth 0
    // means natural widths, single row.
    internal static (int Rows, int PerRow, int FixedWidth)
        BalancedTabLayout(int[] naturalWidths, int stripWidth)
    {
        int count = naturalWidths.Length;
        if (count == 0 || stripWidth <= 0)
            return (1, Math.Max(1, count), 0);
        long total = 0;
        foreach (int w in naturalWidths)
            total += Math.Max(1, w);
        if (total <= stripWidth)
            return (1, count, 0);
        int rows = (int)((total + stripWidth - 1) / stripWidth);
        if (rows < 2)
            rows = 2;
        int perRow = (count + rows - 1) / rows;
        // 4px slack for native strip borders so perRow tabs
        // really fit on one row instead of wrapping early
        // into an extra stubby row.
        int fixedWidth = Math.Max(40, (stripWidth - 4) / perRow);
        return (rows, perRow, fixedWidth);
    }

    // U33 pure stable tab rects: position of tab i depends
    // only on order, natural widths, strip width, row
    // height. Selection is not an input, so no click can
    // reorder or move any tab. Row-major order always.
    // Harness-tested (U33Test order invariant).
    internal static Rectangle[] StableTabRects(
        int[] naturalWidths, int stripWidth, int rowHeight)
    {
        var layout = BalancedTabLayout(naturalWidths, stripWidth);
        var rects = new Rectangle[naturalWidths.Length];
        if (layout.FixedWidth == 0)
        {
            int x = 0;
            for (int i = 0; i < rects.Length; i++)
            {
                int w = Math.Max(40, naturalWidths[i]);
                rects[i] = new Rectangle(x, 0, w, rowHeight);
                x += w;
            }
            return rects;
        }
        for (int i = 0; i < rects.Length; i++)
        {
            int row = i / layout.PerRow;
            int col = i % layout.PerRow;
            rects[i] = new Rectangle(
                col * layout.FixedWidth, row * rowHeight,
                layout.FixedWidth, rowHeight);
        }
        return rects;
    }

    private void BalanceTabs(int stripWidth)
    {
        if (_balancingTabs)
            return;
        _balancingTabs = true;
        try
        {
            var widths = new int[_tabs.TabPages.Count];
            using var measureFont = new Font(_tabs.Font, FontStyle.Bold);
            for (int i = 0; i < widths.Length; i++)
                widths[i] = TextRenderer.MeasureText(
                    _tabs.TabPages[i].Text, measureFont).Width + 28;
            _tabRects = StableTabRects(
                widths, stripWidth, ClusterButtonHeight());
            _tabRows = Math.Max(1,
                BalancedTabLayout(widths, stripWidth).Rows);
            _tabStrip.Invalidate();
        }
        catch { }
        finally { _balancingTabs = false; }
    }

    private void PlaceCluster(int hostRight, int stripHeight)
    {
        int width = ClusterButtonWidth();
        int height = ClusterButtonHeight();
        int actionWidth = width + 28;
        _clusterPanel.Bounds = new Rectangle(
            Math.Max(0, hostRight - ClusterWidthFor(width) - 4), 0,
            ClusterWidthFor(width) + 4, Math.Max(height + 4, stripHeight));
        _updateButton.Size = new Size(width, height);
        _updateButton.Location = new Point(Math.Max(0, hostRight - width - 2), 2);
        _updateButton.BringToFront();
        _folderButton.Size = new Size(width, height);
        _folderButton.Location = new Point(Math.Max(0, hostRight - (width * 2) - 4), 2);
        _folderButton.BringToFront();
        _noteToggle.Size = new Size(actionWidth, height);
        _noteToggle.Location = new Point(
            Math.Max(0, hostRight - (width * 2) - actionWidth - 6), 2);
        _noteToggle.BringToFront();
        // Cluster order: + Pull Run Note CD U, always visible,
        // in its own reserved strip - tabs wrap before it,
        // never under it (U29).
        _runButton.Size = new Size(actionWidth, height);
        _runButton.Location = new Point(
            Math.Max(0, _noteToggle.Left - actionWidth - 2), 2);
        _runButton.BringToFront();
        _pullButton.Size = new Size(actionWidth, height);
        _pullButton.Location = new Point(
            Math.Max(0, _runButton.Left - actionWidth - 2), 2);
        _pullButton.BringToFront();
        _plusButton.Size = new Size(width, height);
        _plusButton.Location = new Point(
            Math.Max(0, _pullButton.Left - width - 2), 2);
        _plusButton.BringToFront();
        // Keep the note title exactly CD/U height on every
        // relayout/DPI change, top-aligned with the buttons.
        _noteTitle.AutoSize = false;
        _noteTitle.Height = NoteTitleHeight();
        _notePanel.Padding = new Padding(0, 2, 0, 0);
    }

    // U24 pure tab-step logic, harness-tested: move `steps`
    // tabs from `current` among `realCount` tabs, clamped
    // at both ends, no wrap.
    internal static int WheelTabIndex(int current, int realCount, int steps)
    {
        if (realCount <= 0)
            return -1;
        int next = current + steps;
        if (next < 0)
            next = 0;
        if (next > realCount - 1)
            next = realCount - 1;
        return next;
    }

    private void Tabs_MouseWheel(object? sender, MouseEventArgs e)
    {
        // Only the strip scrolls tabs. Wheel over the terminal
        // or note never reaches here (child controls), and
        // wheel over empty page area below the strip is ignored.
        if (sender == _tabStrip)
        {
            // U27: the strip can be two (or more) rows tall.
            // TopBarHeight is the bottom of the lowest tab
            // rect across all rows, so wheel over the second
            // row scrolls tabs too; the old first-tab bottom
            // would have ignored it as page area.
            if (e.Location.Y > TopBarHeight())
                return;
        }
        // Accumulate sub-notch deltas (trackpads, smooth
        // wheels) so one notch of travel is one tab step.
        _wheelRemainder += e.Delta;
        int steps = 0;
        while (_wheelRemainder <= -120)
        {
            steps++;
            _wheelRemainder += 120;
        }
        while (_wheelRemainder >= 120)
        {
            steps--;
            _wheelRemainder -= 120;
        }
        if (steps == 0)
            return;
        int real = RealTabCount();
        int current = _tabs.SelectedIndex;
        if (current < 0 || current >= real)
            current = real - 1;
        int next = WheelTabIndex(current, real, steps);
        if (next >= 0 && next != _tabs.SelectedIndex)
            _tabs.SelectedIndex = next;
    }

    // U28: Pull/Run click. Runs the command in the active
    // tab immediately (typed plus Enter via TryRunCommand).
    // Refusal (busy shell, half-typed line, exited shell)
    // shows the reason instead of injecting blindly.
    private void RunClusterCommand(string command)
    {
        TabPage? page = _tabs.SelectedTab;
        TerminalControl? term = page == null
            ? null : TabTerminal(page);
        if (term == null)
            return;
        if (!term.TryRunCommand(command, out string error))
        {
            MessageBox.Show(error, "Less Retarded Powershell",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        term.Focus();
    }

    private void PickFolder()
    {
        TabPage? page = _tabs.SelectedTab;
        TerminalControl? term = page == null
            ? null : TabTerminal(page);
        if (term == null)
            return;
        using (var dialog = new FolderBrowserDialog())
        {
            // MyComputer is This PC: every drive, no assumption
            // about where she is headed. No InitialDirectory, which
            // would override the root and start somewhere narrower.
            dialog.RootFolder = Environment.SpecialFolder.MyComputer;
            dialog.Description = "Pick a folder for this tab";
            dialog.UseDescriptionForTitle = true;
            dialog.ShowNewFolderButton = false;
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                term.Focus();
                return;
            }
            if (!term.TryChangeDirectory(dialog.SelectedPath, out string error))
            {
                MessageBox.Show(error, "Less Retarded Powershell",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            term.Focus();
        }
    }

    private async void StartSelfUpdate()
    {
        FlushNote();
        SaveSession();
        string canonical = Environment.ProcessPath ?? string.Empty;
        bool dev = BinaryUpdate.IsDevInstall(canonical, SelfUpdate.RepoDir,
            SelfUpdate.DefaultGitExe, SelfUpdate.DefaultDotnetExe);
        _updateButton.Enabled = false;
        try
        {
            if (dev)
            {
                // Penny path (U13): git pull, rebuild, restart.
                if (!SelfUpdate.TryStartHelper(out string devError))
                    throw new InvalidOperationException(devError);
                Close();
                return;
            }
            // Binary path (U30): no git, no compiler. Check the
            // latest GitHub Release, download and verify while
            // the terminal stays open, then hand the staged
            // build to the helper for the swap and restart.
            _updateButton.Text = "...";
            BinaryUpdate.ReleaseInfo? release =
                await BinaryUpdate.CheckLatestAsync(AppPaths.AppDir);
            if (release == null)
                throw new InvalidOperationException(
                    "No downloadable release found yet.");
            if (BinaryUpdate.CompareVersions(
                    release.Version, BinaryUpdate.CurrentVersion) <= 0)
            {
                MessageBox.Show(
                    "Already on the newest version (" +
                    BinaryUpdate.CurrentVersion + ").",
                    "Less Retarded Powershell",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            BinaryUpdate.StagedUpdate staged =
                await BinaryUpdate.DownloadAndStageAsync(release, AppPaths.AppDir,
                    text => BeginInvoke(new Action(() =>
                        _updateToolTip.SetToolTip(_updateButton, text))));
            FlushNote();
            SaveSession();
            if (!BinaryUpdate.TryStartApplyHelper(staged, out string error))
                throw new InvalidOperationException(error);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Update did not happen, terminal left open: " + ex.Message,
                "Less Retarded Powershell",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!IsDisposed)
            {
                _updateButton.Text = "U";
                _updateButton.Enabled = true;
            }
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        FlushNote();
        SaveSession();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // U29: drop this window pages from the static registry
        // so disposed terminals are never handed back out.
        foreach (TabPage page in _tabs.TabPages)
            _terminals.Remove(page);
        base.OnFormClosed(e);
    }

    /// <summary>
    /// Rename a tab and save the session immediately. The dialog is
    /// the usual path in; this method is the underlying operation
    /// (and what the harness drives). An empty title is ignored.
    /// The title is stored verbatim — SaveSession strips a trailing
    /// " (exited)" so a dead tab never restores with that suffix.
    /// </summary>
    public void RenameTab(TabPage page, string title)
    {
        if (title.Length == 0)
            return;
        page.Text = title;
        LayoutMain();
        if (page == _tabs.SelectedTab)
            ApplyNoteTitle(page);
        SaveSession();
    }

    private void RenameTab(TabPage page)
    {
        using (var dialog = new RenameDialog(page.Text))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            RenameTab(page, dialog.TabTitle);
        }
    }

    /// <summary>
    /// U16 duplicate title: finn-game becomes finn-game (1), then
    /// finn-game (2), using the lowest unused number. A trailing
    /// " (exited)" never becomes part of the name, and duplicating
    /// finn-game (1) continues the same family instead of making
    /// finn-game (1) (1).
    /// </summary>
    internal static string NextDuplicateTitle(string sourceTitle, IEnumerable<string> existingTitles)
    {
        string root = SessionStore.StripExitedSuffix(sourceTitle).Trim();
        if (root.Length == 0)
            root = "PowerShell";
        int open = root.LastIndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && root.EndsWith(")", StringComparison.Ordinal)
            && int.TryParse(root.Substring(open + 2, root.Length - open - 3), out int parsed)
            && parsed > 0)
        {
            root = root.Substring(0, open).TrimEnd();
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string title in existingTitles)
            used.Add(SessionStore.StripExitedSuffix(title).Trim());
        for (int n = 1; ; n++)
        {
            string candidate = root + " (" + n + ")";
            if (!used.Contains(candidate))
                return candidate;
        }
    }

    private void DuplicateTab(TabPage source)
    {
        // Same directory, fresh session, numbered copy of the
        // source title. U19: new stable identity seeded with a
        // snapshot of source history, then fully independent.
        TerminalControl? term = TabTerminal(source);
        string? dir = term != null ? term.CurrentDirectory : null;
        if (string.IsNullOrEmpty(dir))
            dir = term != null ? term.StartingDirectory : null;
        var titles = new List<string>();
        foreach (TabPage page in _tabs.TabPages)
            titles.Add(page.Text);
        string duplicateId = Guid.NewGuid().ToString("D");
        if (term != null)
        {
            new HistoryStore(AppPaths.AppDir, duplicateId)
                .ReplaceAll(term.HistorySnapshot());
            // U21: note snapshot too, then independent. Flush
            // first so unsaved keystrokes are in the snapshot.
            FlushNote();
            new NoteStore(AppPaths.AppDir, duplicateId).Save(
                new NoteStore(AppPaths.AppDir, term.TabId).Load());
        }
        NewTab(dir, NextDuplicateTitle(source.Text, titles), duplicateId);
    }

    private void CloseTab(TabPage page)
    {
        TerminalControl? term = TabTerminal(page);
        // U21: flush, but never delete the note file. An orphan
        // notes/<guid>.txt is cheap; a destroyed note is not.
        FlushNote();
        if (term != null && _noteTabId == term.TabId)
            _noteTabId = null;
        _tabs.TabPages.Remove(page);
        _terminals.Remove(page);
        term?.Dispose();
        page.Dispose();
        SyncTerminalVisibility();
        // Closing can unwrap a row; host reclaims the height.
        LayoutMain();
        SaveSession();
        if (RealTabCount() == 0)
            Close();
        else
            ShowNoteForSelected();
    }

    private int RealTabCount() => _tabs.TabPages.Count;

    private void Tabs_SelectedIndexChanged(object? sender, EventArgs e)
    {
        // Activation owns the keyboard. Without this, focus can
        // remain with the tab strip or prior control after a click,
        // making Up look like it belongs to the wrong tab.
        // U32: repaint the whole strip so the previously active
        // tab loses its glow and the new one gains it; native
        // owner-draw invalidation alone can leave the old tab lit.
        _tabStrip.Invalidate();
        SyncTerminalVisibility();
        ShowNoteForSelected();
        TabPage? page = _tabs.SelectedTab;
        TerminalControl? term = page == null ? null : TabTerminal(page);
        if (term != null && IsHandleCreated)
            BeginInvoke(new Action(() => term.Focus()));
    }

    private static Color Blend(Color a, Color b, double amountOfA) =>
        Color.FromArgb(255,
            (int)(a.R * amountOfA + b.R * (1 - amountOfA)),
            (int)(a.G * amountOfA + b.G * (1 - amountOfA)),
            (int)(a.B * amountOfA + b.B * (1 - amountOfA)));

    // U32 obvious active tab (Penny Dec 26 2026 ~05:23 EST):
    // with a bunch of unrenamed tabs all named PowerShell, the
    // U23 cue (full color vs 78 percent blend, 1px white
    // outline) was too subtle to match the strip to the
    // terminal below. The active tab now GLOWS by luminance
    // and shape, never hue alone (protan-safe): fill
    // brightened toward white while inactive tabs dim hard
    // toward the wash, a thick white border with a dark inner
    // line so it reads on bright fills too, translucent white
    // glow insets, bold title, and a solid white marker bar
    // along the bottom edge. Any one cue survives identical
    // titles and identical colors; together they are
    // unmissable. Pure helpers, harness-tested (U32Test).
    internal static Color TabFillFor(Color tab, bool selected) =>
        selected
            ? Blend(tab, Color.White, 0.62)
            : Blend(tab, TerminalControl.WashColor, 0.38);

    internal static int TabBorderWidthFor(bool selected) =>
        selected ? 4 : 1;

    // U33 Penny: big obvious colored square border around
    // active tab, thick yellow, distinct from white/gray
    // cell borders of inactive tabs.
    internal static Color TabBorderColorFor(bool selected) =>
        selected ? Color.Yellow : Color.FromArgb(110, 110, 110);

    internal static int TabMarkerHeightFor(bool selected) =>
        selected ? 5 : 0;

    internal static FontStyle TabFontStyleFor(bool selected) =>
        selected ? FontStyle.Bold : FontStyle.Regular;

    private void TabStrip_Paint(object? sender, PaintEventArgs e)
    {
        for (int i = 0; i < _tabRects.Length
                && i < _tabs.TabPages.Count; i++)
            DrawTab(e.Graphics, i, _tabRects[i]);
    }

    private void DrawTab(Graphics g, int index, Rectangle rect)
    {
        TabPage page = _tabs.TabPages[index];
        bool selected = _tabs.SelectedIndex == index;
        // U23 tab color coding kept, U32 separation widened:
        // selected brightened, unselected dimmed. Text flips
        // black/white by fill luminance so every color stays
        // readable.
        Color tab = TabColors.Parse(TabColorHex(page));
        Color fill = TabFillFor(tab, selected);
        using (Brush b = new SolidBrush(fill))
            g.FillRectangle(b, rect);
        if (selected)
        {
            // Glow: translucent white insets just inside the
            // border, strongest at the edge, fading inward.
            for (int i = 0; i < 3; i++)
            {
                int inset = 3 + i;
                using Pen glow = new Pen(
                    Color.FromArgb(110 - i * 35, 255, 255, 255), 1);
                g.DrawRectangle(glow,
                    rect.X + inset, rect.Y + inset,
                    rect.Width - 1 - inset * 2,
                    rect.Height - 1 - inset * 2);
            }
        }
        int borderWidth = TabBorderWidthFor(selected);
        using (Pen outline = new Pen(
            TabBorderColorFor(selected), borderWidth))
        {
            // Pen centers on the path; inset by half the width
            // so the thick active border stays inside the tab
            // rect and never paints over a neighbor.
            int half = borderWidth / 2;
            g.DrawRectangle(outline,
                rect.X + half, rect.Y + half,
                rect.Width - 1 - half * 2,
                rect.Height - 1 - half * 2);
        }
        if (selected)
        {
            // Dark inner line: white border alone vanishes on
            // the brightest fills (yellow); the plum-dark line
            // inside it keeps the frame visible on any color.
            using Pen inner = new Pen(Color.FromArgb(26, 16, 36), 1);
            g.DrawRectangle(inner,
                rect.X + 5, rect.Y + 5,
                rect.Width - 11, rect.Height - 11);
            // Marker bar along the bottom edge: shape cue that
            // works even at a glance across a full strip.
            int marker = TabMarkerHeightFor(selected);
            using Brush bar = new SolidBrush(Color.White);
            g.FillRectangle(bar,
                rect.X + 3, rect.Bottom - marker - 1,
                rect.Width - 6, marker);
        }
        // Title sits above the marker bar on the active tab.
        Rectangle textRect = selected
            ? new Rectangle(rect.X, rect.Y,
                rect.Width, rect.Height - TabMarkerHeightFor(true))
            : rect;
        using Font font = new Font(_tabs.Font,
            TabFontStyleFor(selected));
        TextRenderer.DrawText(g, page.Text, font, textRect,
            TabColors.TextOn(fill),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    // U34 pure hit test, harness-tested: every painted
    // rect center and edge selects its own tab, points
    // outside all rects select nothing.
    internal static int TabHitIndex(
        Rectangle[] rects, Point location)
    {
        for (int i = 0; i < rects.Length; i++)
            if (rects[i].Contains(location))
                return i;
        return -1;
    }

    private int TabIndexAt(Point location)
    {
        // Self-healing: recompute rects from the strip's
        // current width before hit testing, so a stale
        // rect array can never make painted tabs
        // unclickable or click the wrong tab.
        if (_tabStrip.Width > 0)
            BalanceTabs(_tabStrip.Width);
        int index = TabHitIndex(_tabRects, location);
        return index < _tabs.TabPages.Count ? index : -1;
    }

    private void Tabs_MouseDown(object? sender, MouseEventArgs e)
    {
        int index = TabIndexAt(e.Location);
        if (index < 0)
            return;
        if (e.Button == MouseButtons.Left)
        {
            // U23: clicking the already-selected tab fires no
            // SelectedIndexChanged, so focus stayed in the note
            // box and Up looked like lost history. A tab click
            // always hands the keyboard to that terminal.
            _tabs.SelectedIndex = index;
            _tabStrip.Invalidate();
            SyncTerminalVisibility();
            ShowNoteForSelected();
            FocusSelectedTerminal();
            return;
        }
        if (e.Button != MouseButtons.Right)
            return;
        _tabMenuTarget = _tabs.TabPages[index];
        ShowTabMenu(e.Location);
    }

    private void ShowTabMenu(Point location)
    {
        ContextMenuStrip menu = BuildTabMenu();
        menu.Show(_tabStrip, location);
    }

    private ContextMenuStrip BuildTabMenu()
    {
        var menu = new ContextMenuStrip();
        GhostMenus.Apply(menu);
        var newTab = new ToolStripMenuItem("New Tab");
        newTab.ForeColor = Color.White;
        newTab.Click += (s, e) => NewTab();
        menu.Items.Add(newTab);

        var duplicate = new ToolStripMenuItem("Duplicate Tab");
        duplicate.ForeColor = Color.White;
        duplicate.Click += (s, e) =>
        {
            if (_tabMenuTarget != null)
                DuplicateTab(_tabMenuTarget);
        };
        menu.Items.Add(duplicate);

        var close = new ToolStripMenuItem("Close Tab");
        close.ForeColor = Color.White;
        close.Click += (s, e) =>
        {
            if (_tabMenuTarget != null)
                CloseTab(_tabMenuTarget);
        };
        menu.Items.Add(close);

        var rename = new ToolStripMenuItem("Rename");
        rename.ForeColor = Color.White;
        rename.Click += (s, e) =>
        {
            if (_tabMenuTarget != null)
                RenameTab(_tabMenuTarget);
        };
        menu.Items.Add(rename);

        menu.Items.Add(new ToolStripSeparator());

        var openLog = new ToolStripMenuItem("Open Log");
        openLog.ForeColor = Color.White;
        openLog.Click += (s, e) => OpenLogFor(_tabMenuTarget);
        menu.Items.Add(openLog);

        var saveLog = new ToolStripMenuItem("Save Log As");
        saveLog.ForeColor = Color.White;
        saveLog.Click += (s, e) => SaveLogAsFor(_tabMenuTarget);
        menu.Items.Add(saveLog);

        menu.Items.Add(new ToolStripSeparator());

        // U23/U25 color swatches: one row of 7 between dividers,
        // below Save Log As and above Start with Windows. The
        // panel left edge aligns with menu text start and its
        // right edge with the end of "Start with Windows" text,
        // with the same blank gap on the right the menu already
        // has (U26 margin fix in BuildSwatchHost).
        var colorLabel = new ToolStripMenuItem("Tab Color");
        colorLabel.ForeColor = Color.White;
        colorLabel.Enabled = false;
        menu.Items.Add(colorLabel);
        menu.Items.Add(BuildSwatchHost(menu));

        menu.Items.Add(new ToolStripSeparator());

        // Start with Windows (U9): checkable toggle. Checked =
        // the Startup shortcut exists. The app never re-creates
        // the shortcut on startup, so unchecking (deleting it)
        // turns autostart off for good.
        var startWithWindows = new ToolStripMenuItem("Start with Windows");
        startWithWindows.ForeColor = Color.White;
        startWithWindows.CheckOnClick = true;
        startWithWindows.Checked = TaskbarIdentity.StartupShortcutExists();
        startWithWindows.Click += (s, e) =>
        {
            bool want = startWithWindows.Checked;
            bool ok = want
                ? TaskbarIdentity.EnsureStartupShortcut()
                : TaskbarIdentity.RemoveStartupShortcut();
            if (!ok)
            {
                // Revert the check mark: the operation failed, so
                // the state did not change.
                startWithWindows.Checked = !want;
            }
        };
        menu.Items.Add(startWithWindows);

        return menu;
    }

    private ToolStripControlHost BuildSwatchHost(ContextMenuStrip menu)
    {
        const int cols = 7;
        int textWidth = TextRenderer.MeasureText(
            "Start with Windows", menu.Font).Width;
        // Taller than wide even at Penny DPI, where the menu
        // text (and therefore each cell) is wider.
        int rowHeight = Math.Max(30, Math.Max(120, textWidth) / cols + 8);
        var panel = new Panel
        {
            Width = Math.Max(120, textWidth),
            Height = rowHeight,
            BackColor = TerminalControl.WashColor,
            Margin = new Padding(0),
            Cursor = Cursors.Hand
        };
        panel.Paint += (s, e) =>
        {
            string current = _tabMenuTarget == null
                ? string.Empty : TabColorHex(_tabMenuTarget);
            int cellW = panel.Width / cols;
            for (int i = 0; i < TabColors.Palette.Length; i++)
            {
                int x = (i % cols) * cellW;
                int y = (i / cols) * rowHeight;
                // Taller than wide, big enough to click.
                var rect = new Rectangle(x + 2, y + 2, cellW - 4, rowHeight - 4);
                Color fill = TabColors.Parse(TabColors.Palette[i].Hex);
                using (Brush b = new SolidBrush(fill))
                    e.Graphics.FillRectangle(b, rect);
                using (Pen pen = new Pen(Color.FromArgb(150, 150, 150)))
                    e.Graphics.DrawRectangle(pen, rect.X, rect.Y,
                        rect.Width - 1, rect.Height - 1);
                if (string.Equals(current, TabColors.Palette[i].Hex,
                        StringComparison.OrdinalIgnoreCase))
                    TextRenderer.DrawText(e.Graphics, "\u2713", menu.Font, rect,
                        TabColors.TextOn(fill),
                        TextFormatFlags.HorizontalCenter
                        | TextFormatFlags.VerticalCenter
                        | TextFormatFlags.NoPrefix);
            }
        };
        panel.MouseClick += (s, e) =>
        {
            int cellW = panel.Width / cols;
            int col = e.X / Math.Max(1, cellW);
            int row = e.Y / rowHeight;
            int index = row * cols + col;
            if (_tabMenuTarget == null || index < 0
                || index >= TabColors.Palette.Length)
                return;
            _tabMenuTarget.Tag = TabColors.Palette[index].Hex;
            _tabStrip.Invalidate();
            if (_tabMenuTarget == _tabs.SelectedTab)
                ApplyNoteTitle(_tabMenuTarget);
            SaveSession();
            menu.Close();
        };
        panel.MouseMove += (s, e) =>
        {
            int cellW = panel.Width / cols;
            int index = (e.Y / rowHeight) * cols + e.X / Math.Max(1, cellW);
            if (index >= 0 && index < TabColors.Palette.Length)
                _updateToolTip.SetToolTip(panel, TabColors.Palette[index].Name);
        };
        // U26 (Penny Dec 23 2026 screenshot): the dropdown layout
        // already places this host at the menu text left edge
        // (after the image margin), so the old 36 px left margin
        // double-counted the gutter and left a black unselectable
        // square one swatch wide left of the yellow swatch.
        // Swatches scoot one cell left; panel spans text start to
        // the end of "Start with Windows". Right margin equals
        // the left gutter width, so menu width is gutter + text
        // + gutter: blank space matches both sides and the
        // centered separator lines end exactly at the text end.
        var host = new ToolStripControlHost(panel)
        {
            AutoSize = false,
            Width = panel.Width,
            Height = panel.Height,
            Margin = new Padding(0, 2,
                GhostMenus.ImageMarginWidth(menu), 2),
            Padding = new Padding(0)
        };
        return host;
    }

    private void OpenLogFor(TabPage? page)
    {
        if (page == null)
            return;
        TerminalControl? term = TabTerminal(page);
        if (term == null)
            return;
        string path = term.LogPath;
        if (!File.Exists(path))
        {
            MessageBox.Show("Log file not found yet: " + path,
                "Less Retarded Powershell",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not open the log: " + ex.Message,
                "Less Retarded Powershell",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveLogAsFor(TabPage? page)
    {
        if (page == null)
            return;
        TerminalControl? term = TabTerminal(page);
        if (term == null)
            return;
        string path = term.LogPath;
        if (!File.Exists(path))
        {
            MessageBox.Show("Log file not found yet: " + path,
                "Less Retarded Powershell",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using (var dialog = new SaveFileDialog())
        {
            dialog.Filter = "Log files (*.log)|*.log|All files (*.*)|*.*";
            dialog.FileName = Path.GetFileName(path);
            dialog.Title = "Save a copy of the tab log";
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                // Copy only. The live session keeps appending to its
                // original log file, untouched.
                File.Copy(path, dialog.FileName, overwrite: true);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not save the log copy: " + ex.Message,
                    "Less Retarded Powershell",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.T)
        {
            NewTab();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.W)
        {
            TabPage? current = _tabs.SelectedTab;
            if (current != null)
                CloseTab(current);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.Tab)
        {
            CycleTab(e.Shift ? -1 : 1);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
    }


    private void BuildNotePanel()
    {
        _notePanel.BackColor = TerminalControl.WashColor;
        _noteTitle.Dock = DockStyle.Top;
        // U25: Label AutoSize defaults true and shrinks a
        // docked label to its font height - about half the
        // tab bar. Off, so Height = full tab-bar height.
        _noteTitle.AutoSize = false;
        _noteTitle.Height = TopBarHeight();
        _noteTitle.Font = _tabs.Font;
        _noteTitle.ForeColor = Color.White;
        _noteTitle.BackColor = Color.FromArgb(26, 34, 48);
        _noteTitle.TextAlign = ContentAlignment.MiddleLeft;
        _noteTitle.Padding = new Padding(8, 0, 0, 2);
        _noteTitle.Text = "Note";
        _noteBox.Dock = DockStyle.Fill;
        _noteBox.Multiline = true;
        _noteBox.AcceptsReturn = true;
        _noteBox.AcceptsTab = true;
        _noteBox.WordWrap = true;
        _noteBox.ScrollBars = ScrollBars.Vertical;
        _noteBox.MaxLength = 0;
        _noteBox.BorderStyle = BorderStyle.None;
        _noteBox.BackColor = TerminalControl.WashColor;
        _noteBox.ForeColor = Color.White;
        _noteBox.Font = new Font("Consolas", 12f);
        // A plain TextBox owns its keys: Ctrl+A selects the note
        // only, typing never reaches a shell, and the form tab
        // shortcuts do not fire from in here.
        _noteBox.TextChanged += (s, e) =>
        {
            if (_noteLoading)
                return;
            _noteDirty = true;
            _noteSaveTimer.Stop();
            _noteSaveTimer.Start();
        };
        _notePanel.Controls.Add(_noteBox);
        _notePanel.Controls.Add(_noteTitle);
        Controls.Add(_notePanel);

        _noteSaveTimer.Interval = 400;
        _noteSaveTimer.Tick += (s, e) => FlushNote();

        _noteSplitter.BackColor = Color.FromArgb(90, 90, 90);
        _noteSplitter.Cursor = Cursors.VSplit;
        _noteSplitter.MouseDown += (s, e) => _noteDragging = true;
        _noteSplitter.MouseUp += (s, e) =>
        {
            if (!_noteDragging)
                return;
            _noteDragging = false;
            SaveSession();
        };
        _noteSplitter.MouseMove += (s, e) =>
        {
            if (!_noteDragging)
                return;
            int x = PointToClient(Cursor.Position).X;
            if (ClientSize.Width > 0)
                _noteWidthRatio = Math.Max(0.15, Math.Min(0.60,
                    (double)(ClientSize.Width - x - 6) / ClientSize.Width));
            LayoutMain();
        };
        Controls.Add(_noteSplitter);

        _noteToggle.Text = "Note";
        _noteToggle.Appearance = Appearance.Button;
        _noteToggle.FlatStyle = FlatStyle.Flat;
        _noteToggle.BackColor = TerminalControl.WashColor;
        _noteToggle.ForeColor = Color.White;
        _noteToggle.FlatAppearance.BorderColor = Color.FromArgb(150, 150, 150);
        _noteToggle.FlatAppearance.CheckedBackColor = Color.FromArgb(42, 52, 68);
        _noteToggle.TextAlign = ContentAlignment.MiddleCenter;
        _noteToggle.TabStop = false;
        _noteToggle.Checked = _noteVisible;
        _updateToolTip.SetToolTip(_noteToggle,
            "Show or hide this tab sidecar note. Every tab has its own.");
        _noteToggle.CheckedChanged += (s, e) =>
        {
            _noteVisible = _noteToggle.Checked;
            LayoutMain();
            if (!_noteToggleLoading)
                SaveSession();
        };
        _noteToggle.MouseWheel += Tabs_MouseWheel;
        Controls.Add(_noteToggle);
        _noteToggle.BringToFront();
    }

    private void LayoutMain()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 0 || h <= 0)
            return;
        _noteTitle.Height = NoteTitleHeight();
        // Notes pane width is queried live every layout:
        // window resize and splitter drag both land here, so
        // the strip rewraps against the current sidebar width,
        // never a stale one (U29).
        int hostWidth;
        if (_noteVisible)
        {
            int note = Math.Max(240, Math.Min((int)(w * 0.60),
                (int)Math.Round(w * _noteWidthRatio)));
            _noteWidth = note;
            _notePanel.Visible = true;
            _noteSplitter.Visible = true;
            _notePanel.Bounds = new Rectangle(w - note, 0, note, h);
            _noteSplitter.Bounds = new Rectangle(w - note - 6, 0, 6, h);
            hostWidth = w - note - 6;
        }
        else
        {
            _notePanel.Visible = false;
            _noteSplitter.Visible = false;
            hostWidth = w;
        }
        // Strip gets only the width tabs may actually use:
        // host width minus the + Pull Run Note CD U cluster.
        // Native Multiline then wraps at the true threshold,
        // second/third/fourth rows as needed, no cap.
        int clusterWidth = ClusterWidthFor(ClusterButtonWidth());
        int stripWidth = TabStripWidthFor(hostWidth, clusterWidth);
        BalanceTabs(stripWidth);
        int stripHeight = TopBarHeight();
        // Hidden model can never overlay the strip.
        _tabs.Bounds = new Rectangle(-10000, -10000, 1, 1);
        _tabStrip.Bounds = new Rectangle(
            0, 0, stripWidth, stripHeight);
        PlaceCluster(hostWidth, stripHeight);
        // Strip frontmost over terminal host; cluster
        // buttons sit right of stripWidth, never under it.
        _tabStrip.BringToFront();
        // Terminal keeps the full host width, cluster column
        // included, below however many tab rows there are.
        _terminalHost.Bounds = new Rectangle(
            0, stripHeight, hostWidth, Math.Max(0, h - stripHeight));
    }

    private void FlushNote()
    {
        _noteSaveTimer.Stop();
        if (!_noteDirty || _noteTabId == null)
            return;
        new NoteStore(AppPaths.AppDir, _noteTabId).Save(_noteBox.Text);
        _noteDirty = false;
    }

    private void ShowNoteForSelected()
    {
        TabPage? page = _tabs.SelectedTab;
        TerminalControl? term = page == null
            ? null : TabTerminal(page);
        if (page == null || term == null)
            return;
        if (_noteTabId == term.TabId)
        {
            ApplyNoteTitle(page);
            return;
        }
        FlushNote();
        if (_noteTabId != null)
        {
            int line = _noteBox.IsHandleCreated
                ? (int)SendMessage(_noteBox.Handle,
                    EmGetFirstVisibleLine, IntPtr.Zero, IntPtr.Zero)
                : 0;
            _noteViews[_noteTabId] =
                (_noteBox.SelectionStart, _noteBox.SelectionLength, line);
        }
        _noteTabId = term.TabId;
        ApplyNoteTitle(page);
        string text = new NoteStore(AppPaths.AppDir, term.TabId).Load()
            .Replace("\r\n", "\n").Replace("\n", "\r\n");
        _noteLoading = true;
        try
        {
            _noteBox.Text = text;
            _noteDirty = false;
            if (_noteViews.TryGetValue(term.TabId, out var view))
            {
                int start = Math.Min(view.Start, _noteBox.TextLength);
                _noteBox.Select(start,
                    Math.Min(view.Length, _noteBox.TextLength - start));
                if (_noteBox.IsHandleCreated && view.Line > 0)
                    SendMessage(_noteBox.Handle, EmLineScroll,
                        IntPtr.Zero, (IntPtr)view.Line);
            }
            else
            {
                _noteBox.Select(0, 0);
            }
        }
        finally
        {
            _noteLoading = false;
        }
    }

    private void CycleTab(int direction)
    {
        int real = RealTabCount();
        if (real <= 1)
            return;
        TabPage? selected = _tabs.SelectedTab;
        if (selected == null)
            return;
        int index = _tabs.TabPages.IndexOf(selected);
        if (index < 0)
            return;
        int next = index + direction;
        if (next >= _tabs.TabPages.Count)
            next = 0;
        if (next < 0)
            next = _tabs.TabPages.Count - 1;
        _tabs.SelectedIndex = next;
    }
}

/// <summary>
/// Small input dialog for renaming a tab. TextBox prefilled with the
/// current title; OK with a non-empty name renames, Cancel does
/// nothing. TabTitle trims the input, so a whitespace-only name
/// counts as empty and is ignored by RenameTab.
/// </summary>
internal sealed class RenameDialog : Form
{
    private readonly TextBox _textBox;

    public string TabTitle => _textBox.Text.Trim();

    public RenameDialog(string currentTitle)
    {
        Text = "Rename tab";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = TerminalControl.WashColor;
        ForeColor = Color.White;

        // U16: no fixed outer Size. At Penny's DPI the title bar
        // ate most of the old 140 px and clipped the text box and
        // buttons. The layout owns the client area and the form
        // grows around the real scaled controls.
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var label = new Label
        {
            Text = "Tab name:",
            AutoSize = true,
            ForeColor = Color.White,
            BackColor = TerminalControl.WashColor,
            Margin = new Padding(0, 0, 0, 6)
        };
        _textBox = new TextBox
        {
            Text = currentTitle,
            Width = 380,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 12)
        };
        _textBox.SelectAll();
        var ok = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            AutoSize = true,
            MinimumSize = new Size(84, 32),
            Margin = new Padding(8, 0, 0, 0)
        };
        var cancel = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            MinimumSize = new Size(84, 32),
            Margin = new Padding(8, 0, 0, 0)
        };
        AcceptButton = ok;
        CancelButton = cancel;

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(14),
            Margin = new Padding(0),
            BackColor = TerminalControl.WashColor
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(label, 0, 0);
        layout.Controls.Add(_textBox, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        Controls.Add(layout);
    }
}

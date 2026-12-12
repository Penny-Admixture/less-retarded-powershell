using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace LessRetardedPowershell;

/// <summary>
/// Main window: a tab control with one PowerShell tab per page, plus a
/// "+" tab that opens a new tab. Tab shortcuts live here (KeyPreview):
/// Ctrl+T new tab, Ctrl+W close tab, Ctrl+Tab / Ctrl+Shift+Tab switch.
/// Right-clicking a tab name shows the tab menu.
/// </summary>
public sealed class MainForm : Form
{
    private const string ShellCommand = "powershell.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null\"";

    private readonly TabControl _tabs = new TabControl();
    private readonly TabPage _plusTab = new TabPage("+");
    private TabPage? _tabMenuTarget;

    public MainForm()
    {
        Text = "Less Retarded Powershell";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new System.Drawing.Size(1000, 650);
        KeyPreview = true;

        _tabs.Dock = DockStyle.Fill;
        _tabs.SelectedIndexChanged += Tabs_SelectedIndexChanged;
        _tabs.MouseDown += Tabs_MouseDown;
        _tabs.TabPages.Add(_plusTab);
        Controls.Add(_tabs);

        KeyDown += MainForm_KeyDown;

        NewTab();
    }

    private TerminalControl? TabTerminal(TabPage page)
    {
        if (page.Controls.Count == 0)
            return null;
        return page.Controls[0] as TerminalControl;
    }

    private void NewTab()
    {
        var page = new TabPage("PowerShell");
        var term = new TerminalControl();
        term.Dock = DockStyle.Fill;
        term.ProcessExited += (s, e) =>
        {
            if (!IsDisposed)
                page.Text = "PowerShell (exited)";
        };
        page.Controls.Add(term);
        // Insert before the "+" tab, which always stays last.
        _tabs.TabPages.Insert(_tabs.TabPages.Count - 1, page);
        _tabs.SelectedTab = page;
    }

    private void DuplicateTab(TabPage source)
    {
        // Same shell, fresh session. In Unit 1 every tab runs the same
        // PowerShell command line, so a duplicate is just a new tab.
        _ = source;
        NewTab();
    }

    private void CloseTab(TabPage page)
    {
        if (page == _plusTab)
            return;
        TerminalControl? term = TabTerminal(page);
        _tabs.TabPages.Remove(page);
        term?.Dispose();
        page.Dispose();
        if (RealTabCount() == 0)
            Close();
    }

    private int RealTabCount()
    {
        int count = 0;
        foreach (TabPage page in _tabs.TabPages)
        {
            if (page != _plusTab)
                count++;
        }
        return count;
    }

    private void Tabs_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_tabs.SelectedTab == _plusTab)
            NewTab();
    }

    private void Tabs_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
            return;
        for (int i = 0; i < _tabs.TabPages.Count; i++)
        {
            TabPage page = _tabs.TabPages[i];
            if (page == _plusTab)
                continue;
            if (!_tabs.GetTabRect(i).Contains(e.Location))
                continue;
            _tabMenuTarget = page;
            ShowTabMenu(e.Location);
            return;
        }
    }

    private void ShowTabMenu(System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        var newTab = new ToolStripMenuItem("New Tab");
        newTab.Click += (s, e) => NewTab();
        menu.Items.Add(newTab);

        var duplicate = new ToolStripMenuItem("Duplicate Tab");
        duplicate.Click += (s, e) =>
        {
            if (_tabMenuTarget != null)
                DuplicateTab(_tabMenuTarget);
        };
        menu.Items.Add(duplicate);

        var close = new ToolStripMenuItem("Close Tab");
        close.Click += (s, e) =>
        {
            if (_tabMenuTarget != null)
                CloseTab(_tabMenuTarget);
        };
        menu.Items.Add(close);

        menu.Items.Add(new ToolStripSeparator());

        var openLog = new ToolStripMenuItem("Open Log");
        openLog.Click += (s, e) => OpenLogFor(_tabMenuTarget);
        menu.Items.Add(openLog);

        var saveLog = new ToolStripMenuItem("Save Log As");
        saveLog.Click += (s, e) => SaveLogAsFor(_tabMenuTarget);
        menu.Items.Add(saveLog);

        menu.Show(_tabs, location);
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
        // Skip the "+" tab, which is always last.
        if (next >= _tabs.TabPages.Count - 1)
            next = 0;
        if (next < 0)
            next = _tabs.TabPages.Count - 2;
        _tabs.SelectedIndex = next;
    }
}

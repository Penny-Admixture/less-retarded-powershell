# Less Retarded PowerShell

A tabbed PowerShell terminal for Windows that is not retarded.
Made by Penny. Installed for Elliott to learn the shell in.

## Why this one

Stock PowerShell punishes you: scrollback is capped, selecting text
is a mouse expedition, and right-click pastes when you wanted a menu.
This one fixes that:

- Ctrl+T new tab, Ctrl+W close tab, Ctrl+Tab switch tabs.
  Each tab is its own PowerShell session.
- Ctrl+A selects the ENTIRE tab history, all the way back to when
  the tab opened. Then right-click the selection and pick Copy.
- Unbounded scrollback. Every line is kept, and also written live
  to a per-tab log file in
  %LOCALAPPDATA%\LessRetardedPowershell\logs\
  Nothing is ever deleted for you. Your logs are yours.
- Right-click NEVER pastes. It opens a menu: Copy / Select All on
  selected text, Paste / Select All with no selection.
  Paste is Ctrl+V.
- Ctrl+C is copy, always. To interrupt a running command use
  Ctrl+Shift+C.
- Up/Down arrows walk this tab's own command history, kept
  across restarts.
- Every tab has a sidecar note panel (Note button) that autosaves.
  Typing in the note never reaches the shell. Good for writing
  down what a command did.
- Tab colors: right-click a tab name, pick a swatch.

## First commands to try

    Get-ChildItem
    Get-Date
    echo "hello shell"
    Get-Help Get-ChildItem

## The U button

The U button is self-update. It needs the source repo and git,
which this install does not have yet, so do not press U for now.
Updates arrive as a new installer from Penny. Nothing breaks if
you press it; it will fail safe and relaunch this version.

## Uninstall

Windows Settings > Apps > Less Retarded PowerShell > Uninstall,
or the Start Menu uninstall entry. Logs and notes in
%LOCALAPPDATA%\LessRetardedPowershell\ are left alone on purpose.

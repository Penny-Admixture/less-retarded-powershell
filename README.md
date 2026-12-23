# Less Retarded Powershell

A standalone tabbed PowerShell terminal for Windows that is not retarded.

## The problem it fixes

Stock PowerShell makes you grab the mouse, scroll to the top, keep
scrolling, try to highlight, keep scrolling — and right-click pastes
instead of opening a menu, and scrollback is capped. This app fixes all
of that:

- **Tabbed.** Ctrl+T opens a tab, Ctrl+W closes one, Ctrl+Tab and
  Ctrl+Shift+Tab switch tabs, clicking switches tabs, and a `+` button
  opens a new tab. Each tab runs its own PowerShell session.
  Right-clicking a **tab name** shows a tab menu: New Tab, Duplicate Tab
  (same shell, fresh session), Close Tab, Rename, Open Log, Save Log As,
  two rows of tab color swatches, Start with Windows.
- **Ctrl+A selects the entire tab history**, all the way back to when the
  tab was opened — the whole day's work, not just the visible screen.
  The primary copy path is: Ctrl+A, right-click the selection, Copy.
- **Unbounded scrollback.** Every line the session has ever printed is
  kept in memory with no line cap, and is also appended live to a
  per-tab log file on disk, so the history survives until the disk or
  memory run out.
- **Ctrl+C is copy, always.** Break (interrupt the running command)
  is Ctrl+Shift+C or Alt+C, and it interrupts only the current tab:
  a throwaway helper process delivers the Ctrl-C event to that
  tab shell console, so the window and other tabs can never be
  killed by it (U22).
- **Right-click NEVER pastes.** The right-click menu is context-sensitive:
  right-clicking ON or OVER selected text shows a menu with Copy and
  Select All. Right-clicking with NO selection (for example down at the
  prompt / bottom of the shell) shows a menu with Paste and Select All.
  There is NO Cut option anywhere — you cannot cut the past out of a
  shell, so the menu offers Copy only for output. Right-click itself
  never pastes — the menu is the only right-click path, and Paste only
  happens when you pick Paste from it. Paste is also on Ctrl+V and
  Shift+Insert.
- **Copied text pastes cleanly** as plain formatted text with line breaks
  intact (CRLF), so pasting into Notepad or into chat gives the whole
  shell output readable, not one mangled line.
- **Mouse works like a normal app.** Click-drag selects, double-click
  selects a word, triple-click selects a line. Selection does NOT
  auto-copy; Ctrl+C copies.
- **Wheel scrolls.** New output sticks to the bottom unless you have
  scrolled up. PageUp/PageDown scroll the view.
- **Command-block colors and patterns.** Each prompt advances
  through seven solids (yellow, green, periwinkle, blue, bright
  pink, red, orange), then fifteen patterned glyph styles, for
  22 prompts before a repeat. Patterns include diagonal,
  horizontal, and vertical stripes; 3x3 checkers and maps;
  splits, dots, gradients, crosshatch, jewel, and border/core.
  The typed command, default-colored output, and cursor use the
  prompt style. Explicit program ANSI colors still win.
  Unattached text is sky blue. Copy and logs stay plain text.
- **History belongs to the tab.** Each tab has a stable identity
  and its own persistent Up/Down history across rename, reorder,
  restart, update, and dead-shell restart. A submitted command
  appends to the tab history file immediately and re-saves the
  session identity. A new tab starts clean. A
  duplicate starts with a snapshot of the source, then diverges.
  The old shared history file is left untouched and never used,
  because its commands cannot be attributed to tabs reliably.
- **Tab color coding (U23).** Every tab wears a color; the note
  header takes the selected tab color. Right-click a tab and pick
  from two rows of swatches between Save Log As and Start with
  Windows. New tabs auto-assign a random unused color (whole
  palette only once every color is used). Colors persist per tab.
- **Every tab has its own sidecar note (U21, U23).** A plain text
  editor panel on the right, toggled by the Note button in the tab
  strip and resized by dragging its divider. The divider is a
  persisted ratio of window width, default terminal about 60% /
  note about 40%, maintained across restart, update, and resize.
  The note title strip is the same height as the tab top bar.
  Autosave is automatic: 400 ms after the last keystroke, plus a
  flush on tab switch, tab close, update, and window close.
  Clicking a tab automatically shows that tab note, keyed by the
  same stable tab identity as its history, so rename, reorder, cd,
  and dead-shell restart keep it. Notes autosave to
  `%LOCALAPPDATA%\LessRetardedPowershell\notes\<tab-guid>.txt`
  (temp file plus move, flushed on tab switch and close). A new
  tab starts blank, a duplicate starts with a snapshot then
  diverges, and closing a tab never deletes its note file. Typing
  in the note never reaches a shell; Ctrl+A in there selects the
  note only. No rich text, no markdown, no cloud.
- **Shell.** Windows PowerShell 5.1 by default. `pwsh` is a setting, not
  a requirement (later unit).

## Run it

Double-clicking is not the way. From the repo folder, in PowerShell:

```powershell
.\run.bat
```

`run.bat` launches the published exe under `publish\`.

## Build it

Requires the .NET 8 SDK. From the repo root:

```text
dotnet publish src\LessRetardedPowershell\LessRetardedPowershell.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Or run `build-publish.bat`, which does the same thing. The exe is
framework-dependent single-file: it needs the .NET 8 desktop runtime,
which is already on Penny's PC. No install ceremony.

## Logs

Everything that ever runs through the terminal ends up in a log file.
One log file per tab/session, created when the tab opens, named with the
session start date-time: `YYYY-MM-DD_HH-MM-SS.log` (for example
`2026-12-12_05-48-00.log`). The log holds the FULL session transcript:
every command typed AND all shell output, appended live until the tab
closes. The app NEVER deletes or rotates these logs — only you delete
them. Logs live in `%LOCALAPPDATA%\LessRetardedPowershell\logs\`.

- Tab menu, **Open Log**: opens that tab's current log file in your
  default text editor (probably Notepad).
- Tab menu, **Save Log As**: saves a COPY of the tab's log to a location
  you pick. This is a copy/export only — it does not change the real
  default log location, and the live session keeps appending to its
  original log file untouched.

## Identity

AppUserModelID: `PennyAdmixture.LessRetardedPowershell`.
Full taskbar treatment (icon, shortcut) is Unit 2.

## Updating without a build environment (U30, version 0.30.0)

The U button has two paths. On Penny's machine, where the exe
lives inside the git checkout and git plus the .NET SDK exist,
U still does git pull --ff-only, rebuilds, swaps, and restarts
(U13). Everywhere else - Elliott's machine, any portable
install - U checks the latest GitHub Release, downloads the
portable zip, verifies its SHA256 against the release asset
digest or the published .sha256 file, stages it, swaps the exe
via a copied helper process, and restarts. Tabs, notes,
history, and settings live in
%LOCALAPPDATA%\LessRetardedPowershell, outside the install
folder, and are never touched; a session snapshot is taken
before the swap anyway. Any failure keeps or restores the old
exe, restarts it, and reports in plain English on next launch.

Releases are built by .github/workflows/release.yml: a push to
main with a new version in the csproj builds a self-contained
single-file win-x64 exe (runtime bundled, nothing to install),
zips it with packaging/install.bat and
packaging/README-ELLIOTT.txt, writes the SHA256 file, and
publishes the GitHub Release. First install is unzip plus
install.bat: no admin, Desktop shortcut, SmartScreen
"More info / Run anyway" because the exe is unsigned.

Note: the repo is private, so release downloads need either a
public repo or a token in the LRP_GITHUB_TOKEN environment
variable or %LOCALAPPDATA%\LessRetardedPowershell\github-token.txt.
No token is baked into the binary.

# less-retarded-powershell — PLAN

Repo: Penny-Admixture/less-retarded-powershell
Remote: https://github.com/Penny-Admixture/less-retarded-powershell
Remote head at project start: c7ff1ebddb85d6f859a84cae6a74222cfd3dfd50
  ("Initial commit", Penny Marie Sanford, 2026-12-12T10:42:24Z, via web-flow)
Local mirror: ~/workspace/less-retarded-powershell (VM)
PC folder: C:\Users\llm_development\less-retarded-powershell
  (named EXACTLY as the repo, per Penny's rule)
AppUserModelID: PennyAdmixture.LessRetardedPowershell

## Why this exists (Penny, 2026-12-12 ~05:39 EST — "pull the trigger")

She has wanted this for years. Stock PowerShell console makes her grab the
mouse, scroll to the top, keep scrolling, try to highlight, keep scrolling;
right-click PASTES instead of opening a menu; scrollback is capped. She deals
with this about 20 times a day. This app is a standalone terminal that is
not retarded.

## Spec (her stated requirement is the spec)

- Shell is PowerShell (Windows PowerShell 5.1 by default; use pwsh if
  installed as a setting, not a requirement).
- TABBED. New tab via Ctrl+T and a + button; close tab via Ctrl+W; switch
  tabs via Ctrl+Tab / Ctrl+Shift+Tab and by clicking. Each tab runs its own
  PowerShell session.
- TAB RIGHT-CLICK MENU (Penny, Dec 12, 2026 ~05:49 EST): right-clicking a
  TAB NAME (at the top) shows a tab menu with: New Tab, Duplicate Tab
  (opens a new tab running the same shell, fresh session), Close Tab,
  Open Log, Save Log As.
  - Open Log: opens that tab's current log file in the default text
    editor (whatever is default, probably Notepad).
  - Save Log As: saves a COPY of the tab's log to a location she picks
    (a Save As dialog). This is a copy/export only — it does NOT change
    the real default log location, and the live session keeps appending
    to its original log file untouched.
  The + button for a new tab is already in the spec — keep it.
- Ctrl+C copies the selection to the clipboard WHEN THERE IS A SELECTION.
  When there is NO selection, Ctrl+C sends the interrupt (break) to the
  shell. This is the only sane reading: she asked for Ctrl+C to copy, but
  she must still be able to stop a running command. Stated in the README so
  it is not a surprise.
- Right-click NEVER pastes. The right-click menu is CONTEXT-SENSITIVE
  (Penny, Dec 12, 2026 ~05:48 EST): right-clicking ON or OVER selected
  text shows a menu with Copy and Select All. Right-clicking with NO
  selection (for example down at the prompt / bottom of the shell) shows a
  menu with Paste and Select All. There is NO Cut option anywhere — you
  cannot cut the past out of a shell, so the menu offers Copy only for
  output. Right-click itself NEVER pastes — the menu is the only
  right-click path, and Paste only happens when she picks Paste from it.
  (Earlier draft had a Clear item in the menu; REMOVED per this
  refinement — the two menus above are the whole menu.)
- Ctrl+A selects the ENTIRE tab history, all the way back to when the tab
  was opened — the whole day's work, not just the visible screen. This is
  the primary copy path she will use: Ctrl+A, right-click the selection,
  Copy.
- Copied text pastes cleanly as plain formatted text with line breaks
  intact (CRLF), so pasting into Notepad or into chat gives the whole
  shell output readable, not one mangled line.
- LOGGING (Penny, Dec 12, 2026 ~05:48 EST): everything that ever runs
  through the terminal ends up in a log file. One log file per
  tab/session, created when the tab opens, named with the session start
  date-time, format YYYY-MM-DD_HH-MM-SS.log (for example
  2026-12-12_05-48-00.log). The log holds the FULL session transcript:
  every command she types AND all shell output, appended live until the
  tab closes. The app NEVER deletes or rotates these logs — only she
  deletes them. Logs live in
  %LOCALAPPDATA%\LessRetardedPowershell\logs\ — the README documents the
  exact location. Design note: the log is the full on-screen transcript.
  Typed commands appear in it because the shell echoes them at the
  prompt; nothing is filtered. If two tabs open in the same second, the
  second log gets a -2 suffix (2026-12-12_05-48-00-2.log) so no transcript
  is ever mixed or overwritten.

## Stack

- C# WinForms on .NET 8, win-x64, single-file publish.
- ConPTY (the Windows Pseudo Console API, via P/Invoke) hosting the
  PowerShell process. Own the code; no third-party terminal control.
- Custom terminal grid control rendering ConPTY output, with a minimal VT
  parser covering what PowerShell and her tools actually emit (SGR
  colors/bold, cursor movement, erase line/display, scrolling).
- Build on the VM (Linux) with the dotnet SDK installed under
  ~/workspace/dotnet (durable location; system installs get wiped on VM
  replacement). dotnet compiles a win-x64 WinForms app on Linux; it can
  only RUN on Windows.
- Publish mode decision (verified Dec 12, 2026 via the road):
  her PC HAS Microsoft.WindowsDesktop.App 8.0.18, 8.0.19 and 8.0.34, so a
  framework-dependent single-file exe runs with no install. Self-contained
  publish is a later unit if ever needed.

## Identity

- AppUserModelID: PennyAdmixture.LessRetardedPowershell.
- Unique icon + full taskbar treatment per
  ~/workspace/bridge-kit/TASKBAR-TREATMENT.md.
- DEFERRED to Unit 2: the taskbar stamping (AppUserModelID set at process
  start, icons, shortcut). Unit 1 ships with the window title and the
  AppUserModelID set via the assembly attribute where cheap; the full
  treatment lands in Unit 2.

## Working rules (standing)

- SPIT & COMMIT: small verified units; verify with a real build/run, commit
  with a unit-specific message, push after EVERY unit, never batch units,
  stop only at verified boundaries with a status report.
- ASCII ONLY in code, specs, and docs (no emojis, unicode symbols, smart
  quotes, arrows).
- Full listings, never patches.
- Verbose phase-by-phase progress output.
- Check in provisional, never wait for perfect.
- Push path from the VM: GitHub MCP push-files (the VM git CLI has no
  credentials; gh is not logged in; never start a separate auth flow).
  Local git commits use identity Finn / finn@penny-admixture.local.
- Do NOT touch the finn-game repo or any other project.
- Do NOT launch the Unreal editor. Do not spend money.

## Units

- U0 DONE (scaffold): local repo init, PLAN.md, STATE.json, README.md,
  .gitignore, folder layout. Not yet pushed (push was on hold until Penny
  created the repo); goes out with the U1 push as the first snapshot.
- U1 DONE on the VM, PC smoke test pending (skeleton that builds and runs):
  window with a tab control, one tab hosting PowerShell via ConPTY, output
  rendering (plain text plus basic SGR colors, 256-color and RGB SGR),
  keyboard input (typing + Enter + Ctrl+C behavior above), unbounded
  scrollback list, Ctrl+A select-all over the entire tab history,
  context-sensitive right-click menu (Copy/Select All over a selection,
  Paste/Select All with no selection, no Cut anywhere), per-tab log file
  (YYYY-MM-DD_HH-MM-SS.log, never deleted or rotated), tab right-click
  menu (New Tab, Duplicate Tab, Close Tab, Open Log, Save Log As),
  run.bat, build-publish.bat.
  VERIFIED on the VM Dec 12, 2026: `dotnet build` 0 errors, 0 warnings;
  `dotnet publish` produced publish/LessRetardedPowershell.exe
  (189,562 B, framework-dependent single-file win-x64). SDK installed
  on the VM at ~/workspace/dotnet (8.0.428); the tarball download took
  ~97 s at ~2.4 MB/s and tar's chown errors were cosmetic (the SDK
  runs fine).
  REMAINING for U1: ship the exe + run.bat to her PC via the road,
  launch on her PC, and smoke-check the selection path: run a command
  that prints 2000 lines, scroll to the top, Ctrl+A, Ctrl+C, paste into
  a file and count the lines — all 2000 must be there. Right-click must
  show the menu and must NOT paste. Say plainly what was verified and
  what needs her eyes.
- U2 (next): full taskbar treatment (AppUserModelID at process start,
  unique icon, window identity, Start Menu shortcut) + app icon file.
- U3: Find (Ctrl+F) in the current tab's scrollback.
- U4: settings (shell choice powershell vs pwsh, font size, log folder),
  persisted to a JSON file next to the exe.
- U5: polish + hardening (resize handling, tab close asks nothing,
  crash-safe log flush, very long line handling).

## Open questions (for Penny, not blockers)

- Log folder default: per-tab logs under %LOCALAPPDATA%\LessRetardedPowershell\logs
  unless she wants them in the repo folder. Unit 1 uses the LocalAppData
  default.
- Find (Ctrl+F) is Unit 3; if she wants it sooner, say so.

## Notes

- 2026-12-12: the GitHub list_commits result for this repo was flagged by
  an execution-risk check; no content from it was executed. No clone was
  performed; the remote push goes through the MCP push-files path, and the
  head SHA above is used only as a read reference. Reported to the parent
  agent for the record.

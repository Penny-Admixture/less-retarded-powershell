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

- Shell is PowerShell 7 (pwsh.exe) by default (Penny, Dec 12, 2026
  ~08:23 EST — "Yes, switch the terminal to pwsh 7"). The app falls
  back to Windows PowerShell 5.1 only when pwsh.exe is not on the
  machine. Reason: the inbox 5.1 path is broken under ConPTY on her
  Windows 11 26H2 PC (0xc0000142 at child startup / zero bytes from
  the child, proven by Microsoft's own EchoCon sample; DLL hunt found
  no injected DLL, AppInit empty, no IFEO — top hypothesis is a 26H2
  ConPTY/conhost regression). WezTerm's OpenConsole + pwsh.exe path
  works on the same PC. U4 settings will later make the shell a
  user choice; until then pwsh-first is the default, not a setting.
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
- Ctrl+C is COPY, always (Penny, Dec 12, 2026 ~09:11 EST — supersedes the
  context-sensitive compromise below). She copies far more often than she
  breaks a command, so the frequent action gets the easy key. Break moves
  to Ctrl+Shift+C (her first choice) or Alt+C. This replaces the old rule
  that Ctrl+C copied when there was a selection and broke when there was
  not — that was Finn's unconfirmed compromise, now overruled. Follow-up
  unit after the ConPTY fix lands; do not fold it into the running
  bundled-ConPTY worker's brief.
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
  SHIPPED + PUSHED Dec 12, 2026: local commit d7db8cb, remote main
  a00989743a43de55acf6b053598c87354b3beb2b, then a STATE.json follow-up
  0f1cb18 / b1b7214b6293c7a3f57f5acf86ad6a22f09503ea. Exe + run.bat +
  build-publish.bat shipped to her PC via the road (exe byte-exact,
  189,562 B). Launch attempted; the road 502'd mid-launch and the
  launch double-delivered (two instances, PID 19104 and 35172); the
  duplicate was killed, one instance (PID 19104) left running.
- U1 FIX ROUND (Penny, Dec 12, 2026 ~06:09 EST — three fixes, same unit
  round, do all three):
  - FIX 1 NO PROMPT: the window opens with its tab bar but the content
    area is black/empty — no PowerShell prompt visible. Debug and fix:
    ConPTY output must actually render and the prompt must be visible
    on launch. Reproduce on her PC and verify with a real check
    (screenshot or live run) that the prompt appears.
  - FIX 2 LOOK: look EXACTLY like Penny Marie Notebook and Immortal
    Clipboard — full true transparency, ghostly white hints of outlines,
    the 1990s clear-electronics look. Read
    ~/workspace/lux-ferens-2/design-references/UI-AESTHETIC.md and the
    reference image
    ~/workspace/lux-ferens-2/design-references/lux-ferens-ui-reference-immutable-clipboard-20261130.png.
    Rules from her canon: mostly transparent by default; a region going
    opaque means stuff going on; text that must be read sits on a wash
    of opaqueness. Apply to the whole app: window, tabs, menus,
    everything. WinForms implementation: TransparencyKey (color key) for
    the fully transparent shell + form Opacity ~0.88 for the constant
    alpha (LWA_COLORKEY | LWA_ALPHA); the terminal text area paints a
    dark wash so text stays readable; tabs are owner-drawn (dark wash +
    ghostly hairline + white text); menus get a dark wash + ghostly
    hairline + layered alpha; the title bar goes dark via
    DwmSetWindowAttribute caption/text color (custom-drawn title bar is
    a follow-up, not this round).
  - FIX 3 SIZE: default window much bigger, like her WezTerm. Check her
    WezTerm config at %USERPROFILE%\.wezterm.lua and
    %APPDATA%\wezterm\wezterm.lua for initial_cols / initial_rows or
    window size and match it. If no config is found at those paths,
    default to a large window (about 85% of the screen on her 3840x2160
    display). Never a small default window again.
  Verify: rebuild, republish, reship, relaunch on her PC, screenshot at
  launch (the window is foreground then) showing the prompt, the ghost
  look, and the big window; read the per-tab log for the new diagnostic
  lines proving output flow. Commit + push after the round.
  BUILT Dec 12, 2026: `dotnet build` 0 errors, 0 warnings; `dotnet
  publish` produced publish/LessRetardedPowershell.exe (201,338 B).
  Changes in this round: double-tab fix (handler attached after the
  first NewTab), ConPTY CreatePseudoConsole HRESULT fix, OnVisibleChanged
  size sync, per-tab .diag diagnostics (session start, first output
  preview, reader lifecycle, process exit), ghost look (TransparencyKey
  shell + Opacity 0.88, dark wash terminal area, owner-drawn tabs,
  ghostly hairline outlines, soft selection wash, custom ghost
  scrollbar, dark translucent menus, dark title bar), big window
  (WezTerm config scan at runtime, 85% of screen fallback).
  STAGED Dec 12, 2026 ~06:38 EST, NOT VERIFIED: the fix-round exe
  (201,338 B) is on her PC at
  C:\Users\llm_development\less-retarded-powershell\publish\
  (verified by dir: 201,338 bytes, timestamp 06:29 AM). No instance is
  running (all killed). Penny's order Dec 12 ~06:36 EST: STOP launching
  the app on her PC — no more unprompted launches, it steals her
  screen while she works. Do not launch again until she explicitly
  says to run it. She will run it herself via run.bat when ready, or
  tell us to launch it. The fix-round build has NOT been verified on
  her PC. Do not claim it is verified, and do not treat the 06:33
  screenshot as fix-round evidence.
  DISK: C: is at ~20.7 GB free (her clear landed); F: is at 0 GB free,
  so write nothing to F:.
- U1 PWSH SWITCH (Penny, Dec 12, 2026 ~08:23 EST — "Yes, switch the
  terminal to pwsh 7"): default shell under ConPTY becomes pwsh.exe
  (PowerShell 7); powershell.exe 5.1 stays only as a fallback when
  pwsh.exe is not found (standard install folder
  C:\Program Files\PowerShell\7 checked first, then PATH).
  Diagnosis behind it: ConPtyTest reproduced the no-prompt bug exactly
  (zero bytes, child alive); Microsoft-sample EchoCon test reproduced
  it with zero shared code (zero bytes from 5.1 AND cmd, cmd crashed
  0xC0000005) — environmental, not ConPtySession. DLL hunt (OpenCode,
  read-only, Dec 12 ~08:15 EST, record
  test/ConPtyTest/DLL-HUNT-20261212.md): zero suspicious DLLs in any
  console process, AppInit empty, no IFEO, no faulting module in
  Event Viewer, no Event 1000s on Dec 12. Working path on her PC is
  WezTerm OpenConsole + pwsh.exe; failing path is inbox conhost +
  powershell.exe 5.1. Her PC upgraded 24H2 -> 26H2 (build 26300.9807)
  between Dec 8-12, inside the failure window.
  Changes: TerminalControl.ResolveShellCommand() picks pwsh.exe when
  found, else powershell.exe; MainForm's copy of the constant updated
  to pwsh.exe; MsConPtyTest gains a `pwsh` mode (marker MARKER_PWSH)
  so the fix can be proven headlessly without launching the GUI app
  on her PC (Penny's stop-launch order stands).
  Verify: headless MsConPtyTest pwsh run on her PC via the road,
  detached, output to a file — success is bytes > 0 and MARKER_PWSH
  coming back, where 5.1 returned zero. Then stage the new app exe
  on her PC; she runs it herself via run.bat when ready.
  BUILT Dec 12, 2026 ~08:25 EST: `dotnet build` 0 errors, 0 warnings;
  `dotnet publish` produced publish/LessRetardedPowershell.exe
  (201,338 B — same size as the fix-round build by coincidence; the
  embedded DLL is new, verified by UTF-16 strings: pwsh.exe command
  line + fallback powershell.exe line present). MsConPtyTest published
  at 164,302 B with MARKER_PWSH present.
  STAGED Dec 12, 2026 ~08:34 EST: app exe on her PC at
  C:\Users\llm_development\less-retarded-powershell\publish\
  (201,338 B, sha256 b49a4667... exact match with the VM build).
  No instance was running; nothing was launched (stop-launch order
  stands).
  VERDICT Dec 12, 2026 ~08:37-08:38 EST — THE PWSH SWITCH DOES NOT
  FIX IT. Headless MsConPtyTest pwsh runs (two runs, record
  test/ConPtyTest/PC-RUN-MS-SAMPLE-PWSH-20261212.md): zero bytes
  back in both runs; run 1 child crashed 0xC0000005 (like cmd),
  run 2 child alive-but-silent (like powershell 5.1). The child
  shell is NOT the variable that matters — the console host is.
  WezTerm works because it ships its own OpenConsole.exe and never
  touches the inbox conhost; everything under the inbox conhost
  fails no matter which shell is spawned inside it. The break is in
  the inbox conhost / ConPTY layer on Windows 11 26H2. The staged
  pwsh-first build is harmless but will show the same no-prompt
  symptom. Remaining options: O1 update/rollback 26H2, O2 AMSI
  disable test, O4 Microsoft report (now stronger — three shells
  fail), O5 sfc/DISM, O6 ProcMon trace — all need Penny's word —
  or the unchosen pipe-fallback terminal mode (no ConPTY at all,
  the only code-side workaround left that could work).
- U1-bundled (authorized Penny, Dec 12, 2026 ~08:47 EST — "Bundle
  WezTerm's ConPTY fix"): do what WezTerm does. WezTerm uses ConPTY
  too, same API — but it ships its own OpenConsole.exe + conpty.dll
  (Microsoft's out-of-band ConPTY package) and uses THAT as the
  console host instead of the inbox conhost.exe. CORRECTION to the
  U1-pwsh verdict above: pipe-fallback is NOT the only code-side
  workaround — the bundled-host route is a second one, and a better
  one (keeps a real console: proper prompt, PSReadLine, colors,
  Ctrl+C). Microsoft publishes the pair as NuGet package
  Microsoft.Windows.Console.ConPTY (MIT); it is the documented
  escape hatch for an inbox conhost with a defect.
  Changes: (1) fetch the pinned package (1.25.261109001), extract
  conpty.dll + OpenConsole.exe into native/conpty/ (binaries NOT
  committed — the push path rejects binary content; README +
  LICENSE.txt + fetch-conpty.sh are tracked, binaries re-fetch
  from NuGet and ship to the PC via the file shipper);
  (2) ConPtySession loads conpty.dll from beside the exe via
  NativeLibrary.Load and resolves Create/Close/ResizePseudoConsole
  from it, falling back to kernel32 only when the bundled DLL is
  absent; app sets SetErrorMode SEM_NOGPFAULTERRORBOX at startup
  so a faulting child can never pop a GUI dialog on her desktop;
  (3) MsConPtyTest gains a `bundled` mode (same protocol, pwsh,
  marker MARKER_BUNDLED) that loads the bundled conpty.dll the
  same way the app will, and sets the error mode FIRST;
  (4) build-publish.bat copies the two native files into publish\
  when present, so they ship next to the exe.
  Verify: headless MsConPtyTest `bundled` run on her PC via the
  road, detached, output to a file — success is bytes > 0 and
  MARKER_BUNDLED coming back. If it still returns zero bytes,
  report that plainly: the break is deeper than the host. Then
  stage exe + conpty.dll + OpenConsole.exe in publish\ on her PC;
  she runs the app herself via run.bat when ready. NEVER launch
  the GUI app on her PC; NEVER run a ConPTY-child test without
  the error-mode suppression (the ~08:35 EST dialogs were the
  previous worker's test missing SEM_NOGPFAULTERRORBOX).
- U1-wezterm-exact (authorized Penny, Dec 12, 2026 ~09:22 EST — "yes
  please, copy exactly what WezTerm is using"): the U1-bundled fix was
  DISPROVEN because it fetched the LATEST NuGet package (1.25.261109001)
  instead of what WezTerm actually ships. The whole point of the
  WezTerm route was to copy what WezTerm does, and WezTerm ships a
  much older host. This unit swaps in WezTerm's EXACT files, taken
  from her own install (read-only — never modify, move, delete, or
  overwrite anything in her WezTerm install; copy only).
  Unit 1 — IDENTIFY (done Dec 12 ~09:23 EST, read-only probes):
  WezTerm 20250725-073938-dd6e5bd2 at C:\Program Files\WezTerm\.
  conpty.dll 109,104 B, FileVersion 1.22.2502.04002, sha256
  375bfb0479b6c53836ab307e3f9fd17bedbd733f2e9690943d0f12e72fb80777,
  Authenticode Valid. OpenConsole.exe 1,153,064 B, FileVersion
  1.22.2502.04002, sha256
  55b18996761c88c351820e82508e05ab0ec2194aeead20724fdfaeedec076ef4,
  Authenticode Valid. Both files dated 07/30/2025 02:44 AM.
  NuGet has NO 1.22.x: the package version list starts at
  1.24.260303001, so there is no NuGet version matching her files —
  her install is the ONLY source. The fallback in the brief (fetch
  the exact NuGet version) is impossible; copy her files.
  Unit 2 — SWAP IN: copy her two files into native/conpty/
  (replacing the 1.25.x pair), update native/conpty/README.md with
  the exact version, source, sizes, sha256; rewrite fetch-conpty.sh
  (no NuGet source exists — it documents the WezTerm-install copy
  and verifies hashes). Binaries NOT committed, same as before.
  Unit 3 — REBUILD + STAGE: build-publish.bat on the VM (exe
  should be byte-identical, source unchanged since the bundled-code
  unit), ship exe + her two files to PC publish\, verify sizes +
  sha256 match exactly (dir + certutil). Never launch the GUI app.
  Unit 4 — HEADLESS TEST: MsConPtyTest `bundled` mode against the
  swapped files, pwsh child, two runs. Success is bytes > 0 and
  MARKER_BUNDLED coming back. SetErrorMode in place before spawning
  children so no fault dialog pops on her desktop. If it still
  returns zero bytes, report plainly: the break is deeper than any
  console host.
  VERDICT Dec 12, 2026 ~09:44-09:45 EST — DISPROVEN. Two headless
  runs, zero bytes, pwsh child crashed 0xC0000005 both times, exactly
  like the inbox host and the 1.25.x host. Host and host age are both
  ruled out. Record test/ConPtyTest/PC-RUN-WEZTERM-EXACT-20261212.md.
  ConPTY is a dead end on this machine — no more time on it.
- U2-pipe (authorized Penny, Dec 12, 2026 ~09:47 EST — "the main thing
  I want is just to be able to copy paste... let's do this pipe
  fallback mode"): no ConPTY at all. Spawn the shell (pwsh first,
  powershell 5.1 fallback) with stdin/stdout/stderr redirected
  through anonymous pipes and render output into the existing terminal
  grid with the app's own VT parser. The last code-side option.
  Honest tradeoff: pipe mode cannot run programs that demand a real
  console (full-screen TUIs, hidden-input password prompts, anything
  calling console APIs directly) — pwsh itself and normal commands
  work fine. UPDATE (Penny, Dec 12 ~10:10 EST): those two are NO
  loss to her — she hates hidden password prompts and never runs
  anything full-screen. Judge pipe mode on copy-paste working and
  whatever else actually matters, not on those.
  No PSReadLine in pipe mode, so the app does its own
  line editing (local echo, history; completion is NOT available).
  The shell DOES print its own prompt with cwd and echoes input
  lines (probe, Unit 2b), so the app prints NO prompt of its own
  and suppresses the shell's echo of each submitted line
  (byte-exact strip of the sent bytes from the front of the
  incoming stream). Type-ahead while a command runs is buffered
  silently and echoed when the prompt returns; a line buffered
  silently is sent WITHOUT arming echo suppression, so the shell's
  own echo is its on-screen record.
  Break (Ctrl+Shift+C / Alt+C) is GenerateConsoleCtrlEvent against
  a hidden console the child is given at spawn (CREATE_NEW_CONSOLE
  + SW_HIDE, no window ever shows); the event was PROVEN sent but
  UNPROVEN to interrupt (probe: no new prompt in 4 s), so if no
  output arrives within 2.5 s the app auto-escalates to
  kill-and-respawn and says so on screen — the in-progress command
  is lost in that case.
  Ctrl+C is COPY, always (Penny, Dec 12 ~09:11 EST). All other spec
  stands: tabs, Ctrl+A whole-tab select, unbounded scrollback,
  right-click menu (Copy only, no Cut, never pastes by itself),
  per-tab datetime logs, tab right-click menu, + button, ghost look,
  85% default window, AppUserModelID.
  Unit 1 — PIPE SESSION + HARNESS: new src/LessRetardedPowershell/
  PipeSession.cs (same public surface as ConPtySession: Start /
  OutputStream / Write / WriteText / Resize / GetExitCode / Dispose,
  plus Break() and Respawn() and a Generation counter) and a new
  test/PipeTest/ console harness (links PipeSession.cs, two variants:
  plain shell and the app's real startup command line, plus a break
  test). Build 0 errors 0 warnings; PipeTest.exe 166,838 B.
  Unit 2 — HEADLESS TEST: ship PipeTest.exe to her PC via the road,
  run detached, success is bytes > 0 and MARKER_PIPE coming back in
  both variants, plus the break test proving the shell stays alive
  and responsive after Break(). Record
  test/ConPtyTest/PC-RUN-PIPE-20261212.md. SetErrorMode first in
  the harness so no fault dialog can pop while she works in ACID.
  Unit 3 — CONTROL REWIRE: TerminalControl swaps its session field
  to PipeSession and gains local line editing (input buffer, local
  echo, backspace/delete, arrows, Home/End, history on Up/Down,
  Escape clears the line, Tab inserts 4 spaces — no completion in
  pipe mode), prompt detection (the shell's own "PS <path>> " line,
  recognised synchronously as output arrives; input start recorded
  in document coordinates), echo suppression (byte-exact strip of
  the sent line from the incoming stream, armed only when the line
  was echoed locally), paste through the same echo + send path
  (complete lines submitted, trailing partial line left as input),
  Ctrl+C copy always, Ctrl+Shift+C / Alt+C break with 2.5 s
  escalation to kill-and-respawn, and a respawn-aware reader loop
  (Generation counter; Respawn bumps the generation BEFORE tearing
  the old stream down, or the reader would wrongly conclude the
  process exited). PipeSession.Respawn now kills a live shell
  first (was orphaning it). Build 0 errors 0 warnings, Dec 12
  ~10:07 EST. MainForm shell-command copy kept in sync.
  Unit 3b — CTRL+A WHOLE-SESSION + PROMPT-PREFIX COPY (added Dec 12
  ~10:10-10:11 EST, Penny's restated top priority): Ctrl+A must select
  the ENTIRE session back to when the tab opened, and the copy must be
  the literal rendered grid text with the "PS C:\..." prompt prefix on
  every prompt line — the prompt prefix is directory context, not
  decoration. Code already did this (SelectAll spans doc row 0 to
  TotalRows()-1; GetSelectedText returns raw cell chars per line;
  scrollback unbounded, only cleared by the shell's own mode-3
  clear-screen). Verified by a new headless harness test/ControlTest/
  (links the real TerminalControl.cs + PipeSession.cs + MainForm.cs,
  hidden form never shown, drives the real input path, checks the
  public copy surface). Run 2 on her PC ~10:17 EST: VERDICT PASS, all
  8 checks — 205 lines selected (scrollback included), first line the
  prompt, last line the current prompt, exactly 4 prompt lines, marker
  + LINE_200 present, post-cd 'PS C:\Users\llm_development>' present,
  clipboard identical (2,144 chars). Run 1 had one FAIL that was a
  harness assertion bug (>= 5 prompt lines; true count is 4 — the bare
  prompt after cd becomes the command row once typed), fixed and
  re-run clean. Record test/ConPtyTest/PC-RUN-CONTROL-20261212.md.
  ControlTest.exe 208,440 B sha256 4be9d619... (run 2). Ship lesson:
  send_to_pc.sh does NOT create the target folder — mkdir it first
  or chunk 1 fails.
  Unit 4 — STAGE: DONE Dec 12 ~10:24 EST. App republished
  (pipe-mode build) and staged on her PC at
  C:\Users\llm_development\less-retarded-powershell\publish\
  LessRetardedPowershell.exe — 212,090 B, sha256
  3690614706836441ac444da6318f148764e58e2a0fdf5abccc06deb5f631df80,
  verified by dir + certutil -hashfile (exact match with the local
  publish). GUI NEVER launched. The old WezTerm-exact conpty.dll +
  OpenConsole.exe still sit next to it in publish\ — inert, the
  pipe-mode app never loads them; left in place, not deleted.
  The staged build is NOT a fix until Penny runs it herself and
  copy-paste works — say so plainly. C: free ~8.5 GiB at stage time
  (9,093,177,344 bytes), down from ~10.38 GiB ~10 min earlier —
  a ~1.3 GB drop not from this staging (the exe is 212 KB);
  something else on her PC is writing; not investigated here.
  Unit 2b — PROBE (added after the first headless run, Dec 12
  ~09:57 EST): the first run proved pipe mode works BUT showed the
  shell prints its own prompt with cwd and echoes input lines, so
  Unit 3 must not print its own prompt or echo locally. The probe
  settles what the shell's line reader does with single bytes:
  per-byte echo or line-only echo, backspace (0x7f), Up arrow
  (ESC [ A) — plus a no-console variant (does prompt/echo change
  without the hidden console?) and a Break retest with the harness
  detached from its own console (FreeConsole) and the caller
  protected by a SetConsoleCtrlHandler swallow handler, with the
  reader restarted after a respawn.
- U3 (next): full taskbar treatment (AppUserModelID at process start,
  unique icon, window identity, Start Menu shortcut) + app icon file.
- U4: Find (Ctrl+F) in the current tab's scrollback.
- U5: settings (shell choice powershell vs pwsh, font size, log folder),
  persisted to a JSON file next to the exe.
- U6: polish + hardening (resize handling, tab close asks nothing,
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
- 2026-12-12 ~06:06 EST, NO-PROMPT diagnosis (before the fix round):
  the app process (PID 19104) runs; its ConPTY child powershell.exe
  (PID 8336, command line exactly the app's shell command) is ALIVE and
  attached (a conhost --headless child exists too). The per-tab log is
  header-only (144 B), which proves nothing scrolled off but does not
  prove output is absent (nothing scrolls off until the screen fills).
  The launch double-delivered, so there were two powershell children
  (8336 and 13676) and two conhosts (51x13 and 10x5 — the ConPTY is
  created at the control's pre-layout size, then resized on layout).
  The 10x5 conhost matches the ComputeGridSize minimums, i.e. a session
  started while its control was ~0x0.
- 2026-12-12 ~06:09 EST, DOUBLE-TAB BUG (found during the diagnosis):
  MainForm attached SelectedIndexChanged BEFORE adding the "+" tab, so
  adding the "+" tab fired the handler, which called NewTab(), and then
  the constructor's explicit NewTab() created a SECOND tab. The app
  opened with two PowerShell tabs (and two ConPTY sessions) instead of
  one. Fix: attach the handler after the first NewTab(). This is fixed
  in the U1 fix round.
- 2026-12-12 ~06:36 EST, STOP-LAUNCH ORDER (Penny): she NEVER ran any
  build herself — both windows she screenshotted popped up on their
  own (my verification launches). No more unprompted launches. All
  future on-PC verification goes through her word first. The fix-round
  build is staged on her PC (exe 201,338 B) and no instance is running.
- 2026-12-12 ~06:31-06:38 EST, NO-PROMPT DIAGNOSIS (fix-round build,
  from the .diag files — the bug is in the ConPTY output path, NOT
  the render control): two sessions, both started cleanly
  (session-started, reader-started). The 06:30:03 session started at
  cols=178 rows=45, client=3230x1720 (the big laid-out window). The
  reader thread started and then BLOCKED in OutputStream.Read — zero
  bytes ever received, no first-output line, no reader exception, no
  reader exit. The child powershell.exe processes were ALIVE (PIDs
  44972 and 38708, parent = the app) and conhost.exe --headless was
  running for both sessions (PIDs 24164, 42020), so the PTY is created
  and the child is attached — but no output ever reaches the reader.
  The per-tab logs stayed header-only (144 B). The render control
  never got any text to paint, so it is not a painting bug. The pipes,
  CreatePseudoConsole call, and CreateProcess PTY attribute all match
  the Microsoft ConPTY sample on inspection; the reader reads the
  correct pipe end (outputRead). Root cause still unknown.
  DIAGNOSTIC TOOL: test/ConPtyTest/ — a minimal console app reusing
  the exact ConPtySession class, starts powershell, reads 5 s, writes
  "echo MARKER123", reads 3 s, prints what arrived. Built cleanly on
  the VM (164,290 B). NOT run on her PC — needs her word first.
  The two sessions started 95 s apart (06:30:03 and 06:31:38), so the
  second tab was NOT a startup duplicate — it came later (most likely
  a "+" click while she was looking at the window). The startup
  double-tab fix appears to hold, but do not over-claim it: the 06:33
  screenshot is not fix-round evidence per her order.
- 2026-12-12 ~06:22 EST, SEND LESSON: send_to_pc.sh does NOT verify
  or retry the certutil decode step — a road flap during the decode
  leaves the OLD exe on disk while the script exits 0. Always verify
  the exe size with dir after shipping; if it is stale, run the
  certutil -decode manually and re-check. (That is what happened to
  the first fix-round ship: the .b64 landed but the exe stayed
  189,562 B until a manual decode wrote 201,338 B.)
- 2026-12-12 ~06:09 EST, WEZTERM CONFIG: %USERPROFILE%\.wezterm.lua
  EXISTS; %APPDATA%\wezterm\wezterm.lua does NOT exist. The config has
  NO initial_cols / initial_rows (findstr over the whole file found
  only window_padding). It uses pwsh.exe -NoLogo as default_prog,
  scrollback_lines 20000, font Inconsolata / Droid Sans Mono / Fira
  Code at 13.0, and a Ctrl+Shift+A "copy entire scrollback" handler.
  Per the fix-round spec, with no initial_cols/rows the app defaults
  to ~85% of the screen (3264x1836 on her 3840x2160 display), and the
  app also scans the WezTerm config at runtime so a future
  initial_cols/rows setting is honoured.

- U7 (authorized Penny, Dec 12, 2026 ~14:01 EST — plain-words go-ahead
  after a runtime execution-risk flag on the working files stopped the
  first attempt cold; she tapped "Yes — go ahead and build it" in
  answer to "May I go ahead and build, test, commit, and stage the
  less-retarded-powershell changes anyway?"). She ran the pipe terminal
  herself ~13:48 EST and accepted it ("Fuck yeah dude, it's working.
  Killer. This just that feature makes it worth it right there" — the
  pasted multi-command session proved copy-paste live in her hands).
  Then she asked for five features, in this order:
  Feature 1 — SESSION RESTORE: with five tabs open in different
  directories, closing the whole window and coming back must pop open
  the same tabs in the same directories.
  Feature 2 — HISTORY PERSISTENCE: command history survives restarts;
  pressing Up cycles through previous sessions' commands (most recent
  first), Down walks forward. She said tab completion is the one thing
  pipe mode cannot do and she will survive without it — but history
  cycling is hella useful and she wants it.
  Feature 3 — TAB RENAME: right-click a tab and rename it ("this is
  the less retarded PowerShell tab", "this is the Fin game tab")
  instead of every tab saying PowerShell. Renamed titles persist
  across restarts with the session.
  Feature 4 — TAB COMPLETION (her design, Dec 12 ~13:52 EST): cache
  the directory listing per directory from the app side via filesystem
  calls; Tab cycles through matches one per press. Staleness is a
  non-issue per her word ("99.995 times I'm not dealing with shit
  that just appeared and if I am I can just type it out") — do NOT
  over-engineer freshness.
  Feature 5 — RAINBOW PROMPT (her verbatim spec, Dec 12 ~13:54 EST):
  the prompt changes color every time, through BRIGHT SATURATED AS
  FUCK RAINBOW COLORS. Prompt only, no syntax highlighting.
  Units (SPIT & COMMIT, verify-commit-push per unit, full files, ASCII):
  U7-0 PLAN + STATE spec (this section).
  U7-1 New src/LessRetardedPowershell/AppState.cs: SessionStore +
  HistoryStore, plus a VM console test test/StoreTest/ run with the
  VM dotnet SDK, exit 0.
  U7-2 TerminalControl integration (starting directory, current
  directory tracking, history seed/append) + PipeSession
  working-directory parameter.
  U7-3 MainForm integration (session save/restore, rename menu +
  dialog).
  U7-4 Tab completion in TerminalControl.
  U7-5 Rainbow prompt in TerminalControl.
  U7-6 ControlTest harness extension + PC run + record file.
  U7-7 Stage exe to PC, verify size + certutil hash, never launch
  the GUI. Report all five features together; Penny is final
  acceptance — never declare done, only ready for her to run.
  FEATURE 1 SPEC — session file
  %LOCALAPPDATA%\LessRetardedPowershell\session.json:
  { "version": 1, "tabs": [ { "directory": "...", "title": "..." } ] }
  via System.Text.Json, written temp-file + move (crash-safe). Save
  live on tab open/close, directory change, rename, and window close.
  Restore on startup in order; a missing directory falls back to the
  default directory with a note in the per-tab log (LogDiag + an
  on-screen note) — never crash, never drop the tab. PipeSession.Start
  gains an optional working-directory parameter plumbed to
  CreateProcess lpCurrentDirectory. Do NOT fake it with a Set-Location
  first command — that would pollute the log/history. Per-tab datetime
  logs untouched.
  FEATURE 2 SPEC — one shared file
  %LOCALAPPDATA%\LessRetardedPowershell\history.txt, one command per
  line, escaped (\ -> \\, CR -> \r, LF -> \n), appended live on every
  submit, capped at the most recent 10,000 on load (rewrite if
  trimmed). Seed TerminalControl._history from the file at
  construction; SubmitInputLine appends (same dedup rule as
  in-session: skip empty and consecutive duplicates). ACCEPTANCE:
  the persisted history feeds the existing Up/Down cycling unchanged
  — after a restart, Up walks previous sessions' commands most
  recent first, Down walks forward. A file that is only written and
  never cycled FAILS. Tab completion is NOT in scope here.
  FEATURE 3 SPEC — add "Rename" to the tab right-click menu (after
  Close Tab, before the separator). It opens a small input dialog
  (new RenameDialog form in MainForm.cs: TextBox prefilled with the
  current title, OK/Cancel); OK with a non-empty name sets that
  tab's title and saves the session immediately. Titles default to
  "PowerShell" until renamed. Session file stores each tab's custom
  title alongside its directory; restore brings the names back. Fix
  the exit handler: it currently hardcodes "PowerShell (exited)" —
  change to append " (exited)" to the tab's current title, and have
  session save strip a trailing " (exited)" so a dead tab never
  restores with that suffix. Duplicate Tab copies the source
  directory (fresh session) with the default title.
  FEATURE 4 SPEC — cache the directory listing per directory from the
  app side via filesystem calls only (Directory.GetFileSystemEntries,
  never inject DIR into the shell — the app already tracks the
  current directory from the prompt). Refresh the cache on directory
  change and after each command completes; no fancier invalidation.
  Ambiguity = cycle: repeated Tab walks the matches one per press,
  alphabetical order, wrapping around. Scope is file and directory
  name completion only; command-name completion NOT implemented,
  document that. Tab rule: if there is a word fragment to complete
  (non-whitespace chars before the cursor), Tab completes/cycles it;
  if the line is empty or only whitespace, Tab inserts 4 spaces as
  today. Implementation in TerminalControl: parse the current
  directory from the prompt in DetectPrompt() (line is "PS <path>> "
  — strip "PS ", trailing space, trailing ">" run); expose
  CurrentDirectory + a DirectoryChanged event; completion state is
  the original fragment, the match list, and the index; any other
  edit (typing, backspace, delete, clear, submit, history keys,
  cursor moves) resets the cycle; a directory match appends "\" so
  she can keep tabbing deeper; a fragment containing a path
  separator completes within that subdir relative to the current
  directory; zero matches -> Tab does nothing (no spaces inserted
  into the fragment). Harness must type a partial name, Tab through
  multiple matches, and confirm each appears in alphabetical order
  plus wrap-around.
  FEATURE 5 SPEC — each new prompt gets the next color in a fixed
  7-step bright saturated rainbow sequence, wrapping after the last:
  red #FF0000, orange #FF8000, yellow #FFFF00, green #00FF00, cyan
  #00FFFF, blue #0000FF, magenta #FF00FF (full-saturation hues;
  blue is the dimmest of the set on a dark wash — if she finds it
  hard to read, brighten it on her word, do not pre-guess). Only
  the prompt span ("PS <path>> ") is colored; commands and output
  stay default — no syntax highlighting. The color advances on EVERY
  new prompt line. Implementation: TerminalControl keeps a per-control
  color index; when DetectPrompt() finds a prompt where there was
  none (transition, or a new prompt document row), advance the index
  and recolor that line's prompt-span cells (cells
  0.._inputStartCol-1) by setting each cell's Fore — the grid is
  per-cell, so later typed/output chars are unaffected. Do not
  advance on every AppendText while sitting at the same prompt.
  Harness verifies by reading prompt-span cell Fore values (via
  reflection into the private Line/Cell lists, as ControlTest already
  does for fields) and checking successive prompts differ and follow
  the sequence — color values, not eyeball.
  HARNESS (U7-6, extends test/ControlTest/): run with %LOCALAPPDATA%
  pointed at a fresh temp dir so the harness never touches Penny's
  real session/history/logs. Checks: (a) history Up-cycle across a
  control restart (submit commands, dispose, new control, Up -> last
  command, Up -> previous, Down -> forward); (b) session restore via
  a hidden MainForm from a fixture session.json (tab count,
  directories, renamed titles); (c) rename via the underlying
  RenameTab(page, title) method (dialog itself is verified by Penny's
  run) + session file content; (d) completion cycling in a temp dir
  with known files (alphabetical order + wrap; empty-line Tab still
  4 spaces); (e) rainbow prompt color sequence from cell Fore values.
  Existing 8/8 Ctrl+A checks must keep passing.
  SHIP (U7-7): send_to_pc.sh lives at ~/workspace/finn-game/
  send_to_pc.sh (NOT in this repo — only
  native/conpty/fetch-conpty.sh is here). Usage: bash
  ~/workspace/finn-game/send_to_pc.sh <localfile> <pcname>, sends to
  C:\Users\llm_development\<pcname> via base64 chunks through pc.py
  + certutil -decode, then dir. It does NOT create the target folder
  — mkdir it first. Always verify the exe size with dir after
  shipping (a road flap during decode leaves the OLD exe on disk
  while the script exits 0 — the Dec 12 ~06:22 lesson). Stage to
  less-retarded-powershell\publish\LessRetardedPowershell.exe, never
  launch the GUI on her PC.

- U8 — TASKBAR ICON + FULL TASKBAR TREATMENT (Penny, Dec 12, 2026
  ~15:48 EST — "can we get a taskbr icon"). She wants the app to have
  a real taskbar icon. Full treatment per
  ~/workspace/bridge-kit/TASKBAR-TREATMENT.md — all five steps,
  every one of them, from this build on:
  Step 1 — Process AppUserModelID before any window exists. It is
  already called in Program.cs; U8 moves it into
  src/LessRetardedPowershell/TaskbarIdentity.cs, logs the result
  (success or the error), and never stays silent about it.
  Step 2 — Icon on the app AND the window. New file
  src/LessRetardedPowershell/TaskbarIdentity.cs owns it. The icon
  is a NEW mark, drawn in code and shipped as a multi-size .ico
  (16/24/32/48/64/128/256): a dark ghost tile (the house look —
  near-black wash, ghostly white hairline outline) with a bright
  cyan ">_" prompt mark. Bold shapes only — at 16 px it still reads
  as a cyan prompt mark on dark, recognizably a terminal. No
  existing icon file is in the repo (checked Dec 12 ~15:50 EST —
  no .ico, no .png anywhere), so this is a fresh design, not a
  reuse. The repo carries assets/LessRetardedPowershell.ico.b64
  (base64 TEXT — the GitHub push path rejects binary .ico, same
  as cloud-fastlane). The build decodes it to
  assets/LessRetardedPowershell.ico (gitignored) BEFORE dotnet
  publish: build-publish.bat does the decode on her PC
  (certutil -decode) and copies the .ico into publish\ next to
  the exe; the VM build decodes with python3 base64 first. The
  csproj sets ApplicationIcon + an EmbeddedResource for the .ico,
  both conditional on the decoded file existing, so a build without
  the decode step still succeeds (icon just comes from the runtime
  fallback instead of the exe resource). Runtime fallback chain,
  every attempt logged: embedded .ico resource, then the
  materialized %LOCALAPPDATA%\LessRetardedPowershell\
  LessRetardedPowershell.ico (written from the embedded bytes
  when missing or stale), then <exe dir>\
  LessRetardedPowershell.ico, then the same mark drawn in code
  (System.Drawing). Never a null icon, never silent.
  Step 3 — Per-window property store. In MainForm.OnHandleCreated,
  after the DWM title-bar calls: SHGetPropertyStoreForWindow on
  the form handle, then SetValue + Commit for PKEY_AppUserModel_ID
  (same ID as step 1), PKEY_AppUserModel_RelaunchIconResource
  "<materialized .ico path>,0", PKEY_AppUserModel_
  RelaunchDisplayNameResource "Less Retarded Powershell", and
  PKEY_AppUserModel_RelaunchCommand (the repo run.bat when it
  exists next to the exe's folder, else the exe path itself). All
  values VT_LPWSTR PROPVARIANTs. Property set fmtid
  {9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3}; pids: RelaunchCommand
  2, RelaunchIconResource 3, RelaunchDisplayNameResource 4, ID 5.
  Log every SetValue/Commit result. A failed identity step never
  stops the app starting — it just gets logged.
  Step 4 — Start Menu shortcut with the ID stamped on it.
  <Start Menu>\Programs\Less Retarded Powershell.lnk, created and
  verified on EVERY startup (idempotent — rewrite only when
  missing or stale), target = run.bat (else the exe), IconLocation
  = the materialized .ico path, and the AppUserModelID written
  into the shortcut's own property store (IShellLink + IPersistFile
  load + IPropertyStore set PKEY_AppUserModel_ID + Commit + Save).
  This is the shell's durable identity-to-icon anchor — the piece
  an installer gives Excel and a bare script never has.
  Step 5 — Log every step's result at startup to
  %LOCALAPPDATA%\LessRetardedPowershell\identity.log (append,
  timestamped, best-effort, never throws). Never silent: the
  cloud-fastlane Build 34 lesson — an unrecorded identity call
  leaves no way to tell whether it even ran when a button goes
  missing.
  WinForms reality note (recorded here so the next worker does not
  re-derive it): this app is a native .NET exe, not a Python
  script hosted by pythonw.exe, so the process image IS the app's
  own — the embedded <ApplicationIcon> and the window icon are
  the durable anchors, and the property store + shortcut are the
  belt-and-braces. The Python reference (cloud-fastlane taskbar.py)
  shapes the module (function-local COM/ctypes imports, never
  raises) but the P/Invoke surface is WinForms/.NET, not Qt.
  Units (SPIT & COMMIT, verify-commit-push per unit, full files,
  ASCII): U8-0 spec (this section + STATE). U8-1 implementation
  (TaskbarIdentity.cs, icon assets + generator script, Program.cs
  wiring, MainForm hookup in OnHandleCreated, csproj
  ApplicationIcon + EmbeddedResource conditional, build-publish.bat
  decode + copy, .gitignore assets/*.ico).
  U8-1 DONE Dec 12, 2026 ~16:00 EST: TaskbarIdentity.cs (new, the
  full module: SetProcessAppUserModelId, icon chain, per-window
  property store, IShellLink/IPersistFile shortcut helpers,
  EnsureStartMenuShortcut, ApplyToWindow, identity.log); icon
  generator src/LessRetardedPowershell/assets/make-icon.py + the
  .ico (15,820 B, 7 sizes, sha256 52e498f9...) + the .b64 text the
  repo carries (21,374 chars, round-trips byte-identical — the
  generator re-run reproduces the same sha256). The icon files live
  in src/LessRetardedPowershell/assets/, NOT repo-root assets/ —
  the csproj and build-publish.bat both resolve the .ico relative
  to the project dir, so that is where the generator writes it
  (the U8-0 spec's bare "assets/" shorthand means this folder).
  Program.cs now calls TaskbarIdentity.SetProcessAppUserModelId()
  (the SetErrorMode flags are unchanged: SEM_FAILCRITICALERRORS |
  SEM_NOGPFAULTERRORBOX); MainForm.OnHandleCreated calls
  ApplyToWindow + EnsureStartMenuShortcut after the DWM calls;
  csproj gains the conditional ApplicationIcon + EmbeddedResource;
  build-publish.bat decodes the .b64 with certutil before publish
  and copies the .ico into publish\ after. VM VERIFY: dotnet build
  0 errors 0 warnings; dotnet publish produced
  LessRetardedPowershell.exe 279,162 B sha256
  9b60ea4271daf033873a44f2938ba78c6d50b2ca4aa936f8e75d2030cadd41f4,
  and the 256 px PNG from the .ico is embedded verbatim in the exe
  (PNG bytes present). NOT yet staged on the PC (U8-3) and the
  ControlTest identity checks + PC run are U8-2 — the property
  store and shortcut code paths are unproven on Windows until
  then; the build proof above is the compile + resource proof only.
  U8-2 build + verify
  (VM build 0 errors 0 warnings + publish; .ico parsed on the VM
  — 7 sizes, valid PNG entries; published exe contains the 256 px
  PNG bytes; ControlTest extended with identity checks — hidden
  MainForm, Icon non-null, property-store ID round-trips to the
  AppUserModelID, identity.log lines present, Start Menu shortcut
  exists with the ID stamped (harness uses temp-folder overrides
  so it never touches her real Start Menu) — PC run + record file;
  existing U7 checks must keep passing).
  U8-2 DONE Dec 12, 2026 ~18:12 EST — run 21 PASS, failures=0
  (all 15 identity checks + all U7 checks, no crash). It took 21
  PC runs (3–21). The investigation proved the per-window
  AppUserModelID read-back from .NET is a broken path (returns
  VT_EMPTY for accepted writes; GetValue returns a pointer that
  AVs on any touch, even a vt-only read followed by Clear or
  Release — runs 11–13, 15, 17–20), so the batch read-backs were
  removed from the harness and the acceptance is the WRITE
  ("window-props: ALL OK") plus the process AppId, the shortcut
  byte search, the icon, and probes G/I (solo-set reads, never
  crashed). The fix that landed: `SetWindowProperties` batch uses
  `SetPropNoFree` (strings kept alive — the store keeps the
  pointer, freeing it leaves a dangling pointer); `MainForm`
  applies the icon in OnHandleCreated and the properties in
  OnShown (once, first Show). Record:
  test/ControlTest/PC-RUN-U8-20261212.md (runs 1–21, dead
  theories, ship trap). ControlTest.exe run 21 sha256
  72c7f21049484d6b2a492317cff9112d2305f4f234233650704d598a78847e5d
  (280,120 B, hash-verified on the PC). U8-3 stage exe + .ico to
  the PC (tasklist first; if LessRetardedPowershell.exe is
  running, stage as .new.exe and report the swap step — NEVER kill
  her terminal; verify size + certutil SHA256; do NOT assume which
  build is on disk — verify by hash, because the parent is swapping
  the U7 exe in parallel).
  U8-3 DONE Dec 12, 2026 ~18:20 EST: her terminal was NOT running
  (tasklist confirmed), so the U8 exe went in directly — no
  .new.exe swap needed. Staged to
  C:\Users\llm_development\less-retarded-powershell\publish\:
  LessRetardedPowershell.exe 290,938 B sha256
  f56353e0c5b2d9e5671712719c5bc79861d9fd2d14e420469aed292f536079ef
  (fresh publish of the U8-2 code, 0 errors) and
  LessRetardedPowershell.ico 15,820 B sha256 52e498f9... (the U8-1
  icon), both hash-verified on the PC. The GUI was NOT launched.
  She runs .\run.bat when ready; the icon should show on the
  taskbar and the app should group under
  PennyAdmixture.LessRetardedPowershell. Report: what the icon is, identity +
  shortcut verification, per-unit commits, staged exe hash + path,
  how Penny tries it. Penny is final acceptance — ready for her to
  run, never declared done.

- U9 — START WITH WINDOWS (Penny, Dec 12, 2026 ~15:49 EST — she
  uses the app all the time, so it should start with Windows).
  Folded in as the next unit after U8.
  Startup-folder shortcut, NOT a registry Run key: the shortcut
  lives at %APPDATA%\Microsoft\Windows\Start Menu\Programs\
  Startup\Less Retarded Powershell.lnk, target =
  LessRetardedPowershell.exe, carrying the same AppUserModelID
  (PennyAdmixture.LessRetardedPowershell) stamped in its property
  store. The Startup folder is preferred specifically because she
  can remove it herself by deleting the file — no regedit needed.
  The app does NOT re-create the Startup shortcut on startup, so
  deleting it turns autostart off for good. The final report says
  exactly where the shortcut lives and how to remove it.
  In-app toggle: a checkable "Start with Windows" item in the tab
  right-click menu (after Save Log As, behind a separator),
  checked = the Startup shortcut exists; clicking it creates or
  deletes the shortcut via TaskbarIdentity. It fits cleanly — the
  same helper that builds the Start Menu shortcut builds this one.
  CLI flags for staging: Program.Main handles --install-startup and
  --remove-startup BEFORE any UI (no window is ever shown), so
  staging installs autostart by running the staged exe with the
  flag. Exit 0 on success, 1 on failure, result in identity.log.
  Units: U9-0 spec (this section + STATE). U9-1 implementation
  (StartupShortcut methods + CLI flags + toggle menu item). U9-2
  verify (harness checks with a temp-folder override — create,
  exists-check, delete, toggle round-trip — plus a CLI flag run on
  the PC with the staged exe; record file). U9-3 stage (rebuild +
  restage the exe, run --install-startup on the PC, verify the
  .lnk exists in the Startup folder, points at the right exe, and
  carries the AppUserModelID; report the shortcut path and the
  removal steps).
  U9-1 DONE Dec 12, 2026 ~18:30 EST: TaskbarIdentity gains
  StartupFolderOverride (harness temp dir), StartupShortcutPath,
  ShortcutHasAppId (UTF-16 byte search — the IPropertyStore read
  returns VT_EMPTY from .NET), StartupShortcutExists (target +
  AppId), EnsureStartupShortcut (target = StartupTarget, idempotent),
  RemoveStartupShortcut, and StartupTarget (maps the staging name
  LessRetardedPowershell.new.exe to the canonical
  LessRetardedPowershell.exe so a shortcut installed from the
  .new.exe points at the right exe after the swap). Program.Main
  handles --install-startup / --remove-startup before any UI,
  exit 0/1, result in identity.log. MainForm tab menu gains a
  checkable "Start with Windows" item after Save Log As, behind a
  separator; checked = the Startup shortcut exists; clicking
  creates/deletes it (check mark reverts on failure). The app does
  NOT re-create the Startup shortcut on startup — deleting it turns
  autostart off for good. VM build 0 errors.
  U9-2 DONE Dec 12, 2026 ~18:40 EST: ControlTest Phase G (13
  startup checks, temp-folder override) — no shortcut initially,
  Ensure creates, Exists true after create, .lnk exists with
  target = this exe and AppId bytes present, Remove deletes,
  Exists false after remove, .lnk gone, Remove idempotent,
  Ensure re-creates (toggle round-trip), Exists true after
  re-create, identity.log records a Startup shortcut step. PC run
  PASS, failures=0 (ControlTest.exe sha256
  3bcb79c6ca28914d7eaab447fd6ef75dd861f885d2fd4eaa4db9ba8c868c0012).
  One re-run was needed: the first U9-2 run failed the
  "window-props ALL OK" check because a SetPropNoFree variant
  failed the relaunch-icon SetValue with 0x80070008 — reverted to
  the run-21 SetProp form (free after SetValue) and it passed.
  The no-free idea is dead; do not re-try it.
  U9-3 DONE Dec 12, 2026 ~18:44 EST: her terminal was running
  (PID 19648, the U8 build), so the U9 exe was staged as
  LessRetardedPowershell.new.exe (292,986 B, sha256
  11bfbdf1db0fd9399333f89057ccb006f93dfb30b363e74636c24d381d706b1e,
  hash-verified on the PC). Ran
  LessRetardedPowershell.new.exe --install-startup — exit 0, no
  UI. Verified the real Startup shortcut:
  C:\Users\llm_development\AppData\Roaming\Microsoft\Windows\
  Start Menu\Programs\Startup\Less Retarded Powershell.lnk
  (2,491 bytes), target =
  C:\Users\llm_development\less-retarded-powershell\publish\
  LessRetardedPowershell.exe (canonical, not .new.exe), and the
  AppUserModelID bytes are present in the file. SWAP STEP for
  Penny: close the terminal, then LessRetardedPowershell.new.exe
  is moved over LessRetardedPowershell.exe (same as the U7 swap);
  after that the app starts with Windows on next login. To turn
  autostart off: delete the Startup shortcut above, or uncheck
  "Start with Windows" in the tab right-click menu, or run
  LessRetardedPowershell.exe --remove-startup. The app never
  re-creates the shortcut on startup.

  U10 DONE Dec 13, 2026 ~04:10 EST: icon recolour — fuchsia tile,
  yellow prompt mark. Penny: she likes the taskbar icon, wants the
  black part intense fuchsia and the foreground (white) part bright
  yellow or lime green so it really stands out on the taskbar.
  Yellow picked (max pop on a dark taskbar; lime green is the swap
  option — one constant change in make-icon.py). The generator is the
  living spec: TILE_FILL (255, 0, 255), MARK (255, 255, 0), white
  hairline outline kept. Regenerated .ico (12,222 B, 7 sizes
  16/24/32/48/64/128/256, sha256
  77b19032786f5074201daca46c5871c0e2485946ce9caf9445b01561d381c8b1)
  and .b64 (16,511 bytes). Preview verified at 256 px and 48 px:
  fuchsia tile, yellow ">_" — screams. PC step (same as U8-3/U9-3):
  pull, build-publish.bat (decodes .b64, publishes, ships .ico),
  stage as .new.exe if the terminal is running, swap on close. The
  U9 autostart swap is still pending, so one close-and-swap covers
  both. Windows icon cache can be stubborn: if the taskbar still
  shows the old icon after the swap, unpin + repin fixes it.

  U10-1 DONE Dec 13, 2026 ~04:40 EST: NU1301 build fix + stage U10
  exe as .new.exe. Penny pulled U10 and ran build-publish.bat; it
  failed at restore with NU1301: the local source 'C:\Program
  Files (x86)\Microsoft Visual Studio\Shared\NuGetPackages'
  doesn't exist. VERIFIED CAUSE: that path is the Visual Studio
  fallback package folder declared in the machine-wide config
  C:\Program Files (x86)\NuGet\Config\Microsoft.VisualStudio.
  FallbackLocation.config. The Dec 12-13 disk cleanup deleted the
  folder (and the whole %USERPROFILE%\.nuget\packages cache).
  The csproj has ZERO PackageReferences, so no package actually
  comes from that folder — restore fails on the missing folder
  alone. FIX: recreated the folder empty (mkdir, it is just an
  existence check for restore). TESTED AND DEAD: dotnet publish
  --ignore-failed-sources does NOT fix this NU1301 (same error,
  folder missing, Dec 13 04:35 EST) — do not add that flag for
  this. If NU1301 about Shared\NuGetPackages ever returns, the
  folder was deleted again; recreate it empty. STAGED: fresh
  publish 04:36 EST to publish-tmp, then copied to
  publish\LessRetardedPowershell.new.exe 281,831 B sha256
  83e1530f1ba1b67fe5087df1e6bd7e7eab9a79f0b1f94ce7a8a20e5c3e7a4552
  (hash matches publish-tmp build) and the new fuchsia .ico to
  publish\LessRetardedPowershell.ico 12,222 B sha256
  77b19032786f5074201daca46c5871c0e2485946ce9caf9445b01561d381c8b1.
  The src .ico was ALREADY the new one (12,222 B, same hash,
  decoded 04:32 AM during Penny's bat run) so no .ico delete was
  needed. Terminal still running (PID 58476, U8 build) — NOT
  killed, exe NOT overwritten. SWAP PENDING: Penny closes the
  terminal, .new.exe moves over .exe; that one close also covers
  the still-pending U9 autostart swap. The Startup shortcut
  already targets the canonical exe (U9-3 verified), so no
  --install-startup re-run was needed. Temp dirs publish-tmp and
  publish-test removed. NOTE: publish\*.b64 files are stale U9
  staging artifacts and were not touched.

  U11 Dec 13, 2026 ~22:34 EST: rainbow prompt starts bright
  yellow. Penny likes the new icon and the functionality, and likes
  that the rainbow prompt is deterministic, but it started dark red
  on black and she could not see it well at all with her color
  blindness. Exact fix: TerminalControl._rainbowIndex starts at 1,
  so the first prompt advance lands on yellow #FFFF00 (index 2).
  Palette, order, and deterministic wrapping are unchanged:
  yellow, green, cyan, blue, magenta, red, orange, then yellow.
  Red is not removed; it returns as the sixth prompt. No palette
  redesign without Penny's word. ControlTest expected sequence
  updated to the same rotation. VM verification: app build and
  ControlTest build both succeeded with 0 warnings and 0 errors;
  sequence check PASS 10/10. PC build and staging follow the push;
  the running terminal is not killed.

  U11 PC STAGING DONE Dec 13, 2026: code pushed as
  4dd40b92c9d430c7af8efea871f5ce6462f5b939 and verified as the
  GitHub main head. PC repo fast-forwarded to 4dd40b9. The stock
  build-publish.bat was not used because it publishes directly
  into publish while Penny's terminal was running. Instead the PC
  published to publish-tmp-u11-20261213, ControlTest built on the
  PC with 0 warnings and 0 errors, and only
  publish\LessRetardedPowershell.new.exe was staged: 281,831 B,
  sha256 d297ef5c5d64fab4b7a117671c0bbd830d5631ecae27ffd37dd50cb8183be433,
  exact match to the fresh temp build. The running canonical exe
  stayed 281,831 B, sha256
  83e1530f1ba1b67fe5087df1e6bd7e7eab9a79f0b1f94ce7a8a20e5c3e7a4552.
  Terminal and UnrealEditor were not killed and no app was
  launched. NOT LIVE YET: swap pending until Penny closes the
  terminal, then .new.exe moves over the canonical exe.

  U12 Dec 14, 2026 ~03:31 EST: cls works. Penny: in less retarded
  powershell "cls" dont work, can we make it work. ROOT CAUSE PROVEN
  on her PC with a byte-exact pipe probe: this terminal is pipe mode,
  not ConPTY, and stock Clear-Host emits zero bytes to the redirected
  stdout pipe (it acts on the hidden console, if anything), so the
  grid never hears about it. The VT parser already handled
  erase-display; nothing was reaching it. FIX: the shell startup
  command defines Clear-Host for this session only, writing
  ESC[2J ESC[H to the pipe and flushing; the cls and clear aliases
  resolve to Clear-Host, so all three names work (probe-proven in
  real pwsh). EraseDisplay mode 2/3 archives the cleared screen lines
  into scrollback and logs each exactly once, then blanks the screen
  and follows it. No VT sequence destroys scrollback: Ctrl+A still
  selects the entire session back to when the tab opened, the per-tab
  datetime log keeps the full transcript and is never deleted, and
  scrollback stays unbounded. MainForm shell-command copy in sync.
  VERIFIED Dec 14 ~03:35 EST: VM app build 0 warnings 0 errors;
  new test/ClsTest/ harness (hidden form, real control, real pwsh,
  temp app dir) PASS 18/18 on her PC - after cls and after clear the
  visible screen holds only the prompt at row 0, cursor home, view
  following, Ctrl+A and the on-disk log keep the pre-clear history,
  commands still run. Record test/ClsTest/PC-RUN-U12-20261214.md.
  The U11 yellow-first rainbow prompt is in the same source, so the
  staged build carries both. Her running terminal and UnrealEditor
  were not killed; staging/swap state in STATE.json.
  U12 record Dec 14, 2026: code pushed to GitHub main
  159117d3e747a2a2f35a98564df111f7857c3768 and remote-verified;
  PC fast-forwarded to it. PC publish succeeded and staged only
  publish\LessRetardedPowershell.new.exe, 282,343 B, sha256
  8420fb761e31c4ab2c4cb281485be720df5d345c49804b5481ef82def58653ff,
  exact match to the temp build. It includes U11 yellow-first prompt
  plus U12 cls. Canonical running exe unchanged, 281,831 B, sha256
  83e1530f1ba1b67fe5087df1e6bd7e7eab9a79f0b1f94ce7a8a20e5c3e7a4552;
  terminal PID 12176 and UnrealEditor PID 23664 left running, no GUI
  launched. NOT LIVE YET: when Penny closes the terminal, swap
  .new.exe over .exe in publish, then relaunch.

  U13 Dec 14, 2026 ~03:41 EST: self-update button. Penny asked for
  a small tiny button, same size as the plus by the tabs, that does
  a git pull in the appropriate location, shuts itself down, and
  restarts itself instead of close, WezTerm, pull, run. The exe is
  NOT in git (publish/ ignored), so pull alone is not an update.
  Tiny U button at the right end of the tab strip, sized from the
  plus tab, tooltip "Update: git pull, rebuild, restart. Tabs and
  logs are kept." Click saves session first, copies the current exe
  to a detached helper under the app dir, closes. Helper waits up
  to 60 seconds for the exact old PID, runs absolute git pull
  --ff-only in C:\Users\llm_development\less-retarded-powershell,
  publishes with absolute dotnet to a fresh temp folder, swaps the
  canonical exe only after a verified successful build (previous
  exe kept as backup), and relaunches. Any failure preserves and
  relaunches the old canonical when not already running; timeout
  leaves the running terminal alone with no duplicate. Never reset,
  stash, or delete, so dirty files only fail safe. Verbose dated
  update log under app logs, no console windows, tab restore and
  per-tab logs untouched. First update still needs one manual
  close/swap because the running version has no button.
  U13 record Dec 14, 2026: code pushed GitHub main
  3d3767aff61781c914b2d0b943045f5bece43d20, PC fast-forwarded.
  UpdateTest PASS 22/22 on PC (success swap/relaunch, pull failure
  and build failure preserve/relaunch old, dirty untouched).
  Record test/UpdateTest/PC-RUN-U13-20261214.md. Staged
  publish\LessRetardedPowershell.new.exe 292,583 B sha256
  4b51e42861941aa185adef5a0b4ea283633e7461bfd53a5ff1e07a66d495bb06,
  exact temp match, includes U11+U12+U13. Canonical unchanged.
  No GUI launched or killed; tasklist at staging showed terminal
  and UnrealEditor not running. NOT LIVE: one manual swap first.

  U14 Dec 14, 2026 ~03:48 EST: typing invisibility. Root cause was
  not the pipe: local line editing and echo already existed, but
  InputChar wrote cells without invalidating the paint, so typed
  characters stayed invisible until Enter or another refresh.
  InputChar now drops selection, follows the prompt, and refreshes
  immediately. Ctrl+Shift+C break also made reachable (Ctrl+C copy
  check no longer swallows Shift). PasteText split from clipboard
  for testing. Type-ahead while a command runs stays buffered and
  echoes at the next prompt, so output cannot corrupt it.
  U14 record: InputTest 12/12 on PC, code acc899cb, test 655630d.
  Staged .new.exe updated; U button is the normal path now.

  U15 Dec 14, 2026 ~03:54 EST: folder picker CD button. Tiny CD
  button left of U; native FolderBrowserDialog rooted at This PC;
  cancel no-op; OK submits Set-Location -LiteralPath with doubled
  single quotes, only at an idle empty prompt. Running command or
  partly typed line refused, never injected or destroyed. Prompt
  parsing updates tab directory and saved session. FolderTest
  11/11 on PC with real pwsh in a spaces/apostrophe/brackets/dollar
  folder. Code d027ddd pushed and remote verified. Click U to go
  live. Record test/FolderTest/PC-RUN-U15-20261214.md.

  U16 Dec 14, 2026 ~06:43 EST: dead tab restart, rename dialog,
  duplicate numbering. Penny's finn-game shell returned to a prompt
  after GAME-LAUNCHED, then died -1073741510 (0xC000013A,
  STATUS_CONTROL_C_EXIT) when the game/editor was closed. That code
  proves a console control exit, not a hang. PipeSession gives pwsh
  a hidden CREATE_NEW_CONSOLE console; cmd run.bat inherits it and
  starts UnrealEditor -log, so a descendant/log-console shutdown
  delivering the event to the shared console is the likely source,
  but the exact sender is not proven. The terminal bug was proven:
  _exited blocked input and no restart path existed. Now the note
  names the code and directory; Enter or Ctrl+Shift+C manually
  restarts the same tab in the last prompt directory, with starting
  or default fallback; scrollback, history, selection, and log stay;
  a fresh reader starts; tab (exited) suffix clears; no automatic
  respawn loop. Notes own whole lines so the new prompt starts at
  column zero. Rename dialog uses autosized layout instead of a
  fixed outer size eaten by the DPI-scaled title bar. Duplicate
  finn-game becomes finn-game (1), then (2), lowest unused,
  (exited) stripped, directory and shared history preserved.
  DeadTabTest 21/21 on PC, real pwsh hidden. Click U to go live.
  Record test/DeadTabTest/PC-RUN-U16-20261214.md.

  U17 Dec 14, 2026 ~13:20 EST: command-block colors. Penny found
  the magenta prompt barely visible and the gray command/output
  plain. #FF00FF becomes bright pink #FF7EB6 (relative luminance
  0.3956 versus 0.2848; 8.21:1 versus 6.17:1 on the #0A0E14
  wash). Unattached default text becomes sky blue #9FD8FF
  (12.65:1). Each detected prompt starts a per-tab block: locally
  typed text and default-colored output keep that prompt color
  through wrapping, multiline output, blank Enter, and cls.
  Explicit ANSI foreground colors still win, and an ANSI reset
  returns to the block. A new prompt resets leftover SGR state.
  Startup, exit, and restart text is sky blue. Cells retain color
  in scrollback; Ctrl+A, copy, and logs remain characters only,
  with no color codes. Striped glyphs were speculative and were
  not implemented. ColorTest 20/20 on PC, real pwsh hidden.
  Click U to go live. Record test/ColorTest/PC-RUN-U17-20261214.md.

  U18 Dec 14, 2026 ~13:33 EST: pattern cycle. Penny clicked U
  for U17 and called self-update slick; typed text matched the
  prompt and she loves the green. Cyan looked gray to her, so
  that step is periwinkle #8FA8FF (8.48:1 on the wash versus
  pure blue 2.25:1; her eyes are the final test). Seven solids
  now continue into fifteen cell-local glyph patterns before
  repeating, 22 prompts total: candy diagonal, horizontal
  stripes, 3x3 checker, top/bottom split, reverse diagonal,
  vertical stripes, 3x3 all over the map, left/right split,
  dots, vertical gradient, inverted checker, crosshatch,
  horizontal gradient, center jewel, and border/core. Prompt,
  typed command, default output, and cursor use the block
  style; explicit ANSI stays solid and reset returns. Cached
  alpha-mask glyphs keep patterns cell-anchored and repaint
  fast. Scrollback retains style; copy and logs stay plain.
  ColorTest 21/21 on PC, real pwsh hidden, 9x19 cells, proof
  sheet actual size plus 3x inset. Click U to go live. Record
  test/ColorTest/PC-RUN-U18-20261214.md.

  U19 Dec 14, 2026: per-tab history. Penny reported coding
  apparatus and cloud-fastlane Up showing the same run.bat command.
  Root cause was one shared history.txt seeding every tab. Each tab
  now has a stable GUID in session.json and its own
  histories/<guid>.txt, list, index, and saved partial line.
  Activation focuses the selected terminal. New tabs start clean;
  duplicates snapshot source history under a new GUID then diverge;
  rename, reorder, directory change, and dead restart keep identity.
  Restore saves once complete and repairs invalid or duplicate GUIDs.
  Migration: 5 tabs, 39 shared lines, 51 logs, no stable identity,
  so existing tabs start clean and legacy history.txt stays
  untouched, never read or written. HistoryTest 27/27 on PC, real
  pwsh hidden, exact coding-to-cloud regression included. Click U
  to go live. Record test/HistoryTest/PC-RUN-U19-20261214.md.

  U20 Dec 15, 2026: one-turn prompt offset. Penny screenshot showed
  git pull, Already up to date., then the next prompt offset to the
  end column of the output for exactly one turn. Root cause was
  ground-state bare LF advancing the row while keeping the column.
  That handler now returns to column zero before LineFeed; CR alone
  and LineFeed itself are unchanged, so progress overwrite and VT
  index/scroll keep their behavior. PC LineFeedTest 9/9, real
  parser, no shell or running-terminal contact. Click U to go live.
  Record test/LineFeedTest/PC-RUN-U20-20261215.md.

  U21 Dec 16, 2026: per-tab sidecar note. Penny idea 20:34 EST:
  persistent toggleable side panel, little text editor, clicking a
  tab foregrounds that tab notebook, N notebooks for N tabs, lined
  up with no window-manager work. Built anti-bloat in the existing
  files: NoteStore in AppState.cs (notes/<guid>.txt, U19 GUID,
  atomic temp+move), panel in MainForm.cs (Note toggle in the tab
  strip, drag divider, title, plain TextBox, 400 ms debounced
  autosave, flush on switch/close/update/window close, cursor and
  selection and first visible line per tab, duplicate snapshot,
  close retains orphan). Prefs noteVisible/noteWidth in
  session.json, pre-U21 default shown at 420. VM verified: app and
  NoteTest and HistoryTest build 0 warnings 0 errors, store logic
  8/8 run on VM. PC NoteTest 24/24 exit 0 Dec 17, 2026, real
  MainForm shown offscreen at opacity 0, temp app dir, running
  terminal untouched. First PC run 14/24 was a harness defect:
  never-Shown form, no SelectedIndexChanged; OpenForm fixed, no
  app code changed. Click U to go live. Record
  test/NoteTest/PC-RUN-U21-20261217.md.

  U22 Dec 17, 2026: Ctrl+Shift+C break kills whole window fix.
  Penny report 14:41 EST: break instantly killed entire window
  and all tabs. Root cause: PipeSession.Break AttachConsole'd the
  GUI process itself to the tab shell hidden console, so the
  Ctrl-C event was delivered to the GUI too. Fix: GUI never
  attaches; a throwaway helper copy of the exe (--send-ctrl-c
  <pid>, Program.cs hook) ignores Ctrl-C via
  SetConsoleCtrlHandler(NULL, TRUE) plus swallow handler,
  attaches to that tab console only, sends the event, exits.
  Other tabs have separate consoles. Fallback kill is this tab
  shell only. Idle-prompt break no longer arms the no-response
  respawn timer. PC BreakTest 12/12 Dec 17 2026: Start-Sleep
  interrupted, same shell pid, other tab untouched, idle break
  safe, parent survived. First helper version died with
  STATUS_CONTROL_C_EXIT (managed handler alone insufficient);
  ignore call fixed it. Record
  test/BreakTest/PC-RUN-U22-20261217.md. Click U to go live
  (also brings U21 note panel live; PC checkout was still U20).

  U23 Dec 17, 2026: note title/divider, tab colors, history
  focus. Penny screenshots: Note-cloud-fastlane title clipped
  vertically; divider default should match screenshot about
  60/40 and persist; cloud-fastlane Up seemed to lose ./run.bat;
  tab right-click color swatches between Save Log As and Start
  with Windows, two rows taller-than-wide aligned with menu
  text, tab background and note header take the color, new tab
  random unused color. Diagnosis on PC: cloud history file
  intact with git pull / ./run.bat alternating; data was not
  lost. Causes fixed: clicking already-selected tab did not
  refocus terminal (Up went to note box), wrapped long-directory
  prompts were not detected (_atPrompt never set, input/history
  invisible), session saves during restore could write a partial
  tab set, and session identity was not re-saved on submit.
  Note autosave answer: automatic, 400 ms debounce after last
  keystroke plus flush on switch/close/update/window close.
  Divider is now persisted noteWidthRatio default 0.40, pre-U23
  absolute width migrates once. Note title height equals top
  bar height. Palette protan-safe by lightness/blue-yellow,
  text contrast by luminance. PC U23Test 22/22, NoteTest 24/24, HistoryTest 27/27 Dec 17 2026. Record test/U23Test/PC-RUN-U23-20261217.md. Click U to go live.

  U24 Dec 21, 2026: tab overflow. Penny: with many tabs the
  plus button scrolls out of view. Fix: pinned "+" button
  fixed left of Note in the Note/CD/U cluster, always
  visible; mouse wheel over the tab strip (or the cluster)
  scrolls through tabs, down = next, up = previous,
  clamped, never lands on the "+" page, sub-notch deltas
  accumulate, wheel below the strip ignored. VM build 0/0,
  U24Test harness built; PC run and her eyes pending.
  Click U to go live.

  U25 Dec 23 2026: Penny Ctrl+Shift+C "[break sent]" then
  "[break: no response, restarting shell]" but program never
  closed (finn-game tab stuck). Root causes: (1) any output
  cancelled kill escalation, so chatty programs ignoring
  Ctrl-C cancelled their own kill; (2) escalation terminated
  only pwsh, orphaning the real program. Fix: escalation
  cancels only when prompt returns; second press forces;
  grace 2.5s -> 1.2s with immediate status note; per-tab job
  object (kill-on-close, breakaway-ok) assigned suspended at
  spawn; KillTree = TerminateJobObject + descendant snapshot
  terminate + verify dead, used by break fallback, respawn,
  dispose. Note title: AutoSize off, height exactly CD/U
  button height, top-aligned, descenders no clip. Tab
  colors exact spec: 7 swatches right-click menu below Save
  Log As above Start with Windows, persisted, Note-<name>
  label matches selected tab color, new tab random unused
  then least-used, unselected blend stronger. VM build 0/0.
  PC BreakTest 17/17 incl child sleeper tree-killed verified
  dead, other tab untouched. Click U to go live.

  U26 Dec 23 2026 menu polish (Penny screenshot): Tab Color
  swatches offset one cell right with a black unselectable
  square left of yellow - dropdown layout already places the
  swatch host at menu text left, so the 36 px left margin
  double-counted the image gutter. Left margin removed,
  right margin = gutter width: swatches scoot one cell left,
  panel spans text start to end of "Start with Windows",
  menu width = gutter + text + gutter.
  Separator lines: Penny likes them not full width with left
  blank gap; GhostRenderer now draws each separator spanning
  the longest menu text, centered, same blank gap right side,
  ending where "Start with Windows" text ends. U23Test
  geometry checks updated to U25/U26 reality (Tab Color label,
  one row of 7, margin 0/gutter, separator symmetry). Click U to
  go live.
  PC render verified Dec 23 2026 (offscreen menu harness,
  temp folder, her terminal untouched): menu 324 wide, swatch
  panel X=33 width=246 exactly spanning "Start with Windows"
  text block, no black square; separator line 39..285,
  blank 39 px both sides.

  U27 Dec 23 2026 dynamic tab rows (Penny: keep more tabs
  open than one row holds; second row when plus has no
  room, or always two rows, whichever easiest). Easiest
  robust = native TabControl.Multiline: one row while tabs
  fit, wraps to a second row on overflow, more rows if she
  keeps going, unwraps when tabs close or window widens.
  No empty row allocated. Owner-draw colors, right-click
  menu, click selection work on every row unchanged.
  Wheel-over-strip bottom is now the lowest row bottom
  (TopBarHeight), so wheel over row two scrolls tabs.
  Cluster +/Note/CD/U stays pinned top-right, button width
  clamped 28..96 so a stretched wrapped "+" tab can never
  stretch the cluster; note title height still exactly
  CD/U height. U27Test added (wrap/unwrap, all rects inside
  strip, cluster/note/colors preserved, wheel row two).
  VM build app + U27Test + U24Test 0 warnings 0 errors.
  PC run of U27Test pending Penny clicking U.

  U28 Dec 23 2026 Pull/Run buttons + plus tab removed
  (Penny: two small buttons between Note and +, one runs
  git pull + Enter instantly, other runs .\run.bat + Enter
  instantly, not just populate; then: remove the plus
  button next to the tabs, superfluous, keep cluster plus).
  Cluster order now + Pull Run Note CD U, text labels Pull
  and Run at Note width. Core is TerminalControl
  TryRunCommand with the U15 CD safety contract: idle
  prompt + empty input line only; busy shell or half-typed
  line refused with a message, never injected into a
  running program's stdin. Accepted command echoes and
  submits exactly like typed input plus Enter (history,
  log, prompt parsing normal). The "+" TabPage is deleted
  outright: NewTab appends, RealTabCount is TabPages.Count,
  cycle wraps over all pages, draw/menu/save have no plus
  special case; cluster sizing reads the first tab rect.
  U28Test added (labels/order/width, no plus page, cluster
  plus kept, append+select, partial refusal, echo executes,
  busy refusal); U27Test cluster order updated. VM build
  app + U28/U27/U24/Folder tests 0 warnings 0 errors.
  PC run of U28Test pending Penny clicking U.

  U29 Dec 23 2026 tab wrap threshold fix (Penny live:
  Pull/Run work, adding tabs past visible room did not add
  a second row until an absolute fuck ton; account for the
  notes pane; then: threshold must subtract the + Pull Run
  Note CD U cluster AND the sidebar/notes pane current
  adjustable width queried live, splitter resize rewraps;
  unlimited rows third/fourth/etc by actual window width
  minus cluster/sidebar). Root cause: strip spanned whole
  terminal width, cluster only overlaid it, native
  Multiline wrapped at full width. Fix: _tabs is strip
  only, width = window - live notes pane/splitter -
  cluster; terminals moved to a host panel below the strip
  at full terminal width, selected visible, rest hidden
  alive; TabPages empty labels, static page->terminal
  registry (TerminalFor for harnesses; older tests updated
  off page.Controls). Cluster buttons square at row height
  (U28 first-tab-rect sizing ballooned them once the "+"
  page was gone), Pull/Run/Note +28. LayoutMain queries
  notes ratio live on resize/splitter/toggle/new/close tab,
  strip height = lowest row bottom, host below all rows.
  U29Test added (pure width math, second row at visible
  overflow, no rect under cluster, 18 tabs 3+ rows, host
  full width/visibility, splitter wider rewraps, wider
  window unwraps, hide notes gains width). VM build app +
  U29/U27/U28/U24/Folder/History/Note/U23/Control tests
  0 warnings 0 errors. PC run pending Penny clicking U.

## U30 binary-release updater (2026-12-23, Penny order for Elliott)

U button split: dev install (exe inside checkout + git + dotnet)
keeps U13 pull/rebuild; binary install checks GitHub Releases,
downloads portable zip, verifies SHA256 (asset digest or
.sha256 file), staged helper swap with previous-exe backup and
rollback, state snapshot, plain-English status on next launch.
Version 0.30.0 in csproj, shown in window title. Release
workflow builds self-contained single-file win-x64, packages
install.bat + README-ELLIOTT.txt, publishes release + checksum.
Tests: test/BinaryUpdateTest, 29/29 on VM. Repo private:
anonymous download blocked until public or token supplied.

## U31 balanced tab rows + scroll snap (2026-12-26, Penny)

Screenshot Dec 26 ~02:26 EST: tab rows uneven, first row
ends short, second row long. Root cause native WinForms
TabControl.Multiline greedy wrap, selected row renders at
bottom so stubby remainder sits on top. Fix in MainForm:
BalancedTabLayout pure function computes rows from natural
title widths vs strip width (strip still subtracts cluster
+ live notes pane per U29); overflow switches SizeMode to
Fixed with ItemSize width (strip-4)/ceil(count/rows) so
rows carry about equal counts; single row keeps natural
widths SizeMode.Normal. BalanceTabs guard flag against
layout feedback, called from LayoutMain on resize, splitter,
new/close tab. Pull/Run, U button, plum visual, colors,
titles unchanged. Version 0.31.0.
Same unit, Penny ~02:29 EST: scrolled way up, hit Enter,
new lines at bottom but view stayed in history. Terminal
SnapToBottom re-arms follow and sets offset to max; called
on Enter submission (SubmitInputLine, covers paste-submit
and Pull/Run) and on fresh prompt detection. Streaming
output does not snap, so reading history while output
streams is not yanked down line by line.
Tests: test/U31Test (pure layout: single row natural,
empty, 25 tabs 13/12, uneven widths, 60 tabs, resize
wide/narrow; live: fixed mode on overflow, row counts
differ by at most 1, wider window fewer rows; scroll:
history exceeds viewport, streaming no yank, Enter snap,
fresh prompt snap). Also fixed pre-existing U30 breakage:
test projects including MainForm.cs were missing the
BinaryUpdate.cs compile include and did not build.
VM build app + U31/U29/U27/U28/U24/BinaryUpdate tests
0 warnings 0 errors. Live PC run pending Penny U update.

## U32 obvious active tab (2026-12-26, Penny ~05:23 EST)
Many unrenamed tabs all named PowerShell; U23 cue (full
color vs 78 percent blend, 1px white outline) too subtle
to match strip to terminal. Active tab now glows by
luminance and shape, never hue alone (protan-safe): fill
brightened toward white (62 percent tab color) while
inactive tabs dim hard toward wash (38 percent), 3px
white border plus dark plum inner line (reads on bright
yellow too), translucent white glow insets, bold title,
solid white 5px marker bar on bottom edge. Whole strip
invalidated on selection change so previous tab loses
glow. BalanceTabs measures titles in bold so active tab
never ellipsizes for being selected; U31 balanced rows
and Enter scroll snap untouched. Version 0.32.0.
Tests: test/U32Test (per-palette active/inactive luminance
gap >= 60, measured 123-138; text contrast both fills;
border/marker/bold shape cues; U31 layout + SnapToBottom
regression). VM build app + U32/U31/U29/BinaryUpdate
0 warnings 0 errors. Live PC run pending Penny U update.

## U33 stable tab strip, no rearrange on click (2026-12-26, Penny ~05:27 EST)
Live regression: clicking a tab rearranged tabs, same
position cycled PowerShell -> Less Retarded File Manager
-> Penny Marie Notes; active indicator unclear. Root
cause: native multiline TabControl rotates selected row
to bottom on every click. Fix: _tabs hidden model only,
custom _tabStrip panel paints StableTabRects (order/
widths/strip width only, selection not an input), hit
testing and right-click menu on same rects. Active tab
thick 4px yellow square border distinct from gray cell
borders, plus U32 glow/bold/marker. Rename/exited title
relayout strip. U31 balanced rows, Enter snap preserved.
Version 0.33.0.
Tests: test/U33Test (click-every-tab order invariant,
row-major, uneven wrap, single row, yellow border,
U31/SnapToBottom regression).

## U34 tab click fix (2026-12-27, Penny ~21:55 EST)
Live regression after U33 update: tabs broken, cannot
select a tab at all. Root cause: U33 custom _tabStrip
Panel BackColor was Fuchsia, the form TransparencyKey,
so the strip surface was click-through in the layered
window; native TabControl had handled its own hit
testing, painted Panel does not. Fix: strip opaque
WashColor, hand cursor, pure TabHitIndex, rects
recomputed from current strip width before every hit
test (stale-proof), selection syncs terminal/note/focus
explicitly, hidden _tabs model parked offscreen, strip
frontmost after cluster placement. U33 stable rects,
yellow border, U31 rows preserved. Version 0.34.0.
Tests: test/U34Test (every rect center/corner selects
own tab, outside selects nothing, single row, U33
invariants, source invariant strip never Fuchsia).

# Headless pipe-mode test on Penny's PC — Dec 12, 2026

## Question

Does spawning pwsh.exe through anonymous pipes (no ConPTY at all)
work on this PC, where every ConPTY child (powershell 5.1, cmd,
pwsh 7.5.4) under every host (inbox conhost, bundled 1.25.x,
WezTerm-exact 1.22.x) returns zero bytes and crashes 0xC0000005?

## Tool

PipeTest.exe (166,838 B, sha256
0dac1b818e1682dfce289228162e766360d1ed44e07d56999b2c012df752b024),
verified on the PC by dir + certutil -hashfile. It drives the new
PipeSession class: CreateProcess with stdin/stdout/stderr on
anonymous pipes (stdout AND stderr share one pipe, so error records
stay visible), CREATE_NEW_CONSOLE + SW_HIDE so the child gets a
hidden console purely so Break can deliver a real Ctrl-C event.
The test sets SetErrorMode SEM_FAILCRITICALERRORS |
SEM_NOGPFAULTERRORBOX FIRST, before anything else. No fault
dialog was reported during the run.

Two variants in one run: A is the plain shell
(`pwsh.exe -NoLogo -NoExit -Command "chcp 65001 | Out-Null"`),
B is the app's real startup command line (adds
`$PSStyle.OutputRendering = 'Ansi'` and a prompt function that
prints `PS <cwd>> `). B also runs a break test: Start-Sleep 30,
then Break(), then proves the shell is still alive.

Run command on the PC (cmd via pc.py road):

```
C:\Users\llm_development\pipe-test\PipeTest.exe > C:\Users\llm_development\pipe-test\pipe-run-20261212.log 2>&1
```

Road call EXIT 0, ~29 s. Output verbatim:

```
PIPE-TEST start session-kind=pipe (anonymous pipes, hidden console for Ctrl-C)
=== VARIANT A-plain ===
CMD=pwsh.exe -NoLogo -NoExit -Command "chcp 65001 | Out-Null"
STARTED IsRunning=True pid=31788
AFTER-3S bytes=41
AFTER-3S text=[PS C:\Users\llm_development\finn-hands>  ]
WRITING echo MARKER_PIPE
AFTER-MARKER bytes=113
AFTER-MARKER text=[PS C:\Users\llm_development\finn-hands>  echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands>  ]
WRITING Get-Location
AFTER-LOCATION bytes=243
AFTER-LOCATION text=[PS C:\Users\llm_development\finn-hands>  echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands>  Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands<CR><LF><CR><LF>PS C:\Users\llm_development\finn-hands>  ]
WRITING Write-Error TESTERR123
AFTER-ERROR bytes=351
AFTER-ERROR text=[PS C:\Users\llm_development\finn-hands>  echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands>  Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands<CR><LF><CR><LF>PS C:\Users\llm_development\finn-hands>  Write-Error TESTERR123<CR><LF><ESC>[31;1mWrite-Error: <ESC>[31;1mTESTERR123<ESC>[0m<CR><LF>PS C:\Users\llm_development\finn-hands>  ]
WRITING exit
READER pipe-closed read=0
END IsRunning=True exit=0
FINAL bytes=357
FINAL text=[PS C:\Users\llm_development\finn-hands>  echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands>  Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands<CR><LF><CR><LF>PS C:\Users\llm_development\finn-hands>  Write-Error TESTERR123<CR><LF><ESC>[31;1mWrite-Error: <ESC>[31;1mTESTERR123<ESC>[0m<CR><LF>PS C:\Users\llm_development\finn-hands>  exit<CR><LF>]
VERDICT A-plain marker=True location=True stderr=True ansi=True prompt=True
=== VARIANT B-app ===
CMD=pwsh.exe -NoLogo -NoExit -Command "chcp 65001 | Out-Null; $PSStyle.OutputRendering = 'Ansi'; function prompt { 'PS ' + $executionContext.SessionState.Path.CurrentLocation + ('>' * ($nestedPromptLevel + 1)) + ' ' }"
STARTED IsRunning=True pid=34912
AFTER-3S bytes=40
AFTER-3S text=[PS C:\Users\llm_development\finn-hands> ]
WRITING echo MARKER_PIPE
AFTER-MARKER bytes=111
AFTER-MARKER text=[PS C:\Users\llm_development\finn-hands> echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands> ]
WRITING Get-Location
AFTER-LOCATION bytes=240
AFTER-LOCATION text=[PS C:\Users\llm_development\finn-hands> echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands> Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands<CR><LF><CR><LF>PS C:\Users\llm_development\finn-hands> ]
WRITING Write-Error TESTERR123
AFTER-ERROR bytes=347
AFTER-ERROR text=[PS C:\Users\llm_development\finn-hands> echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands> Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands<CR><LF><CR><LF>PS C:\Users\llm_development\finn-hands> Write-Error TESTERR123<CR><LF><ESC>[31;1mWrite-Error: <ESC>[31;1mTESTERR123<ESC>[0m<CR><LF>PS C:\Users\llm_development\finn-hands> ]
WRITING Start-Sleep -Seconds 30
CALLING Break()
BREAK-RESULT=Killed
READER pipe-closed read=0
AFTER-BREAK bytes=372
AFTER-BREAK text=[PS C:\Users\llm_development\finn-hands> echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands> Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands<CR><LF><CR><LF>PS C:\Users\llm_development\finn-hands> Write-Error TESTERR123<CR><LF><ESC>[31;1mWrite-Error: <ESC>[31;1mTESTERR123<ESC>[0m<CR><LF>PS C:\Users\llm_development\finn-hands> Start-Sleep -Seconds 30<CR><LF>]
RESPAWNING after killed break
RESPAWNED IsRunning=True pid=50244
WRITING echo MARKER_AFTER_BREAK
AFTER-BREAK-MARKER bytes=372
AFTER-BREAK-MARKER text=[PS C:\Users\llm_development\finn-hands> echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands> Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands> Start-Sleep -Seconds 30<CR><LF>]
WRITING exit
END IsRunning=True exit=0
FINAL bytes=372
FINAL text=[PS C:\Users\llm_development\finn-hands> echo MARKER_PIPE<CR><LF>MARKER_PIPE<CR><LF>PS C:\Users\llm_development\finn-hands> Get-Location<CR><LF><CR><LF><ESC>[32;1mPath<ESC>[0m<CR><LF><ESC>[32;1m----<ESC>[0m<CR><LF>C:\Users\llm_development\finn-hands<CR><LF><CR><LF>PS C:\Users\llm_development\finn-hands> Write-Error TESTERR123<CR><LF><ESC>[31;1mWrite-Error: <ESC>[31;1mTESTERR123<ESC>[0m<CR><LF>PS C:\Users\llm_development\finn-hands> Start-Sleep -Seconds 30<CR><LF>]
VERDICT B-app marker=True location=True stderr=True ansi=True prompt=True
VERDICT B-app after-break-marker=False
PIPE-TEST done
```

## Verdict — PIPE MODE WORKS

Both variants: marker comes back, Get-Location works, error
records arrive (stderr is merged), ANSI colors are emitted, and
`exit` ends the shell cleanly (exit code 0). Pipe mode is the
first thing on this PC that gets ANY output out of pwsh — every
ConPTY path returned zero bytes.

## Two surprises that change the Unit 3 design

The design assumed the shell would print no prompt and echo
nothing in pipe mode. Both assumptions are WRONG:

1. **The shell DOES print a prompt** — `PS
   C:\Users\llm_development\finn-hands> ` with the cwd, before
   every command, in both variants. The app does NOT need to print
   its own prompt. Variant B's custom prompt function works as
   written (one trailing space; the default prompt has two).
2. **The shell DOES echo the input line** — `echo MARKER_PIPE`
   appears in the output after the prompt, before the result.
   The app must NOT echo locally, or every command would appear
   twice on screen.

What is still unknown (decides the Unit 3 line-editing design):
whether the shell echoes per-byte as keys arrive or only the
completed line, and what backspace (0x7f) and arrow keys
(ESC [ A) do to the shell's line buffer. If the shell's reader
does not process editing keys, the app must buffer the line
locally and send it whole on Enter — but then typing is blind
until Enter unless the shell echoes per-byte. A byte-by-byte
probe run will settle it before the control rewire is written.

## Break test — INCONCLUSIVE, two harness bugs

BREAK-RESULT=Killed: the Ctrl-C event path failed. The likely
cause is the HARNESS, not PipeSession: PipeTest.exe is a console
app, so it already owns a console and AttachConsole fails
(ERROR_ACCESS_DENIED). The real app is a WinForms app with no
console, so AttachConsole should work there — but that is
unproven until the harness detaches from its own console first
(FreeConsole) and retries. Second bug: after Respawn the harness
never started a new reader thread on the new OutputStream, so the
respawned session's output was never read — AFTER-BREAK-MARKER
is byte-identical to AFTER-BREAK and after-break-marker=False
proves nothing about the respawn. Both fixed in the probe
harness: FreeConsole + CancelKeyPress swallow before Break, and
restart the reader after Respawn.

Also note: `END IsRunning=True exit=0` after `exit` is not a bug
— IsRunning clears only on Dispose, same as ConPtySession; the
reader detects the real exit via the pipe closing.

## Probe run — Dec 12, 2026 ~10:02 EST (PipeTest 170,422 B, sha256 89760d7e)

Second harness build (reader restartable after respawn, FreeConsole +
CancelKeyPress swallow before Break, SetConsoleCtrlHandler swallow
handler in PipeSession, byte-by-byte probe, no-console variant).
Shipped to the PC (dir + certutil sha256 verified exact), run
detached to pipe-probe-20261212.log, EXIT 0 in ~50 s. Variants A
and B re-ran identically to run 1 (all verdicts True). The new
evidence:

### Break retest — event SENT, no observable interrupt

```
WRITING Start-Sleep -Seconds 30
DETACHING own console for Break test
FREECONSOLE=True
CALLING Break()
BREAK-RESULT=CtrlCEventSent
AFTER-BREAK bytes=372
... (no new output — ends with the Start-Sleep echo)
WRITING echo MARKER_AFTER_BREAK
AFTER-BREAK-MARKER bytes=372
... (still nothing new)
WRITING exit
END IsRunning=True exit=259
```

The Ctrl-C event is delivered (GenerateConsoleCtrlEvent returned
TRUE) but the running Start-Sleep is NOT observably interrupted
within 4 s: no new prompt, the queued echo never executes, the
process stays alive (exit 259 = STILL_ACTIVE). The kill-and-respawn
fallback IS proven (run 1: Killed, respawned, new pid). Design
consequence for Unit 3: Break tries the event first; if no new
prompt arrives within ~2.5 s, the app auto-escalates to
kill-and-respawn and says so on screen. One orphaned pwsh from
this test (pid 51720) was left running its 30 s sleep with a queued
echo + exit behind it; it exits on its own, no window, no dialog.

### Byte probe — per-byte echo, no editing keys (DECISIVE for Unit 3)

```
PROBE-START bytes=40 text=[PS C:\Users\llm_development\finn-hands> ]
PROBE sending 'e' / PROBE-AFTER-e bytes=41 text=[PS ...> e]
PROBE sending 'c' / PROBE-AFTER-c bytes=42 text=[PS ...> ec]
PROBE sending 'h' / PROBE-AFTER-h bytes=43 text=[PS ...> ech]
PROBE sending 'o' / PROBE-AFTER-o bytes=44 text=[PS ...> echo]
PROBE sending backspace 0x7f / PROBE-AFTER-BACKSPACE bytes=45 text=[PS ...> echo<DEL>]
PROBE sending Enter / PROBE-AFTER-ENTER bytes=478
  text=[PS ...> echo<DEL><CR><LF><ESC>[31;1mecho<DEL>: <ESC>[31;1mThe term 'echo<DEL>' is not recognized ...<ESC>[0m ...]
PROBE sending Up arrow ESC [ A / PROBE-AFTER-UP bytes=481 text=[PS ...> <ESC>[A]
PROBE sending Enter / PROBE-AFTER-UP-ENTER bytes=834
  text=[PS ...> <ESC>[A<CR><LF><ESC>[31;1m<ESC>[A: <ESC>[31;1mThe term '<ESC>[A' is not recognized ...<ESC>[0m ...]
```

- **Per-byte echo CONFIRMED**: each byte is echoed as it arrives
  (41, 42, 43, 44 bytes). The shell echoes live, so typing sent
  immediately is visible — the app must NOT echo locally on top of
  it, or every char would appear twice.
- **Backspace (0x7f) is taken LITERALLY**: it is echoed as a DEL
  byte and the executed command is `echo<DEL>`, which fails
  ("The term 'echo<DEL>' is not recognized"). The shell's line
  reader does no editing.
- **Up arrow is taken LITERALLY**: ESC [ A is echoed into the
  line and the executed command is `<ESC>[A`, which fails the same
  way. No history recall, no completion — PSReadLine is not
  loaded, as expected with redirected stdin.

Unit 3 design that follows: the app buffers the input line
locally and echoes it locally (so backspace, arrows, Home/End,
history, and Escape-clear all work), sends the completed line on
Enter, and SUPPRESSES the shell's echo of the submitted line
(byte-exact, so the app strips the exact bytes it sent from the
front of the incoming stream). Paste goes through the same
echo + send + suppress path, line by line. The shell's prompt
(with cwd) is rendered as-is; the app prints no prompt of its own.
Type-ahead while a command runs is buffered silently and echoed
when the prompt returns.

### No-console variant — profile errors, keep the hidden console

```
=== VARIANT D-noconsole ===
AFTER-3S bytes=1543
text=[<ESC>[31;1mSetValueInvocationException: <ESC>[0mC:\Users\llm_development\Documents\PowerShell\Microsoft.PowerShell_profile.ps1:1<ESC>[0m ... Exception setting "BufferSize": "Cannot set the buffer size because the size specified is too large or too small. (Parameter 'value') Actual value was 200,3000." ... Exception setting "WindowSize": "Window cannot be wider than the screen buffer. (Parameter 'value.Width') Actual value was 150." ... PS C:\Users\llm_development\finn-hands> ]
VERDICT D-noconsole marker=True location=True stderr=True ansi=True prompt=True
```

With NO console at all, her PowerShell profile
(`C:\Users\llm_development\Documents\PowerShell\Microsoft.PowerShell_profile.ps1`)
fails setting `$Host.UI.RawUI.BufferSize` (200,3000) and
`WindowSize` (150) — 1,543 bytes of red errors at every tab
open. With the hidden console (variants A/B/C) those sets
succeed and startup is clean. So the hidden console is required
for profile compatibility, not just for Break. KEEP
CREATE_NEW_CONSOLE + SW_HIDE. Everything else works in variant D
(marker, location, stderr, ANSI, prompt all True), so the echo /
prompt behavior does not depend on the console.

## Notes

- C: free space on the PC was 10,408,333,312 bytes (~9.7 GiB)
  at ship time. The WezTerm-exact worker flagged ~7.7 GiB
  earlier the same day; no investigation, nothing deleted.
- No fault dialog popped on her desktop during the run (the
  harness sets the error mode first). The hidden console never
  showed a window.
- The shell's working directory is the road's
  C:\Users\llm_development\finn-hands (inherited from the
  launching cmd). The app will inherit its own working directory
  the same way.

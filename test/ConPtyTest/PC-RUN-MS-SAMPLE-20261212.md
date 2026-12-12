# MsConPtyTest PC run — Microsoft-sample ConPTY — 2026-12-12

## What was run

Standalone diagnostic `MsConPtyTest.exe`, built from
`~/workspace/less-retarded-powershell/test/MsConPtyTest/` (Program.cs +
MsConPtyTest.csproj, .NET 8, win-x64, PublishSingleFile,
framework-dependent). Built on the VM with ~/workspace/dotnet 8.0.428:
`dotnet build` 0 warnings, 0 errors; `dotnet publish` produced
163,790 bytes, sha256
ce986ea1f8f2fe7ff6458737cb4a40c2905d01e50f7ca961fc0feb0b0c9bbf73.

PROVENANCE: fresh C# P/Invoke translated from Microsoft's official
EchoCon sample (microsoft/terminal, samples/ConPTY/EchoCon/EchoCon.cpp,
fetched 2026-12-12). It shares NO code with the
less-retarded-powershell ConPtySession class — no ConPty.cs was read
or reused. Differences from the literal sample, all deliberate and
noted: (a) spawns an interactive shell (powershell.exe / cmd.exe)
instead of `ping localhost`, with the same timed read protocol as the
earlier ConPtyTest (read 5s, write a marker, read 3s more) so
results are directly comparable; (b) 80x24 fallback size when the
process has no console (EchoCon takes the size from
GetConsoleScreenBufferInfo; road-launched processes have no console,
GLE=6); (c) received bytes are accumulated and printed escaped
instead of echoed raw to the console.

What it does per run: CreatePipe x2 (NULL attributes, per EchoCon),
CreatePseudoConsole, close the PTY-end handles, blocking ReadFile on a
background thread (512-byte buffer, per EchoCon), attribute list via
InitializeProcThreadAttributeList / UpdateProcThreadAttribute with
PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, CreateProcess with
bInheritHandles=FALSE and EXTENDED_STARTUPINFO_PRESENT, then the
5s/marker/3s read protocol, child exit code, EchoCon closedown.

## Shipping

- Local exe: `~/workspace/less-retarded-powershell/test/MsConPtyTest/publish/MsConPtyTest.exe`
  — 163,790 bytes.
- Shipped via `~/workspace/finn-game/send_to_pc.sh` (base64 chunks
  through pc.py, certutil -decode on the PC): 73 chunks.
- Landed at: `C:\Users\llm_development\conpty-test-ms\MsConPtyTest.exe`
  (own folder, separate from the earlier
  `C:\Users\llm_development\conpty-test\` folder).
- Verified on the PC with `dir` after shipping: **163,790 bytes —
  exact match with the VM build.** (The ship script does not verify
  the decode step; the dir check is what proves it.)
- Road flapped during setup: mkdir took 2 attempts (502 on attempt 1).
  Per the road-down protocol this was treated as weather, not a PC
  problem, and it recovered on its own.
- The leftover `.b64` file (`MsConPtyTest.exe.b64`) is still in the
  same folder; harmless, remove whenever.

## Run 1 — powershell

Command on the PC (cmd via pc.py road):

```
C:\Users\llm_development\conpty-test-ms\MsConPtyTest.exe powershell & echo MS-TEST-PS-EXIT=%ERRORLEVEL%
```

Run at ~07:54 EST Dec 12, 2026. Road call EXIT 0.

Full console output (verbatim):

```
MS-CONPTY-TEST start shell=powershell
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=58701504
READER started
ATTR ok
STARTED child-pid=44980
AFTER-5S bytes=0
AFTER-5S text=[]
WRITING echo MARKER_PS
WRITE ok=True written=16 GLE=0
AFTER-WRITE bytes=0
AFTER-WRITE text=[]
CHILD gotExit=True exit=259 (STILL_ACTIVE)
READER ReadFile-failed GLE=109
MS-CONPTY-TEST done
MS-TEST-PS-EXIT=0
```

Exit code of MsConPtyTest.exe itself: 0.

## Run 2 — cmd

Command on the PC (cmd via pc.py road):

```
C:\Users\llm_development\conpty-test-ms\MsConPtyTest.exe cmd & echo MS-TEST-CMD-EXIT=%ERRORLEVEL%
```

Run at ~07:55 EST Dec 12, 2026. Road call EXIT 0.

Full console output (verbatim):

```
MS-CONPTY-TEST start shell=cmd
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=57539504
READER started
ATTR ok
STARTED child-pid=43824
AFTER-5S bytes=0
AFTER-5S text=[]
WRITING echo MARKER_CMD
WRITE ok=True written=17 GLE=0
AFTER-WRITE bytes=0
AFTER-WRITE text=[]
CHILD gotExit=True exit=3221225794
READER ReadFile-failed GLE=109
MS-CONPTY-TEST done
MS-TEST-CMD-EXIT=0
```

Exit code of MsConPtyTest.exe itself: 0.

## What it proves

- The Microsoft-sample code reproduces the bug EXACTLY: CreatePseudoConsole
  succeeds, the attribute list and CreateProcess succeed, the child
  starts, writes to the input pipe succeed (16 / 17 bytes, GLE=0) —
  but ZERO bytes ever arrive on the output pipe for BOTH shells.
- Suspect 1 is RULED OUT: the bug is NOT inside ConPtySession. An
  independent implementation built straight from Microsoft's own sample
  gets the same zero bytes. Nothing in the project's pipe/handle code
  can be the cause.
- It is ENVIRONMENTAL on her PC (suspect 2). Something in the
  console subsystem path on this machine makes a correctly-built
  ConPTY emit nothing.
- The cmd run adds a second, louder signal: cmd.exe did not just stay
  silent — it EXITED with code 3221225794 = 0xC0000005
  (STATUS_ACCESS_VIOLATION) before the test's closedown. cmd.exe
  crashing under a plain ConPTY is not normal; powershell.exe stayed
  alive (259 = STILL_ACTIVE) but silent. Two shells, two different
  failure modes, both zero bytes.
- The `READER ReadFile-failed GLE=109` line at the end of both runs
  is teardown noise, not the bug: 109 = ERROR_BROKEN_PIPE, raised
  when ClosePseudoConsole runs during the test's own closedown and
  breaks the pipe under the still-blocked reader. The earlier
  ConPtyTest never printed it only because that test exited before
  its own closedown.
- `VT-MODE no-console GLE=6` / `SIZE-FALLBACK 80x24 GLE=6` in both
  runs: the road-launched test process has no console of its own
  (GLE=6 = ERROR_INVALID_HANDLE). That is expected for a road launch
  and is NOT the cause by itself — the terminal app, launched from
  her desktop with a console present, shows the same zero-byte
  symptom. But it is worth re-testing from a real console window on
  her desktop to confirm the parent-console state changes nothing.

## Verdict

The no-prompt bug is environmental on Penny's PC, not a bug in the
terminal app's ConPTY code. The fix does not belong in ConPtySession.
The next diagnostic step (not done — diagnosis only) is to find WHAT
in the environment breaks ConPTY output. Candidates, in order of
cheapest to check:

1. Run MsConPtyTest from a real console window on her desktop
   (not via the road) — confirms the no-console parent is innocent.
2. Does Windows Terminal show a prompt? If Microsoft's own ConPTY
   terminal is also blank, the break is system-wide, not our code.
3. What is hooked into console processes: check what DLLs are loaded
   into conhost.exe / cmd.exe (antivirus, overlays, console
   enhancers, anything injecting). A crashing cmd.exe points at
   something interfering at process-attach time.
4. Windows build / conhost version and recent updates; sfc /scannow
   (needs Penny's word — it is a system repair scan, not diagnosis).

## Rules observed

- less-retarded-powershell itself was NOT launched. The running
  terminal session (PID 11820) was NOT killed or touched. No WezTerm
  tabs, ACID Pro, or PadForge touched. No source files of
  less-retarded-powershell edited. Diagnosis only.

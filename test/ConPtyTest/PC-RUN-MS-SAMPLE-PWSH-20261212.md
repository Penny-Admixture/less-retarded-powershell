# Headless pwsh ConPTY test on Penny's PC — Dec 12, 2026

## Question

Does switching the child shell from powershell.exe 5.1 to pwsh.exe
(PowerShell 7) fix the ConPTY no-prompt bug? The DLL hunt's sharpest
finding was that WezTerm's OpenConsole + pwsh.exe works on her PC
while inbox conhost + powershell.exe 5.1 fails. This test splits the
two variables: same inbox ConPTY, different child shell.

## Tool

MsConPtyTest.exe with a new `pwsh` mode (marker MARKER_PWSH),
built from the Microsoft EchoCon sample translation — zero shared
code with the app's ConPtySession. Exe 164,302 B, sha256
bba5681799e382187f7849bac3da73fb4966097cc35f22c833e32164df5a839b,
verified on the PC by dir + certutil -hashfile after shipping.

pwsh.exe on her PC: C:\Program Files\PowerShell\7\pwsh.exe,
295,456 B, version 7.5.4 (verified by `where pwsh.exe` + dir +
$PSVersionTable, Dec 12 ~08:36 EST). A WindowsApps shim also exists.

## Run 1 — pwsh, ~08:37 EST Dec 12, 2026

Command on the PC (cmd via pc.py road):

```
C:\Users\llm_development\conpty-test-ms\MsConPtyTest.exe pwsh > C:\Users\llm_development\conpty-test-ms\pwsh-run-20261212.log 2>&1
```

Road call EXIT 0. Output verbatim:

```
MS-TEST-PWSH-EXIT=0
MS-CONPTY-TEST start shell=pwsh
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=49549040
READER started
ATTR ok
STARTED child-pid=36548
AFTER-5S bytes=0
AFTER-5S text=[]
WRITING echo MARKER_PWSH
WRITE ok=True written=18 GLE=0
AFTER-WRITE bytes=0
AFTER-WRITE text=[]
CHILD gotExit=True exit=3221225794
READER ReadFile-failed GLE=109
MS-CONPTY-TEST done
```

exit=3221225794 is 0xC0000005 (STATUS_ACCESS_VIOLATION) — pwsh.exe
crashed under ConPTY, exactly like cmd.exe did in the 5.1 test.

## Run 2 — pwsh repeat, ~08:38 EST Dec 12, 2026

Same command, output to pwsh-run2-20261212.log. Output verbatim:

```
MS-TEST-PWSH2-EXIT=0
MS-CONPTY-TEST start shell=pwsh
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=53400032
READER started
ATTR ok
STARTED child-pid=44232
AFTER-5S bytes=0
AFTER-5S text=[]
WRITING echo MARKER_PWSH
WRITE ok=True written=18 GLE=0
AFTER-WRITE bytes=0
AFTER-WRITE text=[]
CHILD gotExit=True exit=259 (STILL_ACTIVE)
READER ReadFile-failed GLE=109
MS-CONPTY-TEST done
```

Zero bytes again; this time the child stayed alive (STILL_ACTIVE),
exactly like the powershell.exe 5.1 run.

## Verdict — the pwsh switch does NOT fix it

pwsh.exe 7.5.4 under inbox ConPTY fails identically to the other two
shells: zero bytes back in both runs, child crashed with 0xC0000005
in run 1 and alive-but-silent in run 2. The child shell is NOT the
variable that matters. The variable that matters is the console host:
WezTerm works because it ships its own OpenConsole.exe and never
touches the inbox conhost; everything under the inbox conhost fails
no matter which shell is spawned inside it.

The break is in the inbox conhost / ConPTY layer on Windows 11 26H2
(build 26300.9807), consistent with the DLL hunt's top hypothesis
(H1 — 26H2 ConPTY/conhost regression). The app's pwsh-first build
is staged on her PC (201,338 B, sha256 b49a4667... — see below) and
is harmless, but it will show the same no-prompt symptom as the 5.1
build when she runs it. Do not claim the terminal is fixed.

## What is still open

- O1: newer cumulative update past 26300.9807, or roll back to 24H2.
  Needs Penny's approval.
- O2: targeted AMSI disable test. Touches AV settings — needs her
  explicit word.
- O3 (switch to pwsh): DISPROVEN by this test.
- O4: report to Microsoft with the repro — now stronger: THREE
  shells fail (powershell 5.1, cmd, pwsh 7.5.4), all under inbox
  ConPTY, while WezTerm's OpenConsole works.
- O5: sfc /scannow + DISM. Needs Penny's word.
- O6: ProcMon boot trace of conhost/powershell startup. Needs a
  reboot and her cooperation.
- Unchosen alternative from Dec 12 ~07:57 EST: the no-ConPTY
  pipe-fallback mode for the terminal app. Plain pipes do not involve
  conhost at all, so it is the only code-side workaround left that
  could actually work — at the cost of a dumber terminal (no proper
  prompt, no PSReadLine, colors / Ctrl+C half-broken).

## Staged app build (this unit)

publish\LessRetardedPowershell.exe on her PC:
C:\Users\llm_development\less-retarded-powershell\publish\
201,338 B, dated 12/12/2026 08:34 AM, sha256
b49a46674902261b00886d6b1b7af5f2576282bf04480260bcaac029f647ac17
— exact match with the VM build. Same size as the fix-round build
by coincidence; the embedded DLL is new (UTF-16 strings prove the
pwsh.exe command line + powershell.exe fallback are present).
No instance was running when it was staged (tasklist confirmed none);
nothing was launched. Penny's stop-launch order stands — she runs
it herself via run.bat when ready.

## Notes

- `READER ReadFile-failed GLE=109` in both runs is teardown noise
  (broken pipe on ClosePseudoConsole), same as the earlier runs.
- `GLE=6` VT-mode/size lines mean the road-launched test has no
  console of its own — expected, not the cause. The app launched
  from her desktop shows the same zero-byte symptom.
- Road was down (3x 502 TUNNEL-DOWN) ~08:24 EST and recovered by
  ~08:36 EST. The first ship attempt was interrupted mid-send by a
  VM service restart (partial .b64, 93,093 of ~268,452 bytes); state
  was verified before reissuing and the re-send completed (90 chunks).

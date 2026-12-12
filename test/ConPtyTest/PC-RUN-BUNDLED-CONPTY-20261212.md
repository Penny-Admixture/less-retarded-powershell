# Headless bundled-ConPTY test on Penny's PC — Dec 12, 2026

## Question

Does loading ConPTY from the BUNDLED conpty.dll + OpenConsole.exe
(Microsoft's out-of-band ConPTY package, the WezTerm route) fix the
no-prompt bug, where the inbox conhost fails for every shell?

## Tool

MsConPtyTest.exe with a new `bundled` mode (marker MARKER_BUNDLED),
built from the Microsoft EchoCon sample translation — zero shared
code with the app's ConPtySession. Exe 166,350 B, sha256
6a3fb8301380e7771c8de091d47d0bf6111a9a23fed564dd74fcb5069741e7f9,
verified on the PC by dir + certutil -hashfile after shipping.

Bundled host files, shipped beside the test exe in
C:\Users\llm_development\conpty-test-ms\ (both verified by dir +
certutil -hashfile, both Authenticode Valid):

- conpty.dll — 119,608 B, sha256
  e971856f89748dc3b458125e9afdd79b5e9574a7c937676116d3cbbd3b71f492
- OpenConsole.exe — 1,089,336 B, sha256
  b17e48b07ef153b420f0a6e178bacd31fb4c3390e21ae746586213fc0719a775

Both from NuGet package Microsoft.Windows.Console.ConPTY
1.25.261109001 (MIT). The test refuses to run in `bundled` mode
when conpty.dll is missing (exit 2) so it cannot silently fall
back to the inbox host and prove nothing.

The test sets SetErrorMode SEM_FAILCRITICALERRORS |
SEM_NOGPFAULTERRORBOX FIRST, before anything else. No fault
dialog was reported during either run below (the previous worker's
test, missing this, popped two 0xc0000142 dialogs on her desktop
~08:35 EST).

## Run 1 — bundled pwsh, ~09:01 EST Dec 12, 2026

Command on the PC (cmd via pc.py road):

```
C:\Users\llm_development\conpty-test-ms\MsConPtyTest.exe bundled > C:\Users\llm_development\conpty-test-ms\bundled-run-20261212.log 2>&1
```

Road call EXIT 0. Output verbatim:

```
MS-CONPTY-TEST start shell=bundled-pwsh
CONPTY-HOST bundled-conpty.dll
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=46682032
READER started
ATTR ok
STARTED child-pid=4728
AFTER-5S bytes=0
AFTER-5S text=[]
WRITING echo MARKER_BUNDLED
WRITE ok=True written=21 GLE=0
AFTER-WRITE bytes=0
AFTER-WRITE text=[]
CHILD gotExit=True exit=3221225794
READER ReadFile-failed GLE=109
MS-CONPTY-TEST done
```

exit=3221225794 is 0xC0000005 (STATUS_ACCESS_VIOLATION) — pwsh.exe
crashed under the BUNDLED host, exactly like it did under the inbox
host.

## Run 2 — bundled pwsh repeat, ~09:02 EST Dec 12, 2026

Same command, output to bundled-run2-20261212.log. Output verbatim:

```
MS-CONPTY-TEST start shell=bundled-pwsh
CONPTY-HOST bundled-conpty.dll
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=46255920
READER started
ATTR ok
STARTED child-pid=49360
AFTER-5S bytes=0
AFTER-WRITE bytes=0
AFTER-WRITE text=[]
CHILD gotExit=True exit=3221225794
MS-CONPTY-TEST done
READER ReadFile-failed GLE=109
```

Identical signature: zero bytes, child crashed 0xC0000005.

## Verdict — the bundled host does NOT fix it

The bundled conpty.dll loads, CreatePseudoConsole succeeds, the
child starts — and pwsh.exe 7.5.4 still returns zero bytes and
crashes with 0xC0000005, exactly as under the inbox conhost. The
console host is NOT the variable either. The break is deeper than
the host: something the child loads or does at startup when
attached to ANY pseudoconsole on this Windows 11 26H2 build
(26300.9807) faults before the shell prints anything.

What this rules out:

- Child shell (powershell 5.1, cmd, pwsh 7.5.4 — all fail).
- Console host (inbox conhost AND bundled conpty.dll 1.25.x —
  both fail).
- The app's own ConPtySession (Microsoft's sample, zero shared
  code, fails identically).

What still stands: WezTerm works on the same PC. The remaining
difference is the AGE of the console host: WezTerm's bundled
OpenConsole.exe is from mid-2023 (last stable WezTerm release,
Feb 2024); the inbox 26H2 conhost and the 1.25.x out-of-band
package share a much newer codebase lineage. A real next split
would be testing an OLDER conpty.dll (the exact one WezTerm
ships, or a 1.19/1.20-era build) — untested, needs Penny's word
and another ship. Also still open: O1 update/rollback 26H2,
O2 AMSI disable test, O4 Microsoft report (now stronger — four
shell/host combinations fail), O5 sfc/DISM, O6 ProcMon trace,
and the pipe-fallback terminal mode (no ConPTY at all — the only
code-side workaround left that has not been disproven).

## The staged app build

The app build with the bundled loader (203,386 B, sha256
c4e8cedbe6d0a171602577ce8ec4028571637c8a7adec140f46eb1971494df93)
is staged in publish\ on her PC with conpty.dll + OpenConsole.exe
beside it. It is NOT a fix: it will show the same no-prompt
symptom. The one genuine improvement in it is the SetErrorMode
suppression — a faulting child can no longer pop a GUI dialog on
her desktop. Do not claim the terminal is fixed.

## Notes

- `READER ReadFile-failed GLE=109` in both runs is teardown noise
  (broken pipe on ClosePseudoConsole), same as the earlier runs.
- `GLE=6` VT-mode/size lines mean the road-launched test has no
  console of its own — expected, not the cause.
- The first `type` read-back of run 1 hung at the transport level
  (~3 min, killed) and was retried; the log file itself was
  complete on the PC. A hung road call is not a failed test.
- Road was up throughout the ship except the one hung read-back.

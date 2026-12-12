# Headless WezTerm-exact ConPTY test on Penny's PC — Dec 12, 2026

## Question

Does loading ConPTY from WezTerm's EXACT bundled host files
(conpty.dll + OpenConsole.exe 1.22.2502.04002, taken byte-identical
from her own WezTerm 20250725-073938-dd6e5bd2 install) fix the
no-prompt bug, where every shell under the inbox conhost AND under
the bundled 1.25.x host returns zero bytes?

## Tool

MsConPtyTest.exe with `bundled` mode (marker MARKER_BUNDLED),
built from the Microsoft EchoCon sample translation — zero shared
code with the app's ConPtySession. Exe 166,350 B, sha256
6a3fb8301380e7771c8de091d47d0bf6111a9a23fed564dd74fcb5069741e7f9,
verified on the PC by dir + certutil -hashfile. The test refuses
to run in `bundled` mode when conpty.dll is missing (exit 2) so it
cannot silently fall back to the inbox host and prove nothing.

The test sets SetErrorMode SEM_FAILCRITICALERRORS |
SEM_NOGPFAULTERRORBOX FIRST, before anything else. No fault
dialog was reported during either run below.

## Host files under test (WezTerm-exact, NOT the NuGet package)

In C:\Users\llm_development\conpty-test-ms\ beside the test exe
(copied from the staged publish\ pair, both verified by dir +
certutil -hashfile after the copy):

- conpty.dll — 109,104 B, FileVersion 1.22.2502.04002, sha256
  375bfb0479b6c53836ab307e3f9fd17bedbd733f2e9690943d0f12e72fb80777
- OpenConsole.exe — 1,153,064 B, FileVersion 1.22.2502.04002,
  sha256
  55b18996761c88c351820e82508e05ab0ec2194aeead20724fdfaeedec076ef4

Both from Penny's WezTerm 20250725-073938-dd6e5bd2 install at
C:\Program Files\WezTerm\ (read-only copy, Dec 12, 2026).
1.22.x was never published on NuGet (package list starts at
1.24.260303001) — her install is the only source.

## Run 1 — WezTerm-exact bundled pwsh, ~09:44 EST Dec 12, 2026

Command on the PC (cmd via pc.py road):

```
C:\Users\llm_development\conpty-test-ms\MsConPtyTest.exe bundled > C:\Users\llm_development\conpty-test-ms\wezterm-run-20261212.log 2>&1
```

Road call EXIT 0. Output verbatim:

```
MS-CONPTY-TEST start shell=bundled-pwsh
CONPTY-HOST bundled-conpty.dll
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=46981872
READER started
ATTR ok
STARTED child-pid=49788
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
crashed under the WezTerm-exact host, exactly like it did under
the inbox host and under the bundled 1.25.x host.

## Run 2 — WezTerm-exact bundled pwsh repeat, ~09:45 EST Dec 12, 2026

Same command, output to wezterm-run2-20261212.log. Output verbatim:

```
MS-CONPTY-TEST start shell=bundled-pwsh
CONPTY-HOST bundled-conpty.dll
VT-MODE no-console GLE=6
PIPES ok
SIZE-FALLBACK 80x24 (no console) GLE=6
SIZE 80x24
CREATEPSEUDOCONSOLE ok hPC=45109808
READER started
ATTR ok
STARTED child-pid=50292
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

Identical signature: zero bytes, child crashed 0xC0000005.

## Verdict — WezTerm's exact host does NOT fix it

The WezTerm-exact conpty.dll loads, CreatePseudoConsole succeeds,
the child starts — and pwsh.exe 7.5.4 still returns zero bytes and
crashes with 0xC0000005, exactly as under the inbox conhost and
under the bundled 1.25.x host. The console host is NOT the
variable, and host AGE is not the variable either: the 1.22.x host
from mid-2023 fails identically to the newest 1.25.x and the inbox
26H2 conhost. The break is deeper than the host: something the
child loads or does at startup when attached to ANY pseudoconsole
on this Windows 11 26H2 build (26300.9807) faults before the
shell prints anything.

What this rules out:

- Child shell (powershell 5.1, cmd, pwsh 7.5.4 — all fail).
- Console host (inbox conhost, bundled 1.25.x, WezTerm-exact
  1.22.x — all three fail identically).
- Host age (2023-era 1.22.x vs 2026-era 1.25.x — no difference).
- The app's own ConPtySession (Microsoft's sample, zero shared
  code, fails identically).

What still stands: WezTerm itself works on the same PC, and it
uses these exact files. The remaining difference is NOT the host
binaries — it is how WezTerm drives them (its own PTY session
setup, its own child spawn path, its environment) versus the
CreatePseudoConsole + CreateProcess path every failing test uses.
Next splits: O1 update/rollback 26H2, O2 AMSI disable test,
O4 Microsoft report (now strongest — five shell/host
combinations fail, three hosts), O5 sfc/DISM, O6 ProcMon trace
of the child startup, and the pipe-fallback terminal mode (no
ConPTY at all — the only code-side workaround left that has not
been disproven).

## The staged app build

The app build with the bundled loader (203,386 B, sha256
fb6ecce36293bae441ecfd3caf722527a4df20945bbe192240e71b253d0d7089)
is staged in publish\ on her PC with the WezTerm-exact
conpty.dll + OpenConsole.exe beside it (both hash-verified on
the PC). It is NOT a fix: it will show the same no-prompt
symptom. The one genuine improvement in it is the SetErrorMode
suppression — a faulting child can no longer pop a GUI dialog on
her desktop. Do not claim the terminal is fixed.

## Notes

- `READER ReadFile-failed GLE=109` in both runs is teardown noise
  (broken pipe on ClosePseudoConsole), same as the earlier runs.
- `GLE=6` VT-mode/size lines mean the road-launched test has no
  console of its own — expected, not the cause.
- The road went down (3x HTTP 502, TUNNEL-DOWN) at ~09:42 EST
  during staging and recovered on its own within minutes; the
  ship and both test runs ran on the recovered road. Nothing was
  re-issued blindly: every PC-side write was verified by dir +
  certutil -hashfile after the fact.
- C: free space on her PC is down to ~7.7 GB (was 20.71 GB at
  06:09 EST Dec 12) — flagged, not investigated; nothing was
  deleted.
- Unit 2 swap-in (fetch-conpty.sh verify-only rewrite, README,
  STATE.json) pushed Dec 12 ~09:43 EST: local 8944afd, remote
  8801d649. STATE.json-only follow-up: remote 8dcb4a8a.
  Penny's plain-words go-ahead for the blocked steps came at
  ~09:39 EST Dec 12.

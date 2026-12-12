OPENCODE HUNT BRIEF — DLL / hook breaking console-process startup on Penny's PC
Date: Dec 12, 2026. READ-ONLY diagnosis. No fixes. No money. Free model only.

BACKGROUND — read these two records first (same directory):
- PC-RUN-20261212.md (standalone ConPtyTest reproduces zero-bytes bug)
- PC-RUN-MS-SAMPLE-20261212.md (Microsoft EchoCon sample code, zero bytes from
  both powershell.exe and cmd.exe; cmd.exe child exited 0xC0000005 access violation)

SYMPTOMS:
- less-retarded-powershell launches but shows no prompt. ConPTY starts fine,
  child powershell.exe stays alive, ZERO bytes ever come back on the output pipe.
- Penny's screenshot ~07:55 EST Dec 12: running .\run.bat produced a
  "cmd.exe - Application Error (0xc0000142)" dialog (DLL init failure).
  run.bat only does: start "" publish\LessRetardedPowershell.exe
  So the failing process is cmd.exe itself.
- NARROWING COUNTER-EVIDENCE: PowerShell inside her WezTerm tabs works fine
  (git pull ran there). Road commands (pc.py, which runs cmd on her PC via
  finn-hands) have worked all morning — tasklist, dir, etc. all succeed.
  So cmd.exe does NOT fail everywhere; it fails at startup in some contexts
  (ConPTY children, bat launch via start).
- HYPOTHESIS: something hooks / injects into console processes at startup —
  antivirus, overlay, console enhancer, AppInit DLL, IFEO debugger, broken
  system DLL.

YOUR TOOLS — the road to her PC:
- pc.py reads its command from STDIN, argv is ignored. ALWAYS call it as:
  echo '<cmd>' | python3 ~/workspace/agent-link/pc.py
  A bare `python3 pc.py <cmd>` hangs forever. Road shell is cmd, NOT PowerShell.
  On her PC use `py`, not `python` / `python3`.
- If the road returns HTTP 502, retry up to 3x with backoff. A down road is
  weather, not her PC being off — re-probe, never declare failure on one try.

CHECKS TO RUN (all read-only, road commands only, never launch a GUI app):
1. tasklist /m for conhost.exe, cmd.exe, powershell.exe (and conhost children):
   `tasklist /m /FI "IMAGENAME eq conhost.exe"`,
   `tasklist /m /FI "IMAGENAME eq cmd.exe"`,
   `tasklist /m /FI "IMAGENAME eq powershell.exe"`.
   List every loaded DLL. Flag anything NOT signed by Microsoft or living
   outside System32 / SysWOW64 / WinSxS. Note full paths.
2. Registry (reg query, read-only):
   - `reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows" /v AppInit_DLLs`
   - `reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows" /v LoadAppInit_DLLs`
   - `reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\cmd.exe"`
   - same IFEO query for conhost.exe and powershell.exe
   - `reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows" /s` only if the above shows something; keep output bounded.
3. Event Viewer Application log around the failure times. Failures today:
   ~07:54-07:55 EST (= 12:54-12:55 UTC) for the 0xc0000142 dialog,
   ~07:55 EST (= 12:55 UTC) for the MS-test cmd crash (0xC0000005).
   Use wevtutil with a time-bounded query, newest first, e.g.:
   wevtutil qe Application /c:30 /rd:true /f:text /q:"*[System[TimeCreated[@SystemTime>='2026-12-12T12:40:00.000Z']]]"
   The faulting module name (Event ID 1000, Application Error) is the gold —
   capture it VERBATIM with its full path. Also look for 0xc0000142 / 0xc0000005
   events in the last 24h.
4. AV / overlay / console-enhancer inventory (read-only):
   - `wmic /namespace:\\root\SecurityCenter2 path AntiVirusProduct get displayName,productState /format:list`
   - `powershell -NoProfile -Command "Get-MpComputerStatus | Select-Object AMServiceEnabled,AntivirusEnabled,RealTimeProtectionEnabled"`
   - tasklist for known overlay/AV processes (Discord, Steam, Nvidia, Razer, etc.)
     — just list what is running; do NOT kill anything.
   - Check for known console enhancers (ConEmu, Cmder, Clink, ANSICON) in
     Program Files / startup entries.
5. Windows build + recent updates:
   - `reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion" /v CurrentBuild /v DisplayVersion /v UBR`
   - `wmic qfe get HotFixID,InstalledOn /format:list` (last few only; note
     anything installed in the last 7 days).
6. Baseline comparison if possible: same tasklist /m from a healthy conhost
   (e.g. the conhost backing her working WezTerm PowerShell tabs). Compare
   module sets: what is loaded in the FAILING contexts that is absent in the
   healthy one (or vice versa).

DELIVERABLE — write this file (absolute path):
  /home/hatch/workspace/less-retarded-powershell/test/ConPtyTest/DLL-HUNT-20261212.md
Contents, ASCII only:
- Faulting module if found (verbatim name + full path + which event).
- Full list of suspicious non-Microsoft DLLs with paths and which process loads them.
- AppInit / IFEO findings (verbatim values or "none found").
- AV / overlay inventory summary.
- Ranked hypotheses (most likely first) with the evidence for each.
- Recommended fix OPTIONS at the end (do NOT apply any fix).

HARD RULES:
- READ-ONLY. No disabling, uninstalling, registry edits, DLL removal,
  or sfc /scannow (a system repair scan needs Penny's word first).
- Do NOT launch any GUI app or console window on her PC. Road commands only.
- Do NOT launch less-retarded-powershell. Do NOT kill her terminal session
  (PID 11820) or anything else running. Do NOT touch her WezTerm tabs,
  ACID Pro, or PadForge.
- ASCII only in anything you write.
- If a check returns nothing useful, say so plainly — do not invent a culprit.

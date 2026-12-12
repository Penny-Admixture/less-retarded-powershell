# Bundled ConPTY host (WezTerm route)

The terminal app loads its ConPTY functions from the bundled
`conpty.dll` in this folder instead of `kernel32.dll`, so the
pseudoconsole is served by the bundled `OpenConsole.exe` — the same
console host WezTerm ships — instead of the inbox `conhost.exe`.

Why: on Penny's PC (Windows 11 26H2, build 26300.9807) every shell
spawned under the INBOX conhost via ConPTY returns zero bytes
(powershell 5.1, cmd, pwsh 7.5.4 — all proven with Microsoft's own
EchoCon sample). WezTerm works on the same PC because it never
touches the inbox conhost. This folder is the app doing what WezTerm
does. If `conpty.dll` is absent, the app falls back to `kernel32.dll`
(inbox conhost) and behaves as before.

## Source — WezTerm's exact files, NOT the latest NuGet package

The files here are byte-identical copies of the ones WezTerm
**20250725-073938-dd6e5bd2** ships, taken from Penny's own install
at `C:\Program Files\WezTerm\` (read-only copy, Dec 12, 2026).
Do NOT replace them with a newer ConPTY package: the latest NuGet
package (1.25.261109001) was tested Dec 12, 2026 and DISPROVEN —
pwsh still returned zero bytes and crashed 0xC0000005 under it,
exactly like the inbox host. The point is to copy what WezTerm
actually ships, and WezTerm ships the 1.22.x host below.

There is NO NuGet version matching these files: the
`Microsoft.Windows.Console.ConPTY` package version list starts at
1.24.260303001, so 1.22.x was never published there. Penny's
WezTerm install is the only source. To re-fetch, copy from a
WezTerm 20250725 install:

```
copy "C:\Program Files\WezTerm\conpty.dll" native\conpty\conpty.dll
copy "C:\Program Files\WezTerm\OpenConsole.exe" native\conpty\OpenConsole.exe
```

then verify the hashes below.

## Files in this folder

- `conpty.dll` — 109,104 B, FileVersion 1.22.2502.04002, sha256
  375bfb0479b6c53836ab307e3f9fd17bedbd733f2e9690943d0f12e72fb80777
  (from `C:\Program Files\WezTerm\conpty.dll`, WezTerm
  20250725-073938-dd6e5bd2, dated 07/30/2025 02:44 AM,
  Authenticode Valid)
- `OpenConsole.exe` — 1,153,064 B, FileVersion 1.22.2502.04002,
  sha256
  55b18996761c88c351820e82508e05ab0ec2194aeead20724fdfaeedec076ef4
  (from `C:\Program Files\WezTerm\OpenConsole.exe`, same build,
  dated 07/30/2025 02:44 AM, Authenticode Valid)
- `LICENSE.txt` — MIT license text (SPDX MIT, copyright Microsoft
  Corporation, per the ConPTY package nuspec)

BOTH files must ship next to the exe. `conpty.dll` alone silently
falls back to the built-in console host. `conpty.dll` loads the
`OpenConsole.exe` sitting beside it as the console host.

## Re-fetch / verify

Run `fetch-conpty.sh`. It verifies the two files in this folder
against the hashes above and prints the Windows copy command if
they are missing or wrong. It does NOT download them: no NuGet
version matches, and the files come from the WezTerm install.

## Git

The two binaries are NOT committed (the GitHub push path rejects
binary content). This README, LICENSE.txt and fetch-conpty.sh are
tracked; the binaries are copied from the WezTerm install. The PC
gets them via the file shipper, into `publish\` next to the exe.

## History

- Dec 12, 2026 ~08:47 EST: first attempt bundled NuGet 1.25.261109001
  (conpty.dll 119,608 B / OpenConsole.exe 1,089,336 B). DISPROVEN
  ~09:02 EST: two headless runs, zero bytes, pwsh child crashed
  0xC0000005 both times. Record:
  test/ConPtyTest/PC-RUN-BUNDLED-CONPTY-20261212.md
- Dec 12, 2026 ~09:22 EST: Penny authorized copying exactly what
  WezTerm ships. Files swapped to the 1.22.2502.04002 pair above.

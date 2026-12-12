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

## Source

NuGet package `Microsoft.Windows.Console.ConPTY`, version
**1.25.261109001** (latest stable, Dec 12, 2026), MIT licensed,
(C) Microsoft Corporation, project https://github.com/microsoft/terminal

Download:
https://api.nuget.org/v3-flatcontainer/microsoft.windows.console.conpty/1.25.261109001/microsoft.windows.console.conpty.1.25.261109001.nupkg

Package sha256:
3d77f535df848e44225c2a8912ac844fecb23f3057732b639f3034b587496f09

## Files in this folder

- `conpty.dll` — 119,608 B, sha256
  e971856f89748dc3b458125e9afdd79b5e9574a7c937676116d3cbbd3b71f492
  (from `runtimes/win-x64/native/conpty.dll` in the package)
- `OpenConsole.exe` — 1,089,336 B, sha256
  b17e48b07ef153b420f0a6e178bacd31fb4c3390e21ae746586213fc0719a775
  (from `build/native/runtimes/x64/OpenConsole.exe` in the package)
- `LICENSE.txt` — MIT license text (SPDX MIT, copyright Microsoft
  Corporation, per the package nuspec)

BOTH files must ship next to the exe. `conpty.dll` alone silently
falls back to the built-in console host. `conpty.dll` loads the
`OpenConsole.exe` sitting beside it as the console host.

## Re-fetch

Run `fetch-conpty.sh` (needs curl + unzip). It downloads the pinned
version above and re-extracts both files into this folder.

## Git

The two binaries are NOT committed (the GitHub push path rejects
binary content). This README, LICENSE.txt and fetch-conpty.sh are
tracked; the binaries are re-fetched from NuGet. The PC gets them
via the file shipper, into `publish\` next to the exe.

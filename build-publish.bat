@echo off
setlocal
cd /d %~dp0
where dotnet >nul 2>&1
if errorlevel 1 goto NODOTNET
rem Taskbar icon (U8): decode the shipped base64 .ico before
rem publishing, so the exe embeds it and ships it next to the exe.
rem The .ico itself is not committed (the push path rejects binary
rem content); the .b64 text is the source of truth.
if exist src\LessRetardedPowershell\assets\LessRetardedPowershell.ico goto ICONOK
if not exist src\LessRetardedPowershell\assets\LessRetardedPowershell.ico.b64 goto ICONOK
certutil -decode src\LessRetardedPowershell\assets\LessRetardedPowershell.ico.b64 src\LessRetardedPowershell\assets\LessRetardedPowershell.ico >nul
:ICONOK
dotnet publish src\LessRetardedPowershell\LessRetardedPowershell.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
if errorlevel 1 goto FAILED
echo Published to publish\LessRetardedPowershell.exe
rem Ship the .ico next to the exe when present (the window icon
rem falls back to the exe-dir file when the resource is missing).
if exist src\LessRetardedPowershell\assets\LessRetardedPowershell.ico copy /Y src\LessRetardedPowershell\assets\LessRetardedPowershell.ico publish\LessRetardedPowershell.ico
rem Bundled ConPTY host (WezTerm route): ship conpty.dll +
rem OpenConsole.exe next to the exe when present in the repo.
rem If they are absent (binaries are not committed), the app falls
rem back to the inbox conhost.
if exist native\conpty\conpty.dll copy /Y native\conpty\conpty.dll publish\conpty.dll
if exist native\conpty\OpenConsole.exe copy /Y native\conpty\OpenConsole.exe publish\OpenConsole.exe
goto END
:NODOTNET
echo dotnet SDK not found on PATH. Install the .NET 8 SDK first.
goto END
:FAILED
echo Publish failed. See the output above.
:END
endlocal

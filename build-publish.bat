@echo off
setlocal
cd /d %~dp0
where dotnet >nul 2>&1
if errorlevel 1 goto NODOTNET
dotnet publish src\LessRetardedPowershell\LessRetardedPowershell.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
if errorlevel 1 goto FAILED
echo Published to publish\LessRetardedPowershell.exe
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

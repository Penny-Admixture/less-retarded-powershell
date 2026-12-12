@echo off
setlocal
cd /d %~dp0
where dotnet >nul 2>&1
if errorlevel 1 goto NODOTNET
dotnet publish src\LessRetardedPowershell\LessRetardedPowershell.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
if errorlevel 1 goto FAILED
echo Published to publish\LessRetardedPowershell.exe
goto END
:NODOTNET
echo dotnet SDK not found on PATH. Install the .NET 8 SDK first.
goto END
:FAILED
echo Publish failed. See the output above.
:END
endlocal

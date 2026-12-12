@echo off
setlocal
cd /d %~dp0
if not exist publish\LessRetardedPowershell.exe goto MISSING
start "" publish\LessRetardedPowershell.exe
goto END
:MISSING
echo LessRetardedPowershell.exe not found under publish.
echo Run build-publish.bat first.
pause
:END
endlocal

@echo off
setlocal
rem Less Retarded Powershell first install. No admin, no git,
rem no compiler. Copies the app to your own Programs folder,
rem makes a Desktop shortcut, and starts it.
set "DEST=%LOCALAPPDATA%\Programs\LessRetardedPowershell"
if not exist "%DEST%" mkdir "%DEST%"
copy /Y "%~dp0LessRetardedPowershell.exe" "%DEST%\LessRetardedPowershell.exe" >nul
if errorlevel 1 goto FAILED
if exist "%~dp0LessRetardedPowershell.ico" copy /Y "%~dp0LessRetardedPowershell.ico" "%DEST%\LessRetardedPowershell.ico" >nul
if exist "%~dp0conpty.dll" copy /Y "%~dp0conpty.dll" "%DEST%\conpty.dll" >nul
if exist "%~dp0OpenConsole.exe" copy /Y "%~dp0OpenConsole.exe" "%DEST%\OpenConsole.exe" >nul
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop')+'\Less Retarded Powershell.lnk'); $s.TargetPath='%DEST%\LessRetardedPowershell.exe'; $s.WorkingDirectory='%DEST%'; $s.Save()"
echo Installed to %DEST%
echo A shortcut named Less Retarded Powershell is on your Desktop.
echo To update later, open the app and click the U button.
start "" "%DEST%\LessRetardedPowershell.exe"
goto END
:FAILED
echo Install failed. The exe could not be copied.
echo If the app is already running, close it and run this again.
pause
:END
endlocal

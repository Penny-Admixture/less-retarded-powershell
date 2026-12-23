@echo off
setlocal
rem Publish a binary release from a machine with the build
rem environment and gh auth. Used while GitHub Actions is
rem unavailable on the account; the release workflow in
rem .github\workflows\release.yml does the same thing in CI
rem once Actions runs again. Version comes from the csproj.
cd /d %~dp0..
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" src\LessRetardedPowershell\LessRetardedPowershell.csproj') do set "VERSION=%%v"
if "%VERSION%"=="" goto NOVERSION
echo Publishing version %VERSION%
if exist src\LessRetardedPowershell\assets\LessRetardedPowershell.ico goto ICONOK
certutil -decode src\LessRetardedPowershell\assets\LessRetardedPowershell.ico.b64 src\LessRetardedPowershell\assets\LessRetardedPowershell.ico >nul
:ICONOK
dotnet run --project test\BinaryUpdateTest
if errorlevel 1 goto FAILED
dotnet publish src\LessRetardedPowershell\LessRetardedPowershell.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish-release
if errorlevel 1 goto FAILED
if exist package rmdir /s /q package
mkdir package
copy /Y publish-release\LessRetardedPowershell.exe package\ >nul
if exist src\LessRetardedPowershell\assets\LessRetardedPowershell.ico copy /Y src\LessRetardedPowershell\assets\LessRetardedPowershell.ico package\ >nul
copy /Y packaging\install.bat package\ >nul
copy /Y packaging\README-ELLIOTT.txt package\ >nul
set "ZIP=LessRetardedPowershell-v%VERSION%-win-x64.zip"
powershell -NoProfile -Command "Compress-Archive -Path 'package\*' -DestinationPath '%ZIP%' -Force; $sha=[Security.Cryptography.SHA256]::Create(); $fs=[IO.File]::OpenRead('%ZIP%'); $h=([BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-','').ToLower(); $fs.Close(); Set-Content -NoNewline -Path '%ZIP%.sha256' -Value ($h + '  %ZIP%'); Write-Host ($h + '  %ZIP%')"
if errorlevel 1 goto FAILED
gh release create v%VERSION% %ZIP% %ZIP%.sha256 --repo Penny-Admixture/less-retarded-powershell --title "Less Retarded Powershell %VERSION%" --notes "Portable Windows build. Unzip, run install.bat, then update any time with the U button. No git, no compiler, no admin. SHA256 checksum is in the .sha256 file and in the asset digest."
if errorlevel 1 goto FAILED
echo Release v%VERSION% published.
goto END
:NOVERSION
echo Could not read Version from the csproj.
goto FAILED
:FAILED
echo Publish failed.
exit /b 1
:END
endlocal

# Build Less Retarded PowerShell installer (U23). ASCII only.
# Run on Penny PC. Does not touch running terminal or its config.
$ErrorActionPreference = "Stop"
$Repo = "C:\Users\llm_development\less-retarded-powershell"
$Stage = "C:\Users\llm_development\less-retarded-powershell-installer"
$Payload = Join-Path $Stage "payload"
$Iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $Iscc)) { throw "ISCC not found: $Iscc" }
if (Test-Path $Payload) { Remove-Item $Payload -Recurse -Force }
New-Item -ItemType Directory -Force $Payload | Out-Null
# Icon: decode from b64 source of truth if ico absent in repo
$Ico = Join-Path $Repo "src\LessRetardedPowershell\assets\LessRetardedPowershell.ico"
$IcoB64 = "$Ico.b64"
if (-not (Test-Path $Ico)) {
  certutil -decode $IcoB64 $Ico | Out-Null
}
dotnet publish "$Repo\src\LessRetardedPowershell\LessRetardedPowershell.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $Payload
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed $LASTEXITCODE" }
Copy-Item $Ico (Join-Path $Payload "LessRetardedPowershell.ico") -Force
foreach ($f in @("conpty.dll","OpenConsole.exe")) {
  $src = Join-Path $Repo "publish\$f"
  if (Test-Path $src) { Copy-Item $src $Payload -Force }
}
Get-ChildItem $Payload | Select-Object Name,Length
& $Iscc (Join-Path $Stage "less-retarded-powershell.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC failed $LASTEXITCODE" }
Get-ChildItem (Join-Path $Stage "dist") | Select-Object Name,Length
Get-FileHash (Join-Path $Stage "dist\LessRetardedPowershell-Setup-U23.exe") -Algorithm SHA256

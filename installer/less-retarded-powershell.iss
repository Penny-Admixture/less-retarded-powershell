; Less Retarded PowerShell - Inno Setup definition. ASCII only.
; Build on Windows: ISCC.exe less-retarded-powershell.iss
; Per-user install, no admin. Payload is self-contained single-file
; publish (no .NET runtime needed on target machine).
#define MyAppName "Less Retarded PowerShell"
#define MyAppVersion "U23"
#define MyAppPublisher "Penny Admixture"
#define MyAppExeName "LessRetardedPowershell.exe"

[Setup]
AppId={{7E4A2C91-5B3D-4F08-9A6E-1C8D2B4F6A30}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\LessRetardedPowershell
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=dist
OutputBaseFilename=LessRetardedPowershell-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile=payload\LessRetardedPowershell.ico

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "README-ELLIOTT.md"; DestDir: "{app}"; Flags: ignoreversion isreadme

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\LessRetardedPowershell.ico"; AppUserModelID: "PennyAdmixture.LessRetardedPowershell"
Name: "{group}\Readme - learn the shell"; Filename: "{app}\README-ELLIOTT.md"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\LessRetardedPowershell.ico"; AppUserModelID: "PennyAdmixture.LessRetardedPowershell"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: postinstall nowait skipifsilent

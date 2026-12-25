; kazak — Native Windows Installer (Inno Setup 6)
; Per-user install (no UAC Admin prompt), self-contained .NET 9 desktop + backend,
; Chrome extension bundle, Start Menu / optional Desktop shortcuts, and clean uninstaller.
;
; Build example:
;   ISCC.exe /DAppVersion=1.5.0 /DSourceDir=..\..\artifacts\stage /DOutputDir=..\..\artifacts /DOutputBaseFilename=kazak-Setup-v1.5.0-win-x64 kazak.iss

#ifndef AppVersion
  #define AppVersion "1.5.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\..\artifacts\stage"
#endif

#ifndef OutputDir
  #define OutputDir "..\..\artifacts"
#endif

#ifndef OutputBaseFilename
  #define OutputBaseFilename "kazak-Setup-v" + AppVersion + "-win-x64"
#endif

#define AppName "kazak"
#define AppPublisher "kazak contributors"
#define AppURL "https://nhanduc2912.github.io/kazak/"
#define AppExeName "Kazak.Desktop.exe"

[Setup]
AppId={{7E8C3B4D-2F91-4A6E-9B5C-81D4F0A3E62C}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL=https://github.com/Nhanduc2912/kazak/issues
AppUpdatesURL=https://github.com/Nhanduc2912/kazak/releases
DefaultDirName={localappdata}\Programs\kazak
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile=..\..\assets\logo\kazak-logo.ico
UninstallDisplayIcon={app}\Kazak.Desktop.exe
UninstallDisplayName={#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=Kazak.Desktop.exe,BrainBackend.exe
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Installs self-contained Kazak.Desktop.exe (+ runtime), backend\BrainBackend.exe (+ runtime),
; chrome-extension\, LICENSE, THIRD_PARTY_LICENSES.md, and README.md.
; Excludes developer .bat/.ps1 scripts and any locally downloaded Stockfish binaries
; (Stockfish 17 is provisioned automatically on first launch by Kazak.Desktop.exe).
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.bat,*.ps1,.env.example,stockfish*"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch kazak now"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExeName}"; Flags: nowait skipifnotsilent
Filename: "{win}\explorer.exe"; Parameters: """{app}\chrome-extension"""; Description: "Open Chrome Extension folder"; Flags: nowait postinstall skipifsilent unchecked

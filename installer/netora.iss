; NETORA installer (Inno Setup 6.3+). Built by .github/workflows/build.yml:
;   iscc /DVersion=1.0.0 /DArch=x64 installer\netora.iss
; Installs per user (no administrator prompt) to %LOCALAPPDATA%\Programs\NETORA.

#ifndef Version
  #define Version "1.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif

[Setup]
AppId={{6F1D2C3B-8E4A-4C59-9B1E-2A7D5C3E9F10}
AppName=NETORA
AppVersion={#Version}
AppVerName=NETORA {#Version}
AppPublisher=ASHENDRA2004
AppPublisherURL=https://github.com/ASHENDRA2004/NETORA-win
AppSupportURL=https://github.com/ASHENDRA2004/NETORA-win/issues
AppUpdatesURL=https://github.com/ASHENDRA2004/NETORA-win/releases
DefaultDirName={autopf}\NETORA
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=NETORA-Setup-{#Version}-{#Arch}
SetupIconFile=..\src\Netora.App\Assets\netora.ico
UninstallDisplayIcon={app}\NETORA.exe
UninstallDisplayName=NETORA
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no
MinVersion=10.0.17763
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "startup"; Description: "Start NETORA when I sign in (recommended)"; GroupDescription: "Startup:"

[Files]
Source: "..\out\win-{#Arch}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\NETORA"; Filename: "{app}\NETORA.exe"; Comment: "Internet data usage monitor"
Name: "{autodesktop}\NETORA"; Filename: "{app}\NETORA.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NETORA"; ValueData: """{app}\NETORA.exe"" --background"; Flags: uninsdeletevalue; Tasks: startup
; NETORA can also add this value itself from Settings; always remove it on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "NETORA"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\NETORA.exe"; Description: "Open NETORA now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM NETORA.exe /F"; Flags: runhidden; RunOnceId: "StopNetora"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN NETORA /F"; Flags: runhidden; RunOnceId: "RemoveTask"

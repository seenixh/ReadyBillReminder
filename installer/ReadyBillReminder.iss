; Inno Setup script for Ready Bill Reminder.
; Built by tools\publish.ps1, which passes the version:  ISCC.exe /DAppVersion=1.2.3 installer\ReadyBillReminder.iss
;
; Installs per user (no administrator prompt) into %LOCALAPPDATA%\Programs\Ready Bill Reminder, so the in-app
; updater can run it silently. Bills and settings live in %APPDATA%\BillReminder and are never touched by
; installing, updating, or uninstalling.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "Ready Bill Reminder"
#define AppExe "ReadyBillReminder.exe"
#define RepoUrl "https://github.com/seenixh/ready-bill-reminder"

[Setup]
AppId={{8C4E5B1A-6F0D-4E2B-9C3A-5D7E1F2A9B41}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=seenixh
AppPublisherURL={#RepoUrl}
AppSupportURL={#RepoUrl}/issues
AppUpdatesURL={#RepoUrl}/releases
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=ReadyBillReminder-Setup-{#AppVersion}
SetupIconFile=..\src\BillReminder.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; Close a running copy before replacing it (the updater also closes the app itself first).
CloseApplications=force
RestartApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoCompany=seenixh
VersionInfoDescription={#AppName} Setup

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\dist\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; The app adds its own "start when I sign in" entry (and keeps it pointed at the right place).
; Remove it on uninstall, and remove the entry left by builds from before the rename.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Bill Reminder"; Flags: deletevalue dontcreatekey

[Run]
; Without "skipifsilent", this also runs after a silent update, so the app comes straight back.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "StopReadyBillReminder"

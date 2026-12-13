; Inno Setup script for Ready Bill Reminder.
; Built by tools\publish.ps1, which passes the version:  ISCC.exe /DAppVersion=1.2.3 installer\ReadyBillReminder.iss
; (/DSourceExe=<path> takes the program from elsewhere than dist\ReadyBillReminder.exe.)
;
; Installs per user (no administrator prompt) into %LOCALAPPDATA%\Programs\Ready Bill Reminder, so the in-app
; updater can run it silently. Bills and settings live in %APPDATA%\BillReminder and are never touched by
; installing, updating, or uninstalling.
;
; Updates: the app downloads the new installer and runs it with /UPDATE=auto (nothing shown; the app comes back in the
; tray), /UPDATE=click (its progress shown; the app comes back) or /UPDATE=exit (nothing shown, as the app closes; it
; isn't started again), and /UPDATEPID=<its process ID>: the installer waits for that process to end before it puts
; anything in. The app is started again whether or not the update went in, and it tells by its own version. A copy with
; its own data folder passes /DATADIR="<folder>", so it comes back with the same one. Versions before 1.7.0 run it with
; /SILENT and no /UPDATE; the app is started after that too.
;
; /DTestBuild makes an installer for testing updates without touching a real install: another name, ID and folder,
; no startup entry, nothing that stops other copies, and the app is only started with /DATADIR (a test data folder).

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\dist\ReadyBillReminder.exe"
#endif
#define AppExe "ReadyBillReminder.exe"
#define RepoUrl "https://github.com/seenixh/ReadyBillReminder"
#ifdef TestBuild
  #define AppId "{{5D0E4A9C-2B7F-4C1E-8A63-9F4B2E7D1C58}"
  #define AppName "Ready Bill Reminder Test"
#else
  #define AppId "{{8C4E5B1A-6F0D-4E2B-9C3A-5D7E1F2A9B41}"
  #define AppName "Ready Bill Reminder"
#endif

[Setup]
AppId={#AppId}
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
#ifdef TestBuild
OutputBaseFilename=ReadyBillReminder-Setup-{#AppVersion}-TEST
#else
OutputBaseFilename=ReadyBillReminder-Setup-{#AppVersion}
#endif
SetupIconFile=..\src\BillReminder.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; Close a running copy before replacing it (an update waits for the app that started it to close first).
CloseApplications=force
RestartApplications=no
VersionInfoVersion={#AppVersion}
; The app's updater checks this name (a test installer has it too).
VersionInfoProductName=Ready Bill Reminder
VersionInfoCompany=seenixh
VersionInfoDescription={#AppName} Setup

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestName: "{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

#ifndef TestBuild
[Registry]
; The app adds its own "start when I sign in" entry (and keeps it pointed at the right place).
; Remove it on uninstall, and remove the entry left by builds from before the rename.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Bill Reminder"; Flags: deletevalue dontcreatekey
#endif

[Run]
; Without "skipifsilent", this also runs after a silent install (and after an update from a version before 1.7.0), so
; the app comes straight back. An update with /UPDATE starts it in DeinitializeSetup instead.
Filename: "{app}\{#AppExe}"; Parameters: "{code:StartArgs}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall; Check: StartAfterInstall

[UninstallDelete]
; What an update of a stand-alone copy leaves after swapping in a new version (it goes the next time the app starts).
Type: files; Name: "{app}\{#AppExe}.old"

#ifndef TestBuild
[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "StopReadyBillReminder"
#endif

[Code]
var
  UpdateMode: String;  // /UPDATE=auto, click or exit: run by the app's own update (see the top)

function InitializeSetup(): Boolean;
begin
  UpdateMode := Lowercase(ExpandConstant('{param:UPDATE|}'));
  Result := True;
end;

// ' --data-dir "<folder>"' for a copy with its own data folder (/DATADIR), otherwise nothing.
function DataDirArgs: String;
var
  Dir: String;
begin
  Dir := ExpandConstant('{param:DATADIR|}');
  if Dir = '' then Result := '' else Result := ' --data-dir "' + Dir + '"';
end;

function StartArgs(Param: String): String;
begin
  Result := Trim(DataDirArgs);
end;

// The [Run] entry: not for an update with /UPDATE (DeinitializeSetup starts the app then), and a test installer starts
// the app only with a test data folder.
function StartAfterInstall: Boolean;
begin
  Result := UpdateMode = '';
#ifdef TestBuild
  Result := Result and (ExpandConstant('{param:DATADIR|}') <> '');
#endif
end;

// An update: the app comes back when the installer is done, whether or not the update went in (it can tell by its
// version), unless it was exited on purpose.
procedure DeinitializeSetup;
var
  Args: String;
  Code: Integer;
begin
  if UpdateMode = 'auto' then Args := '--restart --updated --silent --tray'
  else if UpdateMode = 'click' then Args := '--restart --updated'
  else exit;
#ifdef TestBuild
  if ExpandConstant('{param:DATADIR|}') = '' then exit;
#endif
  try
    Exec(ExpandConstant('{app}\{#AppExe}'), Args + DataDirArgs, ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code);
  except
  end;
end;

function OpenProcess(dwDesiredAccess: Longword; bInheritHandle: Bool; dwProcessId: Longword): Longword;
external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(hHandle: Longword; dwMilliseconds: Longword): Longword;
external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(hObject: Longword): Bool;
external 'CloseHandle@kernel32.dll stdcall';

// An update: the app that started it closes right away; wait up to 30 seconds for it to be gone.
procedure WaitForUpdatingCopy;
var
  Pid, H: Longword;
begin
  Pid := StrToIntDef(ExpandConstant('{param:UPDATEPID|0}'), 0);
  if Pid = 0 then exit;
  H := OpenProcess($00100000, False, Pid);  // SYNCHRONIZE
  if H = 0 then exit;                       // gone already
  WaitForSingleObject(H, 30000);
  CloseHandle(H);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if UpdateMode <> '' then WaitForUpdatingCopy;
#if defined(TestBuild) && defined(TestFail)
  // /DTestFail (test installers only): stops here, as an update that can't go in would.
  Result := 'This test installer stops on purpose.';
#endif
end;

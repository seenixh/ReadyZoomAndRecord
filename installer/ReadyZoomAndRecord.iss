; Ready Zoom and Record's installer (Inno Setup 6). Made by release.ps1, which passes the version and the program:
;   ISCC /DAppVersion=1.0.0 /DSourceExe=<folder>\ReadyZoomAndRecord.exe /O<folder> /F<file name> installer\ReadyZoomAndRecord.iss
; It installs for the current Windows account only (no administrator needed), in %LOCALAPPDATA%\Programs\Ready Zoom and Record,
; with a Start menu shortcut. It is a silent installer: it asks nothing and shows only its progress, then starts the app
; (an update over an installed copy starts it in the tray, the way it was running). The usual Inno Setup options still
; work: /DIR="folder", /TASKS="desktopicon" for a desktop shortcut, /SILENT (progress only, the app not started) and
; /VERYSILENT (nothing shown). Settings stay in %APPDATA%\Ready Zoom and Record and pictures and
; recordings in Pictures / Videos, so uninstalling leaves them. "Start with Windows" and the graphics card choice are the app's
; own settings; uninstalling removes them if they belong to this copy.
; Updates: an installed copy downloads the new installer and runs it with /UPDATE=auto (nothing shown; the app comes back in
; the tray), /UPDATE=click (its progress shown; the app comes back) or /UPDATE=exit (nothing shown, as the app closes; it
; isn't started again, unless a copy started meanwhile had to be closed), and /UPDATEPID=<its process ID>: the installer
; waits for that process to end before it puts anything in. The app is started again whether or not the update went in, and
; it tells by its own version.
; /DTestBuild makes a copy for testing the installer itself: another name and ID, its startup entry in a test key, and no
; closing of a running Ready Zoom and Record (/DTestMutex puts that back).

#ifndef AppVersion
  #error Pass the version: /DAppVersion=1.0.0
#endif
#ifndef SourceExe
  #define SourceExe "..\bin\ReadyZoomAndRecord.exe"
#endif

#define ExeName "ReadyZoomAndRecord.exe"
#if !defined(TestBuild) || defined(TestMutex)
  #define Mutex "Local\ReadyZoomAndRecord.SingleInstance.v1"
#else
  #define Mutex "Local\ReadyZoomAndRecord.InstallerTest.NotUsed"
#endif
#define GpuKey "Software\Microsoft\DirectX\UserGpuPreferences"
#ifdef TestBuild
  #define AppId "{{2F5FA525-ADDC-4C2E-86F8-70CBF8DC82D6}"
  #define AppName "Ready Zoom and Record Test"
  #define RunKey "Software\ReadyZoomAndRecordInstallerTest\Run"
#else
  #define AppId "{{33AC364E-D0E5-41E1-B859-708EA446CD57}"
  #define AppName "Ready Zoom and Record"
  #define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
#endif
#define RunValue "Ready Zoom and Record"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=seenixh
AppPublisherURL=https://github.com/seenixh/ReadyZoomAndRecord
AppSupportURL=https://github.com/seenixh/ReadyZoomAndRecord/issues
AppUpdatesURL=https://github.com/seenixh/ReadyZoomAndRecord/releases
AppCopyright=seenixh
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Ready Zoom and Record
VersionInfoDescription={#AppName} Setup
; For this Windows account only: {autopf} is %LOCALAPPDATA%\Programs, and there's no administrator prompt.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
; No questions: only the progress is shown (the tasks page is skipped in ShouldSkipPage below).
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
; Windows 10 version 2004 or later, 64-bit (live zoom's magnifier and recording need it).
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#ExeName}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
; A running copy is asked to close in PrepareToInstall below (so it can save its settings), not by Restart Manager.
CloseApplications=no
RestartApplications=no

[Tasks]
; Not asked: off on a first install, as before on an update; /TASKS="desktopicon" turns it on.
Name: "desktopicon"; Description: "Put a shortcut on the desktop"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "{#ExeName}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#ExeName}"; Comment: "Screen zoom, capture, recording and drawing"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: desktopicon

[Run]
; Started when the installer is run normally (double-clicked); not with /SILENT or /VERYSILENT.
Filename: "{app}\{#ExeName}"; Parameters: "{code:StartArgs}"; Flags: nowait skipifsilent

[UninstallDelete]
; What Check for updates leaves after swapping in a new version (it goes the next time the app starts).
Type: files; Name: "{app}\{#ExeName}.old"

[Code]
var
  Updating: Boolean;     // installing over a copy that is already there
  UpdateMode: String;    // /UPDATE=auto, click or exit: run by the app's own update (see the top)
  ClosedACopy: Boolean;  // a running copy had to be asked to close

// No questions: the desktop shortcut keeps its earlier choice (none on a first install).
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := PageID = wpSelectTasks;
end;

// Inno Setup shows the Ready page when every other page is skipped. Setup goes straight on to installing instead, as
// soon as its window is up (a click on Install before then wouldn't count).
function SetTimer(hWnd, nIDEvent, uElapse, lpTimerFunc: Longword): Longword;
external 'SetTimer@user32.dll stdcall';
function KillTimer(hWnd, nIDEvent: Longword): Bool;
external 'KillTimer@user32.dll stdcall';

var
  StartTimer: Longword;

procedure StartInstalling(Arg1, Arg2, Arg3, Arg4: Longword);
begin
  KillTimer(0, StartTimer);
  StartTimer := 0;
  if (WizardForm <> nil) and (WizardForm.CurPageID = wpReady) then
    WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID <> wpReady then exit;
  // For the moment it is up, it looks like the progress page that follows.
  WizardForm.PageNameLabel.Caption := SetupMessage(msgWizardInstalling);
  WizardForm.PageDescriptionLabel.Caption := FmtMessage(SetupMessage(msgInstallingLabel), ['{#AppName}']);
  WizardForm.ReadyLabel.Visible := False;
  WizardForm.ReadyMemo.Visible := False;
  if StartTimer = 0 then
    StartTimer := SetTimer(0, 0, 50, CreateCallback(@StartInstalling));
end;

function InitializeSetup(): Boolean;
begin
  UpdateMode := Lowercase(ExpandConstant('{param:UPDATE|}'));
  Result := True;
end;

// An update: the app comes back when the installer is done, whether or not the update went in (it can tell by its version),
// unless it was closed on purpose.
procedure DeinitializeSetup;
var
  Args: String;
  Code: Integer;
begin
  if StartTimer <> 0 then KillTimer(0, StartTimer);
  if UpdateMode = 'auto' then Args := '--restart --tray --updated --silent'
  else if (UpdateMode = 'click') or ((UpdateMode = 'exit') and ClosedACopy) then Args := '--restart --updated'
  else exit;
  try
    Exec(ExpandConstant('{app}\{#ExeName}'), Args, ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code);
  except
  end;
end;

// A first install opens the app (its settings and a tip about the tray icon); an update starts it in the tray.
function StartArgs(Param: String): String;
begin
  if Updating then Result := '--tray' else Result := '';
end;

// Asks a running Ready Zoom and Record to exit (it saves its settings first; one that is recording, or has a picture
// open that isn't saved, asks first), and waits up to 15 seconds for it to go. True once none is running.
function CloseRunningCopy(Exe: String): Boolean;
var
  Code, I: Integer;
begin
  Result := not CheckForMutexes('{#Mutex}');
  if Result or (Exe = '') then exit;
  Exec(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to 30 do
  begin
    if not CheckForMutexes('{#Mutex}') then
    begin
      Sleep(500);  // a moment for the process itself to end after it lets go of the lock
      Result := True;
      exit;
    end;
    Sleep(500);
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

// Installing over a running copy: close it first. The copy already in the folder (or else the new one, unpacked to a
// temporary folder) passes the request on to whichever copy is running.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
begin
  Result := '';
  Updating := FileExists(ExpandConstant('{app}\{#ExeName}'));
  if UpdateMode <> '' then WaitForUpdatingCopy;
  if not CheckForMutexes('{#Mutex}') then exit;
  Exe := ExpandConstant('{app}\{#ExeName}');
  if not FileExists(Exe) then
  begin
    ExtractTemporaryFile('{#ExeName}');
    Exe := ExpandConstant('{tmp}\{#ExeName}');
  end;
  while not CloseRunningCopy(Exe) do
    if SuppressibleMsgBox('Ready Zoom and Record is still running. If it is asking whether to save a picture, answer it first, then click Retry.',
                          mbInformation, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then
    begin
      Result := 'Ready Zoom and Record is still running. Right-click its icon in the notification area, choose Exit, then run this installer again.';
      exit;
    end;
  ClosedACopy := True;
end;

function InitializeUninstall(): Boolean;
begin
  Result := CloseRunningCopy(ExpandConstant('{app}\{#ExeName}'));
  while not Result do
  begin
    if SuppressibleMsgBox('Ready Zoom and Record is still running. If it is asking whether to save a picture, answer it first, then click Retry.',
                          mbInformation, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then exit;
    Result := CloseRunningCopy(ExpandConstant('{app}\{#ExeName}'));
  end;
end;

// Uninstalling: the startup entry and the graphics card choice go too, if they belong to this copy (another copy's are
// left alone).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command, Exe: String;
begin
  if CurUninstallStep <> usUninstall then exit;
  Exe := ExpandConstant('{app}\{#ExeName}');
  if RegQueryStringValue(HKCU, '{#RunKey}', '{#RunValue}', Command) then
    if Pos(Lowercase(Exe), Lowercase(Command)) > 0 then
      RegDeleteValue(HKCU, '{#RunKey}', '{#RunValue}');
  if RegValueExists(HKCU, '{#GpuKey}', Exe) then
    RegDeleteValue(HKCU, '{#GpuKey}', Exe);
end;

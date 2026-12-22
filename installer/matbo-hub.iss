; MatboHub installer.
;
; It writes the app into the same layout the Hub uses for its own updates:
;   C:\Program Files\MatboHub\apps\matbo-hub\<version>\
; so a fresh install from this setup and a self-update end up in exactly the same shape,
; and the Hub only has to notice where it is running from.
;
; Nothing is carried inside this file except the Hub itself. Both runtimes it needs are
; fetched at install time, and only when they are missing:
;   - .NET 10 Desktop Runtime (about 57 MB): before anything is written, so a machine that
;     cannot get it is left exactly as it was.
;   - Windows App Runtime 2.7 (about 120 MB): after the files are in place.
; A machine that already has them downloads neither, and the Hub's own updates never carry
; them: an update only ever replaces the app, about 12 MB.

; The workflow sets MATBOHUB_VERSION. Using the environment instead of /D keeps the
; version as a plain string, so a value like 0.1.12 cannot be read as a number.
#define MyVersion GetEnv("MATBOHUB_VERSION")
#if MyVersion == ""
  #define MyVersion "0.0.0"
#endif

; One installer for everyone.
#define BuildSrc "..\publish"
#define BuildOut "..\dist"
#define OutName "MatboHub-Setup-" + MyVersion

[Setup]
AppId={{6C4A3E52-9F1B-4C77-9D3E-2B0A5E8F71C4}
AppName=MatboHub
AppVersion={#MyVersion}
AppVerName=MatboHub {#MyVersion}
AppPublisher=MatboHub
DefaultDirName={code:HubDir}
DefaultGroupName=MatboHub
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
; The old build ran from another folder, so the files Inno would lock-check are not the ones
; that are running. PrepareToInstall ends that exe, and this closes anything holding the new folder.
CloseApplications=yes
RestartApplications=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
InfoBeforeFile=instructions.rtf
OutputDir={#BuildOut}
OutputBaseFilename={#OutName}
SetupIconFile=..\src\MatboHub.Windows\Assets\hub.ico
UninstallDisplayIcon={app}\MatboHub.exe
UninstallDisplayName=MatboHub {#MyVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "instructions.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BuildSrc}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\MatboHub"; Filename: "{app}\MatboHub.exe"; WorkingDir: "{app}"; IconFilename: "{app}\MatboHub.exe"; Comment: "MatboHub"

[Run]
; curl.exe ships with Windows 10 1803 and later. No script block here on purpose:
; a brace inside a [Run] parameter would be read as the start of an Inno constant.
Filename: "curl.exe"; Parameters: "-fsSL --retry 2 -o ""{tmp}\WindowsAppRuntimeInstall-x64.exe"" ""https://aka.ms/windowsappsdk/2.7/2.7.0/windowsappruntimeinstall-x64.exe"""; StatusMsg: "Downloading the Windows App Runtime (about 120 MB, one time)..."; Flags: runhidden waituntilterminated; Check: NeedRuntime
Filename: "{tmp}\WindowsAppRuntimeInstall-x64.exe"; Parameters: "--quiet"; StatusMsg: "Installing the Windows App Runtime..."; Flags: runhidden waituntilterminated; Check: RuntimeMissing
Filename: "{tmp}\WindowsAppRuntimeInstall-x64.exe"; Parameters: "--quiet --force"; StatusMsg: "Repairing the Windows App Runtime..."; Flags: runhidden waituntilterminated; Check: RuntimeBroken
; Registering the helper here is what makes the first update quiet: the setup is already
; elevated, so the task is created with no extra prompt, and Settings can put it back later.
Filename: "{app}\MatboHub.exe"; Parameters: "--helper-register --quiet"; StatusMsg: "Setting up quiet updates..."; Flags: runhidden waituntilterminated
Filename: "{app}\MatboHub.exe"; Description: "Start MatboHub"; Flags: nowait postinstall skipifsilent

[InstallDelete]
; This setup keeps the AppId of the build called AppsHub, so it upgrades that installation in
; place. What the old build put down is removed here, so no second icon or folder is left.
; The old Hub's own folder only, never its siblings: Video Assets and the other apps live next to it.
Type: filesandordirs; Name: "{autopf}\AppsHub\apps\appshub"
Type: files; Name: "{userprograms}\Apps Hub.lnk"
Type: files; Name: "{commonprograms}\Apps Hub.lnk"
Type: filesandordirs; Name: "{userprograms}\Apps Hub"
Type: filesandordirs; Name: "{commonprograms}\Apps Hub"
Type: files; Name: "{userdesktop}\Apps Hub.lnk"
Type: files; Name: "{commondesktop}\Apps Hub.lnk"

[UninstallDelete]
Type: filesandordirs; Name: "{autopf}\MatboHub\apps\matbo-hub"
Type: filesandordirs; Name: "{autopf}\AppsHub\apps\matbo-hub"
; The Hub's data folders are not listed here. They are emptied in CurUninstallStepChanged
; below, which keeps builder.unlock and builder.grant (see the comment there).

[Messages]
UninstalledAll=MatboHub was removed.%n%nFolders that MatboHub created for other apps were left in place.

[Code]
// Pascal Script: semicolons end statements here, so every comment in this section is a
// double slash. Never a semicolon and never a brace, on any line of [Code].

const
  // The 10.0 channel link Microsoft keeps current. It always points at the newest 10.0
  // patch, so this setup does not have to be rebuilt every time .NET ships one.
  DotNetUrl = 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe';

// The folder the other apps already live in on a machine that had the old build, else the new one.
// An empty AppsHub\apps or one holding only the old Hub's own folder does not count, so a machine
// that only had the old Hub moves fully to the new name. Must match Legacy.InstallRootName in the app.
function LegacyRootInUse(): Boolean;
var
  Base: String;
  Rec: TFindRec;
begin
  Result := False;
  Base := ExpandConstant('{autopf}\AppsHub\apps\');
  if FindFirst(Base + '*', Rec) then
  begin
    try
      repeat
        if ((Rec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and (Rec.Name <> '.') and
           (Rec.Name <> '..') and (CompareText(Rec.Name, 'appshub') <> 0) then
          Result := True;
      until Result or (not FindNext(Rec));
    finally
      FindClose(Rec);
    end;
  end;
end;

function HubDir(Param: String): String;
begin
  if LegacyRootInUse() then
    Result := ExpandConstant('{autopf}\AppsHub\apps\matbo-hub\{#MyVersion}')
  else
    Result := ExpandConstant('{autopf}\MatboHub\apps\matbo-hub\{#MyVersion}');
end;

// Ends the old build before anything is replaced. It runs from a different folder than the new
// files, so Inno would not see it. The helper it started is the same exe, so this ends that too.
// A Hub that is open right now is ended as well: otherwise the "Start MatboHub" at the end
// starts a second copy that loses the single-instance check and quits, and he stays on the old
// version without knowing.
// The old logon task is removed as well, so it can never start a deleted exe.
// One request to close is not a promise: an app that is saving, or one showing a prompt, is
// still there a moment later, and replacing files under it is what produced "the file is locked"
// and an update that never finished. The setup asks, then waits for the process to really go, and
// if it will not go it says which program is open and lets the person close it and press Retry -
// instead of failing on a locked file with nothing on screen.
function HubStillRunning(): Boolean;
var
  ResultCode: Integer;
begin
  // find exits 0 when the name is in tasklist's answer and 1 when it is not, so no file has to
  // be read and no output has to be parsed here.
  if Exec(ExpandConstant('{cmd}'),
          '/c tasklist /FI "IMAGENAME eq MatboHub.exe" /NH | find /I "MatboHub.exe" >nul',
          '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := ResultCode = 0
  else
    Result := False;
end;

// Empty when the Hub is gone; the sentence to show when it is still there.
function HubBlockingMessage(Seconds: Integer): String;
var
  Waited: Integer;
begin
  Waited := 0;
  while (Waited < Seconds * 2) and HubStillRunning() do
  begin
    Sleep(500);
    Waited := Waited + 1;
  end;

  if HubStillRunning() then
    Result := 'MatboHub is still open. Close it, then press Retry.' + #13#10 +
              'MatboHub ما زال مفتوحًا. أغلقه ثم اضغط «إعادة المحاولة».'
  else
    Result := '';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AppsHub.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM MatboHub.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "AppsHub\Helper" /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := HubBlockingMessage(30);
end;

var
  RuntimeStateCache: Integer;

// The Windows App Runtime check. One PowerShell run, written to a file first so no quoting
// has to survive the command line. Exit code 0 means the runtime is installed and healthy:
// the 2.x framework package at 2.7.0.0 or newer for x64 with Status Ok, and its Main package
// with Status Ok. 1 means no 2.7 or newer framework package is listed at all. 2 means
// something is listed but is not Ok, or the Main package is missing, which needs a repair.
// Healthy means nothing is downloaded and nothing is run.
function RuntimeState(): Integer;
var
  ResultCode: Integer;
  Script: String;
  ScriptFile: String;
begin
  if RuntimeStateCache <> 0 then
  begin
    Result := RuntimeStateCache - 1;
    Exit;
  end;
  Script :=
    '$ErrorActionPreference = ''Stop''' + #13#10 +
    'try {' + #13#10 +
    '  $fw = @(Get-AppxPackage -Name ''Microsoft.WindowsAppRuntime.2*'' | Where-Object { [version]$_.Version -ge [version]''2.7.0.0'' })' + #13#10 +
    '  if ($fw.Count -eq 0) { exit 1 }' + #13#10 +
    '  $fwOk = @($fw | Where-Object { $_.Status -eq ''Ok'' -and "$($_.Architecture)" -match ''x64'' })' + #13#10 +
    '  $main = @(Get-AppxPackage -Name ''*WinAppRuntime.Main.2*'' | Where-Object { $_.Status -eq ''Ok'' })' + #13#10 +
    '  if ($fwOk.Count -ge 1 -and $main.Count -ge 1) { exit 0 }' + #13#10 +
    '  exit 2' + #13#10 +
    '} catch { exit 3 }' + #13#10;
  ScriptFile := ExpandConstant('{tmp}\runtime-check.ps1');
  SaveStringToFile(ScriptFile, Script, False);
  if Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptFile + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := ResultCode
  else
    Result := 3;
  // A check that could not run is treated like a missing runtime: install, as before.
  if Result > 2 then Result := 1;
  RuntimeStateCache := Result + 1;
  Log('MatboHub setup: Windows App Runtime check result ' + IntToStr(Result) + ' (0 healthy, 1 missing, 2 broken)');
end;

function RuntimeMissing(): Boolean;
begin
  Result := RuntimeState() = 1;
end;

function RuntimeBroken(): Boolean;
begin
  Result := RuntimeState() = 2;
end;

// True when the runtime has to be downloaded: missing or broken. False, and nothing fetched,
// when it is installed and healthy.
function NeedRuntime(): Boolean;
begin
  Result := RuntimeState() <> 0;
end;

// Stops the install with a reason. In a silent install there is nobody to answer a dialog,
// and a message box there waits for ever instead of failing, so silent runs log the reason
// and exit nonzero, which is what the thing that started the setup can actually see.
procedure StopInstall(Message: String);
begin
  Log('MatboHub setup: ' + Message);
  if not WizardSilent() then
    MsgBox(Message, mbError, MB_OK);
  Abort;
end;

// One signal that a 10.x desktop runtime is installed: a version value under this key.
// Microsoft's installers write it in one registry view or the other, so both are read.
function KeyHasTen(Root: Integer; const Sub: String): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(Root, Sub, Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Pos('10.', Names[I]) = 1 then
      begin
        Result := True;
        exit;
      end;
    end;
  end;
end;

// Another signal: the runtime's own folder holds a 10.x version. The files are the thing
// the Hub actually needs, so their presence counts even when the registry disagrees.
function FolderHasTen(): Boolean;
var
  Base: String;
  Rec: TFindRec;
begin
  Result := False;
  Base := ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App\');
  if FindFirst(Base + '10.*', Rec) then
  begin
    try
      repeat
        if (Rec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          Result := True;
      until Result or (not FindNext(Rec));
    finally
      FindClose(Rec);
    end;
  end;
end;

// And a third: what dotnet itself reports. Written to a file because Pascal Script cannot
// read a program's output directly.
function ListRuntimesHasTen(): Boolean;
var
  ResultCode: Integer;
  OutFile: String;
  Text: AnsiString;
begin
  Result := False;
  OutFile := ExpandConstant('{tmp}\dotnet-runtimes.txt');
  if not Exec(ExpandConstant('{cmd}'), '/C dotnet --list-runtimes > "' + OutFile + '" 2>nul', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    exit;
  if FileExists(OutFile) and LoadStringFromFile(OutFile, Text) then
    Result := Pos('Microsoft.WindowsDesktop.App 10.', Text) > 0;
end;

// True when this machine has no .NET 10 desktop runtime. The guard is here to help someone
// who lacks it, never to stop someone who has it, so any one signal is enough and only a
// machine where every signal says missing is asked to install it. A machine can hold the
// runtime and still fail one signal: the .NET installers have written this key in the
// 32-bit registry view only, which is what the first version of this guard did not allow for.
function NeedDotNet(): Boolean;
var
  Sub: String;
begin
  Sub := 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App';
  Result := False;

  if KeyHasTen(HKLM64, Sub) then
    exit;
  if KeyHasTen(HKLM32, Sub) then
    exit;
  if FolderHasTen() then
    exit;
  if ListRuntimesHasTen() then
    exit;

  Result := True;
end;

// Runs before anything is written to disk, so a machine that cannot get the runtime is left
// exactly as it was, instead of ending up with a Hub that will not start.
procedure InstallDotNetIfNeeded();
var
  ResultCode: Integer;
  Target: String;
  Command: String;
begin
  if not NeedDotNet() then
    exit;

  Target := ExpandConstant('{tmp}\windowsdesktop-runtime-10-win-x64.exe');

  WizardForm.StatusLabel.Caption := 'Downloading the .NET 10 Desktop Runtime (about 57 MB, one time)...';
  WizardForm.Update;

  Command := '-fsSL --retry 3 --retry-delay 2 -o "' + Target + '" "' + DotNetUrl + '"';
  if (not Exec('curl.exe', Command, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)) or
     (ResultCode <> 0) or (not FileExists(Target)) then
  begin
    StopInstall('MatboHub needs the .NET 10 Desktop Runtime, and it could not be downloaded.' + #13#10#13#10 +
                'Check the connection and run this setup again, or install the runtime once from:' + #13#10 +
                DotNetUrl + #13#10#13#10 +
                'Nothing was installed.');
  end;

  WizardForm.StatusLabel.Caption := 'Installing the .NET 10 Desktop Runtime...';
  WizardForm.Update;

  // 3010 and 1641 both mean the runtime went in and Windows wants a restart. Not a failure.
  if (not Exec(Target, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode)) or
     ((ResultCode <> 0) and (ResultCode <> 3010) and (ResultCode <> 1641)) then
  begin
    StopInstall('The .NET 10 Desktop Runtime did not install (code ' + IntToStr(ResultCode) + ').' + #13#10#13#10 +
                'Install it once from:' + #13#10 + DotNetUrl + #13#10#13#10 +
                'Then run this setup again. Nothing was installed.');
  end;

  if NeedDotNet() then
  begin
    StopInstall('The .NET 10 Desktop Runtime reported success, but Windows still does not list it.' + #13#10#13#10 +
                'Restart Windows and run this setup again. Nothing was installed.');
  end;
end;

// builder.unlock and builder.grant are the two files that decide whether the Builder is on for
// this machine. An uninstall removes everything else in the Hub's data folder as before, but
// these two stay: removing them would take the owner's Builder away without any message, and a
// reinstall would then have no way to know it had ever been there.
procedure EmptyDataFolder(const Dir: String);
var
  FindRec: TFindRec;
  Full: String;
begin
  if not DirExists(Dir) then Exit;
  if FindFirst(Dir + '\*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
        begin
          Full := Dir + '\' + FindRec.Name;
          if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
            DelTree(Full, True, True, True)
          else if (CompareText(FindRec.Name, 'builder.unlock') <> 0) and (CompareText(FindRec.Name, 'builder.grant') <> 0) then
            DeleteFile(Full);
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
  // RemoveDir only removes an empty folder, so the folder stays while those two are in it.
  RemoveDir(Dir);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    EmptyDataFolder(ExpandConstant('{localappdata}\MatboHub'));
    EmptyDataFolder(ExpandConstant('{localappdata}\AppsHub'));
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    InstallDotNetIfNeeded();
  end;

  // Once the old Hub folder is gone, an old install folder with nothing left in it is removed.
  // RemoveDir only removes an empty folder, so a machine where other apps still live there keeps it.
  if CurStep = ssPostInstall then
  begin
    RemoveDir(ExpandConstant('{autopf}\AppsHub\apps'));
    RemoveDir(ExpandConstant('{autopf}\AppsHub'));
  end;

  // The Windows App Runtime installs after the files, so the only thing left is to say so
  // plainly when it did not arrive: otherwise the Hub installs and then refuses to open.
  if CurStep = ssDone then
  begin
    RuntimeStateCache := 0;
    if NeedRuntime() then
    begin
      // The files are installed at this point, so a silent run is not failed over this note:
      // it is logged, and a person running it by hand still gets the dialog.
      Log('MatboHub setup: the Windows App Runtime is still missing, so the Hub will not open yet. Install it from https://aka.ms/windowsappsdk/2.7/2.7.0/windowsappruntimeinstall-x64.exe');
      if not WizardSilent() then
        MsgBox('MatboHub was installed, but the Windows App Runtime is still missing, so it will not open yet.' + #13#10#13#10 +
               'Install it once from:' + #13#10 +
               'https://aka.ms/windowsappsdk/2.7/2.7.0/windowsappruntimeinstall-x64.exe' + #13#10#13#10 +
               'Then open MatboHub again.', mbError, MB_OK);
    end;
  end;
end;

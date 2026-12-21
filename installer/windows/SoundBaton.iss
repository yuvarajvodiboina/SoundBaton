; SoundBaton for Windows: setup wizard (Inno Setup 6).
;   iscc /DAppVersion=2.7.1 /DSourceExe=..\..\out\SoundBaton.exe installer\windows\SoundBaton.iss
; Settings and the Mac link live in %APPDATA%\SoundBaton. Setup offers to start fresh when it finds
; them; the uninstaller asks whether to delete them (or deletes them when given /DELETEDATA).
; Per-user install, no admin: the same folder the app installs itself to
; (%LOCALAPPDATA%\Programs\SoundBaton), so self-updates keep working. "Start with Windows" stays
; the app's own setting (its setup turns it on); settings in %APPDATA%\SoundBaton are kept on uninstall.

#ifndef AppVersion
  #define AppVersion "2.7.2"
#endif
#ifndef SourceExe
  #define SourceExe "..\..\out\SoundBaton.exe"
#endif

[Setup]
AppId=SoundBaton
AppName=SoundBaton
AppVersion={#AppVersion}
AppVerName=SoundBaton {#AppVersion}
AppPublisher=CodeHorizon
AppPublisherURL=https://soundbaton.com
AppSupportURL=https://soundbaton.com/guide/
AppCopyright=© 2026 CodeHorizon
VersionInfoVersion={#AppVersion}
VersionInfoDescription=SoundBaton Setup
DefaultDirName={localappdata}\Programs\SoundBaton
UsePreviousAppDir=no
; Show the welcome page even on an upgrade (Inno Setup 6 hides it by default), so opening the
; setup always shows a window before anything is installed.
DisableWelcomePage=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\..\out
OutputBaseFilename=SoundBaton-Setup
SetupIconFile=..\..\windows\Assets\SoundBaton.ico
UninstallDisplayIcon={app}\SoundBaton.exe
UninstallDisplayName=SoundBaton
WizardStyle=modern
; Pictures drawn from the logo by design/make-setup-images.swift (100% and 200% sizes).
WizardImageFile=wizard.bmp,wizard@2x.bmp
WizardSmallImageFile=small.bmp,small@2x.bmp
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Messages]
WelcomeLabel2=This installs [name/ver], which shares your AirPods between this PC and your Mac.%n%nNo admin rights needed. SoundBaton for Mac is a separate download from soundbaton.com.
FinishedLabel=SoundBaton is installed. It runs in the notification area, next to the clock.%n%nYou can find it later in the Start menu.

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\SoundBaton"; Filename: "{app}\SoundBaton.exe"; WorkingDir: "{app}"; Comment: "SoundBaton: AirPods switching between this PC and your Mac"

[Run]
; A silent run is a self-update: start the new version in the tray, as before the update.
Filename: "{app}\SoundBaton.exe"; Parameters: "{code:RunArgs}"; Description: "Open SoundBaton"; Flags: nowait postinstall

[UninstallRun]
; Close a running SoundBaton first, so its files can be removed.
Filename: "{app}\SoundBaton.exe"; Parameters: "--quit"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "QuitSoundBaton"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  OldAppsKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\SoundBaton';

var
  DataPage: TInputOptionWizardPage;

function RunArgs(Param: String): String;
begin
  if WizardSilent() then Result := '--tray' else Result := '';
end;

{ SoundBaton 2.7.0 and 2.7.1 update by starting the download with --tray (it used to be the app
  itself). Given that, run this setup again without its windows, as newer versions do. }
function InitializeSetup(): Boolean;
var
  I, Code: Integer;
begin
  Result := True;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '--tray') = 0 then
    begin
      Exec(ExpandConstant('{srcexe}'), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-', '', SW_HIDE, ewNoWait, Code);
      Result := False;
      Exit;
    end;
end;

function DataDir(): String;
begin
  Result := ExpandConstant('{userappdata}\SoundBaton');
end;

function HasData(): Boolean;
begin
  Result := FileExists(DataDir() + '\settings.json');
end;

procedure InitializeWizard();
begin
  DataPage := CreateInputOptionPage(wpWelcome,
    'Your SoundBaton settings', 'SoundBaton was set up on this PC before.',
    'Keep your settings and the link to your Mac, or start fresh and set SoundBaton up again after installing.',
    True, False);
  DataPage.Add('Keep my settings and the link to my Mac');
  DataPage.Add('Start fresh: delete them (link the Mac again afterwards)');
  DataPage.Values[0] := True;
end;

{ Started from SmartScreen's "Run anyway", Windows can open the wizard minimized, so a new user sees
  nothing happen. Show it on top instead. }
procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpWelcome then
    BringToFrontAndRestore();
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = DataPage.ID) and not HasData();
end;

{ Ask a running SoundBaton to quit (it saves its state and unmutes the speakers) instead of
  letting Windows close it, which it can't tell from a shutdown. }
procedure QuitRunning();
var
  Code: Integer;
begin
  if FileExists(ExpandConstant('{app}\SoundBaton.exe')) then
    Exec(ExpandConstant('{app}\SoundBaton.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  QuitRunning();
  if HasData() and DataPage.Values[1] then
    DelTree(DataDir(), True, True, True);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { A copy that installed itself (before this setup existed) listed itself in Settings > Apps
    under its own entry; this setup's entry replaces it. }
  if CurStep = ssPostInstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKCU, OldAppsKey);
    { Settings > Apps > Uninstall runs SoundBaton's own questions, which open on top (this
      uninstaller's could open minimized); it then runs this uninstaller with /SILENT. }
    RegWriteStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\SoundBaton_is1',
      'UninstallString', '"' + ExpandConstant('{app}\SoundBaton.exe') + '" --uninstall');
  end;
end;

function DeleteDataAsked(): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/DELETEDATA') = 0 then Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if DirExists(ExpandConstant('{userappdata}\SoundBaton')) then
      if DeleteDataAsked() or (not UninstallSilent() and (MsgBox(
          'Also delete your SoundBaton settings and the link to your Mac?' + #13#10#13#10 +
          'Choose No to keep them for the next time you install SoundBaton.',
          mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES)) then
        DelTree(ExpandConstant('{userappdata}\SoundBaton'), True, True, True);
    RegDeleteValue(HKCU, RunKey, 'SoundBaton');
    RegDeleteValue(HKCU, ApprovedKey, 'SoundBaton');
    RegDeleteKeyIncludingSubkeys(HKCU, OldAppsKey);
  end;
end;

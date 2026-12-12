; SoundBaton for Windows: setup wizard (Inno Setup 6).
;   iscc /DAppVersion=2.7.1 /DSourceExe=..\..\out\SoundBaton.exe installer\windows\SoundBaton.iss
; Per-user install, no admin: the same folder the app installs itself to
; (%LOCALAPPDATA%\Programs\SoundBaton), so self-updates keep working. "Start with Windows" stays
; the app's own setting (its setup turns it on); settings in %APPDATA%\SoundBaton are kept on uninstall.

#ifndef AppVersion
  #define AppVersion "2.7.0"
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
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Messages]
WelcomeLabel2=This installs SoundBaton [ver], which shares your AirPods between this PC and your Mac.%n%nNo admin rights needed. SoundBaton for Mac is a separate download from soundbaton.com.

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\SoundBaton"; Filename: "{app}\SoundBaton.exe"; WorkingDir: "{app}"; Comment: "SoundBaton: AirPods switching between this PC and your Mac"

[Run]
Filename: "{app}\SoundBaton.exe"; Description: "Open SoundBaton"; Flags: nowait postinstall

[UninstallRun]
; Close a running SoundBaton first, so its files can be removed.
Filename: "{app}\SoundBaton.exe"; Parameters: "--quit"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "QuitSoundBaton"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  OldAppsKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\SoundBaton';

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
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { A copy that installed itself (before this setup existed) listed itself in Settings > Apps
    under its own entry; this setup's entry replaces it. }
  if CurStep = ssPostInstall then
    RegDeleteKeyIncludingSubkeys(HKCU, OldAppsKey);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKCU, RunKey, 'SoundBaton');
    RegDeleteValue(HKCU, ApprovedKey, 'SoundBaton');
    RegDeleteKeyIncludingSubkeys(HKCU, OldAppsKey);
  end;
end;

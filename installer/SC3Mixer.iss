; Built by scripts/build-installer.ps1 using Inno Setup 7.
#define Product "SC3 Mixer"
#define ProjectUrl "https://github.com/cryss1ut/sc3-mixer"
#define Exe "Sc3Mixer.exe"

#ifdef TestId
  ; The integration test never points at the user's shortcuts, Run key or app.
  #define Id "SC3Mixer-Test-" + TestId
  #define MutexName "Local\" + Id
  #define Target "{src}\test install"
  #define Menu "{app}\..\menu"
  #define Desktop "{app}\..\desktop"
  #define LoginKey "Software\" + Id
#else
  #define Id "SC3Mixer.cryss1ut"
  #define MutexName "Local\Sc3Mixer.Fifine.1"
  #define Target "{localappdata}\Programs\SC3 Mixer"
  #define Menu "{userprograms}"
  #define Desktop "{userdesktop}"
  #define LoginKey "Software\Microsoft\Windows\CurrentVersion\Run"
#endif

[Setup]
AppId={#Id}
AppName={#Product}
AppVersion={#AppVersion}
AppVerName={#Product} {#AppVersion}
AppPublisher=SC3 Mixer contributors
AppPublisherURL={#ProjectUrl}
AppSupportURL={#ProjectUrl}/issues
AppUpdatesURL={#ProjectUrl}/releases
AppMutex={#MutexName}
SetupMutex=Local\{#Id}.Setup
CloseApplications=no
RestartApplications=no
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
DefaultDirName={#Target}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableReadyPage=yes
ShowLanguageDialog=yes
UsePreviousTasks=no
SetupIconFile=..\src\Sc3Mixer.ico
UninstallDisplayIcon={app}\{#Exe}
WizardStyle=modern dark
WizardImageFile=panel.png
WizardSmallImageFile=mark.png
VersionInfoDescription=SC3 Mixer Setup
VersionInfoProductName={#Product}
VersionInfoVersion={#FileVersion}
VersionInfoProductTextVersion={#AppVersion}
#ifdef TestId
OutputBaseFilename={#Id}
#else
OutputBaseFilename=SC3Mixer-Setup
#endif
Compression=lzma2/normal
SolidCompression=yes
#ifdef SignRelease
SignTool=sc3
SignedUninstaller=yes
#endif

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

#include "messages.iss"

[Tasks]
Name: "desktop"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked; Check: OfferDesktop(False)
Name: "desktop"; Description: "{cm:CreateDesktopIcon}"; Check: OfferDesktop(True)
Name: "login"; Description: "{cm:Login}"; Flags: unchecked; Check: OfferLogin(False)
Name: "login"; Description: "{cm:Login}"; Check: OfferLogin(True)

[Files]
Source: "{#Payload}\{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\notices\*.txt"; DestDir: "{app}\notices"; Flags: ignoreversion

[Icons]
Name: "{#Menu}\{#Product}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Flags: uninsneveruninstall; Check: MenuAvailable
Name: "{#Desktop}\{#Product}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Tasks: desktop; Flags: uninsneveruninstall; Check: DesktopAvailable

#ifndef TestId
[Run]
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,{#Product}}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent
Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Flags: nowait skipifnotsilent; Check: RestartAfterUpdate
#endif

[Code]
const
  RunKey = '{#LoginKey}';
  Name = '{#Product}';
  Suffix = '\{#Exe}" --tray';

var
  OriginalLogin: String;
  LoginAllowed: Boolean;

function RestartAfterUpdate: Boolean;
begin
  Result := ExpandConstant('{param:SC3UPDATE|0}') = '1';
end;

function InstalledCommand: String;
begin
  Result := '"' + ExpandConstant('{app}\{#Exe}') + '" --tray';
end;

{ Match LaunchOptions.Registered, including the portable version. Never replace
  a command that happens to use our display name for something else. }
function ReadLogin(var Command: String): Boolean;
begin
  Command := '';
  Result := not RegValueExists(HKCU, RunKey, Name);
  if Result then Exit;
  if not RegQueryStringValue(HKCU, RunKey, Name, Command) then Exit;
  Result := (Length(Command) > Length(Suffix) + 1) and
    (Copy(Command, 1, 1) = '"') and
    (Pos('"', Copy(Command, 2, Length(Command))) = Length(Command) - Length('" --tray')) and
    (CompareText(Copy(Command, Length(Command) - Length(Suffix) + 1, Length(Suffix)), Suffix) = 0);
end;

function OfferLogin(Enabled: Boolean): Boolean;
begin
  Result := LoginAllowed and ((OriginalLogin <> '') = Enabled);
end;

function DesktopLink: String;
begin
  Result := ExpandConstant('{#Desktop}\{#Product}.lnk');
end;

function MenuLink: String;
begin
  Result := ExpandConstant('{#Menu}\{#Product}.lnk');
end;

function OwnLink(Path: String): Boolean;
var
  Shell, Shortcut: Variant;
begin
  Result := False;
  if not FileExists(Path) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Shortcut := Shell.CreateShortcut(Path);
    Result := CompareText(Shortcut.TargetPath, ExpandConstant('{app}\{#Exe}')) = 0;
  except
    Log('Could not inspect shortcut. Leaving it unchanged.');
  end;
end;

function MenuAvailable: Boolean;
begin
  Result := not FileExists(MenuLink) or OwnLink(MenuLink);
end;

function DesktopAvailable: Boolean;
begin
  Result := not FileExists(DesktopLink) or OwnLink(DesktopLink);
end;

function OfferDesktop(Enabled: Boolean): Boolean;
begin
  if Enabled then Result := OwnLink(DesktopLink)
  else Result := not FileExists(DesktopLink);
end;

function InitializeSetup: Boolean;
begin
  LoginAllowed := ReadLogin(OriginalLogin);
  Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Current: String;
begin
  #ifdef TestId
  if (CurStep = ssDone) and WizardSilent and RestartAfterUpdate then
    Log('SC3 Mixer relaunch requested');
  #endif
  if CurStep <> ssPostInstall then Exit;
  if not WizardIsTaskSelected('desktop') and OwnLink(DesktopLink) then DeleteFile(DesktopLink);
  if not LoginAllowed then Exit;
  if not ReadLogin(Current) or (Current <> OriginalLogin) then Exit;
  if WizardIsTaskSelected('login') then begin
    if not RegWriteStringValue(HKCU, RunKey, Name, InstalledCommand) then
      Log('Could not set the SC3 Mixer startup entry.');
  end else if Current <> '' then begin
    if not RegDeleteValue(HKCU, RunKey, Name) then Log('Could not remove the SC3 Mixer startup entry.');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Current: String;
begin
  if CurUninstallStep = usUninstall then begin
    if OwnLink(MenuLink) then DeleteFile(MenuLink);
    if OwnLink(DesktopLink) then DeleteFile(DesktopLink);
  end;
  if CurUninstallStep = usPostUninstall then
    if ReadLogin(Current) and (CompareText(Current, InstalledCommand) = 0) then
      RegDeleteValue(HKCU, RunKey, Name);
end;

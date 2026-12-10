; Lostek installer.
;
; Per-user throughout: installs under %LOCALAPPDATA%\Programs\Lostek, writes only to HKCU, and asks
; for no elevation, so it can be installed on a managed machine by someone who isn't an administrator.
;
; Lostek is a self-contained native exe, so unlike Termyn there's no .NET runtime to look for.
;
; Built by packaging/build.ps1, which publishes the app first and passes the version in.

#ifndef AppVersion
  ; No fallback on purpose. A default here would be a second place the version lives, and compiling
  ; this directly would then produce an installer confidently mislabelled with a stale number.
  #error AppVersion must be passed in: build with packaging/build.ps1
#endif

#ifndef PublishDir
  ; Only for compiling the script by hand. build.ps1 passes the directory it actually published to.
  #define PublishDir "..\artifacts\publish"
#endif

#define AppName "Lostek"
#define AppPublisher "Tridian"
#define AppExe "Lostek.exe"
#define AppUrl "https://github.com/tridian-tn/Lostek"

[Setup]
AppId={{4CB685E7-8DA7-4DE5-B88A-91D34FA58E21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}

; Per-user: no UAC prompt, nothing in Program Files. Empty overrides mean it can't be talked into a
; machine-wide install from the command line or a dialog.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}

; Lostek is often left open on a log, so an upgrade usually finds it running. Restart Manager asks
; it to close (it's an ordinary window, so it just goes) rather than leaving files in use.
CloseApplications=yes
RestartApplications=no

OutputDir=..\artifacts
OutputBaseFilename=Lostek-{#AppVersion}-setup
SetupIconFile=..\assets\lostek.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]

{ Whether to delete the user's settings, highlight rules, saved searches and saved tabs.

  Asked when there's someone to ask. Running unattended it keeps them unless told otherwise with
  /REMOVEDATA=yes: keeping them is the recoverable half of the choice. }
function ShouldRemoveUserData(): Boolean;
var
  Requested: String;
begin
  Requested := LowerCase(ExpandConstant('{param:REMOVEDATA|}'));

  if (Requested = 'yes') or (Requested = 'true') or (Requested = '1') then
  begin
    Log('User data: removing, asked for on the command line.');
    Result := True;
    Exit;
  end;

  if (Requested = 'no') or (Requested = 'false') or (Requested = '0') then
  begin
    Log('User data: keeping, asked for on the command line.');
    Result := False;
    Exit;
  end;

  if UninstallSilent() then
  begin
    Log('User data: keeping, because this is an unattended uninstall and nobody was asked.');
    Result := False;
    Exit;
  end;

  Result := MsgBox(
    'Remove your Lostek settings, highlight rules, saved searches and saved tabs?' + #13#10#13#10 +
    ExpandConstant('{userappdata}\Lostek') + #13#10#13#10 +
    'Choose No to keep them, so reinstalling picks up where you left off.',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;

  if Result then
    Log('User data: removing, at the user''s request.')
  else
    Log('User data: keeping, at the user''s request.');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;

  { Only if there's something there, so nobody's asked about files they never had. }
  if not DirExists(ExpandConstant('{userappdata}\Lostek')) then
    Exit;

  if ShouldRemoveUserData() then
  begin
    DelTree(ExpandConstant('{userappdata}\Lostek'), True, True, True);
    Log('User data removed.');
  end;
end;

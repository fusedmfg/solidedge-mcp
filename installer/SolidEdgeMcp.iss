; SolidEdge-MCP Windows Installer (Inno Setup 6)
; Supports seamless in-place upgrades via fixed AppId GUID without touching AI client MCP configs.

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0-preview.1"
#endif

#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif

#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

#define MyAppName "SolidEdge-MCP"
#define MyAppPublisher "FusedMfg"
#define MyAppURL "https://github.com/fusedmfg/solidedge-mcp"
#define MyAppExeName "solidedge-mcp.exe"

[Setup]
; Fixed AppId GUID ensures newer installers automatically upgrade in-place
AppId={{7C4B9E3D-6E1A-4D8C-A7F2-9B3C4E5D6F7A}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\SolidEdgeMcp
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=SolidEdgeMcp-Setup-{#MyAppVersion}-win-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Per-user install by default (no admin UAC required on corporate workstations); allow elevation if requested
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ChangesEnvironment=yes
CloseApplications=yes
RestartApplications=no
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "addtopath"; Description: "Add SolidEdge-MCP to your PATH (recommended so AI clients can invoke 'solidedge-mcp')"; GroupDescription: "System Integration:"

[Files]
Source: "{#PublishDir}\solidedge-mcp.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\SolidEdge-MCP Doctor (Check Environment)"; Filename: "powershell.exe"; Parameters: "-NoExit -Command ""& '{app}\{#MyAppExeName}' doctor"""; WorkingDir: "{app}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"

[Run]
Filename: "powershell.exe"; Parameters: "-NoExit -Command ""& '{app}\{#MyAppExeName}' doctor"""; Description: "Run environment check (solidedge-mcp doctor)"; Flags: nowait postinstall skipifsilent unchecked

[Code]
const
  EnvironmentKey = 'Environment';

function GetPathRootKey: Integer;
begin
  if IsAdminInstallMode then
    Result := HKEY_LOCAL_MACHINE
  else
    Result := HKEY_CURRENT_USER;
end;

function GetPathSubKey: string;
begin
  if IsAdminInstallMode then
    Result := 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
  else
    Result := EnvironmentKey;
end;

procedure AddToPath(const NewDir: string);
var
  Paths: string;
  UpperPaths, UpperDir: string;
begin
  if not RegQueryStringValue(GetPathRootKey, GetPathSubKey, 'Path', Paths) then
    Paths := '';

  UpperPaths := ';' + Uppercase(Paths) + ';';
  UpperDir := ';' + Uppercase(NewDir) + ';';
  if Pos(UpperDir, UpperPaths) > 0 then
    Exit;

  if (Length(Paths) > 0) and (Paths[Length(Paths)] <> ';') then
    Paths := Paths + ';';
  Paths := Paths + NewDir;

  RegWriteExpandStringValue(GetPathRootKey, GetPathSubKey, 'Path', Paths);
end;

procedure RemoveFromPath(const DirToRemove: string);
var
  Paths, NewPaths, Segment: string;
  P: Integer;
  UpperTarget: string;
begin
  if not RegQueryStringValue(GetPathRootKey, GetPathSubKey, 'Path', Paths) then
    Exit;

  UpperTarget := Uppercase(DirToRemove);
  NewPaths := '';
  while Length(Paths) > 0 do
  begin
    P := Pos(';', Paths);
    if P = 0 then
    begin
      Segment := Paths;
      Paths := '';
    end
    else
    begin
      Segment := Copy(Paths, 1, P - 1);
      Delete(Paths, 1, P);
    end;

    if (Length(Segment) > 0) and (Uppercase(Segment) <> UpperTarget) then
    begin
      if Length(NewPaths) > 0 then
        NewPaths := NewPaths + ';';
      NewPaths := NewPaths + Segment;
    end;
  end;

  RegWriteExpandStringValue(GetPathRootKey, GetPathSubKey, 'Path', NewPaths);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('addtopath') then
    AddToPath(ExpandConstant('{app}'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RemoveFromPath(ExpandConstant('{app}'));
end;

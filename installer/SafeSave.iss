; SafeSave for Revit - Inno Setup installer script
;
; Build:  run build-all.ps1 (it stages installer\stage\<version>\SafeSave.dll), then
;         ISCC.exe installer\SafeSave.iss
; Silent: SafeSave-Setup-x.y.z.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
;
; Payload DLLs live under {commonappdata}\SafeSave\Addins\<version>\ and are the
; same for every user. The .addin manifests are written by Pascal code below into
; the correct all-users folder for each detected Revit version:
;   Revit <= 2026 : %ProgramData%\Autodesk\Revit\Addins\<year>
;   Revit 2027+   : %ProgramFiles%\Autodesk\Revit\Addins\<year>   (Autodesk moved it)
; Both subfolder spellings ("2026" and "Revit 2026") are honoured when present.
;
; Uninstall removes the manifests and payloads. Per-user data under
; %LocalAppData%\SafeSave (settings, snapshots, logs) is deliberately preserved.

#define MyAppName "SafeSave for Revit"
#define MyAppVersion "1.0.17"
#define MyAppPublisher "SafeSave"
#define MyAppExeName "SafeSave.dll"
#define AddInClientId "C4E7B219-5A6D-4F03-8B1C-2D3E4F5A6B7C"

[Setup]
AppId={{6D5A1C3E-8B2F-4A9D-9E7C-1F2A3B4C5D6E}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=
DefaultDirName={commonappdata}\SafeSave\Addins
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName=SafeSave
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=Output
OutputBaseFilename=SafeSave-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#MyAppName}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=SafeSave for Revit setup

[Files]
; Staged by build-all.ps1: stage\2023\, stage\2025\, stage\2026\, stage\2027\
; A wildcard is used so the installer still builds when only some Revit
; versions were built on the build machine.
Source: "stage\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "company.settings.sample.json"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
; Manifests written by Pascal code (also removed in [Code] below).
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2023\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\Revit 2023\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2024\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\Revit 2024\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2025\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\Revit 2025\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2026\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\Revit 2026\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2027\SafeSave.addin"
Type: files; Name: "{pf}\Autodesk\Revit\Addins\2027\SafeSave.addin"
Type: files; Name: "{pf}\Autodesk\Revit\Addins\Revit 2027\SafeSave.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\Revit 2027\SafeSave.addin"

[Code]
function PayloadAssembly(StageFolder: String): String;
begin
  Result := ExpandConstant('{app}\') + StageFolder + '\SafeSave.dll';
end;

function RevitInstalled(Year: String): Boolean;
begin
  Result :=
    DirExists(ExpandConstant('{pf}\Autodesk\Revit ') + Year) or
    DirExists(ExpandConstant('{commonpf}\Autodesk\Revit ') + Year) or
    DirExists(ExpandConstant('{commonappdata}\Autodesk\Revit\Addins\') + Year) or
    DirExists(ExpandConstant('{commonappdata}\Autodesk\Revit\Addins\Revit ') + Year) or
    DirExists(ExpandConstant('{pf}\Autodesk\Revit\Addins\') + Year);
end;

{ All-users manifest folder for a Revit year. 2027 moved to Program Files. }
function ManifestRoot(Year: String): String;
begin
  if Year = '2027' then
    Result := ExpandConstant('{pf}\Autodesk\Revit\Addins')
  else
    Result := ExpandConstant('{commonappdata}\Autodesk\Revit\Addins');
end;

{ Honours an existing "Revit 2026"-style subfolder when the machine has one. }
function ManifestFolder(Year: String): String;
var
  Root: String;
begin
  Root := ManifestRoot(Year);
  if DirExists(Root + '\Revit ' + Year) and not DirExists(Root + '\' + Year) then
    Result := Root + '\Revit ' + Year
  else
    Result := Root + '\' + Year;
end;

procedure WriteManifestTo(Folder: String; StageFolder: String);
var
  Content: String;
begin
  ForceDirectories(Folder);
  Content :=
    '<?xml version="1.0" encoding="utf-8" standalone="no"?>' + #13#10 +
    '<RevitAddIns>' + #13#10 +
    '  <AddIn Type="Application">' + #13#10 +
    '    <Name>SafeSave</Name>' + #13#10 +
    '    <Assembly>' + PayloadAssembly(StageFolder) + '</Assembly>' + #13#10 +
    '    <ClientId>{#AddInClientId}</ClientId>' + #13#10 +
    '    <FullClassName>SafeSave.App</FullClassName>' + #13#10 +
    '    <Text>SafeSave</Text>' + #13#10 +
    '    <Description>Timed auto-save, recovery snapshots and safe sync for Revit.</Description>' + #13#10 +
    '    <VendorId>SafeSave</VendorId>' + #13#10 +
    '  </AddIn>' + #13#10 +
    '</RevitAddIns>' + #13#10;
  SaveStringToFile(Folder + '\SafeSave.addin', Content, False);
end;

procedure WriteManifest(Year: String; StageFolder: String);
var
  Root: String;
begin
  { Only register versions whose payload was actually staged on this build. }
  if FileExists(PayloadAssembly(StageFolder)) then
  begin
    { Write BOTH subfolder spellings ("2025" and "Revit 2025"): Revit versions
      differ in which one they scan, and a manifest in the unscanned spelling
      is simply ignored. This eliminates "installed but no tab" failures. }
    Root := ManifestRoot(Year);
    WriteManifestTo(Root + '\' + Year, StageFolder);
    WriteManifestTo(Root + '\Revit ' + Year, StageFolder);
  end;
end;

procedure InstallManifests;
begin
  if RevitInstalled('2023') then WriteManifest('2023', '2023');
  if RevitInstalled('2024') then WriteManifest('2024', '2023'); { net48 payload serves 2024 }
  if RevitInstalled('2025') then WriteManifest('2025', '2025');
  if RevitInstalled('2026') then WriteManifest('2026', '2026');
  if RevitInstalled('2027') then
  begin
    WriteManifest('2027', '2027');
    { Belt and braces: some 2027 pre-releases still scanned ProgramData. }
    WriteManifestTo(ExpandConstant('{commonappdata}\Autodesk\Revit\Addins\2027'), '2027');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Found: String;
begin
  if CurStep = ssPostInstall then
  begin
    InstallManifests;
    Found := '';
    if RevitInstalled('2023') or RevitInstalled('2024') then Found := Found + '2023/2024 ';
    if RevitInstalled('2025') then Found := Found + '2025 ';
    if RevitInstalled('2026') then Found := Found + '2026 ';
    if RevitInstalled('2027') then Found := Found + '2027 ';
    if Found <> '' then
      MsgBox('SafeSave installed for Revit: ' + Found + #13#10 + #13#10 +
             'Please fully close and reopen Revit - the SafeSave tab will appear in the ribbon.',
             mbInformation, MB_OK)
    else
      MsgBox('SafeSave payload installed, but no Revit version was detected. ' +
             'If Revit is installed in a custom location, reinstall after closing Revit, ' +
             'or run tools\\diagnose-install.ps1 from the repository for a diagnosis.',
             mbInformation, MB_OK);
  end;
end;

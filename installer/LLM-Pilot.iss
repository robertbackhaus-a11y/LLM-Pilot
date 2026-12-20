; ---------------------------------------------------------------------------
; LLM-PILOT - Inno Setup 6 installer script (setup UI in German and English).
;
; Build (from the repository root):
;   1. dotnet publish src\LLM-Pilot\LLM-Pilot.csproj -c Release -r win-x64 --self-contained false -o publish
;   2. ISCC.exe installer\LLM-Pilot.iss
;
; ISCC.exe was not found at the default system paths on this machine; Inno Setup 6
; is installed per user at %LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe.
; Alternatives (winget / choco / silent install) are documented in docs/PERFORMANCE.md.
; ---------------------------------------------------------------------------

#define MyAppName "LLM-PILOT"
#define MyAppVersion "0.3.0"
#define MyAppPublisher "LLM-PILOT project"
#define MyAppExeName "LLM-Pilot.exe"
#define PublishDir "..\publish"

[Setup]
; NOTE: Inno Setup has no "Version" or "SetupAppTitle" directive; the version is AppVersion.
AppId=LLMPilotApp0.3.0
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\LLM-PILOT
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=..\artifacts
OutputBaseFilename=LLM-PILOT-{#MyAppVersion}-setup
Compression=lzma2
SolidCompression=yes
UninstallDisplayName={#MyAppName} {#MyAppVersion}
UninstallDisplayIcon={app}\{#MyAppExeName}
ShowLanguageDialog=yes
LicenseFile=..\LICENSE
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UsePreviousAppDir=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Components]
Name: "main"; Description: "LLM-PILOT application"; Types: full

[Types]
Name: "full"; Description: "Full installation"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: main
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion; Components: main
Source: "..\NOTICE"; DestDir: "{app}"; Flags: ignoreversion; Components: main

[Dirs]
Name: "{userappdata}\LLM-Pilot"; Permissions: users-full; Components: main

[Tasks]
Name: "autostart"; Description: "Start LLM-PILOT at sign-in (autostart)"; Components: main
Name: "launch_now"; Description: "Start LLM-PILOT now"; Components: main

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Start LLM-PILOT now"; Parameters: "--minimized"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  RunKey: string;
begin
  if CurStep = ssPostInstall then
  begin
    RunKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
    if WizardIsTaskSelected('autostart') then
      RegWriteStringValue(HKCU, RunKey, 'LLM-PILOT', ExpandConstant('{app}\{#MyAppExeName}') + ' --minimized')
    else
      RegDeleteValue(HKCU, RunKey, 'LLM-PILOT');
  end;
end;

procedure DeinitializeUninstall;
begin
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LLM-PILOT');
end;

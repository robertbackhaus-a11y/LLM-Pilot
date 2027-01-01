; ---------------------------------------------------------------------------
; LLM-PILOT - Inno Setup 6 installer script (setup UI in German and English).
;
; Build (from the repository root):
;   1. build.cmd  (Release build + .\publish + portable ZIP in .\artifacts)
;   2. ISCC.exe installer\LLM-Pilot.iss  -> .\artifacts\LLM-PILOT-<version>-setup.exe
; The installer and the portable ZIP share the same publish output and the same runtime
; requirement: Microsoft .NET 10 Desktop Runtime (win-x64).
;
; ISCC.exe was not found at the default system paths on this machine; Inno Setup 6
; is installed per user at %LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe.
; Alternatives (winget / choco / silent install) are documented in docs/PERFORMANCE.md.
; ---------------------------------------------------------------------------

#define MyAppName "LLM-PILOT"
#define MyAppVersion "1.6.0"
#define MyAppPublisher "LLM-PILOT project"
#define MyAppExeName "LLM-Pilot.exe"
#define PublishDir "..\publish"

[Setup]
; NOTE: Inno Setup has no "Version" or "SetupAppTitle" directive; the version is AppVersion.
AppId=LLMPilotApp0.6.0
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

[Icons]
; Start menu group is created by DefaultGroupName={#MyAppName}.
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "Ollama monitoring and model management"; Components: main
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "Ollama monitoring and model management"; Tasks: desktopicon; Components: main

[Tasks]
Name: "autostart"; Description: "Start LLM-PILOT at sign-in (autostart)"; Components: main; Check: IsFirstInstall
Name: "desktopicon"; Description: "Create a desktop icon"; Components: main; Flags: unchecked
Name: "launch_now"; Description: "Start LLM-PILOT now"; Components: main

; Exactly one launch entry, gated by the "launch_now" task. The two former entries without
; Flags/Parameters started the application once per line in every installation, which is why
; LLM-PILOT appeared several times in a row and had to be closed repeatedly before the
; installer finished (fixed in 0.9.2).
[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Start LLM-PILOT now"; Parameters: "--minimized"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent; Tasks: launch_now

[Code]
var
  FirstInstall: Boolean;

function InitializeSetup: Boolean;
var
  UninstallKey: string;
begin
  // Read before the installation writes the key itself.
  UninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#SetupSetting("AppId")}_is1';
  FirstInstall := not RegKeyExists(HKA, UninstallKey);
  Result := True;
end;

// An update must not touch the autostart entry: it is changed in the settings of the application.
function IsFirstInstall: Boolean;
begin
  Result := FirstInstall;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  RunKey: string;
begin
  if CurStep = ssPostInstall then
  begin
    RunKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
    if WizardIsTaskSelected('autostart') then
      RegWriteStringValue(HKCU, RunKey, 'LLM-PILOT', ExpandConstant('"{app}\{#MyAppExeName}"') + ' --minimized');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // Remove only the desktop shortcut this installer may have created; leave other files alone.
    DeleteFile(ExpandConstant('{userdesktop}\{#MyAppName}.lnk'));
  end;
end;

procedure DeinitializeUninstall;
begin
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LLM-PILOT');
end;

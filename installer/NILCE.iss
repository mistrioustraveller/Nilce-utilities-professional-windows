; NILCE Professional installer (Inno Setup 6).
; Build: ISCC.exe /DAppVersion=0.1.0 /DSourceDir=<publish folder> /DOutputDir=<folder> installer\NILCE.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

#define AppName "NILCE Professional"
#define AppExe "NILCE.exe"

[Setup]
; Keep this GUID constant forever: it is how upgrades and repairs recognise an existing installation.
AppId={{6F1D2B3A-5C7E-4A90-9B1E-3D8A4C2E7F10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=NILCE
AppCopyright=Copyright (c) 2026 NILCE
DefaultDirName={autopf}\NILCE
DefaultGroupName=NILCE
DisableProgramGroupPage=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=nilce.ico
WizardStyle=modern
DisableWelcomePage=no
WizardImageFile=art\wizard-large.bmp
WizardSmallImageFile=art\wizard-small.bmp
OutputDir={#OutputDir}
OutputBaseFilename=NILCE_Professional_Setup
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Installing to Program Files needs administrator approval; Windows shows its normal UAC prompt.
PrivilegesRequired=admin
CloseApplications=yes
RestartApplications=no
; If anything fails, Inno Setup removes what it already installed (automatic rollback).
UsePreviousAppDir=yes
UsePreviousTasks=yes
VersionInfoVersion={#AppVersion}
VersionInfoCompany=NILCE
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
; Uncomment when a code-signing certificate is available (see docs/CODE_SIGNING.md):
; SignTool=nilcesign $f

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "startup"; Description: "Start NILCE when &Windows starts"; GroupDescription: "Options:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

Source: "..\docs\manual\*.html"; DestDir: "{app}\manual"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\docs\OPEN_SOURCE_DEPENDENCIES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\NILCE\NILCE Professional"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\{#AppExe}"
Name: "{autoprograms}\NILCE\Manual de instalacion (Espanol)"; Filename: "{app}\manual\Manual_Instalacion_ES.html"
Name: "{autoprograms}\NILCE\Installation manual (English)"; Filename: "{app}\manual\Installation_Manual_EN.html"
Name: "{autoprograms}\NILCE\Uninstall NILCE Professional"; Filename: "{uninstallexe}"
Name: "{autodesktop}\NILCE Professional"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NILCE"; ValueData: """{app}\{#AppExe}"" --minimized"; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch NILCE Professional"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only files NILCE itself created in its install folder. User data in %LOCALAPPDATA%\NILCE is kept on purpose.
Type: filesandordirs; Name: "{app}"

[Code]
function InitializeSetup(): Boolean;
begin
  Result := True;
  if not IsWin64 then
  begin
    MsgBox('NILCE Professional requires 64-bit Windows 10 or Windows 11.', mbCriticalError, MB_OK);
    Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    if not UninstallSilent then
      MsgBox('NILCE has been removed. Your reports and settings in %LOCALAPPDATA%\NILCE were kept. You can delete that folder if you no longer need them.', mbInformation, MB_OK);
end;

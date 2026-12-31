; Tone for Windows installer (Inno Setup 6). Built by .github/workflows/windows.yml.
; Pass /DAppVersion=x.y.z /DSourceDir=<publish dir> /DOutputDir=<dir> on the command line.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\Tone-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish"
#endif

[Setup]
AppId={{6F1C2B8E-4C1D-4E6A-9D3B-2A7E5C0F9B41}
AppName=Tone
AppVersion={#AppVersion}
AppVerName=Tone {#AppVersion}
AppPublisher=Ali Zafar
AppPublisherURL=https://github.com/Ferosnow95/Tone-desktop
DefaultDirName={autopf}\Tone
DefaultGroupName=Tone
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=Tone-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no
UninstallDisplayIcon={app}\Tone.exe
LicenseFile=..\LICENSE

[Tasks]
Name: "startup"; Description: "Start Tone with Windows"; Flags: unchecked
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[InstallDelete]
; the .fac factory presets of 0.2
Type: filesandordirs; Name: "{app}\Factsoft"

[Icons]
Name: "{group}\Tone"; Filename: "{app}\Tone.exe"
Name: "{autodesktop}\Tone"; Filename: "{app}\Tone.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Tone"; ValueData: """{app}\Tone.exe"" --minimized"; Tasks: startup; Flags: uninsdeletevalue
Root: HKLM; Subkey: "Software\Tone"; ValueType: string; ValueName: "InstallDir"; ValueData: "{app}"; Flags: uninsdeletekey

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Driver\install-driver.ps1"""; StatusMsg: "Installing the audio driver..."; Flags: runhidden waituntilterminated
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Widget\install-widget.ps1"""; StatusMsg: "Installing the Xbox Game Bar widget..."; Flags: runhidden waituntilterminated
Filename: "{app}\Tone.exe"; Description: "Open Tone"; Flags: nowait postinstall

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Get-AppxPackage *ToneGameBarWidget* | Remove-AppxPackage"""; Flags: runhidden; RunOnceId: "RemoveWidget"
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Driver\install-driver.ps1"" -Uninstall"; Flags: runhidden; RunOnceId: "RemoveDriver"; Check: not FxSoundInstalled

[Code]
function FxSoundInstalled(): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
  Display: String;
begin
  Result := False;
  if RegGetSubkeyNames(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + Names[I], 'DisplayName', Display) then
        if Pos('FxSound', Display) = 1 then
        begin
          Result := True;
          Exit;
        end;
end;

function WidgetPackaged(): Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\Widget\install-widget.ps1'));
end;

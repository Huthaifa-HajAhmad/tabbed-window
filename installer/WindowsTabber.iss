#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef NumericVersion
  #define NumericVersion "1.0.0"
#endif
#ifndef StageDir
  #define StageDir "..\artifacts\release\stage"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\release"
#endif

[Setup]
AppId={{8E9A54D0-6D79-4E53-9C46-0B28F8A7B351}
AppName=Windows Tabber
AppVersion={#AppVersion}
AppVerName=Windows Tabber {#AppVersion}
AppPublisher=Windows Tabber Contributors
AppPublisherURL=https://github.com/Huthaifa-HajAhmad/windows-tabber
AppSupportURL=https://github.com/Huthaifa-HajAhmad/windows-tabber/issues
DefaultDirName={localappdata}\Programs\WindowsTabber
DefaultGroupName=Windows Tabber
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=WindowsTabber-{#AppVersion}-win-x64-setup
SetupIconFile=..\assets\icon.ico
UninstallDisplayIcon={app}\WindowsTabber.Agent.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
LicenseFile=..\LICENSE
VersionInfoVersion={#NumericVersion}.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startwithwindows"; Description: "Start Windows Tabber automatically when I sign in (per-user)"; Flags: unchecked
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Windows Tabber\Windows Tabber"; Filename: "{app}\WindowsTabber.Agent.exe"; IconFilename: "{app}\WindowsTabber.Agent.exe"
Name: "{autoprograms}\Windows Tabber\Windows Tabber Settings"; Filename: "{app}\WindowsTabber.Settings.exe"; IconFilename: "{app}\WindowsTabber.Settings.exe"
Name: "{autoprograms}\Windows Tabber\Uninstall Windows Tabber"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Windows Tabber"; Filename: "{app}\WindowsTabber.Agent.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WindowsTabber"; ValueData: """{app}\WindowsTabber.Agent.exe"""; Tasks: startwithwindows; Flags: uninsdeletevalue

[Run]
Filename: "{app}\WindowsTabber.Agent.exe"; Description: "Launch Windows Tabber now"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { Always clear Start-with-Windows Run value even if it was toggled later in Settings. }
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'WindowsTabber');
    DataDir := ExpandConstant('{localappdata}\WindowsTabber');
    if DirExists(DataDir) then
    begin
      if not UninstallSilent then
      begin
        if MsgBox('Remove your Windows Tabber settings, saved workspaces, and local logs under:' + #13#10 + DataDir + '?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        begin
          DelTree(DataDir, True, True, True);
        end;
      end;
    end;
  end;
end;

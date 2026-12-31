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
AppName=Tabbed Window
AppVersion={#AppVersion}
AppVerName=Tabbed Window {#AppVersion}
AppPublisher=Tabbed Window Contributors
AppPublisherURL=https://github.com/Huthaifa-HajAhmad/tabbed-window
AppSupportURL=https://github.com/Huthaifa-HajAhmad/tabbed-window/issues
DefaultDirName={localappdata}\Programs\TabbedWindow
DefaultGroupName=Tabbed Window
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=TabbedWindow-{#AppVersion}-win-x64-setup
SetupIconFile=..\assets\icon.ico
UninstallDisplayIcon={app}\TabbedWindow.Agent.exe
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
Name: "startwithwindows"; Description: "Start Tabbed Window automatically when I sign in (per-user)"; Flags: unchecked
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Tabbed Window\Tabbed Window"; Filename: "{app}\TabbedWindow.Agent.exe"; IconFilename: "{app}\TabbedWindow.Agent.exe"
Name: "{autoprograms}\Tabbed Window\Tabbed Window Settings"; Filename: "{app}\TabbedWindow.Settings.exe"; IconFilename: "{app}\TabbedWindow.Settings.exe"
Name: "{autoprograms}\Tabbed Window\Uninstall Tabbed Window"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Tabbed Window"; Filename: "{app}\TabbedWindow.Agent.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TabbedWindow"; ValueData: """{app}\TabbedWindow.Agent.exe"" --startup"; Tasks: startwithwindows; Flags: uninsdeletevalue

[Run]
Filename: "{app}\TabbedWindow.Agent.exe"; Description: "Launch Tabbed Window now"; Flags: nowait postinstall skipifsilent
; After an update from inside the app, the app starts again.
Filename: "{app}\TabbedWindow.Agent.exe"; Flags: nowait skipifnotsilent; Check: IsUpdateFromApp

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
function IsUpdateFromApp: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { Always clear Start-with-Windows Run value even if it was toggled later in Settings. }
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'TabbedWindow');
    DataDir := ExpandConstant('{localappdata}\TabbedWindow');
    if DirExists(DataDir) then
    begin
      if not UninstallSilent then
      begin
        if MsgBox('Remove your Tabbed Window settings, saved workspaces, and local logs under:' + #13#10 + DataDir + '?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        begin
          DelTree(DataDir, True, True, True);
        end;
      end;
    end;
  end;
end;

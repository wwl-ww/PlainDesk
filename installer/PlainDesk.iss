#ifndef ReleaseDir
  #error Specify the path to the staged Windows package with /DReleaseDir.
#endif
#ifndef ReleaseArch
  #error Specify x64 or arm64 with /DReleaseArch.
#endif
#ifndef ReleaseVersion
  #error Specify the application version with /DReleaseVersion.
#endif

#if ReleaseArch == "x64"
  #define SupportedArchitecture "x64os"
#elif ReleaseArch == "arm64"
  #define SupportedArchitecture "arm64"
#else
  #error PlainDesk installers support x64 and arm64.
#endif

[Setup]
AppId={{51624C07-559C-4602-8947-3C243D394BB8}
AppName=PlainDesk
AppVersion={#ReleaseVersion}
AppPublisher=PlainDesk
AppPublisherURL=https://github.com/wwl-ww/PlainDesk
AppUpdatesURL=https://github.com/wwl-ww/PlainDesk/releases/latest
DefaultDirName={localappdata}\Programs\PlainDesk
DefaultGroupName=PlainDesk
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed={#SupportedArchitecture}
ArchitecturesInstallIn64BitMode={#SupportedArchitecture}
MinVersion=10.0
WizardStyle=modern
SetupIconFile=..\crates\desktop\assets\plaindesk.ico
OutputBaseFilename=PlainDesk-{#ReleaseVersion}-win-{#ReleaseArch}-Setup
VersionInfoVersion={#ReleaseVersion}
UninstallDisplayIcon={app}\PlainDesk.exe
CloseApplications=yes
CloseApplicationsFilter=PlainDesk.exe
RestartApplications=no
Compression=lzma2/fast
SolidCompression=yes
#ifdef ReleaseSigning
SignTool=plaindesk
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
english.StartAtLogin=Start PlainDesk when I sign in to Windows
chinesesimp.StartAtLogin=登录 Windows 时启动 PlainDesk

[Tasks]
Name: "startup"; Description: "{cm:StartAtLogin}"; Flags: unchecked

[Files]
Source: "{#ReleaseDir}\PlainDesk.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#ReleaseDir}\*.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#ReleaseDir}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#ReleaseDir}\samples\extensions\reference-card.json"; DestDir: "{app}\samples\extensions"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\PlainDesk"; Filename: "{app}\PlainDesk.exe"; WorkingDir: "{app}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "PlainDesk"; ValueData: """{app}\PlainDesk.exe"""; Tasks: startup

[Run]
Filename: "{app}\PlainDesk.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,PlainDesk}"; Flags: nowait postinstall skipifsilent

[Code]
const
  StartupKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: string;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, StartupKey, 'PlainDesk', Command) then
      if CompareText(Command, ExpandConstant('"{app}\PlainDesk.exe"')) = 0 then
        RegDeleteValue(HKCU, StartupKey, 'PlainDesk');
end;

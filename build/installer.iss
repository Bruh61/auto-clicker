; Inno Setup 6 script for Advanced Auto Clicker.
; Built by build/publish.ps1, which passes AppVersion and SourceDir (the self-contained portable output).
; Manual use:  ISCC.exe /DAppVersion=1.0.0 /DSourceDir=..\artifacts\portable installer.iss

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\portable"
#endif

[Setup]
AppId={{6C1C7B9E-5E2A-4C8F-9C1B-0A3D6E4F2B71}
AppName=Advanced Auto Clicker
AppVersion={#AppVersion}
AppPublisher=Advanced Auto Clicker
DefaultDirName={autopf}\Advanced Auto Clicker
DefaultGroupName=Advanced Auto Clicker
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputBaseFilename=AdvancedAutoClicker-{#AppVersion}-setup-win-x64
SetupIconFile=..\src\AutoClicker.App\Assets\app.ico
UninstallDisplayIcon={app}\AdvancedAutoClicker.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; portable.txt is deliberately excluded: the installed app keeps its data in %APPDATA%.
Source: "{#SourceDir}\AdvancedAutoClicker.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\LIMITATIONS.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Advanced Auto Clicker"; Filename: "{app}\AdvancedAutoClicker.exe"
Name: "{autodesktop}\Advanced Auto Clicker"; Filename: "{app}\AdvancedAutoClicker.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\AdvancedAutoClicker.exe"; Description: "{cm:LaunchProgram,Advanced Auto Clicker}"; Flags: nowait postinstall skipifsilent

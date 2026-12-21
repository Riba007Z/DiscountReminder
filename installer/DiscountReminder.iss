#define MyAppName "WishPal"
#define MyAppVersion "0.7.6"
#define MyAppPublisher "Riba007Z"
#define MyAppURL "https://github.com/Riba007Z/WishPal"
#define MyAppExeName "DiscountReminder.exe"

[Setup]
AppId={{8F4C2A1E-9B7D-4E3A-A1C5-6D2E8F0B4C91}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={localappdata}\Programs\DiscountReminder
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=output
OutputBaseFilename=WishPal-Setup-{#MyAppVersion}
SetupIconFile=..\src\DiscountReminder.App\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startupicon"; Description: "Start {#MyAppName} automatically when Windows starts"; GroupDescription: "Startup:"

[Files]
Source: "..\publish\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DiscountReminder"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: startupicon

[InstallDelete]
Type: files; Name: "{autodesktop}\DiscountReminder.lnk"
Type: files; Name: "{userprograms}\DiscountReminder.lnk"
Type: files; Name: "{userprograms}\DiscountReminder\DiscountReminder.lnk"
Type: files; Name: "{userprograms}\DiscountReminder\Uninstall DiscountReminder.lnk"
Type: dirifempty; Name: "{userprograms}\DiscountReminder"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Flags: nowait postinstall skipifnotsilent

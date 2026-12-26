#define MyAppName "WishPal"
#define MyAppVersion "0.9.1-preview-2"
#define MyAppPublisher "Riba007Z"
#define MyAppURL "https://github.com/Riba007Z/WishPal"
#define MyAppExeName "WishPal.exe"

[Setup]
AppId={{8F4C2A1E-9B7D-4E3A-A1C5-6D2E8F0B4C91}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={localappdata}\Programs\WishPal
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
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WishPal"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: startupicon
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "DiscountReminder"; Flags: deletevalue

[InstallDelete]
Type: files; Name: "{autodesktop}\DiscountReminder.lnk"
Type: files; Name: "{userprograms}\DiscountReminder.lnk"
Type: files; Name: "{userprograms}\DiscountReminder\DiscountReminder.lnk"
Type: files; Name: "{userprograms}\DiscountReminder\Uninstall DiscountReminder.lnk"
Type: dirifempty; Name: "{userprograms}\DiscountReminder"
Type: files; Name: "{localappdata}\Programs\DiscountReminder\DiscountReminder.exe"
Type: files; Name: "{localappdata}\Programs\DiscountReminder\unins000.exe"
Type: files; Name: "{localappdata}\Programs\DiscountReminder\unins000.dat"
Type: dirifempty; Name: "{localappdata}\Programs\DiscountReminder"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Flags: nowait postinstall skipifnotsilent

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM DiscountReminder.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DiscountReminder');
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
  LegacyDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\WishPal');
    LegacyDir := ExpandConstant('{localappdata}\DiscountReminder');

    DelTree(DataDir + '\Icons', True, True, True);
    DelTree(DataDir + '\WebView2Profile', True, True, True);
    DelTree(DataDir + '\logs', True, True, True);
    DelTree(LegacyDir + '\Icons', True, True, True);
    DelTree(LegacyDir + '\WebView2Profile', True, True, True);
    DelTree(LegacyDir + '\logs', True, True, True);

    if not UninstallSilent() then
    begin
      if MsgBox('Do you also want to delete your saved WishPal wishlist and price history?' + #13#10 + '(Choose No if you plan to reinstall WishPal later.)', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
        DelTree(LegacyDir, True, True, True);
      end;
    end;
  end;
end;

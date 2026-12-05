#ifndef MyAppVersion
  #define MyAppVersion "1.5.0"
#endif

[Setup]
AppId={{A66D13B7-FB26-4D0A-B2B0-CB0C7BD614F4}
AppName=VibeSee
AppVersion={#MyAppVersion}
AppPublisher=XL
AppPublisherURL=https://github.com/marcelxl/VibeSee
AppSupportURL=https://github.com/marcelxl/VibeSee
AppUpdatesURL=https://github.com/marcelxl/VibeSee
SetupIconFile=..\Assets\VibeSee.ico
WizardImageFile=wizard-sidebar.bmp
WizardSmallImageFile=wizard-small.bmp
DefaultDirName={autopf}\VibeSee
DefaultGroupName=VibeSee
UninstallDisplayIcon={app}\VibeSee.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesAssociations=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
CloseApplicationsFilter=VibeSee.exe
OutputDir=..\installer-output
OutputBaseFilename=VibeSee-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "fileassoc"; Description: "Associate image files with VibeSee"; GroupDescription: "File associations:"; Flags: unchecked
Name: "fileassoc\jpg"; Description: "JPEG images (.jpg, .jpeg)"; Flags: unchecked
Name: "fileassoc\png"; Description: "PNG images (.png)"; Flags: unchecked
Name: "fileassoc\bmp"; Description: "BMP images (.bmp)"; Flags: unchecked
Name: "fileassoc\gif"; Description: "GIF images (.gif)"; Flags: unchecked
Name: "fileassoc\webp"; Description: "WebP images (.webp)"; Flags: unchecked
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "explorermenu"; Description: "Add ""Browse with VibeSee"" to Explorer folder menus"

[Files]
Source: "..\publish-standalone\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\VibeSee"; Filename: "{app}\VibeSee.exe"; IconFilename: "{app}\VibeSee.exe"
Name: "{autodesktop}\VibeSee"; Filename: "{app}\VibeSee.exe"; IconFilename: "{app}\VibeSee.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\VibeSee.exe"; Description: "Launch VibeSee"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Registry]
Root: HKA; Subkey: "Software\Classes\.jpg"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.jpg\OpenWithProgids"; ValueType: none; ValueName: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.jpeg"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.jpeg\OpenWithProgids"; ValueType: none; ValueName: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.png"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\png; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.png\OpenWithProgids"; ValueType: none; ValueName: "VibeSee.Image"; Tasks: fileassoc\png; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.bmp"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\bmp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.bmp\OpenWithProgids"; ValueType: none; ValueName: "VibeSee.Image"; Tasks: fileassoc\bmp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.gif"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\gif; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.gif\OpenWithProgids"; ValueType: none; ValueName: "VibeSee.Image"; Tasks: fileassoc\gif; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.webp"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\webp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.webp\OpenWithProgids"; ValueType: none; ValueName: "VibeSee.Image"; Tasks: fileassoc\webp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\VibeSee.Image"; ValueType: string; ValueName: ""; ValueData: "VibeSee image"; Tasks: fileassoc\jpg; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"",0"; Tasks: fileassoc\jpg; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Tasks: fileassoc\jpg; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image"; ValueType: string; ValueName: ""; ValueData: "VibeSee image"; Tasks: fileassoc\png; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"",0"; Tasks: fileassoc\png; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Tasks: fileassoc\png; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image"; ValueType: string; ValueName: ""; ValueData: "VibeSee image"; Tasks: fileassoc\bmp; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"",0"; Tasks: fileassoc\bmp; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Tasks: fileassoc\bmp; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image"; ValueType: string; ValueName: ""; ValueData: "VibeSee image"; Tasks: fileassoc\gif; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"",0"; Tasks: fileassoc\gif; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Tasks: fileassoc\gif; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image"; ValueType: string; ValueName: ""; ValueData: "VibeSee image"; Tasks: fileassoc\webp; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"",0"; Tasks: fileassoc\webp; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Tasks: fileassoc\webp; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "VibeSee"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Browse and view images with VibeSee"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "VibeSee"; Tasks: fileassoc\png; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Browse and view images with VibeSee"; Tasks: fileassoc\png; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "VibeSee"; Tasks: fileassoc\bmp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Browse and view images with VibeSee"; Tasks: fileassoc\bmp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "VibeSee"; Tasks: fileassoc\gif; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Browse and view images with VibeSee"; Tasks: fileassoc\gif; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "VibeSee"; Tasks: fileassoc\webp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Browse and view images with VibeSee"; Tasks: fileassoc\webp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpg"; ValueData: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpeg"; ValueData: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities\FileAssociations"; ValueType: string; ValueName: ".png"; ValueData: "VibeSee.Image"; Tasks: fileassoc\png; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bmp"; ValueData: "VibeSee.Image"; Tasks: fileassoc\bmp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities\FileAssociations"; ValueType: string; ValueName: ".gif"; ValueData: "VibeSee.Image"; Tasks: fileassoc\gif; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\VibeSee\Capabilities\FileAssociations"; ValueType: string; ValueName: ".webp"; ValueData: "VibeSee.Image"; Tasks: fileassoc\webp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "VibeSee"; ValueData: "Software\VibeSee\Capabilities"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "VibeSee"; ValueData: "Software\VibeSee\Capabilities"; Tasks: fileassoc\png; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "VibeSee"; ValueData: "Software\VibeSee\Capabilities"; Tasks: fileassoc\bmp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "VibeSee"; ValueData: "Software\VibeSee\Capabilities"; Tasks: fileassoc\gif; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "VibeSee"; ValueData: "Software\VibeSee\Capabilities"; Tasks: fileassoc\webp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\Directory\shell\VibeSee"; ValueType: string; ValueName: ""; ValueData: "Browse with VibeSee"; Tasks: explorermenu; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Directory\shell\VibeSee"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\VibeSee.exe"",0"; Tasks: explorermenu; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Directory\shell\VibeSee\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Tasks: explorermenu; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Directory\Background\shell\VibeSee"; ValueType: string; ValueName: ""; ValueData: "Browse with VibeSee"; Tasks: explorermenu; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Directory\Background\shell\VibeSee"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\VibeSee.exe"",0"; Tasks: explorermenu; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Directory\Background\shell\VibeSee\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%V"""; Tasks: explorermenu; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\VibeSee.exe"; ValueType: string; ValueName: ""; ValueData: "{app}\VibeSee.exe"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\VibeSee.exe"; ValueType: string; ValueName: "Path"; ValueData: "{app}"; Flags: uninsdeletekey

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  SettingsDirectory: String;
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
  begin
    if MsgBox(
      'Do you also want to remove your VibeSee settings and recent folders?',
      mbConfirmation,
      MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      SettingsDirectory := ExpandConstant('{localappdata}\VibeSee');
      if not DelTree(SettingsDirectory, True, True, True) then
        Log('Unable to remove VibeSee settings directory: ' + SettingsDirectory);
    end;
  end;
end;

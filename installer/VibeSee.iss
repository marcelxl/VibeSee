#ifndef AppVersion
  #if GetEnv("VIBESEE_APP_VERSION") == ""
    #define AppVersion "1.2.0"
  #else
    #define AppVersion GetEnv("VIBESEE_APP_VERSION")
  #endif
#endif

[Setup]
AppId={{A66D13B7-FB26-4D0A-B2B0-CB0C7BD614F4}
AppName=VibeSee
AppVersion={#AppVersion}
AppPublisher=XL
SetupIconFile=..\Assets\VibeSee.ico
DefaultDirName={autopf}\VibeSee
DefaultGroupName=VibeSee
UninstallDisplayIcon={app}\VibeSee.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesAssociations=yes
OutputDir=..\installer-output
OutputBaseFilename=VibeSee-Setup-{#AppVersion}
Compression=lzma
SolidCompression=yes
WizardStyle=modern
WizardResizable=no
WizardImageStretch=no
WizardImageFile=wizard-sidebar.bmp
WizardSmallImageFile=wizard-small.bmp

[Tasks]
Name: "fileassoc"; Description: "Associate image files with VibeSee"; GroupDescription: "File associations:"; Flags: unchecked
Name: "fileassoc\jpg"; Description: "JPEG images (.jpg, .jpeg)"; Flags: unchecked
Name: "fileassoc\png"; Description: "PNG images (.png)"; Flags: unchecked
Name: "fileassoc\bmp"; Description: "BMP images (.bmp)"; Flags: unchecked
Name: "fileassoc\gif"; Description: "GIF images (.gif)"; Flags: unchecked
Name: "fileassoc\webp"; Description: "WebP images (.webp)"; Flags: unchecked
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "..\publish-standalone\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\VibeSee"; Filename: "{app}\VibeSee.exe"
Name: "{autodesktop}\VibeSee"; Filename: "{app}\VibeSee.exe"; Tasks: desktopicon

[Registry]
Root: HKA; Subkey: "Software\Classes\.jpg"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.jpeg"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\jpg; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.png"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\png; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.bmp"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\bmp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.gif"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\gif; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.webp"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc\webp; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\VibeSee.Image"; ValueType: string; ValueName: ""; ValueData: "VibeSee image"; Tasks: fileassoc; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\VibeSee.exe,0"; Tasks: fileassoc; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Tasks: fileassoc; Flags: uninsdeletekey

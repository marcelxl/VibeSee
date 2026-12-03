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

[Tasks]
Name: "fileassoc"; Description: "Associate supported image files with VibeSee"; Flags: unchecked

[Files]
Source: "..\publish-standalone\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\VibeSee"; Filename: "{app}\VibeSee.exe"

[Registry]
Root: HKA; Subkey: "Software\Classes\.jpg"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.jpeg"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.png"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.bmp"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.gif"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.webp"; ValueType: string; ValueName: ""; ValueData: "VibeSee.Image"; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\VibeSee.Image"; ValueType: string; ValueName: ""; ValueData: "VibeSee image"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\VibeSee.exe,0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\VibeSee.Image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\VibeSee.exe"" ""%1"""; Flags: uninsdeletekey

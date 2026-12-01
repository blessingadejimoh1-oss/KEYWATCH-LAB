#define MyAppName "KEYWATCH LAB"
#define MyAppVersion "1.0.0"

[Setup]
AppId={{D5A9A6F1-37C1-4E87-9B20-7E7C4A8B1001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={autopf}\KEYWATCH LAB
DefaultGroupName=KEYWATCH LAB
OutputDir=output
OutputBaseFilename=KEYWATCH-LAB-Setup
Compression=lzma
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\KEYWATCH LAB"; Filename: "{app}\KEYWATCH-LAB.exe"
Name: "{autodesktop}\KEYWATCH LAB"; Filename: "{app}\KEYWATCH-LAB.exe"

[Run]
Filename: "{app}\KEYWATCH-LAB.exe"; Description: "Launch KEYWATCH LAB"; Flags: postinstall nowait

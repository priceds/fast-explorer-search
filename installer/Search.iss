#define Version "0.1.0"
#define Repo "https://github.com/priceds/fast-explorer-search"
[Setup]
AppId={{914BF868-0D89-4610-80B1-A192133B8007}
AppName=Fast Search
AppVersion={#Version}
AppPublisher=priceds
AppPublisherURL={#Repo}
AppSupportURL={#Repo}/issues
AppUpdatesURL={#Repo}/releases
DefaultDirName={localappdata}\Programs\FastSearch
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
SetupIconFile=..\assets\search.ico
UninstallDisplayIcon={app}\FastSearch.exe
OutputDir=..\dist
OutputBaseFilename=FastSearch-{#Version}-win-x64-setup
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no
LicenseFile=..\LICENSE

[Tasks]
Name: "startup"; Description: "Start Fast Search when I sign in"

[Files]
Source: "..\target\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Fast Search"; Filename: "{app}\FastSearch.exe"
Name: "{userstartup}\Fast Search"; Filename: "{app}\FastSearch.exe"; Tasks: startup

[Run]
Filename: "{app}\FastSearch.exe"; Description: "Launch Fast Search"; Flags: nowait postinstall skipifsilent runasoriginaluser

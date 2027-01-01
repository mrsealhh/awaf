; Inno Setup script for Awaf (Awa File Explorer).
; Build: ISCC.exe installer\Awaf.iss /DAwafExe=artifacts\publish-aot\Awaf.exe /DAwafVersion=0.21.11 /DRgExe=artifacts\rg.exe

#ifndef AwafVersion
#define AwafVersion "0.21.11"
#endif
#ifndef AwafExe
#define AwafExe "..\artifacts\publish-aot\Awaf.exe"
#endif
#ifndef RgExe
#define RgExe "..\artifacts\rg.exe"
#endif
#ifndef ServiceExe
#define ServiceExe "..\artifacts\publish-service\Awaf.IndexService.exe"
#endif

[Setup]
AppId={{7C4E1B9A-2F6D-4B8E-9A31-6D5F8C2E1A77}
AppName=Awaf
AppVerName=Awaf {#AwafVersion}
AppPublisher=Awaf
AppPublisherURL=https://github.com/mrsealhh/awaf
AppSupportURL=https://github.com/mrsealhh/awaf/issues
AppUpdatesURL=https://github.com/mrsealhh/awaf/releases
DefaultDirName={autopf}\Awaf
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
AllowNoIcons=yes
OutputDir=..\artifacts
OutputBaseFilename=Awaf-Setup
SetupIconFile=..\src\Awaf.App\Assets\awaf.ico
UninstallDisplayIcon={app}\Awaf.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AwafVersion}.0
VersionInfoProductName=Awaf
VersionInfoProductVersion={#AwafVersion}.0
VersionInfoCompany=Awaf
VersionInfoDescription=Awaf (Awa File Explorer) installer
VersionInfoCopyright=Awaf contributors

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#AwafExe}"; DestDir: "{app}"; DestName: "Awaf.exe"; Flags: ignoreversion
Source: "{#RgExe}"; DestDir: "{app}"; DestName: "rg.exe"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#ServiceExe}"; DestDir: "{app}"; DestName: "Awaf.IndexService.exe"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; DestName: "THIRD-PARTY-NOTICES.md"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Awaf"; Filename: "{app}\Awaf.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Awaf.exe"
Name: "{autodesktop}\Awaf"; Filename: "{app}\Awaf.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Awaf.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Awaf.exe"; Description: "{cm:LaunchProgram,Awaf}"; Flags: nowait postinstall skipifsilent

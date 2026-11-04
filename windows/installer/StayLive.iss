#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\out"
#endif

[Setup]
AppId={{6E2B6C61-7A3E-4B8E-9C55-5A1E5741F0A1}
AppName=StayLive
AppVersion={#AppVersion}
AppPublisher=Pradyumna Garg
AppPublisherURL=https://github.com/PradyumnaGarg/StayLive
AppSupportURL=https://github.com/PradyumnaGarg/StayLive/issues
DefaultDirName={localappdata}\Programs\StayLive
DefaultGroupName=StayLive
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
OutputDir=Output
OutputBaseFilename=StayLive-Setup-{#AppVersion}
SetupIconFile=..\StayLive.Windows\Assets\StayLive.ico
UninstallDisplayIcon={app}\StayLive.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\..\LICENSE

[Files]
Source: "{#SourceDir}\StayLive.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\StayLive"; Filename: "{app}\StayLive.exe"
Name: "{autodesktop}\StayLive"; Filename: "{app}\StayLive.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Run]
Filename: "{app}\StayLive.exe"; Description: "Open StayLive"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\StayLive.exe"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "StayLiveCleanup"

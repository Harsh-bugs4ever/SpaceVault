; Installs for the current user only, so no administrator password is needed.
#ifndef Version
  #define Version "1.0.0"
#endif
[Setup]
AppId={{6E3B0D6C-6B7E-4E1B-9C57-52A1D7C0F3A4}
AppName=SpaceVault
AppVersion={#Version}
AppPublisher=Harsh-bugs4ever
AppPublisherURL=https://github.com/Harsh-bugs4ever/SpaceVault
DefaultDirName={autopf}\SpaceVault
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=SpaceVault-Setup-{#Version}
SetupIconFile=..\assets\icon.ico
UninstallDisplayIcon={app}\SpaceVault.exe
UninstallDisplayName=SpaceVault
VersionInfoVersion={#Version}
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "..\dist\SpaceVault.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\lib\WebView2-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\SpaceVault"; Filename: "{app}\SpaceVault.exe"
Name: "{autodesktop}\SpaceVault"; Filename: "{app}\SpaceVault.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SpaceVault.exe"; Description: "Open SpaceVault"; Flags: nowait postinstall skipifsilent

[Code]
// Scan history belongs to the user: removed only if they say so, and never in a silent uninstall.
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if (Step = usPostUninstall) and not UninstallSilent and DirExists(ExpandConstant('{localappdata}\SpaceVault')) then
    if MsgBox('Also delete SpaceVault''s scan history and cache?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{localappdata}\SpaceVault'), True, True, True);
end;

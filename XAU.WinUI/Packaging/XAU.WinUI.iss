; Inno Setup script for the XAU WinUI front end.
;
; This packages the self-contained publish folder (dotnet publish XAU.WinUI -c Release)
; into a per-user installer: no admin needed to install, a Start Menu shortcut, an
; uninstaller, and an optional desktop icon. The app itself runs asInvoker and only asks
; for elevation at runtime when it needs it (the events-token capture), so the installer
; stays out of the way.
;
; Don't run this by hand - build-installer.ps1 publishes the app and passes the version
; and publish folder in:
;   ISCC /DMyAppVersion=26.11.11 /DPublishDir="...\win-x64\publish" XAU.WinUI.iss

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif

#ifndef PublishDir
  ; Default to the Release publish folder relative to this script (Packaging\..\bin\...).
  #define PublishDir "..\bin\Release\net9.0-windows10.0.19041.0\win-x64\publish"
#endif

#ifndef OutputDir
  #define OutputDir "..\..\dist"
#endif

#define MyAppName "Xbox Achievement Unlocker (WinUI)"
#define MyAppShortName "XAU.WinUI"
#define MyAppExe "XAU.WinUI.exe"
#define MyAppPublisher "XAU"
#define MyAppUrl "https://github.com/ItsLogic"

[Setup]
; A stable AppId keeps upgrades and uninstall tied to the same product.
AppId={{B6B9F0E2-7B2A-4C8E-9E2D-3F1A5C7D9A10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppUrl}
VersionInfoVersion={#MyAppVersion}

; Per-user install: no administrator rights required. The user can still pick a
; machine-wide location if they run the installer elevated.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\{#MyAppShortName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes

; 64-bit only, matching the app's win-x64 build.
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

SetupIconFile={#PublishDir}\Assets\cirno.ico
UninstallDisplayIcon={app}\{#MyAppExe}
UninstallDisplayName={#MyAppName}

OutputDir={#OutputDir}
OutputBaseFilename=XAU.WinUI-Setup-{#MyAppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The whole self-contained publish folder. ignoreversion so WindowsAppSDK/runtime
; DLLs are always replaced on upgrade rather than compared by file version.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

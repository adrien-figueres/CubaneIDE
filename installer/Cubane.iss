; Installeur Windows de Cubane (Inno Setup 6).
; Ne pas compiler à la main : tools\Build-Installer.ps1 publie d'abord l'application autonome dans dist\installeur\app.
; Résultat : dist\installeur\Cubane-Setup-<version>.exe

#define AppName "Cubane"
#define AppExe "Cubane.exe"
#define AppDir "..\dist\installeur\app"
#define FileVersion GetVersionNumbersString(AppDir + "\" + AppExe)
; Numéro affiché (1.000.01) : celui de Directory.Build.props, sans le suffixe « +commit » ajouté par .NET.
#define AppVersion GetStringFileInfo(AppDir + "\" + AppExe, "ProductVersion")
#if Pos("+", AppVersion) > 0
  #define AppVersion Copy(AppVersion, 1, Pos("+", AppVersion) - 1)
#endif

[Setup]
; Identifiant fixe : ne jamais le changer, sinon les mises à jour s'installent à côté de l'ancienne version.
AppId={{6C2E7F3A-9B1D-4E5C-8A47-2F0D3B9C1E64}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#FileVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Installation pour l'utilisateur courant sans droits administrateur ; « pour tous » reste proposé.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\src\Cubane.App\Assets\cubane-app-icon.ico
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=..\dist\installeur
OutputBaseFilename=Cubane-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Application autonome : .NET est inclus, rien à installer sur le poste. Les fichiers de débogage ne sont pas livrés.
Source: "{#AppDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; Mise à jour lancée depuis Cubane (Cubane.Core/Updates/DesktopUpdate.cs) : l'application se rouvre d'elle-même.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: RelaunchAfterUpdate

[Code]
function RelaunchAfterUpdate: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELANCER|0}') = '1');
end;

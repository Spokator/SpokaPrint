; SpokaPrint installer (Inno Setup 6).
; Build with scripts\build-installer.ps1, which publishes the application first.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef AppArch
  #define AppArch "x64"
#endif
#if AppArch == "arm64"
  #define SetupSuffix "-arm64"
  ; Pas de « Setup » dans le nom ARM64 : la mise à jour automatique distingue les deux installeurs par leur nom.
  #define SetupKind "Installer"
  #define ArchAllowed "arm64"
#else
  #define SetupSuffix ""
  #define SetupKind "Setup"
  #define ArchAllowed "x64compatible"
#endif
#define AppName "SpokaPrint"
#define AppExe "SpokaPrint.App.exe"
#define CliExe "spokaprint.exe"
#define AppPublisher "Spoka"

[Setup]
AppId={{37FF2434-ECEF-44C5-983A-AA4DBB7B38FB}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/Spokator/SpokaPrint
AppSupportURL=https://github.com/Spokator/SpokaPrint/issues
AppUpdatesURL=https://github.com/Spokator/SpokaPrint/releases
AppComments=Déploiement d'imprimantes d'entreprise : découverte, pilotes vérifiés, profils par site
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} - programme d'installation
; Outil d'administration (pilotes, files d'impression, tâche SYSTEM) : installation pour tous les utilisateurs, dans Program Files.
PrivilegesRequired=admin
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableWelcomePage=no
; x64 : PC Intel/AMD ; arm64 : PC Snapdragon / Surface (installeur distinct).
ArchitecturesAllowed={#ArchAllowed}
ArchitecturesInstallIn64BitMode={#ArchAllowed}
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename={#AppName}-{#SetupKind}-{#AppVersion}{#SetupSuffix}
SetupIconFile=..\src\SpokaPrint.App\Assets\SpokaPrint.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
WizardImageFile=wizard-100.bmp,wizard-200.bmp
WizardSmallImageFile=wizard-small-100.bmp,wizard-small-200.bmp
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=force
RestartApplications=no
; Le dossier d'installation est ajouté au PATH : Windows doit en être informé.
ChangesEnvironment=yes
#ifdef Sign
; Signature facultative (scripts\build-installer.ps1 la définit seulement si un certificat est configuré) :
; ISCC signe l'installeur ET le désinstalleur avec la commande « /Sspokasign=... ».
SignTool=spokasign
SignedUninstaller=yes
SignToolRetryCount=3
SignToolRetryDelay=2000
#endif

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[CustomMessages]
fr.DesktopIcon=Créer un raccourci sur le Bureau
fr.AddToPath=Rendre la commande « spokaprint » disponible dans tous les terminaux (scripts, GPO, Intune)
fr.Options=Options :
fr.LaunchApp=Lancer {#AppName}
fr.RemoveData=Voulez-vous aussi supprimer les réglages, les journaux, les rapports et le cache de SpokaPrint ?%n%n(Les sauvegardes du nettoyage sont conservées. Choisissez « Non » pour tout garder en cas de réinstallation.)

[Messages]
fr.WelcomeLabel2=Cet assistant va installer [name/ver] sur votre ordinateur.%n%nSpokaPrint découvre les imprimantes du réseau, les installe avec un pilote vérifié (Microsoft WHQL, pilote universel du constructeur ou pilote IPP de Windows) et déploie des profils d'imprimantes sur tout le parc, site par site.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:Options}"; Flags: unchecked
Name: "addtopath"; Description: "{cm:AddToPath}"; GroupDescription: "{cm:Options}"

[Dirs]
Name: "{commonappdata}\{#AppName}"

[Files]
Source: "..\dist\app-{#AppArch}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; DestName: "LISEZ-MOI.md"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENCE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Déploiement d'imprimantes"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon; Comment: "Déploiement d'imprimantes"

[Registry]
; Ajout au PATH système (retiré à la désinstallation, voir [Code]).
Root: HKLM; Subkey: "SYSTEM\CurrentControlSet\Control\Session Manager\Environment"; ValueType: expandsz; ValueName: "Path"; \
  ValueData: "{olddata};{app}"; Tasks: addtopath; Check: NeedsAddPath(ExpandConstant('{app}'))

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent runasoriginaluser
; Mise à jour depuis l'application (/RELAUNCH=1) : relance l'interface même en mode silencieux.
; Un déploiement de parc (/VERYSILENT sans ce paramètre) n'ouvre rien sur les postes.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: RelaunchRequested

[UninstallRun]
; La tâche planifiée \SpokaPrint\Deploiement lancerait un exécutable supprimé : elle est retirée avec le programme.
Filename: "{app}\{#CliExe}"; Parameters: "schedule disable"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveDeployTask"

[Code]
function RelaunchRequested(): Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

function NeedsAddPath(Dir: String): Boolean;
var
  Paths: String;
begin
  if not RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', Paths) then
  begin
    Result := True;
    exit;
  end;
  Result := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Paths) + ';') = 0;
end;

procedure RemovePath(Dir: String);
var
  Paths: String;
  P: Integer;
begin
  if not RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', Paths) then
    exit;
  P := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Paths) + ';');
  if P = 0 then
    exit;
  { P pointe sur le « ; » ajouté en tête : il correspond au séparateur qui précède Dir dans Paths. }
  if P = 1 then
    Delete(Paths, 1, Length(Dir) + 1)
  else
    Delete(Paths, P - 1, Length(Dir) + 1);
  RegWriteExpandStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', Paths);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
    RemovePath(ExpandConstant('{app}'));

  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{commonappdata}\{#AppName}');
    if DirExists(DataDir) and not UninstallSilent then
    begin
      if MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir + '\Cache', True, True, True);
        DelTree(DataDir + '\Downloads', True, True, True);
        DelTree(DataDir + '\Extracted', True, True, True);
        DelTree(DataDir + '\Logs', True, True, True);
        DelTree(DataDir + '\Reports', True, True, True);
        DeleteFile(DataDir + '\settings.json');
        DeleteFile(DataDir + '\spokaprint.json');
        DeleteFile(DataDir + '\deploy-task.xml');
      end;
    end;
  end;
end;

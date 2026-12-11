; Installateur PULSAR (Inno Setup). Compilé par l'intégration continue : iscc installer\Pulsar.iss
#define PublishDir GetEnv("PULSAR_PUBLISH_DIR")
#if PublishDir == ""
  #define PublishDir "publish"
#endif
#define OutName GetEnv("PULSAR_OUT_NAME")
#if OutName == ""
  #define OutName "PulsarSetup"
#endif
#define AppVersion GetEnv("PULSAR_VERSION")
#if AppVersion == ""
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6C1F1E0B-6D6B-4B7B-9E0A-5055A5A50001}
AppName=PULSAR - PC Performance Suite
AppVersion={#AppVersion}
AppPublisher=PULSAR
DefaultDirName={localappdata}\Programs\PULSAR
DefaultGroupName=PULSAR
DisableProgramGroupPage=yes
OutputDir=..\setup
OutputBaseFilename={#OutName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\Pulsar.exe
ShowLanguageDialog=no
LanguageDetectionMethod=none

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "Créer un raccourci sur le Bureau"; Flags: unchecked

[Files]
Source: "..\{#PublishDir}\Pulsar.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\PULSAR"; Filename: "{app}\Pulsar.exe"
Name: "{autodesktop}\PULSAR"; Filename: "{app}\Pulsar.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Pulsar.exe"; Description: "Lancer PULSAR"; Flags: nowait postinstall skipifsilent runascurrentuser
; Mise à jour depuis PULSAR (installation silencieuse) : l'application est relancée automatiquement.
Filename: "{app}\Pulsar.exe"; Parameters: "--restarted"; Flags: nowait; Check: WizardSilent

; Les données de l'utilisateur (réglages, journal, sauvegardes, historique dans %AppData%\Pulsar) ne sont JAMAIS supprimées
; par la désinstallation : elles contiennent les sauvegardes qui permettent de restaurer les optimisations appliquées.

; PULSAR tourne en administrateur : seul un installateur lui aussi administrateur peut le fermer pour remplacer Pulsar.exe
; (sinon « DeleteFile a échoué ; code 5 »). Le dossier d'installation reste celui des versions précédentes.
[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Pulsar.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(800);
  Result := '';
end;

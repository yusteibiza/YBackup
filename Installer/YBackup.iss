[Setup]
AppId=YBackup
AppName=YBackup
AppVersion={#ProductVersion}
AppPublisher=YBackup
DefaultDirName={autopf}\YBackup
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=no
ShowLanguageDialog=no
LanguageDetectionMethod=uilanguage
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile={#PayloadDir}\Assets\YBackup.ico
UninstallDisplayIcon={app}\YBackup.exe
OutputBaseFilename=YBackup-Install
Compression=lzma2
SolidCompression=yes
RestartApplications=no

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "ca"; MessagesFile: "compiler:Languages\Catalan.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "pt"; MessagesFile: "compiler:Languages\Portuguese.isl"

[Messages]
es.WelcomeLabel2=YBackup permite hacer copias de archivos, carpetas y bases de datos en un disco local, OneDrive o Google Drive. Puedes programar las copias y restaurarlas cuando las necesites.%n%nEl asistente instalará YBackup en este equipo.
ca.WelcomeLabel2=YBackup permet fer còpies de fitxers, carpetes i bases de dades en un disc local, OneDrive o Google Drive. Pots programar les còpies i restaurar-les quan les necessitis.%n%nL’assistent instal·larà YBackup en aquest equip.
en.WelcomeLabel2=YBackup backs up files, folders and databases to a local drive, OneDrive or Google Drive. You can schedule backups and restore them when needed.%n%nThis wizard will install YBackup on this computer.
fr.WelcomeLabel2=YBackup sauvegarde vos fichiers, dossiers et bases de données sur un disque local, OneDrive ou Google Drive. Vous pouvez planifier les sauvegardes et les restaurer au besoin.%n%nL’assistant installera YBackup sur cet ordinateur.
it.WelcomeLabel2=YBackup salva copie di file, cartelle e database su un disco locale, OneDrive o Google Drive. Puoi programmare i backup e ripristinarli quando ne hai bisogno.%n%nLa procedura guidata installerà YBackup su questo computer.
pt.WelcomeLabel2=Com o YBackup pode fazer cópias de ficheiros, pastas e bases de dados num disco local, no OneDrive ou no Google Drive. Pode agendar as cópias e restaurá-las quando precisar.%n%nO assistente irá instalar o YBackup neste computador.

[CustomMessages]
es.LegacyInstaller=Ya hay una versión de YBackup instalada con el instalador MSI. Desinstálala desde Configuración de Windows > Aplicaciones y vuelve a abrir este instalador.
ca.LegacyInstaller=Ja hi ha una versió de YBackup instal·lada amb l’instal·lador MSI. Desinstal·la-la des de Configuració del Windows > Aplicacions i torna a obrir aquest instal·lador.
en.LegacyInstaller=YBackup is already installed using the MSI installer. Uninstall it from Windows Settings > Apps, then open this installer again.
fr.LegacyInstaller=YBackup est déjà installé avec le programme d’installation MSI. Désinstallez-le dans Paramètres Windows > Applications, puis relancez ce programme.
it.LegacyInstaller=YBackup è già installato tramite il pacchetto MSI. Disinstallalo da Impostazioni di Windows > App e riapri questo programma di installazione.
pt.LegacyInstaller=O YBackup já está instalado através do instalador MSI. Desinstale-o em Definições do Windows > Aplicações e volte a abrir este instalador.

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
Name: "{autoprograms}\YBackup"; Filename: "{app}\YBackup.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\YBackup"; Filename: "{app}\YBackup.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Code]
function InitializeSetup: Boolean;
begin
  Result := not RegValueExists(HKLM64, 'Software\YBackup\Installer', 'StartMenuShortcut');
  if not Result then
    SuppressibleMsgBox(CustomMessage('LegacyInstaller'), mbError, MB_OK, IDOK);
end;

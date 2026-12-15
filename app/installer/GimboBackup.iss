; Gimbo Backup – Installer (Inno Setup 6)
;
; Baut die CI nach dem Veröffentlichen der EXE:
;   iscc /DAppVersion=1.1.17 /DSourceDir=<Ordner mit Gimbo Backup.exe, den DLLs daneben, LICENSE.txt, THIRD-PARTY-NOTICES.txt> /DOutputDir=<Ziel> GimboBackup.iss
;
; Installiert für alle Benutzer nach „Programme\Gimbo Backup“ (Gimbo braucht ohnehin Administratorrechte; dort kann kein
; normales Konto die EXE oder die DLLs daneben austauschen, die die Aufgabenplanung mit höchsten Rechten startet). Aufbau wie bei
; Gimbo Defragger: Das Update aus der App tauscht EXE und DLLs und zieht die Version unter „Apps“ nach (AppInstall.cs), beim Deinstallieren räumt
; die App selbst auf (--deinstallieren). winget installiert denselben Installer.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\publish"
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

#define AppName "Gimbo Backup"
#define ExeName "Gimbo Backup.exe"
; Versionsinfo der Setup-EXE braucht Zahlen: Zusatz wie „-beta“ abschneiden
#if Pos("-", AppVersion) > 0
  #define NumVersion Copy(AppVersion, 1, Pos("-", AppVersion) - 1)
#else
  #define NumVersion AppVersion
#endif

[Setup]
; AppId nie ändern (steht auch in AppInstall.cs und im winget-Manifest): daran erkennen Installer, App und winget die Installation
AppId={{580A5BD9-9243-4696-B1CD-395281A04487}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Hiarni
AppPublisherURL=https://github.com/Hiarni
AppSupportURL=https://github.com/Hiarni/Gimbo-Backup/issues
AppUpdatesURL=https://github.com/Hiarni/Gimbo-Backup/releases
AppCopyright=Copyright (c) 2026 Hiarni
VersionInfoVersion={#NumVersion}
VersionInfoProductVersion={#NumVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
VersionInfoCompany=Hiarni
PrivilegesRequired=admin
DefaultDirName={autopf}\{#AppName}
; kein eigener Ordner: etwa C:\Gimbo Backup erbte die Rechte von C:\ (jedes Konto darf dort ändern), die EXE startet aber erhöht
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
WizardStyle=modern
SetupIconFile=..\src\GimboBackup.App\Assets\GimboBackup.ico
UninstallDisplayIcon={app}\{#ExeName}
UninstallDisplayName={#AppName}
LicenseFile=..\..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=Gimbo-Backup-Setup
Compression=lzma2/max
SolidCompression=yes
; Ein laufendes Gimbo beendet PrepareToInstall vorher selbst (Läufe brechen sauber ab); der Restart Manager bleibt als Rückfall
CloseApplications=force
RestartApplications=no
ShowLanguageDialog=auto

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; alles aus dem Veröffentlichen: die EXE und die DLLs von WPF und WebView2 daneben (nicht mehr unter %TEMP% entpackt)
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#ExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: desktopicon

[Registry]
; „gimbo-backup“ über Win+R und Start-Process
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\gimbo-backup.exe"; ValueType: string; ValueName: ""; ValueData: "{app}\{#ExeName}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\gimbo-backup.exe"; ValueType: string; ValueName: "Path"; ValueData: "{app}"

[CustomMessages]
de.GimboBusy=Gimbo Backup stellt gerade eine Sicherung wieder her oder richtet einen Rettungsstick ein und kann deshalb nicht beendet werden. Bitte warten, bis das fertig ist, und den Installer danach erneut starten.
en.GimboBusy=Gimbo Backup is restoring a backup or setting up a rescue stick and cannot be closed right now. Please wait until it has finished, then run the installer again.

[Run]
; Gimbo braucht Administratorrechte: mit den Rechten des Setups starten (als ursprünglicher Benutzer schlüge der Start fehl)
Filename: "{app}\{#ExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runascurrentuser; Check: not GimboWasRunning
; lief Gimbo vor dem Update (z. B. „winget upgrade“), danach wieder still im Infobereich starten
Filename: "{app}\{#ExeName}"; Parameters: "--tray"; Flags: nowait runascurrentuser; Check: GimboWasRunning

[UninstallRun]
; laufendes Gimbo sicher beenden (Läufe brechen sauber ab) und die Einträge der Aufgabenplanung entfernen, die diese EXE
; starten. Einstellungen, Verlauf und Sicherungen bleiben.
Filename: "{app}\{#ExeName}"; Parameters: "--deinstallieren"; Flags: runhidden waituntilterminated; RunOnceId: "GimboAufraeumen"

[UninstallDelete]
; Reste eines Updates aus dem Programm heraus, dazu DLLs, die ein solches Update neu brachte (stehen nicht im Protokoll des Setups)
Type: files; Name: "{app}\*.old"
Type: files; Name: "{app}\*.new"
Type: files; Name: "{app}\*.old.*"
Type: files; Name: "{app}\*.dll"
Type: filesandordirs; Name: "{app}\runtimes"
Type: files; Name: "{app}\.gimbo-update-*"
; Bilder der Benachrichtigungen (legt das Programm an)
Type: filesandordirs; Name: "{app}\toast"

[Code]
var
  WasRunning: Boolean;

function GimboWasRunning: Boolean;
begin
  Result := WasRunning;
end;

// Update über eine installierte Fassung: das laufende Gimbo über die installierte EXE bitten, sich zu beenden (wie beim
// Deinstallieren, Läufe brechen sauber ab). Bleibt es offen (Wiederherstellung, Rettungsstick), bricht der Installer ab.
// Eine tragbare Kopie bei einer Erstinstallation bleibt unberührt.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  Code: Integer;
begin
  Result := '';
  Exe := ExpandConstant('{app}\{#ExeName}');
  WasRunning := FileExists(Exe) and CheckForMutexes('Local\GimboBackup.Instanz');
  if not WasRunning then
    exit;
  if Exec(Exe, '--fuer-update-beenden', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code <> 0) then
    Result := CustomMessage('GimboBusy');
end;

; iscc /DAppVersion=X.Y.Z /DSourceDir=<publish> /DOutputDir=<Ziel> GimboBackup.iss
; Nach „Programme“: dort kann kein normales Konto die EXE tauschen, die die Aufgabenplanung erhöht startet.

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
; AppId nie ändern (steht auch in AppInstall.cs): daran erkennen Installer und App die Installation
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
; ältere Fassungen ließen den Ordner frei wählen: liegt Gimbo außerhalb von „Programme“, zieht es hierher um
DefaultDirName={code:InstallDir}
UsePreviousAppDir=no
DirExistsWarning=no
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
; PrepareToInstall beendet Gimbo selbst; der Restart Manager ist nur Rückfall
CloseApplications=force
RestartApplications=no
ShowLanguageDialog=auto

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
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
de.GimboOtherSession=Gimbo Backup läuft noch in einer anderen angemeldeten Benutzersitzung (dort kann gerade eine Wiederherstellung laufen). Bitte dort beenden und dann „Wiederholen“ wählen.
en.GimboOtherSession=Gimbo Backup is still running in another signed-in user session (a restore may be in progress there). Please close it there, then choose "Retry".
de.GimboMove=Gimbo Backup liegt in „%1“. Dort können auch Konten ohne Administratorrechte Dateien ändern, darum zieht es jetzt nach „Programme“ um. Bitte Gimbo Backup dafür selbst beenden (Rechtsklick auf das Symbol im Infobereich, „Beenden“, auch in anderen angemeldeten Benutzersitzungen) und dann „Wiederholen“ wählen. Aufgaben, Einstellungen und Sicherungen bleiben.
en.GimboMove=Gimbo Backup is located in "%1". Accounts without administrator rights can change files there, so it is now moved to "Program Files". Please exit Gimbo Backup yourself for this (right-click the icon in the notification area, "Exit", in other signed-in user sessions too), then choose "Retry". Tasks, settings and backups are kept.

[Run]
Filename: "{app}\{#ExeName}"; Parameters: "--umgezogen ""{code:MovedExe}"""; Flags: runhidden waituntilterminated; Check: HasMoved
; mit den Rechten des Setups starten, als ursprünglicher Benutzer schlüge der Start fehl
Filename: "{app}\{#ExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runascurrentuser; Check: not GimboWasRunning
; lief Gimbo vor dem Update, wieder still im Infobereich starten
Filename: "{app}\{#ExeName}"; Parameters: "--tray"; Flags: nowait runascurrentuser; Check: GimboWasRunning

[UninstallRun]
; beendet Gimbo und entfernt seine Einträge der Aufgabenplanung; Einstellungen und Sicherungen bleiben
Filename: "{app}\{#ExeName}"; Parameters: "--deinstallieren"; Flags: runhidden waituntilterminated; RunOnceId: "GimboAufraeumen"

[UninstallDelete]
; Reste von Updates aus der App und von der EXE angelegte DLLs; nur eigene Namen, der Ordner kann fremde Dateien enthalten
Type: files; Name: "{app}\{#ExeName}.*"
Type: files; Name: "{app}\LICENSE.txt.old"
Type: files; Name: "{app}\LICENSE.txt.new"
Type: files; Name: "{app}\LICENSE.txt.old.*"
Type: files; Name: "{app}\THIRD-PARTY-NOTICES.txt.old"
Type: files; Name: "{app}\THIRD-PARTY-NOTICES.txt.new"
Type: files; Name: "{app}\THIRD-PARTY-NOTICES.txt.old.*"
Type: files; Name: "{app}\wpfgfx_cor3.dll*"
Type: files; Name: "{app}\PresentationNative_cor3.dll*"
Type: files; Name: "{app}\D3DCompiler_47_cor3.dll*"
Type: files; Name: "{app}\vcruntime140_cor3.dll*"
Type: files; Name: "{app}\PenImc_cor3.dll*"
Type: files; Name: "{app}\WebView2Loader.dll*"
Type: files; Name: "{app}\runtimes\win-x64\native\WebView2Loader.dll*"
Type: dirifempty; Name: "{app}\runtimes\win-x64\native"
Type: dirifempty; Name: "{app}\runtimes\win-x64"
Type: dirifempty; Name: "{app}\runtimes"
Type: files; Name: "{app}\.gimbo-update-*"
Type: filesandordirs; Name: "{app}\toast"

[Code]
var
  WasRunning, PreviousRead: Boolean;
  Previous: String;

// Ordner der vorhandenen Installation mit \ am Ende, sonst leer; einmal gelesen, denn am Ende steht dort schon der neue
function PreviousDir: String;
begin
  if not PreviousRead then
  begin
    PreviousRead := True;
    if RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{580A5BD9-9243-4696-B1CD-395281A04487}_is1', 'InstallLocation', Previous)
      and (Trim(Previous) <> '') then
      Previous := AddBackslash(ExpandFileName(Trim(Previous)))
    else
      Previous := '';
  end;
  Result := Previous;
end;

function IsBelow(Dir, Root: String): Boolean;
begin
  Result := Pos(Uppercase(AddBackslash(Root)), Uppercase(Dir)) = 1;
end;

function HasMoved: Boolean;
begin
  Result := (PreviousDir <> '') and not IsBelow(PreviousDir, ExpandConstant('{commonpf64}'))
    and not IsBelow(PreviousDir, ExpandConstant('{commonpf32}'));
end;

function InstallDir(Param: String): String;
begin
  if (PreviousDir <> '') and not HasMoved then
    Result := RemoveBackslashUnlessRoot(PreviousDir)
  else
    Result := ExpandConstant('{autopf}\{#AppName}');
end;

function MovedExe(Param: String): String;
begin
  Result := PreviousDir + '{#ExeName}';
end;

function GimboWasRunning: Boolean;
begin
  Result := WasRunning;
end;

function GetCurrentProcessId: Cardinal;
  external 'GetCurrentProcessId@kernel32.dll stdcall';
function ProcessIdToSessionId(ProcessId: Cardinal; var SessionId: Cardinal): Integer;
  external 'ProcessIdToSessionId@kernel32.dll stdcall';

// wie SingleInstance.cs: Schlüssel aus ProgramData\GimboBackup\instanz-<Sitzung>.id, dazu der alte Name ohne Schlüssel und der Ersatzname
function InstanceMutexes: String;
var
  Session: Cardinal;
  Key: AnsiString;
begin
  Result := 'Local\GimboBackup.Instanz,Local\GimboBackup.Instanz.ohne-schluessel';
  if (ProcessIdToSessionId(GetCurrentProcessId, Session) <> 0)
    and LoadStringFromFile(ExpandConstant('{commonappdata}\GimboBackup\instanz-') + IntToStr(Session) + '.id', Key)
    and (Length(Trim(String(Key))) = 32) then
    Result := Result + ',Local\GimboBackup.Instanz.' + Trim(String(Key));
end;

// Gimbo über die installierte EXE beenden lassen (Läufe brechen sauber ab); bleibt es offen, bricht der Installer ab.
// In einer anderen Sitzung soll es dort beendet werden statt hart durch CloseApplications.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  Code, I: Integer;
begin
  Result := '';
  if HasMoved then
  begin
    // die alte EXE nicht starten, auch nicht zum Beenden: jedes Konto könnte sie ausgetauscht haben
    WasRunning := CheckForMutexes(InstanceMutexes);
    while CheckForMutexes(InstanceMutexes + ',Global\GimboBackup.Laeuft') do
      if SuppressibleMsgBox(FmtMessage(CustomMessage('GimboMove'), [RemoveBackslashUnlessRoot(PreviousDir)]), mbInformation, MB_RETRYCANCEL, IDCANCEL) = IDCANCEL then
      begin
        Result := FmtMessage(CustomMessage('GimboMove'), [RemoveBackslashUnlessRoot(PreviousDir)]);
        exit;
      end;
    exit;
  end;
  Exe := ExpandConstant('{app}\{#ExeName}');
  if not FileExists(Exe) then
    exit;
  WasRunning := CheckForMutexes(InstanceMutexes);
  if WasRunning then
  begin
    if Exec(Exe, '--fuer-update-beenden', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code <> 0) then
    begin
      Result := CustomMessage('GimboBusy');
      exit;
    end;
    // das eben beendete Gimbo braucht noch einen Moment, bis sein Prozess weg ist
    I := 0;
    while CheckForMutexes('Global\GimboBackup.Laeuft') and (I < 20) do
    begin
      Sleep(500);
      I := I + 1;
    end;
  end;
  while CheckForMutexes('Global\GimboBackup.Laeuft') do
    if SuppressibleMsgBox(CustomMessage('GimboOtherSession'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDCANCEL then
    begin
      Result := CustomMessage('GimboOtherSession');
      exit;
    end;
end;

// Läuft Gimbo nur in einer anderen Sitzung, bliebe seine EXE gesperrt liegen und eine Wiederherstellung dort verlöre ihre Dateien. Die eigene Sitzung beendet [UninstallRun].
function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and not CheckForMutexes(InstanceMutexes) and CheckForMutexes('Global\GimboBackup.Laeuft') do
    Result := SuppressibleMsgBox(CustomMessage('GimboOtherSession'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
end;

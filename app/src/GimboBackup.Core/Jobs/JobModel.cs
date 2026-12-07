using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Jobs;

/// <summary>Art einer Aufgabe.</summary>
public enum JobKind
{
    /// <summary>Ordner abgleichen: 1:1-Kopien, die man direkt öffnen kann (Spiegeln, Aktualisieren, Zwei-Wege).</summary>
    Sync,
    /// <summary>Abbild ganzer Laufwerke oder Partitionen (System), blockweise, komprimiert, mit Versionen.</summary>
    Image,
}

/// <summary>Wie Ordner abgeglichen werden.</summary>
public enum SyncMode
{
    /// <summary>Ziel wird genau wie die Quelle: Neues und Geändertes kopieren, im Ziel Überzähliges entfernen.</summary>
    Mirror,
    /// <summary>Nur Neues und Geändertes kopieren, im Ziel nie etwas entfernen.</summary>
    Update,
    /// <summary>Änderungen auf beiden Seiten übernehmen (auch Löschungen), Konflikte nach Regel.</summary>
    TwoWay,
}

public enum CompareMethod
{
    /// <summary>Änderungszeit und Größe (schnell; Zeitabweichung bis 2 s und genau 1 h bei Zeitumstellung gilt als gleich).</summary>
    TimeAndSize,
    /// <summary>Inhalt vergleichen (liest beide Seiten, langsam, aber sicher).</summary>
    Content,
}

/// <summary>Was mit Dateien geschieht, die im Ziel gelöscht oder überschrieben werden.</summary>
public enum DeletionHandling
{
    /// <summary>In den Papierkorb (nur auf lokalen Laufwerken möglich; sonst wie Versioning).</summary>
    RecycleBin,
    /// <summary>In den Versionsordner verschieben (mit Datum), Aufbewahrung nach Tagen/Anzahl.</summary>
    Versioning,
    /// <summary>Endgültig löschen.</summary>
    Permanent,
}

/// <summary>Zwei-Wege: beide Seiten haben dieselbe Datei seit dem letzten Abgleich geändert.</summary>
public enum ConflictPolicy
{
    /// <summary>Die neuere Fassung gewinnt, die ältere kommt in die Versionen.</summary>
    NewerWins,
    /// <summary>Beide behalten: die Fassung der Gegenseite bekommt den Zusatz „(Konflikt PC-Name Datum)“.</summary>
    KeepBoth,
    /// <summary>Die linke Seite (Quelle) gewinnt.</summary>
    LeftWins,
    /// <summary>Die rechte Seite (Ziel) gewinnt.</summary>
    RightWins,
}

/// <summary>Ein Ordnerpaar. Bei Zwei-Wege sind beide Seiten gleichwertig (links = Source, rechts = Target).</summary>
public sealed class FolderPair
{
    public string Source { get; set; } = "";

    public string Target { get; set; } = "";

    /// <summary>Wechselnde Laufwerksbuchstaben (USB): Volume-GUID des Ziels beim Anlegen; damit wird der Pfad neu aufgelöst.</summary>
    public string? TargetVolumeId { get; set; }

    public string? SourceVolumeId { get; set; }
}

/// <summary>Filter: Muster mit * und ?, relativ zum Ordner der Quelle; „\“ am Ende = nur Ordner. Leer Include = alles.</summary>
public sealed class FilterSet
{
    public List<string> Include { get; set; } = new();

    public List<string> Exclude { get; set; } = new();

    /// <summary>Kleinste/größte Datei in Bytes (0 = ohne Grenze).</summary>
    public long MinSize { get; set; }

    public long MaxSize { get; set; }

    /// <summary>Nur Dateien, die in den letzten n Tagen geändert wurden (0 = alle).</summary>
    public int MaxAgeDays { get; set; }

    public bool SkipHidden { get; set; }

    public bool SkipSystem { get; set; } = true;

    /// <summary>Übliche Datenmüll-Muster ausschließen (Thumbs.db, desktop.ini-Caches, ~$-Sperrdateien, $RECYCLE.BIN, System Volume Information …).</summary>
    public bool SkipJunk { get; set; } = true;
}

public sealed class SyncSettings
{
    public List<FolderPair> Pairs { get; set; } = new();

    public SyncMode Mode { get; set; } = SyncMode.Mirror;

    public CompareMethod Compare { get; set; } = CompareMethod.TimeAndSize;

    public DeletionHandling Deletion { get; set; } = DeletionHandling.Versioning;

    /// <summary>Versionsordner; leer = „.gimbo-versionen“ im Zielordner (wird beim Abgleich selbst ausgelassen).</summary>
    public string VersionFolder { get; set; } = "";

    /// <summary>Versionen nach so vielen Tagen löschen (0 = nie).</summary>
    public int VersionKeepDays { get; set; } = 30;

    /// <summary>Höchstens so viele Versionen je Datei (0 = ohne Grenze).</summary>
    public int VersionKeepCount { get; set; } = 10;

    public ConflictPolicy Conflicts { get; set; } = ConflictPolicy.KeepBoth;

    /// <summary>Verschobene und umbenannte Dateien erkennen und im Ziel nur verschieben statt neu kopieren.</summary>
    public bool DetectMoves { get; set; } = true;

    /// <summary>Gesperrte Dateien (Outlook, Datenbanken) über eine Schattenkopie lesen.</summary>
    public bool UseShadowCopy { get; set; } = true;

    /// <summary>Jede kopierte Datei noch einmal lesen und vergleichen.</summary>
    public bool VerifyCopies { get; set; }

    /// <summary>NTFS-Berechtigungen mitkopieren.</summary>
    public bool CopyPermissions { get; set; }

    /// <summary>Gleichzeitige Kopiervorgänge (0 = automatisch nach Laufwerksart).</summary>
    public int Threads { get; set; }

    /// <summary>Höchstens so viele Bytes je Sekunde (0 = ohne Grenze), z. B. für ein NAS im WLAN.</summary>
    public long BandwidthLimit { get; set; }

    /// <summary>Sicherheitsbremse: Würde ein Abgleich mehr als diesen Anteil (Prozent) der Zieldateien löschen, wird vorher
    /// gefragt bzw. bei automatischen Läufen abgebrochen (0 = aus). Schützt z. B. vor einer leeren oder falschen Quelle.</summary>
    public int MaxDeletePercent { get; set; } = 50;

    public FilterSet Filter { get; set; } = new();
}

/// <summary>Was ein Abbild umfasst.</summary>
public enum ImageSourceKind
{
    /// <summary>Alles, was Windows zum Starten braucht: die Systemplatte mit EFI-, MSR-, Windows- und Wiederherstellungspartition.</summary>
    System,
    /// <summary>Eine ganze Platte.</summary>
    Disk,
    /// <summary>Einzelne Partition/Laufwerk.</summary>
    Volume,
}

public sealed class ImageSource
{
    public ImageSourceKind Kind { get; set; } = ImageSourceKind.System;

    /// <summary>Platte: Seriennummer oder „model|size“; Laufwerk: Volume-GUID-Pfad („\\?\Volume{…}\“).</summary>
    public string Id { get; set; } = "";

    /// <summary>Für die Anzeige, falls die Quelle gerade fehlt („C: Windows“, „Samsung 990 Pro 2 TB“).</summary>
    public string Label { get; set; } = "";
}

public sealed class ImageSettings
{
    public List<ImageSource> Sources { get; set; } = new() { new ImageSource() };

    /// <summary>Zielordner (lokal, USB oder Netzwerk). Darin entsteht „Gimbo Backup\&lt;Aufgabe&gt;“.</summary>
    public string Target { get; set; } = "";

    public string? TargetVolumeId { get; set; }

    /// <summary>Kompression: 0 schnell, 1 ausgewogen, 2 klein.</summary>
    public int Compression { get; set; } = 1;

    public bool Encrypt { get; set; }

    /// <summary>Kennwort mit Windows-Datenschutz (DPAPI, nur dieser Benutzer) verschlüsselt, Base64; null = beim Lauf fragen.</summary>
    public string? ProtectedPassword { get; set; }

    public RetentionPolicy Retention { get; set; } = new();

    /// <summary>Nach jeder Sicherung prüfen, ob alle neuen Blöcke lesbar und unbeschädigt sind.</summary>
    public bool VerifyAfterBackup { get; set; } = true;

    /// <summary>Auslagerungsdatei, Ruhezustandsdatei und swapfile nicht sichern (spart oft viele GB, Windows legt sie neu an).</summary>
    public bool SkipPageFiles { get; set; } = true;

    /// <summary>Alle Wochen eine vollständige Prüfung aller Daten (0 = nie).</summary>
    public int DeepVerifyWeeks { get; set; } = 4;
}

/// <summary>Wann eine Aufgabe läuft.</summary>
public enum TriggerKind
{
    Manual,
    Daily,
    Weekly,
    Monthly,
    /// <summary>Alle n Stunden.</summary>
    Interval,
    /// <summary>Beim Anmelden.</summary>
    Logon,
    /// <summary>Sobald der PC eine Weile nicht benutzt wird (höchstens einmal je <see cref="JobSchedule.MinHoursBetween"/>).</summary>
    Idle,
    /// <summary>Sobald das Ziel-Laufwerk angeschlossen wird (USB-Platte).</summary>
    DriveConnected,
    /// <summary>Echtzeit: Änderungen in der Quelle werden nach kurzer Wartezeit übernommen (nur Ordner-Abgleich).</summary>
    RealTime,
}

public sealed class JobSchedule
{
    public TriggerKind Kind { get; set; } = TriggerKind.Manual;

    /// <summary>„HH:mm“.</summary>
    public string Time { get; set; } = "20:00";

    /// <summary>Wochentage (0 = Sonntag … 6 = Samstag).</summary>
    public List<int> Days { get; set; } = new() { 1, 2, 3, 4, 5 };

    public int MonthDay { get; set; } = 1;

    public int IntervalHours { get; set; } = 4;

    public int IdleMinutes { get; set; } = 10;

    /// <summary>Für Leerlauf, Anmelden und Laufwerk angeschlossen: höchstens einmal in so vielen Stunden.</summary>
    public int MinHoursBetween { get; set; } = 12;

    /// <summary>Echtzeit: so viele Sekunden nach der letzten Änderung abgleichen.</summary>
    public int RealTimeDelaySeconds { get; set; } = 10;

    /// <summary>PC zum Termin aus dem Energiesparmodus wecken.</summary>
    public bool WakeToRun { get; set; }

    /// <summary>Verpasste Termine (PC war aus) nachholen, sobald es geht.</summary>
    public bool CatchUp { get; set; } = true;

    /// <summary>Nicht im Akkubetrieb starten.</summary>
    public bool NotOnBattery { get; set; } = true;
}

/// <summary>Eine Sicherungsaufgabe.</summary>
public sealed class BackupJob
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    public JobKind Kind { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Einstellungen für den Abgleich (immer vorhanden, damit ein Wechsel der Art im Editor nichts verliert).</summary>
    public SyncSettings Sync { get; set; } = new();

    /// <summary>Einstellungen für Abbilder (immer vorhanden).</summary>
    public ImageSettings Image { get; set; } = new();

    public JobSchedule Schedule { get; set; } = new();

    /// <summary>Befehl vor dem Lauf (z. B. Dienst anhalten); leer = keiner. Schlägt er fehl, bricht der Lauf ab.</summary>
    public string BeforeCommand { get; set; } = "";

    public string AfterCommand { get; set; } = "";

    /// <summary>Hinweis nach jedem Lauf (false: nur bei Fehlern).</summary>
    public bool NotifyAlways { get; set; } = true;

    /// <summary>Warnen, wenn die letzte erfolgreiche Sicherung älter ist als so viele Tage (0 = nie).</summary>
    public int WarnAfterDays { get; set; } = 7;

    public DateTime Created { get; set; } = DateTime.Now;

    // ---------------- Zustand (vom Programm gepflegt) ----------------

    public DateTime LastRun { get; set; }

    public DateTime LastSuccess { get; set; }

    public Runs.RunOutcome? LastOutcome { get; set; }

    public string LastSummary { get; set; } = "";
}

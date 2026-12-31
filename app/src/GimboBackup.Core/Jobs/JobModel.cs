using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Jobs;

public enum JobKind
{
    /// <summary>Ordner abgleichen: 1:1-Kopien, die man direkt öffnen kann (Spiegeln, Aktualisieren, Zwei-Wege).</summary>
    Sync,
    /// <summary>Abbild ganzer Laufwerke oder Partitionen (System), blockweise, komprimiert, mit Versionen.</summary>
    Image,
}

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
    /// <summary>Zeitabweichung bis 2 s und genau 1 h (Zeitumstellung) gilt als gleich.</summary>
    TimeAndSize,
    /// <summary>Langsam, liest beide Seiten.</summary>
    Content,
}

public enum DeletionHandling
{
    /// <summary>Nur auf lokalen Laufwerken; sonst wie Versioning.</summary>
    RecycleBin,
    Versioning,
    Permanent,
}

/// <summary>Zwei-Wege: beide Seiten haben dieselbe Datei seit dem letzten Abgleich geändert.</summary>
public enum ConflictPolicy
{
    /// <summary>Die neuere Fassung gewinnt, die ältere kommt in die Versionen.</summary>
    NewerWins,
    /// <summary>Beide behalten: die Fassung der Gegenseite bekommt den Zusatz „(Konflikt PC-Name Datum)“.</summary>
    KeepBoth,
    LeftWins,
    RightWins,
}

/// <summary>Bei Zwei-Wege sind beide Seiten gleichwertig (links = Source, rechts = Target).</summary>
public sealed class FolderPair
{
    public string Source { get; set; } = "";

    public string Target { get; set; } = "";

    /// <summary>Volume-GUID des Ziels beim Anlegen, damit wechselnde Laufwerksbuchstaben (USB) nicht stören.</summary>
    public string? TargetVolumeId { get; set; }

    public string? SourceVolumeId { get; set; }
}

/// <summary>Filter: Muster mit * und ?, relativ zum Ordner der Quelle; „\“ am Ende = nur Ordner. Leer Include = alles.</summary>
public sealed class FilterSet
{
    public List<string> Include { get; set; } = new();

    public List<string> Exclude { get; set; } = new();

    /// <summary>Ausgelassene Ordner als vollständige Pfade, samt Unterordnern (siehe <see cref="Sync.FolderExclusions"/>).</summary>
    public List<string> ExcludeFolders { get; set; } = new();

    /// <summary>In Bytes, 0 = ohne Grenze (auch MaxSize).</summary>
    public long MinSize { get; set; }

    public long MaxSize { get; set; }

    /// <summary>Nur in den letzten n Tagen Geänderte, 0 = alle.</summary>
    public int MaxAgeDays { get; set; }

    public bool SkipHidden { get; set; }

    public bool SkipSystem { get; set; } = true;

    /// <summary>Thumbs.db, desktop.ini-Caches, ~$-Sperrdateien, $RECYCLE.BIN, System Volume Information …</summary>
    public bool SkipJunk { get; set; } = true;
}

public sealed class SyncSettings
{
    public List<FolderPair> Pairs { get; set; } = new();

    public SyncMode Mode { get; set; } = SyncMode.Mirror;

    public CompareMethod Compare { get; set; } = CompareMethod.TimeAndSize;

    public DeletionHandling Deletion { get; set; } = DeletionHandling.Versioning;

    /// <summary>Leer = „.gimbo-versionen“ im Zielordner (wird beim Abgleich selbst ausgelassen).</summary>
    public string VersionFolder { get; set; } = "";

    /// <summary>0 = nie.</summary>
    public int VersionKeepDays { get; set; } = 30;

    /// <summary>Je Datei, 0 = ohne Grenze.</summary>
    public int VersionKeepCount { get; set; } = 10;

    public ConflictPolicy Conflicts { get; set; } = ConflictPolicy.KeepBoth;

    public bool DetectMoves { get; set; } = true;

    public bool UseShadowCopy { get; set; } = true;

    public bool VerifyCopies { get; set; }

    public bool CopyPermissions { get; set; }

    /// <summary>0 = automatisch nach Laufwerksart.</summary>
    public int Threads { get; set; }

    /// <summary>Bytes je Sekunde, 0 = ohne Grenze.</summary>
    public long BandwidthLimit { get; set; }

    /// <summary>Würde ein Abgleich mehr als so viel Prozent der Zieldateien löschen, wird gefragt bzw. automatisch abgebrochen (0 = aus): schützt vor einer leeren oder falschen Quelle.</summary>
    public int MaxDeletePercent { get; set; } = 50;

    public FilterSet Filter { get; set; } = new();
}

public enum ImageSourceKind
{
    /// <summary>Alles, was Windows zum Starten braucht: EFI-, MSR-, Windows- und Wiederherstellungspartition.</summary>
    System,
    Disk,
    Volume,
}

public sealed class ImageSource
{
    public ImageSourceKind Kind { get; set; } = ImageSourceKind.System;

    /// <summary>Platte: Seriennummer oder „model|size“; Laufwerk: Volume-GUID-Pfad („\\?\Volume{…}\“).</summary>
    public string Id { get; set; } = "";

    /// <summary>Für die Anzeige, falls die Quelle gerade fehlt.</summary>
    public string Label { get; set; } = "";
}

public sealed class ImageFolder
{
    /// <summary>Vollständiger Pfad, wie gewählt.</summary>
    public string Path { get; set; } = "";

    /// <summary>„\\?\Volume{…}\“ beim Wählen: getauschte Laufwerksbuchstaben lassen sonst einen gleichnamigen Ordner auf einem anderen Laufwerk aus.</summary>
    public string? VolumeId { get; set; }

    /// <summary>Pfad innerhalb des Volumes: war es beim Wählen in einen Ordner eingehängt und hat später einen Buchstaben, lässt er sich aus <see cref="Path"/> nicht mehr ableiten.</summary>
    public string? InVolume { get; set; }
}

public sealed class ImageSettings
{
    public List<ImageSource> Sources { get; set; } = new() { new ImageSource() };

    /// <summary>Darin entsteht „Gimbo Backup\&lt;Aufgabe&gt;“.</summary>
    public string Target { get; set; } = "";

    public string? TargetVolumeId { get; set; }

    /// <summary>0 schnell, 1 ausgewogen, 2 klein.</summary>
    public int Compression { get; set; } = 1;

    public bool Encrypt { get; set; }

    /// <summary>Mit DPAPI (nur dieser Benutzer) verschlüsselt, Base64; null = beim Lauf fragen.</summary>
    public string? ProtectedPassword { get; set; }

    public RetentionPolicy Retention { get; set; } = new();

    public bool VerifyAfterBackup { get; set; } = true;

    /// <summary>Auslagerungs-, Ruhezustands- und swapfile: Windows legt sie neu an.</summary>
    public bool SkipPageFiles { get; set; } = true;

    /// <summary>Ordner, deren Inhalt nicht ins Abbild kommt.</summary>
    public List<ImageFolder> SkipFolders { get; set; } = new();

    /// <summary>0 = nie.</summary>
    public int DeepVerifyWeeks { get; set; } = 4;
}

public enum TriggerKind
{
    Manual,
    Daily,
    Weekly,
    Monthly,
    /// <summary>Alle n Stunden.</summary>
    Interval,
    Logon,
    /// <summary>Höchstens einmal je <see cref="JobSchedule.MinHoursBetween"/>.</summary>
    Idle,
    /// <summary>Sobald das Ziel-Laufwerk angeschlossen wird (USB-Platte).</summary>
    DriveConnected,
    /// <summary>Nur Ordner-Abgleich.</summary>
    RealTime,
}

public sealed class JobSchedule
{
    public TriggerKind Kind { get; set; } = TriggerKind.Manual;

    /// <summary>„HH:mm“.</summary>
    public string Time { get; set; } = "20:00";

    /// <summary>0 = Sonntag … 6 = Samstag.</summary>
    public List<int> Days { get; set; } = new() { 1, 2, 3, 4, 5 };

    public int MonthDay { get; set; } = 1;

    public int IntervalHours { get; set; } = 4;

    public int IdleMinutes { get; set; } = 10;

    /// <summary>Für Leerlauf, Anmelden und Laufwerk angeschlossen.</summary>
    public int MinHoursBetween { get; set; } = 12;

    /// <summary>Sekunden nach der letzten Änderung.</summary>
    public int RealTimeDelaySeconds { get; set; } = 10;

    public bool WakeToRun { get; set; }

    public bool CatchUp { get; set; } = true;

    public bool NotOnBattery { get; set; } = true;
}

public sealed class BackupJob
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    public JobKind Kind { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Immer vorhanden, damit ein Wechsel der Art im Editor nichts verliert (auch Image).</summary>
    public SyncSettings Sync { get; set; } = new();

    public ImageSettings Image { get; set; } = new();

    public JobSchedule Schedule { get; set; } = new();

    /// <summary>Leer = keiner. Schlägt er fehl, bricht der Lauf ab.</summary>
    public string BeforeCommand { get; set; } = "";

    public string AfterCommand { get; set; } = "";

    /// <summary>0 = nie.</summary>
    public int WarnAfterDays { get; set; } = 7;

    public DateTime Created { get; set; } = DateTime.Now;

    public DateTime LastRun { get; set; }

    public DateTime LastSuccess { get; set; }

    public Runs.RunOutcome? LastOutcome { get; set; }

    public string LastSummary { get; set; } = "";

    /// <summary>Wann zuletzt daran erinnert wurde, dass die Aufgabe überfällig ist.</summary>
    public DateTime OverdueNotified { get; set; }
}

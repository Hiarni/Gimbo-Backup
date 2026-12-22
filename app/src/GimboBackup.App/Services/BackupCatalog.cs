using GimboBackup.Core.Disks;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.App.Services;

/// <summary>Bestand eines Sicherungsspeichers für die Anzeige; <paramref name="Problem"/>: warum er gerade nicht lesbar ist (dann sind die Zahlen ohne Bedeutung).</summary>
public sealed record StoreStats(int Snapshots, long StoredBytes, string? Problem = null);

public enum RestoreKind
{
    /// <summary>Eine Partition auf ein vorhandenes Laufwerk zurückschreiben.</summary>
    Volume,

    /// <summary>Eine ganze Platte (alle Partitionen samt Starteinträgen) auf eine Platte schreiben.</summary>
    Disk,

    /// <summary>Eine Platte als VHDX-Datei ausgeben (zum Einbinden oder für eine virtuelle Maschine).</summary>
    Vhdx,
}

/// <summary><paramref name="TargetDisk"/>: Merkmale der beim Bestätigen gewählten Zielplatte; hat sich ihre Nummer inzwischen geändert, wird abgelehnt statt eine andere zu treffen.</summary>
public sealed record RestoreRequest(RestoreKind Kind, int SourceDisk, int SourcePartition, string Target, DiskIdentity? TargetDisk = null);

/// <summary>Sicherungsstände der Abbild-Aufgaben lesen und verwalten (echt über den Sicherungsspeicher, Demo mit Beispieldaten).</summary>
public interface IBackupCatalog
{
    Task<StoreStats> StatsAsync(BackupJob job, CancellationToken ct = default);

    Task<IReadOnlyList<SnapshotInfo>> ListAsync(BackupJob job, CancellationToken ct = default);

    Task<SnapshotManifest?> ManifestAsync(BackupJob job, string snapshotId, CancellationToken ct = default);

    Task PinAsync(BackupJob job, string snapshotId, bool pinned);

    /// <summary>Stand löschen und aufräumen; liefert, was beim Aufräumen nicht ging (Platz bleibt dann belegt), sonst null.</summary>
    Task<string?> DeleteAsync(BackupJob job, string snapshotId);

    /// <summary>Stand prüfen: Quick liest nur die Verzeichnisse, sonst jeden Block samt Prüfsumme.</summary>
    Task<RunResult> VerifyAsync(BackupJob job, string snapshotId, bool full, IProgress<RunProgress> progress, CancellationToken ct);

    /// <summary>Partitionen schreibgeschützt einbinden (schon eingebundene wiederverwenden); das Laufwerk der Partition an <paramref name="partitionOffset"/> zuerst.</summary>
    Task<IReadOnlyList<string>> MountAsync(BackupJob job, string snapshotId, int disk, long? partitionOffset, IProgress<RunProgress> progress, CancellationToken ct);

    Task UnmountAllAsync();

    Task<RunResult> RestoreAsync(BackupJob job, string snapshotId, RestoreRequest request, IProgress<RunProgress> progress, PauseGate pause, CancellationToken ct);

    /// <summary>Prüft vor dem Wiederherstellen, ob das Ziel passt. Rückgabe: Liste von Hinweisen; Fehler (Abbruch) beginnen mit „!“.</summary>
    Task<IReadOnlyList<string>> CheckRestoreAsync(BackupJob job, string snapshotId, RestoreRequest request);
}

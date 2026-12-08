using GimboBackup.Core.Disks;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.App.Services;

/// <summary>Bestand eines Sicherungsspeichers für die Anzeige.</summary>
public sealed record StoreStats(int Snapshots, long StoredBytes, long ProtectedBytes, DateTime? Newest);

/// <summary>Was wiederhergestellt werden soll.</summary>
public enum RestoreKind
{
    /// <summary>Eine Partition auf ein vorhandenes Laufwerk zurückschreiben.</summary>
    Volume,

    /// <summary>Eine ganze Platte (alle Partitionen samt Starteinträgen) auf eine Platte schreiben.</summary>
    Disk,

    /// <summary>Eine Platte als VHDX-Datei ausgeben (zum Einbinden oder für eine virtuelle Maschine).</summary>
    Vhdx,
}

/// <summary>
/// Auftrag zum Wiederherstellen. <paramref name="TargetDisk"/>: Merkmale der Zielplatte, festgehalten, als der Benutzer sie
/// bestätigt hat. Damit wird beim Schreiben genau diese Platte erwartet; hat sich die Nummer inzwischen geändert (Platte an- oder
/// abgesteckt), wird abgelehnt statt eine andere Platte zu treffen.
/// </summary>
public sealed record RestoreRequest(RestoreKind Kind, int SourceDisk, int SourcePartition, string Target, DiskIdentity? TargetDisk = null);

/// <summary>Sicherungsstände der Abbild-Aufgaben lesen und verwalten (echt über den Sicherungsspeicher, Demo mit Beispieldaten).</summary>
public interface IBackupCatalog
{
    Task<StoreStats?> StatsAsync(BackupJob job, CancellationToken ct = default);

    Task<IReadOnlyList<SnapshotInfo>> ListAsync(BackupJob job, CancellationToken ct = default);

    Task<SnapshotManifest?> ManifestAsync(BackupJob job, string snapshotId, CancellationToken ct = default);

    Task PinAsync(BackupJob job, string snapshotId, bool pinned);

    Task DeleteAsync(BackupJob job, string snapshotId);

    /// <summary>Stand prüfen: Quick liest nur die Verzeichnisse, sonst jeden Block samt Prüfsumme.</summary>
    Task<RunResult> VerifyAsync(BackupJob job, string snapshotId, bool full, IProgress<RunProgress> progress, CancellationToken ct);

    /// <summary>
    /// Partitionen einer Platte des Stands schreibgeschützt als Laufwerk einbinden (zum Durchsuchen); ist sie schon eingebunden,
    /// wird sie wiederverwendet. Rückgabe: Laufwerke, das der Partition an <paramref name="partitionOffset"/> (falls angegeben) zuerst.
    /// </summary>
    Task<IReadOnlyList<string>> MountAsync(BackupJob job, string snapshotId, int disk, long? partitionOffset, IProgress<RunProgress> progress, CancellationToken ct);

    Task UnmountAllAsync();

    Task<RunResult> RestoreAsync(BackupJob job, string snapshotId, RestoreRequest request, IProgress<RunProgress> progress, PauseGate pause, CancellationToken ct);

    /// <summary>Prüft vor dem Wiederherstellen, ob das Ziel passt. Rückgabe: Liste von Hinweisen; Fehler (Abbruch) beginnen mit „!“.</summary>
    Task<IReadOnlyList<string>> CheckRestoreAsync(BackupJob job, string snapshotId, RestoreRequest request);
}

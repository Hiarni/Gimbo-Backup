using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Die Bausteine, mit denen die Oberfläche arbeitet: Beispieldaten oder die echten Engines.</summary>
public sealed record Engines(IJobExecutor Executor, IBackupCatalog Catalog, IMachine Machine, IRescueBuilder Rescue)
{
    public static Engines Create(bool demo) => demo
        ? new Engines(new Demo.Executor(), new Demo.Catalog(), new Demo.Machine(), new DemoRescue())
        : new Engines(new PendingExecutor(), new PendingCatalog(), new RealMachine(), new DemoRescue());
}

/// <summary>Platzhalter, bis die Engines eingebunden sind.</summary>
internal sealed class PendingExecutor : IJobExecutor
{
    public Task<RunResult> RunAsync(BackupJob job, RunContext context) =>
        Task.FromResult(RunResult.Failed(L.T("Diese Funktion ist noch nicht verfügbar.", "This function is not available yet.")));
}

internal sealed class PendingCatalog : IBackupCatalog
{
    public Task<StoreStats?> StatsAsync(BackupJob job, CancellationToken ct = default) => Task.FromResult<StoreStats?>(null);

    public Task<IReadOnlyList<SnapshotInfo>> ListAsync(BackupJob job, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SnapshotInfo>>([]);

    public Task<SnapshotManifest?> ManifestAsync(BackupJob job, string snapshotId, CancellationToken ct = default) => Task.FromResult<SnapshotManifest?>(null);

    public Task PinAsync(BackupJob job, string snapshotId, bool pinned) => Task.CompletedTask;

    public Task DeleteAsync(BackupJob job, string snapshotId) => Task.CompletedTask;

    public Task<RunResult> VerifyAsync(BackupJob job, string snapshotId, bool full, IProgress<RunProgress> progress, CancellationToken ct) =>
        Task.FromResult(RunResult.Skipped(""));

    public Task<IReadOnlyList<string>> MountAsync(BackupJob job, string snapshotId, int disk, IProgress<RunProgress> progress, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task UnmountAllAsync() => Task.CompletedTask;

    public Task<RunResult> RestoreAsync(BackupJob job, string snapshotId, RestoreRequest request, IProgress<RunProgress> progress, PauseGate pause, CancellationToken ct) =>
        Task.FromResult(RunResult.Skipped(""));

    public Task<IReadOnlyList<string>> CheckRestoreAsync(BackupJob job, string snapshotId, RestoreRequest request) =>
        Task.FromResult<IReadOnlyList<string>>(["!" + L.T("Diese Funktion ist noch nicht verfügbar.", "This function is not available yet.")]);
}

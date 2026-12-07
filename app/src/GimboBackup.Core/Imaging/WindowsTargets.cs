using System.Runtime.InteropServices;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Imaging;

/// <summary>
/// Echte Zielplatte. Öffnen prüft, dass hinter \\.\PhysicalDriveN wirklich die erwartete Platte steckt (Nummer, Größe, Modell,
/// Seriennummer, Datenträger-ID) – Nummern ändern sich beim An- und Abstecken. Erst danach wird gesperrt und geschrieben.
/// </summary>
public sealed unsafe class PhysicalDiskTarget : IRestoreDiskTarget
{
    private readonly SafeFileHandle _handle;
    private readonly VolumeLockSet _locks = new();
    private readonly DiskIdentity _identity;
    private readonly bool _force;
    private bool _prepared;

    private PhysicalDiskTarget(SafeFileHandle handle, DiskIdentity identity, bool allowPartial, bool force)
    {
        _handle = handle;
        _identity = identity;
        _force = force;
        AllowPartial = allowPartial;
        Device = WindowsBlockDevice.FromHandle(handle, @"\\.\PhysicalDrive" + identity.Number, writable: true);
    }

    public string Name => Device.Name;

    public IBlockDevice Device { get; }

    public bool AllowPartial { get; }

    public int DiskNumber => _identity.Number;

    /// <summary>Öffnet die Platte zum Schreiben und prüft ihre Identität. Die Sicherheitsprüfung muss vorher bestanden sein.</summary>
    public static PhysicalDiskTarget Open(DiskIdentity expected, bool allowPartial = false, bool forceDismount = true)
    {
        var h = OpenDiskForWrite(expected);
        try { return new PhysicalDiskTarget(h, expected, allowPartial, forceDismount); }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    internal static SafeFileHandle OpenDiskForWrite(DiskIdentity expected)
    {
        Native.EnsureBackupPrivileges();
        string path = @"\\.\PhysicalDrive" + expected.Number;
        var h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0,
            Native.OPEN_EXISTING, Native.FILE_FLAG_NO_BUFFERING | Native.FILE_FLAG_WRITE_THROUGH, 0);
        if (h.IsInvalid) throw Native.Error(path);
        try
        {
            string? why = VerifyIdentity(h, expected);
            if (why != null)
                throw new RestoreRefusedException([new SafetyIssue("target-changed", SafetySeverity.Blocker, L.T(
                    $"{path} ist nicht mehr die gewählte Platte ({why}). Es wurde nichts geschrieben.",
                    $"{path} is no longer the selected disk ({why}). Nothing was written."))]);
            return h;
        }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    /// <summary>Vergleicht die geöffnete Platte mit der erwarteten; Grund der Abweichung oder null.</summary>
    internal static string? VerifyIdentity(SafeFileHandle h, DiskIdentity e)
    {
        int* num = stackalloc int[3];
        if (!Native.DeviceIoControl(h, Native.IOCTL_STORAGE_GET_DEVICE_NUMBER, null, 0, num, 12, out _, 0)) return "Gerätenummer nicht lesbar";
        if (num[1] != e.Number) return $"Nummer {num[1]} statt {e.Number}";
        long size = WindowsBlockDevice.QueryLength(h) ?? -1;
        if (size != e.Size) return $"Größe {size:N0} statt {e.Size:N0}";
        Span<byte> q = stackalloc byte[12];
        q.Clear();
        var desc = Native.QueryVariable(h, Native.IOCTL_STORAGE_QUERY_PROPERTY, q, out _, 1024);
        if (desc != null)
        {
            var (vendor, product, serial, _, _) = DiskStructs.ParseDeviceDescriptor(desc);
            string model = string.Join(' ', new[] { vendor, product }.Where(s => s.Length > 0));
            if (!string.Equals(model, e.Model, StringComparison.Ordinal)) return $"Modell „{model}“ statt „{e.Model}“";
            if (!string.Equals(serial.Trim(), e.Serial.Trim(), StringComparison.Ordinal)) return "andere Seriennummer";
        }
        else if (e.Model.Length > 0)
        {
            return "Modell nicht lesbar";
        }
        var layout = ReadLayout(h);
        if (e.Style != DiskStyle.Raw)
        {
            if (layout == null) return "Partitionstabelle nicht lesbar";
            if (layout.Style != e.Style) return $"Partitionsstil {layout.Style} statt {e.Style}";
            if (e.Style == DiskStyle.Gpt && layout.DiskId != e.DiskId) return "andere Datenträger-GUID";
            if (e.Style == DiskStyle.Mbr && layout.Signature != e.Signature) return "andere Datenträgersignatur";
        }
        return null;
    }

    internal static DiskLayout? ReadLayout(SafeFileHandle h)
    {
        var buf = Native.QueryVariable(h, Native.IOCTL_DISK_GET_DRIVE_LAYOUT_EX, default, out _, 64 * 1024);
        return buf != null ? DiskStructs.ParseLayout(buf) : null;
    }

    public void Prepare(IRunLog? log)
    {
        // Offline oder schreibgeschützt markiert: für diese Sitzung aufheben (nicht dauerhaft)
        byte* attr = stackalloc byte[16];
        if (Native.DeviceIoControl(_handle, Native.IOCTL_DISK_GET_DISK_ATTRIBUTES, null, 0, attr, 16, out _, 0))
        {
            ulong a = *(ulong*)(attr + 8);
            if ((a & 3) != 0)
            {
                // SET_DISK_ATTRIBUTES: Version@0 (=40), Persist@4, Attributes@8, AttributesMask@16
                byte* set = stackalloc byte[40];
                new Span<byte>(set, 40).Clear();
                *(int*)set = 40;
                set[4] = 0;
                *(ulong*)(set + 8) = 0;
                *(ulong*)(set + 16) = a & 3;
                if (!Native.DeviceIoControl(_handle, Native.IOCTL_DISK_SET_DISK_ATTRIBUTES, set, 40, null, 0, out _, 0))
                    throw Native.Error(L.T($"{Name}: Schreibschutz/Offline lässt sich nicht aufheben", $"{Name}: cannot clear read-only/offline"));
                log.Info(L.T($"{Name}: Schreibschutz/Offline für die Wiederherstellung aufgehoben.", $"{Name}: read-only/offline cleared for the restore."));
                Native.DeviceIoControl(_handle, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
                Thread.Sleep(500);
            }
        }
        _locks.LockDisk(_identity.Number, _force, log);
        _prepared = true;
    }

    public DiskLayout ApplyLayout(DiskLayout layout, IRunLog? log)
    {
        if (!_prepared) throw new InvalidOperationException("ApplyLayout vor Prepare");
        // Identität noch einmal direkt vor dem ersten verändernden Zugriff
        string? why = VerifyIdentity(_handle, _identity);
        if (why != null)
            throw new RestoreRefusedException([new SafetyIssue("target-changed", SafetySeverity.Blocker, L.T(
                $"{Name} ist nicht mehr die gewählte Platte ({why}). Es wurde nichts geschrieben.", $"{Name} is no longer the selected disk ({why}). Nothing was written."))]);

        var create = DiskStructs.BuildCreateDisk(layout.Style, layout.DiskId, layout.Signature, layout.GptMaxPartitions);
        Ioctl(Native.IOCTL_DISK_CREATE_DISK, create, "IOCTL_DISK_CREATE_DISK");
        Native.DeviceIoControl(_handle, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
        if (layout.Style == DiskStyle.Gpt)
        {
            // nutzbaren Bereich so übernehmen, wie Windows ihn für diese Platte angelegt hat
            var fresh = ReadLayout(_handle) ?? throw Native.Error(Name + ": Layout nach CREATE_DISK");
            layout.GptUsableStart = fresh.GptUsableStart;
            layout.GptUsableLength = fresh.GptUsableLength;
            if (fresh.GptMaxPartitions > 0) layout.GptMaxPartitions = fresh.GptMaxPartitions;
            long lastEnd = layout.Partitions.Max(p => p.End);
            if (layout.Partitions.Min(p => p.Offset) < fresh.GptUsableStart || lastEnd > fresh.GptUsableStart + fresh.GptUsableLength)
                throw new IOException(L.T($"{Name}: Partitionen passen nicht in den nutzbaren GPT-Bereich.", $"{Name}: partitions do not fit the usable GPT area."));
        }
        Ioctl(Native.IOCTL_DISK_SET_DRIVE_LAYOUT_EX, DiskStructs.BuildLayout(layout, Device.SectorSize), "IOCTL_DISK_SET_DRIVE_LAYOUT_EX");
        Native.DeviceIoControl(_handle, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);

        var actual = ReadLayout(_handle) ?? throw Native.Error(Name + ": Layout lesen");
        string? diff = RestoreLayout.Compare(layout, actual);
        if (diff != null)
            throw new IOException(L.T($"{Name}: Die Partitionstabelle wurde nicht wie gewünscht übernommen ({diff}). Es wurden keine Daten geschrieben.",
                                      $"{Name}: The partition table was not applied as requested ({diff}). No data was written."));

        // Neue Volumes tauchen kurz nach dem Layout auf, teils mehrmals hintereinander. Hängt Windows dabei ein Dateisystem
        // ein, schreibt es (Protokoll, Kennzeichen) mitten in die Wiederherstellung. Darum ist die Platte beim Schreiben und
        // Prüfen offline (nur für diese Sitzung): dann gibt es keine Volumes, und Rohzugriffe auf die Platte gehen weiter.
        if (!TakeOffline(log))
        {
            // Offline nicht möglich: Volumes sperren, auch solche, die Windows danach noch einmal neu anlegt
            for (int i = 0; i < 12; i++)
            {
                Thread.Sleep(250);
                _locks.LockDisk(_identity.Number, true, log);
            }
        }
        return actual;
    }

    private bool _offline;

    /// <summary>Platte vorübergehend offline nehmen und warten, bis ihre Volumes verschwunden sind.</summary>
    private bool TakeOffline(IRunLog? log)
    {
        if (!SetOffline(true)) return false;
        _offline = true;
        Native.DeviceIoControl(_handle, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
        for (int i = 0; i < 40; i++)
        {
            if (!DiskCatalog.ReadVolumesOnly().Any(v => v.Extents.Any(e => e.Disk == _identity.Number)))
            {
                log.Info(L.T($"{Name}: während des Schreibens offline (keine Laufwerke eingehängt).", $"{Name}: offline while writing (no volumes mounted)."));
                return true;
            }
            Thread.Sleep(250);
        }
        // Volumes bleiben sichtbar: wieder online und auf Sperren ausweichen
        BringOnline();
        return false;
    }

    private void BringOnline()
    {
        if (!_offline) return;
        SetOffline(false);
        _offline = false;
        Native.DeviceIoControl(_handle, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
    }

    private bool SetOffline(bool offline)
    {
        // SET_DISK_ATTRIBUTES: Version@0 (=40), Persist@4 (0: nur bis zum Neustart), Attributes@8, AttributesMask@16 (1 = offline)
        byte* set = stackalloc byte[40];
        new Span<byte>(set, 40).Clear();
        *(int*)set = 40;
        *(ulong*)(set + 8) = offline ? 1UL : 0UL;
        *(ulong*)(set + 16) = 1;
        return Native.DeviceIoControl(_handle, Native.IOCTL_DISK_SET_DISK_ATTRIBUTES, set, 40, null, 0, out _, 0);
    }

    private void Ioctl(uint code, byte[] input, string what)
    {
        fixed (byte* p = input)
            if (!Native.DeviceIoControl(_handle, code, p, input.Length, null, 0, out _, 0))
                throw Native.Error(Name + ": " + what);
    }

    public void Complete(IRunLog? log)
    {
        Device.Flush();
        BringOnline();
        _locks.Dispose();
        Native.DeviceIoControl(_handle, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
    }

    public void Dispose()
    {
        // Auch nach einem Fehler nicht offline zurücklassen
        try { BringOnline(); } catch { }
        _locks.Dispose();
        Device.Dispose();
        _handle.Dispose();
    }
}

/// <summary>Echte Zielpartition auf einer Platte: geschrieben wird über das Plattengerät, das Volume der Partition ist gesperrt.</summary>
public sealed class PhysicalPartitionTarget : IRestorePartitionTarget
{
    private readonly SafeFileHandle _handle;
    private readonly VolumeLockSet _locks = new();
    private readonly DiskIdentity _identity;
    private readonly bool _force;

    private PhysicalPartitionTarget(SafeFileHandle handle, DiskIdentity identity, long offset, long length, bool force)
    {
        _handle = handle;
        _identity = identity;
        _force = force;
        Offset = offset;
        Length = length;
        Device = WindowsBlockDevice.FromHandle(handle, @"\\.\PhysicalDrive" + identity.Number, writable: true);
    }

    public string Name => $"{Device.Name} @ {Offset:N0}";

    public IBlockDevice Device { get; }

    public long Offset { get; }

    public long Length { get; }

    public static PhysicalPartitionTarget Open(DiskIdentity disk, long partitionOffset, long partitionLength, bool forceDismount = true)
    {
        var h = PhysicalDiskTarget.OpenDiskForWrite(disk);
        try
        {
            var layout = PhysicalDiskTarget.ReadLayout(h);
            if (layout == null || !layout.Partitions.Any(p => p.Offset == partitionOffset && p.Length == partitionLength))
                throw new RestoreRefusedException([new SafetyIssue("partition-missing", SafetySeverity.Blocker, L.T(
                    "Die Zielpartition gibt es auf der Platte nicht mehr. Es wurde nichts geschrieben.", "The target partition no longer exists on the disk. Nothing was written."))]);
            return new PhysicalPartitionTarget(h, disk, partitionOffset, partitionLength, forceDismount);
        }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    public void Prepare(IRunLog? log)
    {
        foreach (var v in DiskCatalog.ReadVolumesOnly())
            if (v.Extents.Any(e => e.Disk == _identity.Number && e.Offset < Offset + Length && Offset < e.Offset + e.Length))
                _locks.Lock(v.GuidPath, v.Display, _force, log);
    }

    public void Complete(IRunLog? log)
    {
        Device.Flush();
        _locks.Dispose();
        unsafe { Native.DeviceIoControl(_handle, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0); }
    }

    public void Dispose()
    {
        _locks.Dispose();
        Device.Dispose();
        _handle.Dispose();
    }
}

/// <summary>
/// Wiederherstellung im laufenden Windows bzw. in der Rettungsumgebung: frischer Katalog, Sicherheitsprüfung, Identitätsprüfung,
/// dann Schreiben. Das ist der Weg, den die App aufruft.
/// </summary>
public static class WindowsRestore
{
    /// <summary>Prüfen wie unmittelbar vor dem Schreiben (für die Anzeige in der Oberfläche).</summary>
    public static IReadOnlyList<SafetyIssue> Check(SnapshotManifestRef src, DiskIdentity target, long? targetPartitionOffset, bool keepIds,
        IEnumerable<string> repositoryPaths, DiskCatalogSnapshot? catalog = null)
    {
        catalog ??= DiskCatalog.Read();
        return RestoreSafety.Check(BuildRequest(src, target, targetPartitionOffset, keepIds, repositoryPaths, catalog, out _), catalog);
    }

    private static RestoreSafetyRequest BuildRequest(SnapshotManifestRef src, DiskIdentity target, long? targetPartitionOffset, bool keepIds,
        IEnumerable<string> repositoryPaths, DiskCatalogSnapshot catalog, out DiskInfo? disk)
    {
        disk = catalog.Disk(target.Number);
        // anderer Datenträger unter derselben Nummer: wie „nicht gefunden“ behandeln
        if (disk != null && (disk.Size != target.Size || disk.Model != target.Model || disk.Serial.Trim() != target.Serial.Trim())) disk = null;
        var repo = new HashSet<int>();
        foreach (var p in repositoryPaths) repo.UnionWith(DiskCatalog.DisksForPath(p, catalog));
        return new RestoreSafetyRequest
        {
            Image = src.Disk,
            Partition = src.Partition,
            TargetDisk = disk,
            TargetPartition = targetPartitionOffset is long o ? disk?.Partitions.FirstOrDefault(p => p.Offset == o) : null,
            KeepIds = keepIds,
            MbrExtended = src.Snapshot.Meta.ContainsKey(ImageMeta.ExtendedKey(src.Disk.Number)),
            RepositoryDisks = repo,
        };
    }

    /// <summary>Ganze Platte wiederherstellen. Wirft <see cref="RestoreRefusedException"/>, wenn eine Prüfung es verbietet.</summary>
    public static async Task<RestoreResult> RestoreDiskAsync(SnapshotManifestRef src, Repo.IChunkSource source, DiskIdentity target,
        RestoreOptions options, IEnumerable<string> repositoryPaths, IProgress<RunProgress>? progress = null, PauseGate? pause = null,
        IRunLog? log = null, CancellationToken ct = default)
    {
        var catalog = DiskCatalog.Read();
        var issues = RestoreSafety.Check(BuildRequest(src, target, null, !options.NewIds, repositoryPaths, catalog, out _), catalog);
        if (!RestoreSafety.IsAllowed(issues)) throw new RestoreRefusedException(issues);
        RestoreResult result;
        using (var t = PhysicalDiskTarget.Open(target, allowPartial: false, options.ForceDismount))
            result = await new ImageRestoreEngine(source, options).RestoreDiskAsync(src.Snapshot, src.Disk, t, progress, pause, log, ct).ConfigureAwait(false);
        if (options.NewIds && options.RepairBoot && result.Outcome == RunOutcome.Success)
            BootRepair.TryRepair(target.Number, src.Disk, log);
        return result;
    }

    /// <summary>Eine Partition in eine bestehende Partition (gleich groß oder größer) wiederherstellen.</summary>
    public static async Task<RestoreResult> RestorePartitionAsync(SnapshotManifestRef src, Repo.IChunkSource source, DiskIdentity target,
        long targetPartitionOffset, RestoreOptions options, IEnumerable<string> repositoryPaths, IProgress<RunProgress>? progress = null,
        PauseGate? pause = null, IRunLog? log = null, CancellationToken ct = default)
    {
        if (src.Partition == null) throw new ArgumentException("Partition fehlt", nameof(src));
        var catalog = DiskCatalog.Read();
        var req = BuildRequest(src, target, targetPartitionOffset, !options.NewIds, repositoryPaths, catalog, out var disk);
        var issues = RestoreSafety.Check(req, catalog);
        if (!RestoreSafety.IsAllowed(issues)) throw new RestoreRefusedException(issues);
        var tp = req.TargetPartition!;
        using var t = PhysicalPartitionTarget.Open(target, tp.Offset, tp.Length, options.ForceDismount);
        return await new ImageRestoreEngine(source, options).RestorePartitionAsync(src.Disk, src.Partition, t, progress, pause, log, ct).ConfigureAwait(false);
    }
}

/// <summary>Was wiederhergestellt wird: Sicherungsstand, Platte daraus und ggf. eine Partition davon.</summary>
public sealed record SnapshotManifestRef(Repo.SnapshotManifest Snapshot, Repo.DiskImage Disk, Repo.PartitionImage? Partition = null);

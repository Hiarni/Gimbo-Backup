using System.Runtime.InteropServices;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Imaging;

/// <summary>Öffnen prüft Nummer, Größe, Modell, Seriennummer und Datenträger-ID (Nummern ändern sich beim An- und Abstecken); erst dann wird gesperrt und geschrieben.</summary>
public sealed unsafe class PhysicalDiskTarget : IRestoreDiskTarget
{
    private readonly SafeFileHandle _handle;
    private readonly VolumeLockSet _locks = new();
    private DiskIdentity _identity;
    private readonly bool _force;
    private bool _prepared;
    private bool _completed;

    /// <summary>Für die Wiederherstellung aufgehobene Attribute (1 = offline, 2 = schreibgeschützt); nach einem Fehler wieder gesetzt.</summary>
    private ulong _clearedAttributes;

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
        if (e.Style == DiskStyle.Raw)
        {
            // leer gewählt: eine Platte mit Partitionen ist eine andere (baugleich, ohne eigene Seriennummer)
            if (layout != null && layout.Style != DiskStyle.Raw) return "hat Partitionen, erwartet war eine leere Platte";
        }
        else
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
        _clearedAttributes = ClearReadOnlyOffline(_handle, Name, log);
        // Gleiche ID wie eine andere Platte (Klon): Windows vergibt beim Online-Schalten eine neue. Das Handle zeigt weiter auf dieselbe, beim Öffnen geprüfte Platte.
        if ((_clearedAttributes & 1) != 0) _identity = WithNewId(_identity, ReadLayout(_handle));
        _locks.LockDisk(_identity.Number, _force, log);
        _prepared = true;
    }

    /// <summary>Übernimmt die Datenträger-ID aus der eben gelesenen Tabelle; der Partitionsstil muss derselbe sein, sonst bleibt die alte (und die Prüfung lehnt ab).</summary>
    internal static DiskIdentity WithNewId(DiskIdentity id, DiskLayout? now) =>
        now != null && now.Style == id.Style ? id with { DiskId = now.DiskId, Signature = now.Signature } : id;

    /// <summary>Hebt „offline“ und „schreibgeschützt“ nur für diese Sitzung auf; liefert die aufgehobenen Attribute für <see cref="RestoreAttributes"/> nach einem Fehler.</summary>
    internal static ulong ClearReadOnlyOffline(SafeFileHandle h, string name, IRunLog? log)
    {
        // GET_DISK_ATTRIBUTES: Version@0, Reserved@4, Attributes@8
        byte* attr = stackalloc byte[16];
        if (!Native.DeviceIoControl(h, Native.IOCTL_DISK_GET_DISK_ATTRIBUTES, null, 0, attr, 16, out _, 0)) return 0;
        ulong a = *(ulong*)(attr + 8) & 3;
        if (a == 0) return 0;
        if (!SetAttributes(h, 0, a))
            throw Native.Error(L.T($"{name}: Schreibschutz/Offline lässt sich nicht aufheben", $"{name}: cannot clear read-only/offline"));
        log.Info(L.T($"{name}: Schreibschutz/Offline für die Wiederherstellung aufgehoben.", $"{name}: read-only/offline cleared for the restore."));
        Native.DeviceIoControl(h, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
        Thread.Sleep(500);
        return a;
    }

    /// <summary>Setzt vorher aufgehobene Attribute wieder (nach einem Fehler: die Platte bleibt, wie sie war).</summary>
    internal static void RestoreAttributes(SafeFileHandle h, ulong attributes)
    {
        if (attributes == 0 || h.IsClosed) return;
        if (SetAttributes(h, attributes, attributes))
            Native.DeviceIoControl(h, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
    }

    private static bool SetAttributes(SafeFileHandle h, ulong attributes, ulong mask)
    {
        // SET_DISK_ATTRIBUTES: Version@0 (=40), Persist@4 (0: nur bis zum Neustart), Attributes@8, AttributesMask@16
        byte* set = stackalloc byte[40];
        new Span<byte>(set, 40).Clear();
        *(int*)set = 40;
        *(ulong*)(set + 8) = attributes;
        *(ulong*)(set + 16) = mask;
        return Native.DeviceIoControl(h, Native.IOCTL_DISK_SET_DISK_ATTRIBUTES, set, 40, null, 0, out _, 0);
    }

    public void ApplyLayout(DiskLayout layout, IRunLog? log)
    {
        if (!_prepared) throw new InvalidOperationException("ApplyLayout vor Prepare");
        // Identität noch einmal direkt vor dem ersten verändernden Zugriff
        string? why = VerifyIdentity(_handle, _identity);
        if (why != null)
            throw new RestoreRefusedException([new SafetyIssue("target-changed", SafetySeverity.Blocker, L.T(
                $"{Name} ist nicht mehr die gewählte Platte ({why}). Es wurde nichts geschrieben.", $"{Name} is no longer the selected disk ({why}). Nothing was written."))]);

        var create = DiskStructs.BuildCreateDisk(layout.Style, layout.DiskId, layout.Signature, layout.GptMaxPartitions);
        Ioctl(Native.IOCTL_DISK_CREATE_DISK, create, "IOCTL_DISK_CREATE_DISK");
        // Ab hier ist die alte Partitionstabelle weg: Fehler dürfen nicht mehr „nichts geschrieben“ melden
        try { ApplyAfterCreate(layout, log); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new IOException(L.T(
                $"{ex.Message} Die alte Partitionstabelle von {Name} ist bereits entfernt; die Platte muss erneut wiederhergestellt oder neu initialisiert werden.",
                $"{ex.Message} The old partition table of {Name} has already been removed; the disk needs to be restored again or initialised."), ex);
        }
    }

    private void ApplyAfterCreate(DiskLayout layout, IRunLog? log)
    {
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
            throw new IOException(L.T($"{Name}: Die Partitionstabelle wurde nicht wie gewünscht übernommen ({diff}).",
                                      $"{Name}: The partition table was not applied as requested ({diff})."));

        // Hängt Windows neue Volumes ein, schreibt es mitten in die Wiederherstellung: darum beim Schreiben und Prüfen offline (nur diese Sitzung), Rohzugriffe gehen weiter.
        if (!TakeOffline(log))
        {
            // Offline nicht möglich: Volumes sperren, auch solche, die Windows danach noch einmal neu anlegt
            for (int i = 0; i < 12; i++)
            {
                Thread.Sleep(250);
                _locks.LockDisk(_identity.Number, true, log, beforeWrite: false);
            }
        }
        // Alte Startsektoren löschen: nach einem Abbruch hängt Windows kein halb altes, halb neues Dateisystem ein (die eigenen kommen zuletzt).
        RestoreRegions.ClearStarts(Device, layout.Partitions.Select(p => (p.Offset, p.Length)));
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
        _completed = true;
    }

    public void Dispose()
    {
        // Auch nach einem Fehler nicht offline zurücklassen (das vorübergehende Offline beim Schreiben)
        try { BringOnline(); } catch { }
        _locks.Dispose();
        // Fehlgeschlagen: vorher aufgehobenen Schreibschutz bzw. Offline-Zustand wieder setzen
        if (!_completed)
        {
            try { RestoreAttributes(_handle, _clearedAttributes); } catch { }
        }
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
    private bool _completed;
    private ulong _clearedAttributes;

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
        // Offline oder schreibgeschützt markiert: für diese Sitzung aufheben wie bei der ganzen Platte
        _clearedAttributes = PhysicalDiskTarget.ClearReadOnlyOffline(_handle, Device.Name, log);
        // War die Platte offline, tauchen ihre Volumes erst jetzt nach und nach auf: mehrmals nachsehen und sperren
        int rounds = (_clearedAttributes & 1) != 0 ? 12 : 1;
        for (int i = 0; i < rounds; i++)
        {
            if (i > 0) Thread.Sleep(250);
            LockOverlapping(log);
        }
    }

    private void LockOverlapping(IRunLog? log)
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
        _completed = true;
    }

    public void Dispose()
    {
        _locks.Dispose();
        if (!_completed)
        {
            try { PhysicalDiskTarget.RestoreAttributes(_handle, _clearedAttributes); } catch { }
        }
        Device.Dispose();
        _handle.Dispose();
    }
}

public static class RestoreRegions
{
    /// <summary>So viel wird am Anfang jeder Zielpartition genullt (Startsektor und frühe Kopfdaten des Dateisystems).</summary>
    public const int ClearBytes = 64 * 1024;

    /// <summary>Nullt vor dem Schreiben den Anfang jeder Partition, damit nach einem Abbruch kein alter Startsektor ein Gemisch einhängen lässt.</summary>
    public static void ClearStarts(IBlockDevice device, IEnumerable<(long Offset, long Length)> partitions)
    {
        int sec = Math.Max(512, device.SectorSize);
        using var zero = new AlignedBuffer(ClearBytes);
        zero.Span.Clear();
        foreach (var (offset, length) in partitions)
        {
            if (offset < 0 || offset % sec != 0) continue;
            long n = Math.Min(ClearBytes, Math.Min(length, device.Length - offset));
            n -= n % sec;
            if (n <= 0) continue;
            device.Write(offset, zero.Span[..(int)n]);
        }
        device.Flush();
    }
}

/// <summary>Weg der App: frischer Katalog, Sicherheits- und Identitätsprüfung, dann Schreiben.</summary>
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
        // anderer Datenträger unter derselben Nummer (oder umnummeriert): wie „nicht gefunden“ behandeln
        if (disk != null && !target.Describes(disk)) disk = null;
        var paths = repositoryPaths.ToList();
        var repoExtents = paths.SelectMany(p => DiskCatalog.ExtentsForPath(p, catalog)).ToList();
        var programExtents = ProgramPaths().SelectMany(p => DiskCatalog.ExtentsForPath(p, catalog)).ToList();
        var part = targetPartitionOffset is long o ? disk?.Partitions.FirstOrDefault(p => p.Offset == o) : null;
        return new RestoreSafetyRequest
        {
            Image = src.Disk,
            Partition = src.Partition,
            TargetDisk = disk,
            TargetPartition = part,
            TargetBitLocker = part != null && Rescue.RescueBootEntry.IsBitLocker(disk!.Number, part.Offset),
            RepositoryPlacementUnknown = paths.Any(p => DiskCatalog.PlacementUnknown(p, catalog)),
            KeepIds = keepIds,
            MbrExtended = src.Snapshot.Meta.ContainsKey(ImageMeta.ExtendedKey(src.Disk.Number)),
            Uefi = Rescue.StoreFinder.IsRescueEnvironment() ? Rescue.SystemTools.IsUefi() : null,
            RepositoryDisks = repoExtents.Select(e => e.Disk).ToHashSet(),
            RepositoryExtents = repoExtents,
            ProgramExtents = programExtents,
        };
    }

    /// <summary>Orte, die Gimbo Backup gerade braucht (Programm, Einstellungen, Arbeitsordner): zwangsweises Aushängen träfe sonst das laufende Programm.</summary>
    public static IReadOnlyList<string> ProgramPaths()
    {
        var list = new List<string>();
        void Add(string? p)
        {
            if (!string.IsNullOrWhiteSpace(p) && !list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p);
        }
        try { Add(Path.GetDirectoryName(Environment.ProcessPath)); } catch { }
        try { Add(AppContext.BaseDirectory); } catch { }
        // Aufgaben, Einstellungen, Arbeitsordner und Aufträge aller Konten
        try { Add(Jobs.JobStore.Folder); } catch { }
        return list;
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
            result = BootRepair.Apply(result, BootRepair.TryRepair(target.Number, src.Disk, log));
        // ohne Abbruch: ab hier ist alles geschrieben, und bis zum Leeren stehen dort Dateien mit falschem Inhalt
        return ImageFolderFiles.CleanUp(result, target.Number, src.Disk.Partitions.Select(p => (p, p.Offset)).ToList(), progress, log);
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
        RestoreResult result;
        using (var t = PhysicalPartitionTarget.Open(target, tp.Offset, tp.Length, options.ForceDismount))
            result = await new ImageRestoreEngine(source, options).RestorePartitionAsync(src.Disk, src.Partition, t, progress, pause, log, ct).ConfigureAwait(false);
        result = ImageFolderFiles.CleanUp(result, target.Number, [(src.Partition, tp.Offset)], progress, log);
        return req.TargetBitLocker && result.Outcome == RunOutcome.Success
            ? result.WithWarning(L.T(" · Das Laufwerk war mit BitLocker verschlüsselt und ist jetzt unverschlüsselt. Zeigt Windows es als „nicht formatiert“ an: nicht formatieren, sondern den PC neu starten.",
                                     " · The drive was encrypted with BitLocker and is now unencrypted. If Windows shows it as “not formatted”, do not format it, restart the PC."))
            : result;
    }
}

/// <summary>Was wiederhergestellt wird: Sicherungsstand, Platte daraus und ggf. eine Partition davon.</summary>
public sealed record SnapshotManifestRef(Repo.SnapshotManifest Snapshot, Repo.DiskImage Disk, Repo.PartitionImage? Partition = null);

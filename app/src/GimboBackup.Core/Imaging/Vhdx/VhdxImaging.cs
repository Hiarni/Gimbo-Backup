using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging.Vhdx;

/// <summary>Eine schreibgeschützt eingebundene VHDX (zum Stöbern im Explorer). Dispose trennt sie wieder.</summary>
public sealed class MountedVhdx : IDisposable
{
    private readonly VirtualDisk _disk;

    internal MountedVhdx(VirtualDisk disk, List<VolumeInfo> volumes)
    {
        _disk = disk;
        Volumes = volumes;
    }

    public string FilePath => _disk.FilePath;

    /// <summary>Volumes der eingebundenen Platte (mit den von Windows vergebenen Laufwerksbuchstaben).</summary>
    public List<VolumeInfo> Volumes { get; }

    /// <summary>Laufwerke („X:\“), das der Partition an <paramref name="partitionOffset"/> zuerst.</summary>
    public IReadOnlyList<string> RootsFor(long? partitionOffset) => VhdxImaging.OrderRoots(Volumes, partitionOffset);

    public void Dispose() => _disk.Dispose();
}

/// <summary>Gesicherte Platte in eine neue VHDX wiederherstellen (neue IDs, damit sie neben dem Original eingebunden werden kann) und VHDX schreibgeschützt einbinden.</summary>
public static class VhdxImaging
{
    /// <summary>Ungefährer Platz der VHDX: jeder gespeicherte Block auf ganze VHDX-Blöcke gerundet, dazu Verwaltung und Partitionstabelle.</summary>
    public static long SpaceNeeded(DiskImage d)
    {
        long vb = VirtualDisk.BlockBytes;
        // shortcut: nimmt an, dass Partitionen auf 1 MiB ausgerichtet sind (sonst bis doppelt so viel), bei Fehlschlägen wegen Platz genauer rechnen
        return d.Partitions.Sum(p => Math.Max(p.UsedBytes, p.BlockCount * ((p.BlockSize + vb - 1) / vb * vb))) + 64L * vb;
    }

    /// <summary>Passt eine VHDX von etwa <paramref name="need"/> Bytes in den Ordner (auch \\nas\freigabe\…)? null = ja, sonst der Grund.</summary>
    /// <param name="leftover">Größe einer liegengebliebenen Zwischendatei, die vor dem Schreiben gelöscht wird: ihr Platz zählt als frei.</param>
    public static unsafe string? TargetProblem(string folder, long need, long leftover = 0)
    {
        // UNC-Pfade brauchen den abschließenden Backslash, sonst scheitert die Abfrage und der Platz bliebe ungeprüft
        string dir = Path.EndsInDirectorySeparator(folder) ? folder : folder + "\\";
        long free = Native.GetDiskFreeSpaceEx(dir, out ulong f, out _, out _) ? (long)f + leftover : -1;
        string fs = "";
        char* name = stackalloc char[64];
        if (Native.VolumeRootForPath(folder) is { } root && Native.GetVolumeInformation(root, null, 0, out _, out _, out _, name, 64)) fs = new string(name);
        return TargetRefusal(fs, need, free);
    }

    /// <summary>Entscheidung zu <see cref="TargetProblem"/>; free &lt; 0 = unbekannt.</summary>
    internal static string? TargetRefusal(string fileSystem, long need, long free)
    {
        // FAT/FAT32 (nicht exFAT): Dateien höchstens 4 GiB − 1
        if (fileSystem.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) && need >= 4L << 30)
            return L.T($"Das Ziel ist mit {fileSystem} formatiert, dort darf eine Datei höchstens 4 GB groß sein. Die VHDX braucht etwa {Fmt.Bytes(need)}.",
                       $"The target is formatted with {fileSystem}, where a file can be at most 4 GB. The VHDX needs about {Fmt.Bytes(need)}.");
        if (free >= 0 && free < need)
            return L.T($"Zu wenig Platz: nötig etwa {Fmt.Bytes(need)}, frei {Fmt.Bytes(free)}.", $"Not enough space: about {Fmt.Bytes(need)} needed, {Fmt.Bytes(free)} free.");
        return null;
    }

    /// <summary>Zwischenname, unter dem eine VHDX entsteht: endet Gimbo mittendrin, liegt keine halbe unter dem fertigen Namen.</summary>
    public static string PartialPath(string target) => Path.ChangeExtension(target, ".partial.vhdx");

    /// <summary>Stellt in eine neue, dynamische VHDX wieder her; Teil-Abbilder liegen an ihren Original-Offsets. Bei einem Fehler wird die halbe Datei gelöscht.</summary>
    public static async Task<RestoreResult> RestoreToNewVhdxAsync(string vhdxPath, SnapshotManifestRef src, IChunkSource source, RestoreOptions options,
        IProgress<RunProgress>? progress = null, PauseGate? pause = null, IRunLog? log = null, CancellationToken ct = default)
    {
        var img = src.Disk;
        long size = Math.Max(img.Size, RestoreLayout.RequiredSize(img));
        bool ok = false;
        var vd = VirtualDisk.Create(vhdxPath, size, img.SectorSize, Math.Max(4096, img.SectorSize));
        try
        {
            vd.Attach(readOnly: false, assignLetters: false);
            int n = vd.DiskNumber;
            if (n < 0) throw new IOException(L.T("Gerätepfad der VHDX unbekannt.", "Device path of the VHDX unknown."));
            log.Info(L.T($"VHDX angelegt und als Platte {n} eingebunden: {vhdxPath}", $"VHDX created and attached as disk {n}: {vhdxPath}"));

            // Warten, bis Windows die neue Platte zeigt; doppelt absichern: virtuelle Platte mit genau dieser Größe
            DiskInfo? disk = null;
            DiskCatalogSnapshot? catalog = null;
            for (int i = 0; i < 40 && disk == null; i++)
            {
                catalog = DiskCatalog.Read();
                disk = catalog.Disk(n);
                if (disk == null) await Task.Delay(250, ct).ConfigureAwait(false);
            }
            if (disk == null || catalog == null) throw new IOException(L.T($"Platte {n} der VHDX erscheint nicht.", $"Disk {n} of the VHDX does not appear."));
            if (!disk.IsVirtual || disk.Partitions.Count > 0)
                throw new RestoreRefusedException([new SafetyIssue("target-changed", SafetySeverity.Blocker, L.T(
                    $"Platte {n} ist nicht die eben angelegte, leere VHDX. Es wurde nichts geschrieben.", $"Disk {n} is not the freshly created, empty VHDX. Nothing was written."))]);

            var issues = RestoreSafety.Check(new RestoreSafetyRequest
            {
                Image = img,
                TargetDisk = disk,
                TargetIsNewVhdx = true,
                KeepIds = !options.NewIds,
                MbrExtended = src.Snapshot.Meta.ContainsKey(ImageMeta.ExtendedKey(img.Number)),
            }, catalog);
            if (!RestoreSafety.IsAllowed(issues)) throw new RestoreRefusedException(issues);

            RestoreResult result;
            using (var t = PhysicalDiskTarget.Open(disk.Identity, allowPartial: true, options.ForceDismount))
                result = await new ImageRestoreEngine(source, options).RestoreDiskAsync(src.Snapshot, img, t, progress, pause, log, ct).ConfigureAwait(false);
            if (options.NewIds && options.RepairBoot && result.Outcome == RunOutcome.Success)
                result = BootRepair.Apply(result, BootRepair.TryRepair(n, img, log), vhdx: true);
            result = ImageFolderFiles.CleanUp(result, n, img.Partitions.Select(p => (p, p.Offset)).ToList(), progress, log, ct);
            ok = result.Outcome != RunOutcome.Failed;
            return result;
        }
        finally
        {
            vd.Dispose();
            if (!ok)
            {
                try { File.Delete(vhdxPath); }
                catch
                {
                    // bleibt liegen; der Aufrufer sieht den Fehler
                }
            }
        }
    }

    /// <summary>Laufwerke einer eingebundenen VHDX, das der gesuchten Partition zuerst (Offsets wie im Original, da nicht verkleinert); ohne Treffer wie gefunden.</summary>
    public static IReadOnlyList<string> OrderRoots(IEnumerable<VolumeInfo> volumes, long? partitionOffset) =>
        volumes.Where(v => v.Letter != null)
            .OrderBy(v => partitionOffset is long o && v.Extents.Any(e => e.Offset == o) ? 0 : 1)
            .Select(v => v.Letter + "\\")
            .ToList();

    /// <summary>Haben alle Datenvolumes (null = alle) einen Buchstaben? EFI und Wiederherstellung bekommen nie einen; auf sie zu warten kostete jedes Mal 10 s.</summary>
    internal static bool VolumesReady(IReadOnlyList<VolumeInfo> volumes, IReadOnlySet<long>? dataOffsets) =>
        volumes.Count > 0 && volumes.All(v => v.MountPoints.Count > 0 || v.FileSystem.Length == 0
                                              || (dataOffsets != null && !v.Extents.Any(e => dataOffsets.Contains(e.Offset))));

    /// <summary>Bindet eine VHDX schreibgeschützt ein; Windows vergibt Laufwerksbuchstaben. Wartet bis zu 10 s auf die Volumes.</summary>
    public static async Task<MountedVhdx> MountReadOnlyAsync(string vhdxPath, IRunLog? log = null, CancellationToken ct = default)
    {
        var vd = VirtualDisk.Open(vhdxPath, readOnly: true);
        try
        {
            vd.Attach(readOnly: true, assignLetters: true);
            int n = vd.DiskNumber;
            var disk = DiskCatalog.Read().Disk(n);
            var dataOffsets = disk is { LayoutKnown: true } ? disk.Partitions.Where(p => p.Role == PartitionRole.Basic).Select(p => p.Offset).ToHashSet() : null;
            var volumes = new List<VolumeInfo>();
            for (int i = 0; i < 40; i++)
            {
                volumes = DiskCatalog.ReadVolumesOnly().Where(v => v.Extents.Any(e => e.Disk == n)).ToList();
                if (VolumesReady(volumes, dataOffsets)) break;
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
            log.Info(L.T($"{vhdxPath} eingebunden: {string.Join(", ", volumes.Select(v => v.Display))}",
                         $"{vhdxPath} mounted: {string.Join(", ", volumes.Select(v => v.Display))}"));
            return new MountedVhdx(vd, volumes);
        }
        catch
        {
            vd.Dispose();
            throw;
        }
    }
}

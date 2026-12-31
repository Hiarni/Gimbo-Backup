using GimboBackup.Core.Imaging;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Disks.Vss;

/// <summary>Quellen im laufenden Windows: NTFS/ReFS-Datenvolumes aus Schattenkopien (deren Bitmap!), alles andere direkt; Auslagerungs-, Ruhezustands- und swapfile werden in der Kopie gesucht, fehlen sie dort, stimmt die Bitmap schon.</summary>
public sealed class ShadowImageSourceProvider(string workDir) : DirectImageSourceProvider
{
    private static readonly string[] PageFiles = ["pagefile.sys", "hiberfil.sys", "swapfile.sys"];

    private ShadowCopySet? _set;

    /// <summary>Abbruch des Laufs, auch für das Durchsuchen ausgelassener Ordner in <see cref="Open"/>.</summary>
    private CancellationToken _ct;

    public override async Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct)
    {
        _ct = ct;
        ShadowCopySet.CleanupStale(workDir, log);
        var volumes = plan.ShadowVolumes.ToList();
        if (volumes.Count > 0) _set = await ShadowCopySet.CreateAsync(volumes, workDir, log, ct).ConfigureAwait(false);
    }

    public override PartitionSource Open(PlannedPartition p, ImageBackupOptions options, IRunLog? log)
    {
        if (p.Method != ReadMethod.ShadowCopy || p.Partition.Volume == null)
        {
            var direct = base.Open(p, options, log);
            if (FoldersOf(p, options) is { Count: > 0 })
                direct.Warnings.Add(L.T($"{p.Display}: Ordner auslassen geht hier nicht (nur NTFS, keine USB-Sticks und Speicherkarten), es wird alles gesichert.",
                                        $"{p.Display}: skipping folders is not possible here (NTFS only, no USB sticks or memory cards), everything is backed up."));
            return direct;
        }
        var shadow = _set?.For(p.Partition.Volume.GuidPath)
            ?? throw new InvalidOperationException(L.T($"{p.Display}: keine Schattenkopie vorhanden.", $"{p.Display}: no shadow copy available."));
        var dev = WindowsBlockDevice.OpenRead(shadow.DeviceObject, p.Disk.SectorSize);
        var src = new PartitionSource(dev, 0, p.Partition.Length, null);
        src.Owned.Add(dev);
        try
        {
            OpenTail(p, src);
            if (dev.Length != p.Partition.Length)
                src.Notes.Add(L.T($"{p.Display}: Schattenkopie {dev.Length:N0} Bytes, Partition {p.Partition.Length:N0} Bytes; der Rest kommt vom Volume bzw. von der Platte.",
                                  $"{p.Display}: shadow copy {dev.Length:N0} bytes, partition {p.Partition.Length:N0} bytes; the rest is read from the volume or the disk."));
            WindowsVolumeAllocation alloc;
            try
            {
                alloc = WindowsVolumeAllocation.Open(shadow.DeviceObject);
            }
            catch (Exception ex)
            {
                src.Notes.Add(L.T($"{p.Display}: Belegung der Schattenkopie nicht lesbar ({ex.Message}), es wird jeder Sektor gesichert.",
                                  $"{p.Display}: shadow copy allocation not readable ({ex.Message}), every sector is backed up."));
                return src;
            }
            src.Owned.Add(alloc);
            src.Allocation = alloc;
            if (options.SkipPageFiles) ExcludePageFiles(p, shadow, alloc, src);
            ExcludeShadowStorage(p, shadow, alloc, src);
            ExcludeFolders(p, options, shadow.DeviceObject, alloc.ClusterSize, src, _ct);
            return src;
        }
        catch
        {
            src.Dispose();
            throw;
        }
    }

    /// <summary>Was hinter dem Dateisystem liegt (Sicherungs-Bootsektor), kommt vom eingehängten Volume, weil es wie die Schattenkopie entschlüsselt liefert (bei BitLocker stünde auf der Platte Geheimtext); nur wenn nicht lesbar oder zu kurz, von der Platte.</summary>
    private void OpenTail(PlannedPartition p, PartitionSource src)
    {
        string? why;
        try
        {
            var vol = WindowsBlockDevice.OpenRead(Native.VolumeDevicePath(p.Partition.Volume!.GuidPath), p.Disk.SectorSize);
            if (vol.Length >= p.Partition.Length)
            {
                src.Owned.Add(vol);
                src.TailDevice = vol;
                src.TailDeviceOffset = 0;
                return;
            }
            why = L.T($"Volume {vol.Length:N0} Bytes, Partition {p.Partition.Length:N0} Bytes", $"volume {vol.Length:N0} bytes, partition {p.Partition.Length:N0} bytes");
            vol.Dispose();
        }
        catch (Exception ex)
        {
            why = ex.Message;
        }
        src.TailDevice = DiskDevice(p.Disk);
        src.TailDeviceOffset = p.Partition.Offset;
        src.Notes.Add(L.T($"{p.Display}: Rest hinter dem Dateisystem kommt von der Platte ({why}).",
                          $"{p.Display}: the rest behind the file system comes from the disk ({why})."));
    }

    private static void ExcludePageFiles(PlannedPartition p, ShadowCopy shadow, WindowsVolumeAllocation alloc, PartitionSource src)
    {
        foreach (var name in PageFiles)
        {
            List<ClusterRange>? ext;
            try { ext = FileExtents.Query(shadow.DeviceObject + "\\" + name); }
            catch (Exception ex)
            {
                src.Notes.Add(L.T($"{p.Display}: {name} nicht abfragbar ({ex.Message}), wird mitgesichert.", $"{p.Display}: {name} could not be queried ({ex.Message}), it is backed up as well."));
                continue;
            }
            if (ext == null || ext.Count == 0) continue;
            long clusters = ext.Sum(e => e.Count);
            Exclude(src, alloc, ext);
            src.Notes.Add(L.T($"{p.Display}: {name} ausgelassen ({Fmt.Bytes(clusters * alloc.ClusterSize)}).",
                              $"{p.Display}: {name} skipped ({Fmt.Bytes(clusters * alloc.ClusterSize)})."));
        }
    }

    /// <summary>Datei auslassen. Ihr erster Block wird trotzdem (genullt) gesichert: sonst stünde nach dem Wiederherstellen dort, was vorher auf der Platte lag (alter Ruhezustand, alter Katalog der Schattenkopien).</summary>
    internal static void Exclude(PartitionSource src, IVolumeAllocation alloc, List<ClusterRange> extents)
    {
        src.Excluded.AddRange(extents);
        src.ForcedOffsets.Add(alloc.DataOffset + extents[0].Start * alloc.ClusterSize);
    }

    /// <summary>Speicherbereich der Schattenkopien („System Volume Information\…{3808876b-c176-4e48-b7ae-04046e6cc752}“) enthält die Wiederherstellungspunkte und „Vorherige Versionen“: weggelassen spart Platz, nach dem Wiederherstellen gibt es sie nicht mehr.</summary>
    private static void ExcludeShadowStorage(PlannedPartition p, ShadowCopy shadow, WindowsVolumeAllocation alloc, PartitionSource src)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(shadow.DeviceObject + "\\System Volume Information\\", "*{3808876b-c176-4e48-b7ae-04046e6cc752}").ToList(); }
        catch (DirectoryNotFoundException) { return; }
        catch (Exception ex)
        {
            // nur Platz sparen: geht es nicht, wird der Bereich mitgesichert, die Sicherung läuft weiter
            src.Notes.Add(L.T($"{p.Display}: Speicher der Schattenkopien nicht abfragbar ({ex.Message}), wird mitgesichert.", $"{p.Display}: shadow copy storage could not be queried ({ex.Message}), it is backed up as well."));
            return;
        }
        long clusters = 0;
        foreach (var f in files)
        {
            try
            {
                if (FileExtents.Query(f) is { Count: > 0 } ext)
                {
                    Exclude(src, alloc, ext);
                    clusters += ext.Sum(e => e.Count);
                }
            }
            catch (Exception ex)
            {
                // FileExtents wirft auch Win32Exception (keine IOException): weglassen geht dann nicht, mitsichern
                src.Notes.Add(L.T($"{p.Display}: {Path.GetFileName(f)} nicht abfragbar ({ex.Message}), wird mitgesichert.", $"{p.Display}: {Path.GetFileName(f)} could not be queried ({ex.Message}), it is backed up as well."));
            }
        }
        if (clusters > 0)
            src.Notes.Add(L.T($"{p.Display}: Wiederherstellungspunkte und „Vorherige Versionen“ ausgelassen ({Fmt.Bytes(clusters * alloc.ClusterSize)}), nach dem Wiederherstellen gibt es sie nicht mehr.",
                              $"{p.Display}: restore points and “Previous Versions” skipped ({Fmt.Bytes(clusters * alloc.ClusterSize)}), they are gone after a restore."));
    }

    private static List<string>? FoldersOf(PlannedPartition p, ImageBackupOptions options) =>
        p.Partition.Volume is { } v && options.SkipFolders.TryGetValue(v.GuidPath, out var list) ? list : null;

    /// <summary>Gewählte Ordner auslassen: ihre Dateien gelten als frei, die Einträge löscht <see cref="ImageFolderFiles.CleanUp"/> nach dem Zurückschreiben.</summary>
    internal static void ExcludeFolders(PlannedPartition p, ImageBackupOptions options, string root, int clusterSize, PartitionSource src, CancellationToken ct = default)
    {
        foreach (var folder in FoldersOf(p, options) ?? [])
        {
            string name = (p.Partition.Volume!.Letter ?? p.Partition.Volume.Label) + "\\" + folder;
            // ReFS kann sich Cluster zwischen Dateien teilen (Blockklone): dort fehlte sonst Inhalt außerhalb des Ordners
            if (!p.Partition.Volume.FileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            {
                src.Warnings.Add(L.T($"{name} wird mitgesichert: Ordner auslassen geht nur auf NTFS-Laufwerken.", $"{name} is backed up as well: skipping folders only works on NTFS drives."));
                continue;
            }
            if (ImageFolderFiles.Unusable(root, folder) is int error)
            {
                if (error is Native.ERROR_FILE_NOT_FOUND or Native.ERROR_PATH_NOT_FOUND)
                    src.Notes.Add(L.T($"{name} gibt es nicht (mehr), ausgelassen wird dafür nichts.", $"{name} does not exist (any more), nothing is skipped for it."));
                else
                    src.Warnings.Add(L.T($"{name} wird mitgesichert: Der Ordner ist eine Verknüpfung oder nicht lesbar (Fehler {error}).", $"{name} is backed up as well: the folder is a link or not readable (error {error})."));
                continue;
            }
            var found = ImageFolderFiles.Find(root, folder, ct);
            if (found.Cloud)
            {
                src.Warnings.Add(ImageFolders.Problem(name, ImageFolders.Verdict.Cloud) + L.T(" Er wird mitgesichert.", " It is backed up."));
                continue;
            }
            long bytes = found.Extents.Sum(e => e.Count) * clusterSize;
            src.Excluded.AddRange(found.Extents);
            src.SkippedFolders.Add(new SkippedFolder { Path = folder, Bytes = bytes });
            src.Notes.Add(L.T($"{name} ausgelassen: {found.Files:N0} Dateien, {Fmt.Bytes(bytes)}.", $"{name} skipped: {found.Files:N0} files, {Fmt.Bytes(bytes)}.")
                + (found.Linked > 0 ? L.T($" {found.Linked:N0} Dateien mit weiteren Namen (feste Verknüpfungen) bleiben im Abbild.", $" {found.Linked:N0} files with further names (hard links) stay in the image.") : "")
                + (found.Unknown > 0 ? L.T($" {found.Unknown:N0} Einträge waren nicht abfragbar und bleiben im Abbild.", $" {found.Unknown:N0} entries could not be queried and stay in the image.") : ""));
        }
    }

    protected override void Dispose(bool disposing)
    {
        _set?.Dispose();
        _set = null;
        base.Dispose(disposing);
    }
}

/// <summary>Sicherung im laufenden Windows in einem Aufruf: Katalog, Plan, Schattenkopien, Sicherung, Aufräumen.</summary>
public static class LiveImageBackup
{
    /// <summary>workDir: Arbeitsordner für die Merkdatei der Schattenkopien; fehlende Quellen ergeben „Warnung“, gar nichts zu sichern wirft.</summary>
    public static async Task<ImageBackupResult> RunAsync(ImageSettings settings, IChunkSink sink, string workDir, ImageBackupOptions? options = null,
        IProgress<RunProgress>? progress = null, PauseGate? pause = null, IRunLog? log = null, CancellationToken ct = default,
        DiskCatalogSnapshot? catalog = null)
    {
        options ??= new ImageBackupOptions();
        options.SkipPageFiles = settings.SkipPageFiles;
        progress?.Report(new RunProgress(RunPhase.Prepare, 0, 0));
        catalog ??= DiskCatalog.Read();
        var plan = ImagePlanner.Plan(settings, catalog);
        foreach (var note in plan.Notes) log.Info(note);
        var cloud = ImageFolders.CloudRoots();
        // seit dem Wählen dazugekommen: ein Cloud-Ordner im ausgelassenen Ordner
        foreach (var f in settings.SkipFolders.Where(f => ImageFolders.TouchesCloud(f.Path, cloud)))
            plan.Problems.Add(ImageFolders.Problem(f.Path, ImageFolders.Verdict.Cloud) + L.T(" Er wird mitgesichert.", " It is backed up."));
        options.SkipFolders = ImageFolders.Resolve(settings.SkipFolders.Where(f => !ImageFolders.TouchesCloud(f.Path, cloud)), catalog.Volumes, plan.Problems, byLetter: settings.Sources.Any(s => s.Kind != ImageSourceKind.Volume));
        foreach (var problem in plan.Problems) log.Warn(problem);
        if (plan.IsEmpty)
            throw new InvalidOperationException(plan.Problems.Count > 0 ? string.Join(Environment.NewLine, plan.Problems) : L.T("Nichts zu sichern.", "Nothing to back up."));
        using var provider = new ShadowImageSourceProvider(workDir);
        var result = await new ImageBackupEngine(sink, provider, options).RunAsync(plan, progress, pause, log, ct).ConfigureAwait(false);
        if (plan.Problems.Count == 0 || result.Outcome != RunOutcome.Success) return result;
        return new ImageBackupResult
        {
            Manifest = result.Manifest,
            Outcome = RunOutcome.Warning,
            BytesRead = result.BytesRead,
            UnreadableRanges = result.UnreadableRanges,
            UnreadableBytes = result.UnreadableBytes,
            Duration = result.Duration,
            Summary = result.Summary + " · " + string.Join(" · ", plan.Problems),
        };
    }
}

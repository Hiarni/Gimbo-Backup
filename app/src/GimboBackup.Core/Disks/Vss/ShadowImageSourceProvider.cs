using GimboBackup.Core.Imaging;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Disks.Vss;

/// <summary>
/// Quellen im laufenden Windows: NTFS/ReFS-Datenvolumes aus Schattenkopien (Bitmap der Schattenkopie!), alles andere direkt
/// von der Platte. Auslagerungs-, Ruhezustands- und swapfile werden in der Schattenkopie gesucht; fehlen sie dort (VSS lässt
/// sie in „ClientAccessible“-Kopien je nach Version weg), stimmt die Bitmap schon.
/// </summary>
public sealed class ShadowImageSourceProvider(string workDir) : DirectImageSourceProvider
{
    private static readonly string[] PageFiles = ["pagefile.sys", "hiberfil.sys", "swapfile.sys"];

    private ShadowCopySet? _set;

    public ShadowCopySet? Shadows => _set;

    public override async Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct)
    {
        ShadowCopySet.CleanupStale(workDir, log);
        var volumes = plan.ShadowVolumes.ToList();
        if (volumes.Count > 0) _set = await ShadowCopySet.CreateAsync(volumes, workDir, log, ct).ConfigureAwait(false);
    }

    public override PartitionSource Open(PlannedPartition p, ImageBackupOptions options, IRunLog? log)
    {
        if (p.Method != ReadMethod.ShadowCopy || p.Partition.Volume == null) return base.Open(p, options, log);
        var shadow = _set?.For(p.Partition.Volume.GuidPath)
            ?? throw new InvalidOperationException(L.T($"{p.Display}: keine Schattenkopie vorhanden.", $"{p.Display}: no shadow copy available."));
        var dev = WindowsBlockDevice.OpenRead(shadow.DeviceObject, p.Disk.SectorSize);
        var src = new PartitionSource(dev, 0, p.Partition.Length, null)
        {
            // was die Schattenkopie hinter dem Dateisystem nicht hergibt (Sicherungs-Bootsektor), kommt von der Platte
            TailDevice = DiskDevice(p.Disk),
            TailDeviceOffset = p.Partition.Offset,
        };
        src.Owned.Add(dev);
        try
        {
            if (dev.Length != p.Partition.Length)
                src.Notes.Add($"{p.Display}: Schattenkopie {dev.Length:N0} Bytes, Partition {p.Partition.Length:N0} Bytes; der Rest kommt von der Platte.");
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
            return src;
        }
        catch
        {
            src.Dispose();
            throw;
        }
    }

    private static void ExcludePageFiles(PlannedPartition p, ShadowCopy shadow, WindowsVolumeAllocation alloc, PartitionSource src)
    {
        foreach (var name in PageFiles)
        {
            List<ClusterRange>? ext;
            try { ext = FileExtents.Query(shadow.DeviceObject + "\\" + name); }
            catch (Exception ex)
            {
                src.Notes.Add($"{p.Display}: {name} nicht abfragbar ({ex.Message}), wird mitgesichert.");
                continue;
            }
            if (ext == null || ext.Count == 0) continue;
            long clusters = ext.Sum(e => e.Count);
            src.Excluded.AddRange(ext);
            // erster Block der Datei wird trotzdem (genullt) gesichert: kein alter Ruhezustand nach dem Wiederherstellen
            src.ForcedOffsets.Add(alloc.DataOffset + ext[0].Start * alloc.ClusterSize);
            src.Notes.Add(L.T($"{p.Display}: {name} ausgelassen ({Fmt.Bytes(clusters * alloc.ClusterSize)}).",
                              $"{p.Display}: {name} skipped ({Fmt.Bytes(clusters * alloc.ClusterSize)})."));
        }
    }

    /// <summary>
    /// Speicherbereich der Schattenkopien („System Volume Information\…{3808876b-c176-4e48-b7ae-04046e6cc752}“): Windows legt ihn
    /// vor der Kopie an, in der Kopie gilt er darum als belegt, enthält aber nur alten freien Platz (auch gelöschte Dateien).
    /// Er gehört nie in eine Sicherung und wird wie freier Platz behandelt (genullt bzw. nicht gespeichert).
    /// </summary>
    private static void ExcludeShadowStorage(PlannedPartition p, ShadowCopy shadow, WindowsVolumeAllocation alloc, PartitionSource src)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(shadow.DeviceObject + "\\System Volume Information\\", "*{3808876b-c176-4e48-b7ae-04046e6cc752}").ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        long clusters = 0;
        foreach (var f in files)
        {
            try
            {
                if (FileExtents.Query(f) is { Count: > 0 } ext)
                {
                    src.Excluded.AddRange(ext);
                    clusters += ext.Sum(e => e.Count);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (clusters > 0)
            src.Notes.Add(L.T($"{p.Display}: Speicher der Schattenkopien ausgelassen ({Fmt.Bytes(clusters * alloc.ClusterSize)}).",
                              $"{p.Display}: shadow copy storage skipped ({Fmt.Bytes(clusters * alloc.ClusterSize)})."));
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
    /// <summary>
    /// Sichert die Quellen der Aufgabe. workDir: Arbeitsordner für die Merkdatei der Schattenkopien. Fehlende Quellen ergeben
    /// „Warnung“; ist gar nichts zu sichern, wird eine Ausnahme geworfen.
    /// </summary>
    public static async Task<ImageBackupResult> RunAsync(ImageSettings settings, IChunkSink sink, string workDir, ImageBackupOptions? options = null,
        IProgress<RunProgress>? progress = null, PauseGate? pause = null, IRunLog? log = null, CancellationToken ct = default,
        DiskCatalogSnapshot? catalog = null)
    {
        options ??= new ImageBackupOptions();
        options.SkipPageFiles = settings.SkipPageFiles;
        progress?.Report(new RunProgress(RunPhase.Prepare, 0, 0));
        catalog ??= DiskCatalog.Read();
        var plan = ImagePlanner.Plan(settings, catalog);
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

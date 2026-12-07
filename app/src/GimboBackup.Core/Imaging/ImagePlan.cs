using GimboBackup.Core.Disks;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>Wie eine Partition gelesen wird.</summary>
public enum ReadMethod
{
    /// <summary>NTFS/ReFS-Datenvolume: aus einer Schattenkopie (in sich stimmiger Stand im laufenden Betrieb), nur belegte Cluster.</summary>
    ShadowCopy,
    /// <summary>Direkt von der Platte, belegte Cluster laut Dateisystem (EFI/FAT32, Wiederherstellung): ändert sich im Betrieb praktisch nicht.
    /// FAT/exFAT-Datenvolumes werden dafür gesperrt oder wenigstens geleert (<see cref="ImagePlanner.IsLiveDataVolume"/>).</summary>
    DirectUsed,
    /// <summary>Jeder Sektor, roh (MSR, kein lesbares Dateisystem).</summary>
    Raw,
}

public sealed class PlannedPartition
{
    public required DiskInfo Disk { get; init; }

    public required PartitionInfo Partition { get; init; }

    public ReadMethod Method { get; set; }

    public string Display => $"{Partition.Display} · {PartitionTypes.RoleText(Partition.Role)}";
}

public sealed class PlannedDisk
{
    public required DiskInfo Disk { get; init; }

    /// <summary>Ganze Platte (sonst nur einzelne Partitionen: Partial).</summary>
    public bool Whole { get; set; }

    public List<PlannedPartition> Partitions { get; } = new();
}

/// <summary>Was eine Sicherung liest: Platten und Partitionen samt Lesart. Reine Daten, aus dem Katalog berechnet.</summary>
public sealed class ImagePlan
{
    public List<PlannedDisk> Disks { get; } = new();

    /// <summary>Quellen, die fehlen oder nicht unterstützt sind (zweisprachig, für Protokoll und Oberfläche).</summary>
    public List<string> Problems { get; } = new();

    public IEnumerable<PlannedPartition> Partitions => Disks.SelectMany(d => d.Partitions);

    public bool IsEmpty => !Partitions.Any();

    /// <summary>Volumes, für die eine Schattenkopie gebraucht wird (GUID-Pfade).</summary>
    public IEnumerable<string> ShadowVolumes => Partitions.Where(p => p.Method == ReadMethod.ShadowCopy && p.Partition.Volume != null)
        .Select(p => p.Partition.Volume!.GuidPath).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Summe der Partitionsgrößen (obere Grenze für die Datenmenge).</summary>
    public long TotalPartitionBytes => Partitions.Sum(p => p.Partition.Length);
}

public static class ImagePlanner
{
    public static ImagePlan Plan(ImageSettings settings, DiskCatalogSnapshot catalog) => Plan(settings.Sources, catalog);

    public static ImagePlan Plan(IEnumerable<ImageSource> sources, DiskCatalogSnapshot catalog)
    {
        var plan = new ImagePlan();
        foreach (var src in sources)
        {
            switch (src.Kind)
            {
                case ImageSourceKind.System:
                    {
                        var d = catalog.SystemDisk;
                        if (d == null)
                            plan.Problems.Add(L.T("Keine Systemplatte gefunden (läuft Windows von einer Platte?).", "No system disk found (is Windows running from a disk?)."));
                        else
                            AddDisk(plan, d);
                        break;
                    }
                case ImageSourceKind.Disk:
                    {
                        var d = catalog.FindDisk(src.Id);
                        if (d == null)
                            plan.Problems.Add(L.T($"Platte „{Name(src)}“ ist nicht angeschlossen.", $"Disk “{Name(src)}” is not connected."));
                        else
                            AddDisk(plan, d);
                        break;
                    }
                case ImageSourceKind.Volume:
                    {
                        var v = catalog.FindVolume(src.Id);
                        var loc = v != null ? catalog.Locate(v) : null;
                        if (v == null)
                            plan.Problems.Add(L.T($"Laufwerk „{Name(src)}“ ist nicht vorhanden.", $"Volume “{Name(src)}” is not present."));
                        else if (loc == null)
                            plan.Problems.Add(L.T($"Laufwerk {v.Display}: Partition nicht gefunden (über mehrere Platten verteilt oder ohne Administratorrechte).",
                                                  $"Volume {v.Display}: partition not found (spans several disks or no administrator rights)."));
                        else
                            AddPartition(plan, loc.Value.Disk, loc.Value.Partition);
                        break;
                    }
            }
        }
        foreach (var d in plan.Disks) d.Partitions.Sort((a, b) => a.Partition.Offset.CompareTo(b.Partition.Offset));
        return plan;
    }

    private static string Name(ImageSource s) => s.Label.Length > 0 ? s.Label : s.Id;

    private static bool Usable(ImagePlan plan, DiskInfo d)
    {
        if (d.Unsupported != null)
        {
            plan.Problems.Add($"{d.Display}: {d.Unsupported}");
            return false;
        }
        if (!d.LayoutKnown)
        {
            plan.Problems.Add(L.T($"{d.Display}: Partitionstabelle nicht lesbar (Administratorrechte nötig).", $"{d.Display}: partition table not readable (administrator rights needed)."));
            return false;
        }
        if (d.Style == DiskStyle.Raw)
        {
            plan.Problems.Add(L.T($"{d.Display}: Platte ohne Partitionstabelle.", $"{d.Display}: disk without a partition table."));
            return false;
        }
        return true;
    }

    private static void AddDisk(ImagePlan plan, DiskInfo d)
    {
        if (!Usable(plan, d)) return;
        var pd = plan.Disks.FirstOrDefault(x => x.Disk.Number == d.Number);
        if (pd == null)
        {
            pd = new PlannedDisk { Disk = d };
            plan.Disks.Add(pd);
        }
        pd.Whole = true;
        foreach (var p in d.Partitions)
        {
            if (p.Role == PartitionRole.Extended) continue; // nur Behälter; die logischen Laufwerke darin werden einzeln gesichert
            if (pd.Partitions.Any(x => x.Partition.Offset == p.Offset)) continue;
            pd.Partitions.Add(new PlannedPartition { Disk = d, Partition = p, Method = ChooseMethod(p) });
        }
    }

    private static void AddPartition(ImagePlan plan, DiskInfo d, PartitionInfo p)
    {
        if (!Usable(plan, d)) return;
        var pd = plan.Disks.FirstOrDefault(x => x.Disk.Number == d.Number);
        if (pd == null)
        {
            pd = new PlannedDisk { Disk = d, Whole = false };
            plan.Disks.Add(pd);
        }
        if (pd.Partitions.Any(x => x.Partition.Offset == p.Offset)) return; // schon dabei (ganze Platte oder doppelt angegeben)
        pd.Partitions.Add(new PlannedPartition { Disk = d, Partition = p, Method = ChooseMethod(p) });
    }

    /// <summary>
    /// Lesart je Partition: NTFS/ReFS-Datenvolumes über eine Schattenkopie; EFI, Wiederherstellung und FAT/exFAT direkt mit der
    /// Belegung des Dateisystems (keine Schattenkopie möglich bzw. nötig); MSR und alles ohne lesbares Dateisystem roh.
    /// </summary>
    public static ReadMethod ChooseMethod(PartitionInfo p)
    {
        if (p.Role is PartitionRole.Msr) return ReadMethod.Raw;
        string fs = p.Volume?.FileSystem ?? "";
        if (fs.Length == 0) return ReadMethod.Raw;
        bool snapshottable = fs.Equals("NTFS", StringComparison.OrdinalIgnoreCase) || fs.Equals("ReFS", StringComparison.OrdinalIgnoreCase);
        if (snapshottable && p.Role == PartitionRole.Basic) return ReadMethod.ShadowCopy;
        if (snapshottable || IsFat(fs))
            return ReadMethod.DirectUsed;
        return ReadMethod.Raw;
    }

    private static bool IsFat(string fs) =>
        fs.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) || fs.Equals("exFAT", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// FAT/exFAT-Datenvolume (USB-Stick, Speicherkarte, Datenpartition), das im Betrieb ohne Schattenkopie direkt gelesen
    /// wird: Es wird dafür gesperrt oder wenigstens geleert. EFI und Wiederherstellung nicht (Windows benutzt sie im Betrieb
    /// kaum, und eine Sperre könnte Firmware- oder Startdienste stören).
    /// </summary>
    public static bool IsLiveDataVolume(PlannedPartition p) =>
        p.Method == ReadMethod.DirectUsed && p.Partition.Role == PartitionRole.Basic && IsFat(p.Partition.Volume?.FileSystem ?? "");
}

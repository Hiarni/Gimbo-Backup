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
    /// Datenvolumes ohne Schattenkopie (FAT/exFAT, Wechseldatenträger) werden dafür gesperrt oder wenigstens geleert (<see cref="ImagePlanner.IsLiveDataVolume"/>).</summary>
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

    /// <summary>Hinweise ohne Einschränkung (z. B. Startpartition einer anderen Platte mitgesichert), fürs Protokoll.</summary>
    public List<string> Notes { get; } = new();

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
                        {
                            AddDisk(plan, d);
                            AddBootPartition(plan, catalog, d);
                        }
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
        if (UnusableReason(d) is not { } reason) return true;
        plan.Problems.Add($"{d.Display}: {reason}");
        return false;
    }

    /// <summary>Warum die Platte nicht gesichert werden kann; null = geht.</summary>
    private static string? UnusableReason(DiskInfo d) =>
        d.Unsupported
        ?? (!d.LayoutKnown ? L.T("Partitionstabelle nicht lesbar (Administratorrechte nötig).", "partition table not readable (administrator rights needed).")
            : d.Style == DiskStyle.Raw ? L.T("Platte ohne Partitionstabelle.", "disk without a partition table.")
            : null);

    /// <summary>
    /// Startpartition (EFI bzw. aktive „System-reserviert“) des laufenden Windows, wenn sie auf einer anderen Platte liegt als
    /// Windows (z. B. Windows auf eine neue SSD installiert, während die alte Platte mit ihrer EFI-Partition angeschlossen war):
    /// Ohne sie startet ein wiederhergestelltes Windows nicht. Sie wird als einzelne Partition jener Platte mitgesichert (im
    /// Abbild eine Teilplatte, einzeln wiederherstellbar); geht das nicht, steht es deutlich in den Problemen.
    /// </summary>
    private static void AddBootPartition(ImagePlan plan, DiskCatalogSnapshot catalog, DiskInfo system)
    {
        var boot = catalog.Volumes.FirstOrDefault(v => v.IsBoot);
        if (boot == null) return; // unbekannt (Rettungsumgebung, Registry nicht lesbar): wie bisher nur die Systemplatte
        var loc = catalog.Locate(boot);
        if (loc == null)
        {
            if (boot.Extents.Count > 0 && boot.Extents.All(e => e.Disk == system.Number)) return; // auf der Systemplatte: schon dabei
            plan.Problems.Add(L.T($"Die Startpartition ({boot.Display}) liegt nicht auf der Systemplatte und wurde nicht gefunden; sie fehlt im Abbild. Ohne sie startet ein wiederhergestelltes Windows nicht.",
                                  $"The boot partition ({boot.Display}) is not on the system disk and was not found; it is missing from the image. Without it a restored Windows will not start."));
            return;
        }
        var (disk, part) = loc.Value;
        if (disk.Number == system.Number) return; // auf der Systemplatte: schon dabei
        string role = PartitionTypes.RoleText(part.Role);
        if (UnusableReason(disk) is { } reason)
        {
            plan.Problems.Add(L.T($"Die Startpartition ({role}) liegt auf Platte {disk.Number} ({disk.Display}) und wird nicht mitgesichert: {reason} Ohne sie startet ein wiederhergestelltes Windows nicht.",
                                  $"The boot partition ({role}) is on disk {disk.Number} ({disk.Display}) and is not backed up: {reason} Without it a restored Windows will not start."));
            return;
        }
        AddPartition(plan, disk, part);
        plan.Notes.Add(L.T($"Die Startpartition ({role}) liegt auf Platte {disk.Number} ({disk.Display}) und wird mitgesichert.",
                           $"The boot partition ({role}) is on disk {disk.Number} ({disk.Display}) and is backed up as well."));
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
            pd.Partitions.Add(new PlannedPartition { Disk = d, Partition = p, Method = ChooseMethod(p, d.IsRemovable) });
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
        pd.Partitions.Add(new PlannedPartition { Disk = d, Partition = p, Method = ChooseMethod(p, d.IsRemovable) });
    }

    /// <summary>
    /// Lesart je Partition: NTFS/ReFS-Datenvolumes über eine Schattenkopie; EFI, Wiederherstellung und FAT/exFAT direkt mit der
    /// Belegung des Dateisystems (keine Schattenkopie möglich bzw. nötig); MSR und alles ohne lesbares Dateisystem roh.
    /// Auf Wechseldatenträgern (USB-Stick, Speicherkarte) gibt es keine Schattenkopien: NTFS/ReFS dort wie FAT direkt lesen
    /// (mit Sperre, <see cref="IsLiveDataVolume"/>), sonst scheiterte die ganze Sicherung.
    /// </summary>
    public static ReadMethod ChooseMethod(PartitionInfo p, bool removableMedia = false)
    {
        if (p.Role is PartitionRole.Msr) return ReadMethod.Raw;
        string fs = p.Volume?.FileSystem ?? "";
        if (fs.Length == 0) return ReadMethod.Raw;
        bool snapshottable = fs.Equals("NTFS", StringComparison.OrdinalIgnoreCase) || fs.Equals("ReFS", StringComparison.OrdinalIgnoreCase);
        if (snapshottable && p.Role == PartitionRole.Basic && !removableMedia) return ReadMethod.ShadowCopy;
        if (snapshottable || IsFat(fs))
            return ReadMethod.DirectUsed;
        return ReadMethod.Raw;
    }

    private static bool IsFat(string fs) =>
        fs.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) || fs.Equals("exFAT", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Datenvolume, das im Betrieb ohne Schattenkopie direkt gelesen wird (FAT/exFAT, NTFS/ReFS auf Wechseldatenträgern):
    /// Es wird dafür gesperrt oder wenigstens geleert und über das Volume gelesen. EFI und Wiederherstellung nicht (Windows
    /// benutzt sie im Betrieb kaum, und eine Sperre könnte Firmware- oder Startdienste stören).
    /// </summary>
    public static bool IsLiveDataVolume(PlannedPartition p) =>
        p.Method == ReadMethod.DirectUsed && p.Partition.Role == PartitionRole.Basic && (p.Partition.Volume?.FileSystem.Length ?? 0) > 0;
}

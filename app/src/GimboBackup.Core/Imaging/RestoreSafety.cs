using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

public enum SafetySeverity
{
    /// <summary>Nur zur Kenntnis („das ist die Originalplatte“).</summary>
    Info,
    /// <summary>Erlaubt, aber der Benutzer muss es bestätigen („alle Daten auf E: gehen verloren“).</summary>
    Warning,
    /// <summary>Verboten: die Wiederherstellung findet nicht statt.</summary>
    Blocker,
}

/// <summary>Ergebnis einer Prüfung: stabiler Code (Tests, Oberfläche) und verständlicher Text.</summary>
public sealed record SafetyIssue(string Code, SafetySeverity Severity, string Text);

public sealed class RestoreSafetyRequest
{
    public required DiskImage Image { get; init; }

    /// <summary>Nur diese Partition (null = ganze Platte).</summary>
    public PartitionImage? Partition { get; init; }

    /// <summary>Zielplatte laut aktuellem Katalog (null = nicht gefunden).</summary>
    public DiskInfo? TargetDisk { get; init; }

    /// <summary>Bei Partition: die Zielpartition auf <see cref="TargetDisk"/>.</summary>
    public PartitionInfo? TargetPartition { get; init; }

    /// <summary>Ziel ist eine eben angelegte, eigene VHDX (dann sind Teil-Abbilder erlaubt).</summary>
    public bool TargetIsNewVhdx { get; init; }

    public bool KeepIds { get; init; }

    /// <summary>MBR-Platte mit erweiterten Partitionen (aus dem Sicherungsstand).</summary>
    public bool MbrExtended { get; init; }

    /// <summary>In der Rettungsumgebung: ist dieser PC im UEFI-Modus gestartet? null: läuft im normalen Windows, die Platte kann für einen anderen PC sein.</summary>
    public bool? Uefi { get; init; }

    /// <summary>Platten, auf denen das Repository bzw. die Quelle der Wiederherstellung liegt.</summary>
    public IReadOnlyCollection<int> RepositoryDisks { get; init; } = Array.Empty<int>();

    /// <summary>Lage der Volumes mit dem Repository (für Partitionen: Überschneidung mit dem Ziel).</summary>
    public IReadOnlyCollection<VolumeExtent> RepositoryExtents { get; init; } = Array.Empty<VolumeExtent>();

    /// <summary>Die Sicherung liegt auf diesem PC, aber nicht feststellbar wo (VeraCrypt-Container, RAM-Disk): sie könnte auf dem Ziel liegen.</summary>
    public bool RepositoryPlacementUnknown { get; init; }

    /// <summary>Bei Partition: das Ziel ist mit BitLocker verschlüsselt.</summary>
    public bool TargetBitLocker { get; init; }

    /// <summary>Lage der Volumes, auf denen Gimbo Backup selbst läuft bzw. seine Einstellungen und Arbeitsordner liegen.</summary>
    public IReadOnlyCollection<VolumeExtent> ProgramExtents { get; init; } = Array.Empty<VolumeExtent>();
}

/// <summary>Reine Prüfungen vor jedem Schreiben auf eine Platte; die Oberfläche ruft sie zur Anzeige und unmittelbar vor dem Schreiben mit frischem Katalog erneut auf.</summary>
public static class RestoreSafety
{
    public static bool IsAllowed(IEnumerable<SafetyIssue> issues) => !issues.Any(i => i.Severity == SafetySeverity.Blocker);

    public static IReadOnlyList<SafetyIssue> Check(RestoreSafetyRequest r, DiskCatalogSnapshot catalog)
    {
        var list = new List<SafetyIssue>();
        void Block(string code, string de, string en) => list.Add(new SafetyIssue(code, SafetySeverity.Blocker, L.T(de, en)));
        void Warn(string code, string de, string en) => list.Add(new SafetyIssue(code, SafetySeverity.Warning, L.T(de, en)));
        void Info(string code, string de, string en) => list.Add(new SafetyIssue(code, SafetySeverity.Info, L.T(de, en)));

        var t = r.TargetDisk;
        if (t == null || t.Number < 0 || catalog.Disk(t.Number) == null)
        {
            Block("target-missing", "Die Zielplatte ist nicht (mehr) angeschlossen.", "The target disk is not (or no longer) connected.");
            return list;
        }
        string name = $"{t.Display} (Nr. {t.Number})";
        string nameEn = $"{t.Display} (no. {t.Number})";

        // Ganze Platte: nichts darauf darf gerade gebraucht werden; einzelne Partition: nur die Zielpartition (CheckPartition).
        if (r.Partition == null)
        {
            if (t.IsSystem)
                Block("target-system", $"{name} ist die Platte, auf der das laufende Windows liegt. Sie kann nur aus der Rettungsumgebung überschrieben werden.",
                      $"{nameEn} is the disk the running Windows is on. It can only be overwritten from the recovery environment.");
            else if (t.HasBootPartition)
                Block("target-boot", $"Auf {name} liegt die Startpartition, von der das laufende Windows gestartet ist. Sie kann nur aus der Rettungsumgebung überschrieben werden.",
                      $"{nameEn} holds the boot partition the running Windows started from. It can only be overwritten from the recovery environment.");
            if (r.RepositoryDisks.Contains(t.Number) || r.RepositoryExtents.Any(e => e.Disk == t.Number))
                Block("target-repository", $"Auf {name} liegt die Sicherung, aus der wiederhergestellt wird.",
                      $"The backup being restored from is stored on {nameEn}.");
            if (r.ProgramExtents.Any(e => e.Disk == t.Number))
                Block("target-program", $"Auf {name} liegt Gimbo Backup selbst bzw. seine Einstellungen und Arbeitsdateien.",
                      $"Gimbo Backup itself or its settings and working files are on {nameEn}.");
            if (t.HasPageFile)
                Block("target-pagefile", $"Auf {name} liegt die aktive Auslagerungsdatei von Windows.",
                      $"The active Windows page file is on {nameEn}.");
        }
        if (t.Unsupported != null)
            Block("target-unsupported", $"{name}: {t.Unsupported}", $"{nameEn}: {t.Unsupported}");
        if (!t.LayoutKnown)
            Block("target-unknown-layout", $"Die Partitionstabelle von {name} ist nicht lesbar (Administratorrechte nötig).",
                  $"The partition table of {nameEn} cannot be read (administrator rights needed).");
        if (t.IsWriteProtected)
            Block("target-write-protected", $"{name} ist schreibgeschützt (Schalter oder Richtlinie).", $"{nameEn} is write-protected (switch or policy).");
        else if (t.IsReadOnly)
            Info("target-readonly", $"{name} ist als schreibgeschützt markiert; der Schutz wird für die Wiederherstellung aufgehoben.",
                 $"{nameEn} is marked read-only; the protection is lifted for the restore.");
        if (t.IsOffline)
            Info("target-offline", $"{name} ist offline und wird für die Wiederherstellung online geschaltet.",
                 $"{nameEn} is offline and will be brought online for the restore.");
        if (t.SectorSize != r.Image.SectorSize)
            Block("sector-size", $"Sektorgröße passt nicht: Sicherung {r.Image.SectorSize} Bytes, {name} {t.SectorSize} Bytes.",
                  $"Sector size mismatch: backup {r.Image.SectorSize} bytes, {nameEn} {t.SectorSize} bytes.");

        if (r.RepositoryPlacementUnknown)
            Block("repository-unknown", "Es lässt sich nicht feststellen, auf welcher Platte die Sicherung liegt (z. B. in einem VeraCrypt-Container). Sie könnte auf dem Ziel liegen und würde dann überschrieben. Bitte die Sicherung auf eine andere Platte oder ins Netzwerk kopieren und von dort wiederherstellen.",
                  "It is not possible to tell which disk the backup is on (e.g. inside a VeraCrypt container). It could be on the target and would then be overwritten. Please copy the backup to another disk or to the network and restore from there.");

        if (r.Partition == null) CheckDisk(r, catalog, t, name, nameEn, list, Block, Warn, Info);
        else CheckPartition(r, t, name, nameEn, Block, Warn);
        if (ImageFolders.Notice(r.Image, r.Partition) is { } missing)
        {
            list.Add(new SafetyIssue("skipped-folders", SafetySeverity.Warning, missing));
            // nach dem Zurückschreiben auf ein BitLocker-Laufwerk ist es erst nach einem Neustart lesbar: die Ordner blieben ungeleert
            if (r.TargetBitLocker)
                Block("skipped-folders-bitlocker", "In dieser Sicherung wurden Ordner ausgelassen. Auf ein BitLocker-Laufwerk lässt sie sich nicht zurückschreiben. Bitte BitLocker dort zuerst ausschalten oder ein anderes Ziel wählen.",
                      "Folders were skipped in this backup. It cannot be restored to a BitLocker drive. Please turn off BitLocker there first or choose another target.");
        }
        return list;
    }

    private static void CheckDisk(RestoreSafetyRequest r, DiskCatalogSnapshot catalog, DiskInfo t, string name, string nameEn, List<SafetyIssue> list,
        Action<string, string, string> Block, Action<string, string, string> Warn, Action<string, string, string> Info)
    {
        if (r.Image.Partial && !r.TargetIsNewVhdx)
            Block("partial", "Diese Sicherung enthält nur einzelne Partitionen der Platte; eine ganze Platte lässt sich daraus nicht wiederherstellen.",
                  "This backup only contains some partitions of the disk; a whole disk cannot be restored from it.");
        if (t.SectorSize == r.Image.SectorSize && list.All(i => i.Code != "partial"))
        {
            try { RestoreLayout.Plan(r.Image, t.Size, t.SectorSize, newIds: !r.KeepIds, r.MbrExtended); }
            catch (RestoreLayoutException ex) { list.Add(new SafetyIssue(ex.Code, SafetySeverity.Blocker, ex.Message)); }
        }
        var style = RestoreLayout.ParseStyle(r.Image.Style);
        bool isOriginal = style switch
        {
            DiskStyle.Gpt => r.Image.DiskId != Guid.Empty && t.Style == DiskStyle.Gpt && t.DiskId == r.Image.DiskId,
            DiskStyle.Mbr => r.Image.Signature != 0 && t.Style == DiskStyle.Mbr && t.Signature == r.Image.Signature,
            _ => false,
        } || (r.Image.Serial.Trim().Length > 0 && string.Equals(t.Serial.Trim(), r.Image.Serial.Trim(), StringComparison.OrdinalIgnoreCase));
        if (isOriginal)
            Info("target-original", $"{name} ist die Platte, von der die Sicherung stammt.", $"{nameEn} is the disk the backup was taken from.");
        if (r.KeepIds)
        {
            var others = catalog.DisksWithSameId(style, r.Image.DiskId, r.Image.Signature).Where(d => d.Number != t.Number).ToList();
            if (others.Count > 0)
                Block("id-collision", $"Die Originalplatte ({others[0].Display}) ist noch angeschlossen. Mit den alten IDs gäbe es zwei gleiche Platten; bitte „neue IDs“ wählen.",
                      $"The original disk ({others[0].Display}) is still connected. Keeping the old IDs would create two identical disks; please choose “new IDs”.");
        }
        bool windows = r.Image.IsSystem || r.Image.Partitions.Any(p => p.IsWindows);
        // Windows merkt sich Laufwerksbuchstaben nach der alten Partition: hängt sie noch dran, bekäme sie beim ersten Start C:
        if (windows && !r.KeepIds && !r.TargetIsNewVhdx && catalog.DisksWithSameId(style, r.Image.DiskId, r.Image.Signature).FirstOrDefault(d => d.Number != t.Number) is { } old)
            Warn("original-connected", $"Die Originalplatte ({old.Display}) ist noch angeschlossen. Bitte vor dem ersten Start von der neuen Platte abziehen, sonst kann das neue Windows mit C: der alten Platte arbeiten.",
                 $"The original disk ({old.Display}) is still connected. Please disconnect it before the first start from the new disk, otherwise the new Windows may use C: of the old disk.");
        if (windows && r.Uefi == true && style == DiskStyle.Mbr)
            Warn("firmware-mismatch", "Dieses Windows startet nur im BIOS-Modus (Legacy/CSM), der PC läuft gerade im UEFI-Modus. Lässt er sich nicht umstellen, startet Windows danach nicht.",
                 "This Windows only starts in BIOS mode (Legacy/CSM), the PC is currently running in UEFI mode. If it cannot be switched, Windows will not start afterwards.");
        else if (windows && r.Uefi == false && style == DiskStyle.Gpt)
            Warn("firmware-mismatch", "Dieses Windows startet nur im UEFI-Modus, der PC läuft gerade im BIOS-Modus (Legacy/CSM). Lässt er sich nicht umstellen, startet Windows danach nicht.",
                 "This Windows only starts in UEFI mode, the PC is currently running in BIOS mode (Legacy/CSM). If it cannot be switched, Windows will not start afterwards.");
        var withData = t.Partitions.Where(p => p.Volume != null).Select(p => p.Volume!).ToList();
        if (withData.Count > 0 || t.Partitions.Count > 0)
        {
            string vols = withData.Count > 0 ? string.Join(", ", withData.Select(v => v.Used > 0 ? $"{v.Display} · {Fmt.Bytes(v.Used)}" : v.Display)) : "";
            Warn("data-loss", $"Alle Partitionen und Daten auf {name} werden überschrieben{(vols.Length > 0 ? ": " + vols : "")}.",
                 $"All partitions and data on {nameEn} will be overwritten{(vols.Length > 0 ? ": " + vols : "")}.");
        }
    }

    private static void CheckPartition(RestoreSafetyRequest r, DiskInfo t, string name, string nameEn,
        Action<string, string, string> Block, Action<string, string, string> Warn)
    {
        var src = r.Partition!;
        var tp = r.TargetPartition;
        if (tp == null || !t.Partitions.Any(p => p.Offset == tp.Offset && p.Length == tp.Length))
        {
            Block("partition-missing", $"Die Zielpartition auf {name} gibt es nicht (mehr).", $"The target partition on {nameEn} does not exist (any more).");
            return;
        }
        if (tp.Role == PartitionRole.Extended || PartitionTypes.IsContainer(tp.MbrType))
            Block("partition-container", "Das Ziel ist eine erweiterte Partition (nur ein Behälter).", "The target is an extended partition (only a container).");
        if (tp.Role is PartitionRole.Dynamic or PartitionRole.StoragePool)
            Block("target-unsupported", "Die Zielpartition gehört zu einem dynamischen Datenträger bzw. Speicherpool.", "The target partition belongs to a dynamic disk or storage pool.");
        if (tp.Volume is { IsWindows: true })
            Block("partition-windows", "Die Zielpartition enthält das laufende Windows.", "The target partition holds the running Windows.");
        if (tp.Volume is { HasPageFile: true })
            Block("target-pagefile", "Auf der Zielpartition liegt die aktive Auslagerungsdatei.", "The active page file is on the target partition.");
        if (tp.Volume is { IsBoot: true })
            Block("partition-boot", "Die Zielpartition ist die Startpartition, von der das laufende Windows gestartet ist.",
                  "The target partition is the boot partition the running Windows started from.");
        bool Overlaps(VolumeExtent e) => e.Disk == t.Number && e.Offset < tp.End && tp.Offset < e.Offset + e.Length;
        if (r.RepositoryExtents.Any(Overlaps))
            Block("target-repository", "Auf der Zielpartition liegt die Sicherung, aus der wiederhergestellt wird.",
                  "The backup being restored from is stored on the target partition.");
        if (r.ProgramExtents.Any(Overlaps))
            Block("target-program", "Auf der Zielpartition liegt Gimbo Backup selbst bzw. seine Einstellungen und Arbeitsdateien.",
                  "Gimbo Backup itself or its settings and working files are on the target partition.");
        if (tp.Length < src.Length)
            Block("partition-too-small", $"Die Zielpartition ist zu klein: gebraucht {Fmt.Bytes(src.Length)} ({src.Length:N0} Bytes), vorhanden {Fmt.Bytes(tp.Length)} ({tp.Length:N0} Bytes).",
                  $"The target partition is too small: {Fmt.Bytes(src.Length)} ({src.Length:N0} bytes) needed, it has {Fmt.Bytes(tp.Length)} ({tp.Length:N0} bytes).");
        if (r.TargetBitLocker)
            Warn("target-bitlocker", "Die Zielpartition ist mit BitLocker verschlüsselt. Danach ist sie unverschlüsselt, und Windows muss neu gestartet werden, bevor sie wieder lesbar ist.",
                 "The target partition is encrypted with BitLocker. Afterwards it is unencrypted, and Windows has to be restarted before it can be read again.");
        // Keine Prüfung auf doppelte IDs: die Partitionstabelle des Ziels bleibt unberührt, die Zielpartition behält ihre GUID.
        string what = tp.Volume != null ? (tp.Volume.Used > 0 ? $"{tp.Volume.Display} · {Fmt.Bytes(tp.Volume.Used)}" : tp.Volume.Display) : PartitionTypes.RoleText(tp.Role);
        Warn("data-loss", $"Die Partition {what} auf {name} wird überschrieben.", $"Partition {what} on {nameEn} will be overwritten.");
    }

    /// <summary>„Alte IDs behalten“ vorschlagen, wenn die Originalplatte fehlt oder selbst das Ziel ist (dann startet Windows ohne Reparatur); sonst neue IDs.</summary>
    public static bool SuggestKeepIds(DiskImage image, DiskCatalogSnapshot catalog, int targetDisk)
    {
        var style = RestoreLayout.ParseStyle(image.Style);
        return !catalog.DisksWithSameId(style, image.DiskId, image.Signature).Any(d => d.Number != targetDisk);
    }
}

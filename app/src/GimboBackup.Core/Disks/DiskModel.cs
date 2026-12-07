using GimboBackup.Core.Util;

namespace GimboBackup.Core.Disks;

// Beschreibung der Platten als reine Daten: Planung und Sicherheitsprüfungen arbeiten nur damit und sind so ohne echte
// Platten testbar. Gefüllt von DiskCatalog (echt) oder von Tests.

public enum DiskStyle
{
    Raw,
    Mbr,
    Gpt,
}

public enum PartitionRole
{
    /// <summary>Normale Datenpartition (auch die Windows-Partition).</summary>
    Basic,
    /// <summary>EFI-Systempartition (Bootlader).</summary>
    Efi,
    /// <summary>Microsoft Reserved (ohne Dateisystem).</summary>
    Msr,
    /// <summary>Windows-Wiederherstellung (WinRE).</summary>
    Recovery,
    /// <summary>MBR-Erweiterte Partition (nur Behälter für logische Laufwerke).</summary>
    Extended,
    /// <summary>Dynamischer Datenträger (LDM): nicht unterstützt.</summary>
    Dynamic,
    /// <summary>Mitglied eines Speicherpools (Speicherplätze): nicht unterstützt.</summary>
    StoragePool,
    Other,
}

/// <summary>Bekannte Partitionstypen und ihre Rollen.</summary>
public static class PartitionTypes
{
    public static readonly Guid Efi = new("c12a7328-f81f-11d2-ba4b-00a0c93ec93b");
    public static readonly Guid Msr = new("e3c9e316-0b5c-4db8-817d-f92df00215ae");
    public static readonly Guid Recovery = new("de94bba4-06d1-4d40-a16a-bfd50179d6ac");
    public static readonly Guid BasicData = new("ebd0a0a2-b9e5-4433-87c0-68b6b72699c7");
    public static readonly Guid LdmMetadata = new("5808c8aa-7e8f-42e0-85d2-e1e90434cfb3");
    public static readonly Guid LdmData = new("af9b60a0-1431-4f62-bc68-3311714a69ad");
    public static readonly Guid StorageSpaces = new("e75caf8f-f680-4cee-afa3-b001e56efc2d");

    public const byte MbrRecovery = 0x27;
    public const byte MbrEfi = 0xEF;
    public const byte MbrDynamic = 0x42;

    public static PartitionRole FromGpt(Guid type)
    {
        if (type == Efi) return PartitionRole.Efi;
        if (type == Msr) return PartitionRole.Msr;
        if (type == Recovery) return PartitionRole.Recovery;
        if (type == BasicData) return PartitionRole.Basic;
        if (type == LdmMetadata || type == LdmData) return PartitionRole.Dynamic;
        if (type == StorageSpaces) return PartitionRole.StoragePool;
        return PartitionRole.Other;
    }

    public static PartitionRole FromMbr(byte type) => type switch
    {
        MbrRecovery => PartitionRole.Recovery,
        MbrEfi => PartitionRole.Efi,
        MbrDynamic => PartitionRole.Dynamic,
        0x05 or 0x0F or 0x85 => PartitionRole.Extended,
        // FAT12/16/32, NTFS/exFAT, auch versteckte Varianten (0x1x)
        0x01 or 0x04 or 0x06 or 0x07 or 0x0B or 0x0C or 0x0E or 0x11 or 0x14 or 0x16 or 0x17 or 0x1B or 0x1C or 0x1E => PartitionRole.Basic,
        _ => PartitionRole.Other,
    };

    public static bool IsContainer(byte mbrType) => mbrType is 0x05 or 0x0F or 0x85;

    /// <summary>Rollenname im Sicherungsstand (PartitionImage.Role).</summary>
    public static string ToManifestRole(PartitionRole role) => role switch
    {
        PartitionRole.Efi => "Efi",
        PartitionRole.Msr => "Msr",
        PartitionRole.Recovery => "Recovery",
        PartitionRole.Basic => "Basic",
        _ => "Other",
    };

    public static PartitionRole FromManifestRole(string? role) => role switch
    {
        "Efi" => PartitionRole.Efi,
        "Msr" => PartitionRole.Msr,
        "Recovery" => PartitionRole.Recovery,
        "Basic" => PartitionRole.Basic,
        _ => PartitionRole.Other,
    };

    /// <summary>Anzeigename der Rolle („EFI-Systempartition“).</summary>
    public static string RoleText(PartitionRole role) => role switch
    {
        PartitionRole.Efi => L.T("EFI-Systempartition", "EFI system partition"),
        PartitionRole.Msr => L.T("Microsoft-reserviert (MSR)", "Microsoft reserved (MSR)"),
        PartitionRole.Recovery => L.T("Wiederherstellung", "Recovery"),
        PartitionRole.Basic => L.T("Daten", "Data"),
        PartitionRole.Extended => L.T("Erweiterte Partition", "Extended partition"),
        PartitionRole.Dynamic => L.T("Dynamischer Datenträger", "Dynamic disk"),
        PartitionRole.StoragePool => L.T("Speicherpool", "Storage pool"),
        _ => L.T("Sonstige", "Other"),
    };
}

/// <summary>Ein Volume (Dateisystem), wie Windows es kennt.</summary>
public sealed class VolumeInfo
{
    /// <summary>„\\?\Volume{…}\“.</summary>
    public string GuidPath { get; set; } = "";

    /// <summary>Laufwerksbuchstaben und Ordner-Mount-Punkte („C:\“, „D:\Mount\“).</summary>
    public List<string> MountPoints { get; set; } = new();

    /// <summary>„C:“ oder null.</summary>
    public string? Letter => MountPoints.FirstOrDefault(m => m.Length == 3 && m[1] == ':')?[..2];

    public string Label { get; set; } = "";

    /// <summary>„NTFS“, „FAT32“, „ReFS“, „exFAT“; leer = kein (lesbares) Dateisystem.</summary>
    public string FileSystem { get; set; } = "";

    public long Size { get; set; }

    public long Free { get; set; }

    public long Used => Math.Max(0, Size - Free);

    public int ClusterSize { get; set; }

    /// <summary>Hier läuft das aktuelle Windows.</summary>
    public bool IsWindows { get; set; }

    /// <summary>Hier liegt eine aktive Auslagerungsdatei.</summary>
    public bool HasPageFile { get; set; }

    /// <summary>Startpartition (EFI bzw. aktive Partition), von der das laufende Windows gestartet wurde.</summary>
    public bool IsBoot { get; set; }

    /// <summary>Lage auf den Platten (dynamische/übergreifende Volumes haben mehrere).</summary>
    public List<VolumeExtent> Extents { get; set; } = new();

    public bool SpansDisks => Extents.Select(e => e.Disk).Distinct().Count() > 1;

    /// <summary>„C: Windows (NTFS)“ für Anzeige und Meldungen.</summary>
    public string Display
    {
        get
        {
            string name = Letter ?? MountPoints.FirstOrDefault()?.TrimEnd('\\') ?? "";
            string label = Label.Length > 0 ? Label : "";
            string s = string.Join(' ', new[] { name, label }.Where(x => x.Length > 0));
            if (s.Length == 0) s = L.T("ohne Buchstaben", "no letter");
            return FileSystem.Length > 0 ? $"{s} ({FileSystem})" : s;
        }
    }
}

public readonly record struct VolumeExtent(int Disk, long Offset, long Length);

public sealed class PartitionInfo
{
    /// <summary>Partitionsnummer (1-basiert; 0 = unbekannt, z. B. ohne Administratorrechte).</summary>
    public int Number { get; set; }

    public long Offset { get; set; }

    public long Length { get; set; }

    public long End => Offset + Length;

    public Guid Type { get; set; }

    public Guid Id { get; set; }

    public byte MbrType { get; set; }

    public bool MbrActive { get; set; }

    public string Name { get; set; } = "";

    public ulong Attributes { get; set; }

    public PartitionRole Role { get; set; }

    /// <summary>MBR: logisches Laufwerk in einer erweiterten Partition.</summary>
    public bool IsLogical { get; set; }

    public VolumeInfo? Volume { get; set; }

    public string Display => Volume != null ? Volume.Display : PartitionTypes.RoleText(Role);
}

/// <summary>Merkmale, mit denen eine Platte vor dem Schreiben noch einmal wiedererkannt wird (Nummern können sich ändern).</summary>
public sealed record DiskIdentity(int Number, long Size, string Model, string Serial, DiskStyle Style, Guid DiskId, uint Signature)
{
    /// <summary>
    /// Ist die Platte im Katalog noch dieselbe wie beim Auswählen? Nummer, Größe, Modell, Seriennummer und – bei bekannter
    /// Partitionstabelle – Stil und Datenträger-GUID bzw. -Signatur (gleiche Merkmale wie die Prüfung beim Öffnen).
    /// </summary>
    public bool Describes(DiskInfo d)
    {
        if (d.Number != Number || d.Size != Size || d.Model != Model || d.Serial.Trim() != Serial.Trim()) return false;
        if (Style == DiskStyle.Raw) return true;
        return d.Style == Style && Style switch
        {
            DiskStyle.Gpt => d.DiskId == DiskId,
            DiskStyle.Mbr => d.Signature == Signature,
            _ => true,
        };
    }
}

public sealed class DiskInfo
{
    public int Number { get; set; } = -1;

    public string Path => @"\\.\PhysicalDrive" + Number;

    public string Model { get; set; } = "";

    public string Serial { get; set; } = "";

    /// <summary>„NVMe“, „SATA“, „USB“, „SAS“, „SCSI“, „Virtual“, „VHD“, „Spaces“ …</summary>
    public string Bus { get; set; } = "";

    public long Size { get; set; }

    public int SectorSize { get; set; } = 512;

    public int PhysicalSectorSize { get; set; }

    public DiskStyle Style { get; set; }

    public Guid DiskId { get; set; }

    public uint Signature { get; set; }

    public bool IsRemovable { get; set; }

    /// <summary>Auf dieser Platte läuft das aktuelle Windows.</summary>
    public bool IsSystem { get; set; }

    /// <summary>Hier liegt eine aktive Auslagerungsdatei.</summary>
    public bool HasPageFile { get; set; }

    /// <summary>Hier liegt die Startpartition (EFI bzw. aktive Partition) des laufenden Windows.</summary>
    public bool HasBootPartition { get; set; }

    /// <summary>Virtuelle Platte (VHD/VHDX, „Msft Virtual Disk“).</summary>
    public bool IsVirtual { get; set; }

    /// <summary>Schreibschutz-Attribut (lässt sich vorübergehend aufheben).</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>Echter Schreibschutz des Mediums (Schalter, Richtlinie): nicht beschreibbar.</summary>
    public bool IsWriteProtected { get; set; }

    public bool IsOffline { get; set; }

    /// <summary>Partitionstabelle gelesen (ohne Administratorrechte oft nicht möglich).</summary>
    public bool LayoutKnown { get; set; }

    /// <summary>Grund, warum diese Platte nicht gesichert/wiederhergestellt werden kann (Speicherplätze, dynamisch); null = unterstützt.</summary>
    public string? Unsupported { get; set; }

    public List<PartitionInfo> Partitions { get; set; } = new();

    public bool HasExtendedPartitions => Partitions.Any(p => p.IsLogical || p.Role == PartitionRole.Extended);

    /// <summary>Für ImageSource.Id: Seriennummer, sonst Datenträger-GUID, sonst „Modell|Größe“.</summary>
    public string StableId =>
        Serial.Trim().Length > 0 ? Serial.Trim()
        : Style == DiskStyle.Gpt && DiskId != Guid.Empty ? DiskId.ToString("B")
        : $"{Model}|{Size}";

    public DiskIdentity Identity => new(Number, Size, Model, Serial, Style, DiskId, Signature);

    /// <summary>Könnte Ziel einer Sicherung sein (Wechselplatte/USB, nicht die Systemplatte).</summary>
    public bool IsBackupTargetCandidate => !IsSystem && (IsRemovable || Bus == "USB") && Partitions.Any(p => p.Volume is { FileSystem.Length: > 0 });

    public string Display => $"{(Model.Length > 0 ? Model : L.T("Platte", "Disk"))} · {Fmt.Bytes(Size)}" + (Bus.Length > 0 ? $" · {Bus}" : "");
}

/// <summary>Stand aller Platten und Volumes zu einem Zeitpunkt.</summary>
public sealed class DiskCatalogSnapshot
{
    public List<DiskInfo> Disks { get; set; } = new();

    /// <summary>Alle Volumes, auch solche ohne erkannte Partition (Netzwerk nicht).</summary>
    public List<VolumeInfo> Volumes { get; set; } = new();

    public bool IsAdmin { get; set; }

    /// <summary>Hinweise zu Einschränkungen („ohne Administratorrechte nur Volumes“).</summary>
    public List<string> Notes { get; set; } = new();

    public DateTime Taken { get; set; } = DateTime.Now;

    public DiskInfo? Disk(int number) => Disks.FirstOrDefault(d => d.Number == number);

    /// <summary>Die Platte, auf der das laufende Windows liegt (null z. B. in der Rettungsumgebung).</summary>
    public DiskInfo? SystemDisk => Disks.FirstOrDefault(d => d.IsSystem);

    public IEnumerable<int> SystemDiskNumbers => Disks.Where(d => d.IsSystem).Select(d => d.Number);

    public IEnumerable<int> PageFileDiskNumbers => Disks.Where(d => d.HasPageFile).Select(d => d.Number);

    /// <summary>Volume über GUID-Pfad oder Buchstaben („C:“, „C:\“).</summary>
    public VolumeInfo? FindVolume(string idOrLetter)
    {
        if (string.IsNullOrWhiteSpace(idOrLetter)) return null;
        string key = idOrLetter.Trim();
        if (key.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase))
        {
            string norm = key.TrimEnd('\\') + "\\";
            return Volumes.FirstOrDefault(v => string.Equals(v.GuidPath, norm, StringComparison.OrdinalIgnoreCase));
        }
        string mp = key.Length == 2 && key[1] == ':' ? key + "\\" : key.EndsWith('\\') ? key : key + "\\";
        return Volumes.FirstOrDefault(v => v.MountPoints.Any(m => string.Equals(m, mp, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Platte und Partition, auf der ein Volume liegt (nur einfache Volumes).</summary>
    public (DiskInfo Disk, PartitionInfo Partition)? Locate(VolumeInfo volume)
    {
        foreach (var d in Disks)
            foreach (var p in d.Partitions)
                if (ReferenceEquals(p.Volume, volume) || (p.Volume != null && string.Equals(p.Volume.GuidPath, volume.GuidPath, StringComparison.OrdinalIgnoreCase)))
                    return (d, p);
        return null;
    }

    /// <summary>Platte über ImageSource.Id: Seriennummer, „Modell|Größe“, Datenträger-GUID oder „sig:XXXXXXXX“.</summary>
    public DiskInfo? FindDisk(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        string key = id.Trim();
        var bySerial = Disks.Where(d => d.Serial.Trim().Length > 0 && string.Equals(d.Serial.Trim(), key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (bySerial.Count == 1) return bySerial[0];
        if (Guid.TryParse(key, out var g))
            return Disks.FirstOrDefault(d => d.Style == DiskStyle.Gpt && d.DiskId == g);
        if (key.StartsWith("sig:", StringComparison.OrdinalIgnoreCase) && uint.TryParse(key.AsSpan(4), System.Globalization.NumberStyles.HexNumber, null, out uint sig))
            return Disks.FirstOrDefault(d => d.Style == DiskStyle.Mbr && d.Signature == sig);
        var byModel = Disks.Where(d => string.Equals($"{d.Model}|{d.Size}", key, StringComparison.OrdinalIgnoreCase)).ToList();
        return byModel.Count == 1 ? byModel[0] : null;
    }

    /// <summary>Andere Platten mit derselben GPT-Datenträger-GUID bzw. MBR-Signatur (Kollision bei „alte IDs behalten“).</summary>
    public IEnumerable<DiskInfo> DisksWithSameId(DiskStyle style, Guid diskId, uint signature) => Disks.Where(d =>
        d.Style == style && style switch
        {
            DiskStyle.Gpt => diskId != Guid.Empty && d.DiskId == diskId,
            DiskStyle.Mbr => signature != 0 && d.Signature == signature,
            _ => false,
        });
}

using System.Buffers.Binary;
using System.Text;

namespace GimboBackup.Core.Disks;

/// <summary>Partitionstabelle einer Platte als reine Daten (lesen über IOCTL_DISK_GET_DRIVE_LAYOUT_EX, schreiben über _SET_).</summary>
public sealed class DiskLayout
{
    public DiskStyle Style { get; set; }

    public Guid DiskId { get; set; }

    public uint Signature { get; set; }

    /// <summary>GPT: erster nutzbarer Byte-Offset und nutzbare Länge (von Windows nach CREATE_DISK vorgegeben).</summary>
    public long GptUsableStart { get; set; }

    public long GptUsableLength { get; set; }

    public int GptMaxPartitions { get; set; } = 128;

    public List<LayoutPartition> Partitions { get; set; } = new();
}

public sealed class LayoutPartition
{
    /// <summary>Partitionsnummer laut Windows (0 bei Behältern/leeren MBR-Einträgen).</summary>
    public int Number { get; set; }

    /// <summary>Beim Wiederherstellen: Nummer der Partition im Sicherungsstand.</summary>
    public int SourceNumber { get; set; }

    public long Offset { get; set; }

    public long Length { get; set; }

    public long End => Offset + Length;

    public Guid Type { get; set; }

    public Guid Id { get; set; }

    public byte MbrType { get; set; }

    public bool MbrActive { get; set; }

    public uint HiddenSectors { get; set; }

    /// <summary>MBR: Eintrag in einer erweiterten Partition (EBR-Kette).</summary>
    public bool IsLogical { get; set; }

    public string Name { get; set; } = "";

    public ulong Attributes { get; set; }
}

/// <summary>
/// Windows-Strukturen als Bytepuffer mit festen Offsets (x64 und x86 gleich, da nur 4/8-Byte-Felder): rein, ohne Marshalling,
/// in Tests prüfbar.
/// </summary>
public static class DiskStructs
{
    // DRIVE_LAYOUT_INFORMATION_EX: PartitionStyle@0, PartitionCount@4, Union(MBR/GPT, 40 Bytes)@8, Einträge ab 48
    public const int LayoutHeaderSize = 48;
    // PARTITION_INFORMATION_EX: Style@0, StartingOffset@8, PartitionLength@16, PartitionNumber@24, Rewrite@28, IsService@29, Union@32
    public const int PartitionEntrySize = 144;

    private const int StyleMbr = 0, StyleGpt = 1, StyleRaw = 2;

    public static DiskLayout ParseLayout(ReadOnlySpan<byte> b)
    {
        if (b.Length < LayoutHeaderSize) throw new ArgumentException("Layout-Puffer zu kurz");
        int style = BinaryPrimitives.ReadInt32LittleEndian(b);
        int count = BinaryPrimitives.ReadInt32LittleEndian(b[4..]);
        var layout = new DiskLayout
        {
            Style = style switch { StyleMbr => DiskStyle.Mbr, StyleGpt => DiskStyle.Gpt, _ => DiskStyle.Raw },
        };
        if (layout.Style == DiskStyle.Mbr)
        {
            layout.Signature = BinaryPrimitives.ReadUInt32LittleEndian(b[8..]);
        }
        else if (layout.Style == DiskStyle.Gpt)
        {
            layout.DiskId = new Guid(b.Slice(8, 16));
            layout.GptUsableStart = BinaryPrimitives.ReadInt64LittleEndian(b[24..]);
            layout.GptUsableLength = BinaryPrimitives.ReadInt64LittleEndian(b[32..]);
            layout.GptMaxPartitions = BinaryPrimitives.ReadInt32LittleEndian(b[40..]);
        }
        for (int i = 0; i < count; i++)
        {
            int o = LayoutHeaderSize + i * PartitionEntrySize;
            if (o + PartitionEntrySize > b.Length) break;
            var e = b.Slice(o, PartitionEntrySize);
            var p = new LayoutPartition
            {
                Offset = BinaryPrimitives.ReadInt64LittleEndian(e[8..]),
                Length = BinaryPrimitives.ReadInt64LittleEndian(e[16..]),
                Number = BinaryPrimitives.ReadInt32LittleEndian(e[24..]),
            };
            int pstyle = BinaryPrimitives.ReadInt32LittleEndian(e);
            var u = e[32..];
            if (pstyle == StyleGpt)
            {
                p.Type = new Guid(u[..16]);
                p.Id = new Guid(u.Slice(16, 16));
                p.Attributes = BinaryPrimitives.ReadUInt64LittleEndian(u[32..]);
                p.Name = ReadName(u.Slice(40, 72));
                if (p.Type == Guid.Empty || p.Length <= 0) continue;
            }
            else
            {
                p.MbrType = u[0];
                p.MbrActive = u[1] != 0;
                p.HiddenSectors = BinaryPrimitives.ReadUInt32LittleEndian(u[4..]);
                // leere Einträge und Behälter (erweiterte Partition) zählen nicht als Partition, Behälter merken wir aber
                if (p.MbrType == 0 || p.Length <= 0) continue;
                p.IsLogical = i >= 4;
            }
            layout.Partitions.Add(p);
        }
        return layout;
    }

    private static string ReadName(ReadOnlySpan<byte> raw)
    {
        var s = Encoding.Unicode.GetString(raw);
        int z = s.IndexOf('\0');
        return z >= 0 ? s[..z] : s;
    }

    /// <summary>Puffer für IOCTL_DISK_SET_DRIVE_LAYOUT_EX. MBR: genau 4 Einträge (nur primäre Partitionen).</summary>
    public static byte[] BuildLayout(DiskLayout layout, int sectorSize)
    {
        if (layout.Style == DiskStyle.Raw) throw new ArgumentException("RAW hat keine Partitionstabelle");
        var parts = layout.Partitions.OrderBy(p => p.Offset).ToList();
        int count = layout.Style == DiskStyle.Mbr ? 4 : parts.Count;
        if (layout.Style == DiskStyle.Mbr && (parts.Count > 4 || parts.Any(p => p.IsLogical)))
            throw new NotSupportedException("MBR mit erweiterten Partitionen");
        var b = new byte[LayoutHeaderSize + Math.Max(1, count) * PartitionEntrySize];
        var s = b.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(s, layout.Style == DiskStyle.Gpt ? StyleGpt : StyleMbr);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], count);
        if (layout.Style == DiskStyle.Gpt)
        {
            layout.DiskId.TryWriteBytes(s.Slice(8, 16));
            BinaryPrimitives.WriteInt64LittleEndian(s[24..], layout.GptUsableStart);
            BinaryPrimitives.WriteInt64LittleEndian(s[32..], layout.GptUsableLength);
            BinaryPrimitives.WriteInt32LittleEndian(s[40..], layout.GptMaxPartitions);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(s[8..], layout.Signature);
        }
        for (int i = 0; i < count; i++)
        {
            var e = s.Slice(LayoutHeaderSize + i * PartitionEntrySize, PartitionEntrySize);
            BinaryPrimitives.WriteInt32LittleEndian(e, layout.Style == DiskStyle.Gpt ? StyleGpt : StyleMbr);
            e[28] = 1; // RewritePartition: jeder Eintrag wird geschrieben (auch leere MBR-Einträge, sonst bleibt Altes stehen)
            if (i >= parts.Count) continue;
            var p = parts[i];
            BinaryPrimitives.WriteInt64LittleEndian(e[8..], p.Offset);
            BinaryPrimitives.WriteInt64LittleEndian(e[16..], p.Length);
            BinaryPrimitives.WriteInt32LittleEndian(e[24..], i + 1);
            var u = e[32..];
            if (layout.Style == DiskStyle.Gpt)
            {
                p.Type.TryWriteBytes(u[..16]);
                p.Id.TryWriteBytes(u.Slice(16, 16));
                BinaryPrimitives.WriteUInt64LittleEndian(u[32..], p.Attributes);
                var name = Encoding.Unicode.GetBytes(p.Name.Length > 36 ? p.Name[..36] : p.Name);
                name.CopyTo(u.Slice(40, 72));
            }
            else
            {
                u[0] = p.MbrType;
                u[1] = (byte)(p.MbrActive ? 1 : 0);
                u[2] = 1; // RecognizedPartition
                BinaryPrimitives.WriteUInt32LittleEndian(u[4..], (uint)(p.Offset / sectorSize));
            }
        }
        return b;
    }

    /// <summary>CREATE_DISK: Style@0, Union@4 (MBR: Signature; GPT: DiskId, MaxPartitionCount).</summary>
    public static byte[] BuildCreateDisk(DiskStyle style, Guid diskId, uint signature, int maxPartitions = 128)
    {
        var b = new byte[24];
        var s = b.AsSpan();
        if (style == DiskStyle.Gpt)
        {
            BinaryPrimitives.WriteInt32LittleEndian(s, StyleGpt);
            diskId.TryWriteBytes(s.Slice(4, 16));
            BinaryPrimitives.WriteInt32LittleEndian(s[20..], maxPartitions);
        }
        else if (style == DiskStyle.Mbr)
        {
            BinaryPrimitives.WriteInt32LittleEndian(s, StyleMbr);
            BinaryPrimitives.WriteUInt32LittleEndian(s[4..], signature);
        }
        else
        {
            throw new ArgumentException("RAW");
        }
        return b;
    }

    /// <summary>STORAGE_DEVICE_DESCRIPTOR: Hersteller, Produkt, Seriennummer, Bus, Wechselmedium.</summary>
    public static (string Vendor, string Product, string Serial, int BusType, bool Removable) ParseDeviceDescriptor(ReadOnlySpan<byte> b)
    {
        if (b.Length < 36) return ("", "", "", 0, false);
        return (DescriptorString(b, 12), DescriptorString(b, 16), DescriptorString(b, 24), BinaryPrimitives.ReadInt32LittleEndian(b[28..]), b[10] != 0);
    }

    private static string DescriptorString(ReadOnlySpan<byte> b, int offsetField)
    {
        int o = BinaryPrimitives.ReadInt32LittleEndian(b[offsetField..]);
        if (o <= 0 || o >= b.Length) return "";
        int end = b[o..].IndexOf((byte)0);
        var raw = end >= 0 ? b.Slice(o, end) : b[o..];
        return Encoding.ASCII.GetString(raw).Trim();
    }

    /// <summary>VOLUME_DISK_EXTENTS: Anzahl@0, Einträge ab 8 zu je 24 Bytes (DiskNumber@0, StartingOffset@8, ExtentLength@16).</summary>
    public static List<VolumeExtent> ParseDiskExtents(ReadOnlySpan<byte> b)
    {
        var list = new List<VolumeExtent>();
        if (b.Length < 8) return list;
        int n = BinaryPrimitives.ReadInt32LittleEndian(b);
        for (int i = 0; i < n; i++)
        {
            int o = 8 + i * 24;
            if (o + 24 > b.Length) break;
            list.Add(new VolumeExtent(BinaryPrimitives.ReadInt32LittleEndian(b[o..]), BinaryPrimitives.ReadInt64LittleEndian(b[(o + 8)..]),
                BinaryPrimitives.ReadInt64LittleEndian(b[(o + 16)..])));
        }
        return list;
    }

    /// <summary>STORAGE_BUS_TYPE als kurzer Name.</summary>
    public static string BusName(int busType) => busType switch
    {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "1394",
        6 => "Fibre",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        14 => "Virtual",
        15 => "VHD",
        16 => "Spaces",
        17 => "NVMe",
        18 => "SCM",
        19 => "UFS",
        20 => "NVMeoF",
        _ => "",
    };
}

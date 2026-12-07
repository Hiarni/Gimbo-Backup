using System.Security.Cryptography;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>Das Layout passt nicht auf das Ziel oder wird nicht unterstützt. <see cref="Code"/> wie bei <see cref="SafetyIssue"/>.</summary>
public sealed class RestoreLayoutException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Berechnet die Partitionstabelle für die Wiederherstellung einer ganzen Platte (rein, getestet): gleiche Offsets und Längen
/// wie im Original; größere Zielplatte: Rest bleibt frei; kleinere: nur, wenn die letzte Partition hineinpasst.
/// </summary>
public static class RestoreLayout
{
    private const int GptEntryBytes = 128 * 128;

    /// <summary>Am Plattenende für die GPT-Sicherung reserviert: Eintragstabelle und Kopf (512 B: 33 Sektoren, 4Kn: 5).</summary>
    public static long GptTail(int sectorSize) => (long)(GptEntryBytes / sectorSize + 1) * sectorSize;

    /// <summary>Erster nutzbarer Byte-Offset bei GPT (Schutz-MBR, Kopf, Eintragstabelle: 512 B: 34 Sektoren, 4Kn: 6).</summary>
    public static long GptHead(int sectorSize) => (long)(GptEntryBytes / sectorSize + 2) * sectorSize;

    public static DiskStyle ParseStyle(string? style) => style?.ToUpperInvariant() switch
    {
        "GPT" => DiskStyle.Gpt,
        "MBR" => DiskStyle.Mbr,
        _ => DiskStyle.Raw,
    };

    /// <summary>Mindestgröße der Zielplatte.</summary>
    public static long RequiredSize(DiskImage img)
    {
        long end = img.Partitions.Count > 0 ? img.Partitions.Max(p => p.Offset + p.Length) : 0;
        return ParseStyle(img.Style) == DiskStyle.Gpt ? end + GptTail(img.SectorSize) : end;
    }

    /// <summary>
    /// Layout für eine Zielplatte. newIds: neue Datenträger- und Partitions-GUIDs bzw. MBR-Signatur (sonst gleiche wie im
    /// Original, nötig damit Windows ohne Reparatur des Startmenüs (BCD) startet). Wirft <see cref="RestoreLayoutException"/>.
    /// </summary>
    public static DiskLayout Plan(DiskImage img, long targetSize, int targetSectorSize, bool newIds, bool mbrExtended = false,
        Func<Guid>? newGuid = null, Func<uint>? newSignature = null)
    {
        newGuid ??= Guid.NewGuid;
        newSignature ??= RandomSignature;
        var style = ParseStyle(img.Style);
        if (style == DiskStyle.Raw)
            throw new RestoreLayoutException("raw-style", L.T("Die gesicherte Platte hatte keine Partitionstabelle.", "The backed-up disk had no partition table."));
        if (targetSectorSize != img.SectorSize)
            throw new RestoreLayoutException("sector-size", L.T(
                $"Sektorgröße passt nicht: Sicherung {img.SectorSize} Bytes, Ziel {targetSectorSize} Bytes. Die Dateisysteme ließen sich dort nicht einhängen.",
                $"Sector size mismatch: backup {img.SectorSize} bytes, target {targetSectorSize} bytes. The file systems could not be mounted there."));
        if (style == DiskStyle.Mbr && (mbrExtended || img.Partitions.Count > 4))
            throw new RestoreLayoutException("mbr-extended", L.T(
                "MBR-Platten mit erweiterten Partitionen lassen sich nur partitionsweise wiederherstellen, nicht als ganze Platte.",
                "MBR disks with extended partitions can only be restored partition by partition, not as a whole disk."));
        if (img.Partitions.Count == 0)
            throw new RestoreLayoutException("no-partitions", L.T("Die Sicherung enthält keine Partition dieser Platte.", "The backup contains no partition of this disk."));

        int sec = targetSectorSize;
        var parts = img.Partitions.OrderBy(p => p.Offset).ToList();
        long prevEnd = 0;
        foreach (var p in parts)
        {
            if (p.Offset % sec != 0 || p.Length % sec != 0 || p.Length <= 0)
                throw new RestoreLayoutException("alignment", $"Partition {p.Number}: {p.Offset}+{p.Length} nicht auf Sektoren ({sec}) ausgerichtet");
            if (p.Offset < prevEnd)
                throw new RestoreLayoutException("overlap", $"Partition {p.Number} überlappt die vorige");
            prevEnd = p.Offset + p.Length;
        }
        long first = parts[0].Offset;
        long last = parts[^1].Offset + parts[^1].Length;
        long limit = style == DiskStyle.Gpt ? targetSize - GptTail(sec) : targetSize;
        if (style == DiskStyle.Gpt && first < GptHead(sec))
            throw new RestoreLayoutException("alignment", $"Erste Partition bei {first} liegt in der GPT-Tabelle");
        if (style == DiskStyle.Mbr && (first < sec || last / sec > uint.MaxValue))
            throw new RestoreLayoutException("mbr-limit", L.T("Die Partitionen liegen außerhalb dessen, was MBR beschreiben kann (2 TiB bei 512-Byte-Sektoren).",
                                                              "The partitions lie beyond what MBR can describe (2 TiB with 512-byte sectors)."));
        if (last > limit)
            throw new RestoreLayoutException("too-small", L.T(
                $"Die Zielplatte ist zu klein: gebraucht werden mindestens {Fmt.Bytes(RequiredSize(img))} ({RequiredSize(img):N0} Bytes), vorhanden sind {Fmt.Bytes(targetSize)}.",
                $"The target disk is too small: at least {Fmt.Bytes(RequiredSize(img))} ({RequiredSize(img):N0} bytes) are needed, it has {Fmt.Bytes(targetSize)}."));

        var layout = new DiskLayout
        {
            Style = style,
            DiskId = style == DiskStyle.Gpt ? (newIds ? newGuid() : img.DiskId) : Guid.Empty,
            Signature = style == DiskStyle.Mbr ? (newIds || img.Signature == 0 ? newSignature() : img.Signature) : 0,
            GptUsableStart = style == DiskStyle.Gpt ? GptHead(sec) : 0,
            GptUsableLength = style == DiskStyle.Gpt ? targetSize - GptHead(sec) - GptTail(sec) : 0,
        };
        if (style == DiskStyle.Gpt && layout.DiskId == Guid.Empty) layout.DiskId = newGuid();
        foreach (var p in parts)
        {
            layout.Partitions.Add(new LayoutPartition
            {
                SourceNumber = p.Number,
                Offset = p.Offset,
                Length = p.Length,
                Type = p.Type,
                Id = style == DiskStyle.Gpt ? (newIds || p.Id == Guid.Empty ? newGuid() : p.Id) : Guid.Empty,
                MbrType = p.MbrType,
                MbrActive = p.MbrActive,
                Name = p.Name,
                Attributes = p.Attributes,
            });
        }
        return layout;
    }

    private static uint RandomSignature()
    {
        uint s;
        do s = (uint)RandomNumberGenerator.GetInt32(int.MinValue, int.MaxValue); while (s == 0);
        return s;
    }

    /// <summary>
    /// Stimmen die Partitionen, die Windows nach dem Schreiben meldet, mit dem gewünschten Layout überein? Fehlertext oder null.
    /// Wird vor dem Schreiben der Daten geprüft, damit nie in falsche Bereiche geschrieben wird.
    /// </summary>
    public static string? Compare(DiskLayout wanted, DiskLayout actual)
    {
        if (wanted.Style != actual.Style) return $"Stil {actual.Style} statt {wanted.Style}";
        if (wanted.Style == DiskStyle.Gpt && wanted.DiskId != actual.DiskId) return $"Datenträger-GUID {actual.DiskId} statt {wanted.DiskId}";
        if (wanted.Style == DiskStyle.Mbr && wanted.Signature != actual.Signature) return $"Signatur {actual.Signature:X8} statt {wanted.Signature:X8}";
        var a = actual.Partitions.Where(p => !p.IsLogical).OrderBy(p => p.Offset).ToList();
        var w = wanted.Partitions.OrderBy(p => p.Offset).ToList();
        if (a.Count != w.Count) return $"{a.Count} Partitionen statt {w.Count}";
        for (int i = 0; i < w.Count; i++)
        {
            if (a[i].Offset != w[i].Offset || a[i].Length != w[i].Length)
                return $"Partition {i + 1}: {a[i].Offset}+{a[i].Length} statt {w[i].Offset}+{w[i].Length}";
            if (wanted.Style == DiskStyle.Gpt && (a[i].Type != w[i].Type || a[i].Id != w[i].Id))
                return $"Partition {i + 1}: Typ/GUID weichen ab";
            if (wanted.Style == DiskStyle.Mbr && a[i].MbrType != w[i].MbrType)
                return $"Partition {i + 1}: MBR-Typ {a[i].MbrType:X2} statt {w[i].MbrType:X2}";
        }
        return null;
    }
}

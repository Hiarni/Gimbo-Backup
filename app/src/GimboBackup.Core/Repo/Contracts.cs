using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Serialization;

namespace GimboBackup.Core.Repo;

// Alles hier läuft auch in der Rettungsumgebung (NativeAOT, ohne Reflection): JSON nur über GimboJson (Source Generator).

/// <summary>Inhaltsschlüssel eines Datenblocks: 128-Bit-Hash des unverschlüsselten, unkomprimierten Inhalts.</summary>
[JsonConverter(typeof(ChunkIdJsonConverter))]
public readonly record struct ChunkId(ulong Hi, ulong Lo)
{
    public const int Size = 16;

    public override string ToString() => Hi.ToString("x16", CultureInfo.InvariantCulture) + Lo.ToString("x16", CultureInfo.InvariantCulture);

    public static ChunkId Parse(string hex)
    {
        if (hex.Length != 32) throw new FormatException("ChunkId: 32 Hex-Zeichen erwartet");
        return new ChunkId(ulong.Parse(hex.AsSpan(0, 16), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                           ulong.Parse(hex.AsSpan(16, 16), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    public void Write(Span<byte> dest)
    {
        BinaryPrimitives.WriteUInt64BigEndian(dest, Hi);
        BinaryPrimitives.WriteUInt64BigEndian(dest[8..], Lo);
    }

    public static ChunkId Read(ReadOnlySpan<byte> src) =>
        new(BinaryPrimitives.ReadUInt64BigEndian(src), BinaryPrimitives.ReadUInt64BigEndian(src[8..]));
}

public sealed class ChunkIdJsonConverter : JsonConverter<ChunkId>
{
    // Fehler als JsonException: ein beschädigtes Hex-Zeichen in einem Stand ist ein Datenfehler dieses Stands, kein Programmfehler
    public override ChunkId Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType != System.Text.Json.JsonTokenType.String)
            throw new System.Text.Json.JsonException("ChunkId: Zeichenkette erwartet");
        try
        {
            return ChunkId.Parse(reader.GetString()!);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw new System.Text.Json.JsonException(ex.Message, ex);
        }
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, ChunkId value, System.Text.Json.JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

/// <summary>Verweis auf einen gespeicherten Block: Schlüssel und Länge des Originalinhalts.</summary>
public readonly record struct ChunkRef(ChunkId Id, int Length);

/// <summary>Ein belegter Block einer Partition: Index (Offset = Index × BlockSize) und der gespeicherte Inhalt.</summary>
public readonly record struct BlockRef(long Index, ChunkId Id, int Length);

/// <summary>Ziel für neue Blöcke während einer Sicherung. Thread-sicher: mehrere Arbeiter rufen gleichzeitig auf.</summary>
public interface IChunkSink
{
    /// <summary>Speichert den Inhalt oder erkennt ihn wieder; <paramref name="data"/> darf danach wiederverwendet werden.</summary>
    ValueTask<ChunkRef> PutAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);

    /// <summary>Blockliste einer Partition speichern (aufsteigend nach Index). Liefert die Verweise auf die Listen-Teile.</summary>
    ValueTask<IReadOnlyList<ChunkRef>> PutBlockListAsync(IReadOnlyList<BlockRef> blocks, CancellationToken ct = default);
}

/// <summary>Lesen gespeicherter Blöcke. Thread-sicher, beliebige Reihenfolge.</summary>
public interface IChunkSource
{
    /// <summary>Liest nach <paramref name="dest"/> (mindestens <see cref="ChunkRef.Length"/>) und prüft gegen den Schlüssel; fehlt oder beschädigt: <see cref="RepoCorruptException"/>.</summary>
    ValueTask ReadAsync(ChunkRef chunk, Memory<byte> dest, CancellationToken ct = default);

    ValueTask<IReadOnlyList<BlockRef>> ReadBlockListAsync(IReadOnlyList<ChunkRef> parts, CancellationToken ct = default);

    /// <summary>Ist der Block vorhanden (ohne ihn zu lesen)? Für die Vorprüfung vor dem Wiederherstellen.</summary>
    bool Has(ChunkId id);
}

public class RepoException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Daten fehlen oder sind beschädigt.</summary>
public sealed class RepoCorruptException(string message, Exception? inner = null) : RepoException(message, inner);

/// <summary>Aufräumen abgebrochen, weil der Index unlesbar ist oder ihm benötigte Blöcke fehlen (ein Neuaufbau kann helfen).</summary>
public sealed class RepoIndexDamagedException(string message) : RepoException(message);

public sealed class WrongPasswordException(string message) : RepoException(message);

/// <summary>Eine andere Sicherung schreibt gerade in denselben Ordner.</summary>
public sealed class RepoLockedException(string message) : RepoException(message);

/// <summary>Ein Sicherungsstand. Wird als JSON in snapshots\&lt;Id&gt;.json gespeichert (Source Generator: GimboJson).</summary>
public sealed class SnapshotManifest
{
    /// <summary>Stand mit ausgelassenen Ordnern: Versionen, die das Leeren nach dem Zurückschreiben nicht kennen, lehnen ihn ab.</summary>
    public const int FormatWithSkippedFolders = 2;

    public int Format { get; set; } = 1;

    /// <summary>Eindeutig und sortierbar: „20261207-031500-ab12“.</summary>
    public string Id { get; set; } = "";

    public DateTime Created { get; set; }

    /// <summary>Dauer der Sicherung in Sekunden.</summary>
    public double Seconds { get; set; }

    public string JobId { get; set; } = "";

    public string JobName { get; set; } = "";

    public string Machine { get; set; } = "";

    /// <summary>„Windows 11 Pro 25H2 (26200.1234)“.</summary>
    public string OsVersion { get; set; } = "";

    /// <summary>Vom Benutzer vergebene Notiz („vor dem Grafiktreiber-Update“).</summary>
    public string? Note { get; set; }

    /// <summary>Vor dem automatischen Aufräumen geschützt.</summary>
    public bool Pinned { get; set; }

    public List<DiskImage> Disks { get; set; } = new();

    /// <summary>Summe der gesicherten (belegten) Bytes aller Partitionen.</summary>
    public long TotalBytes { get; set; }

    /// <summary>Davon neu gespeichert (nach Entdoppelung, vor Kompression).</summary>
    public long NewBytes { get; set; }

    /// <summary>Tatsächlich neu auf das Ziel geschrieben (komprimiert, ggf. verschlüsselt).</summary>
    public long StoredBytes { get; set; }

    public Dictionary<string, string> Meta { get; set; } = new();
}

public sealed class DiskImage
{
    /// <summary>Nummer der Quellplatte zum Zeitpunkt der Sicherung (\\.\PhysicalDriveN).</summary>
    public int Number { get; set; }

    public string Model { get; set; } = "";

    public string Serial { get; set; } = "";

    public string Bus { get; set; } = "";

    public long Size { get; set; }

    public int SectorSize { get; set; } = 512;

    /// <summary>„GPT“, „MBR“ oder „RAW“.</summary>
    public string Style { get; set; } = "GPT";

    /// <summary>GPT: Datenträger-GUID.</summary>
    public Guid DiskId { get; set; }

    /// <summary>MBR: Datenträgersignatur.</summary>
    public uint Signature { get; set; }

    /// <summary>Die Platte, auf der Windows lief (Systemplatte).</summary>
    public bool IsSystem { get; set; }

    /// <summary>Nur einzelne Partitionen gesichert (dann ist eine Wiederherstellung der ganzen Platte nicht möglich).</summary>
    public bool Partial { get; set; }

    public List<PartitionImage> Partitions { get; set; } = new();
}

public sealed class PartitionImage
{
    /// <summary>Partitionsnummer auf der Quellplatte (1-basiert).</summary>
    public int Number { get; set; }

    public long Offset { get; set; }

    public long Length { get; set; }

    /// <summary>GPT-Partitionstyp (Guid.Empty bei MBR).</summary>
    public Guid Type { get; set; }

    /// <summary>GPT-Partitions-GUID.</summary>
    public Guid Id { get; set; }

    /// <summary>MBR-Partitionstyp (0 bei GPT).</summary>
    public byte MbrType { get; set; }

    public bool MbrActive { get; set; }

    /// <summary>GPT-Name („Basic data partition“).</summary>
    public string Name { get; set; } = "";

    public ulong Attributes { get; set; }

    /// <summary>„Efi“, „Msr“, „Recovery“, „Basic“, „Other“.</summary>
    public string Role { get; set; } = "Basic";

    public string? Letter { get; set; }

    public string? Label { get; set; }

    /// <summary>„NTFS“, „FAT32“, „ReFS“, „exFAT“ oder null (kein lesbares Dateisystem, roh gesichert).</summary>
    public string? FileSystem { get; set; }

    /// <summary>Die Partition, auf der Windows lief.</summary>
    public bool IsWindows { get; set; }

    public int ClusterSize { get; set; }

    /// <summary>Größe eines Blocks in Bytes (Standard 1 MiB). Der letzte Block einer Partition kann kürzer sein.</summary>
    public int BlockSize { get; set; } = 1 << 20;

    /// <summary>Belegte Bytes laut Dateisystem (für die Anzeige).</summary>
    public long UsedBytes { get; set; }

    /// <summary>Anzahl gespeicherter Blöcke. Nicht gespeicherte Blöcke waren frei und werden beim Wiederherstellen nicht beschrieben.</summary>
    public long BlockCount { get; set; }

    /// <summary>Teile der Blockliste (siehe <see cref="IChunkSink.PutBlockListAsync"/>).</summary>
    public List<ChunkRef> BlockList { get; set; } = new();

    /// <summary>Nur belegte Cluster gesichert (false: jeder Sektor, z. B. ohne lesbares Dateisystem).</summary>
    public bool UsedOnly { get; set; } = true;

    /// <summary>Ausgelassene Ordner, null = keine. Ihre Dateien haben im Abbild keinen gültigen Inhalt: nach dem Zurückschreiben müssen die Ordner geleert werden (Stand hat dann <see cref="SnapshotManifest.FormatWithSkippedFolders"/>).</summary>
    public List<SkippedFolder>? SkippedFolders { get; set; }
}

public sealed class SkippedFolder
{
    /// <summary>Ab der Wurzel des Volumes, z. B. „Users\Alex\Downloads“.</summary>
    public string Path { get; set; } = "";

    /// <summary>So viel wurde nicht gesichert.</summary>
    public long Bytes { get; set; }
}

/// <summary>Kurzinfo eines Sicherungsstands für Listen (ohne Blocklisten zu laden).</summary>
public sealed record SnapshotInfo(string Id, DateTime Created, string JobName, long TotalBytes, long StoredBytes, bool Pinned, string? Note, string Machine = "");

/// <summary>Großvater-Vater-Sohn: die letzten <see cref="KeepLast"/> plus je Tag/Woche/Monat/Jahr der neueste Stand; 0 = Stufe aus, angeheftete bleiben immer.</summary>
public sealed class RetentionPolicy
{
    public int KeepLast { get; set; } = 3;
    public int KeepDaily { get; set; } = 7;
    public int KeepWeekly { get; set; } = 4;
    public int KeepMonthly { get; set; } = 6;
    public int KeepYearly { get; set; } = 1;

    /// <summary>Alles behalten (kein automatisches Aufräumen).</summary>
    [JsonIgnore]
    public bool KeepAll => KeepLast <= 0 && KeepDaily <= 0 && KeepWeekly <= 0 && KeepMonthly <= 0 && KeepYearly <= 0;
}

using System.Buffers.Binary;
using System.IO.Hashing;
using System.Security.Cryptography;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

// Dateiformat des Sicherungsspeichers (Format 1):
//   gimbo-repo.json (+ .bak)   Konfiguration: Format, Repo-Id, Kompression, Pack-Größe, Hash-Seed (ohne Verschlüsselung) oder
//                              verpackter Hauptschlüssel (AES-256-GCM, Schlüssel aus PBKDF2-SHA256 des Kennworts).
//   lock                       Schreibsperre (JSON, offen gehalten mit DeleteOnClose).
//   locks\readers\<name>.reader  Lesemarken laufender Lesevorgänge (offen gehalten mit DeleteOnClose); solange eine lebt,
//                              lassen Aufräumen und Aufbewahrung die Daten stehen. Ältere Versionen ignorieren den Ordner.
//   packs\xx\<name>.pack       Nur anhängend geschrieben. Kopf 32 Byte („GIMBOPAK“, Version, Flags, Name), dann Einträge:
//                              32 Byte Eintragskopf (Magic, Flags, ChunkId, Rohlänge, gespeicherte Länge, XxHash32 des Kopfs)
//                              + Nutzdaten (zstd oder roh; verschlüsselt: Nonce 12 + Chiffrat + Tag 16, Kopf als AAD).
//   index\<name>.idx           Index für ein oder mehrere fertige Packs (Pack-Name, Länge, ChunkId → Offset/Längen),
//                              verschlüsselt als Ganzes, XxHash64 am Ende. Ein Pack ohne Index gilt als unvollständig.
//   snapshots\<id>.json        SnapshotManifest (verschlüsselt: „GIMBOENC“-Umschlag), als Letztes atomar geschrieben.
//   verified.json              Welche Packs die letzte vollständige Prüfung schon gelesen hat.
//   unfinished\<name>.run      Packs (ein Name je Zeile) einer abgebrochenen Sicherung mit Index: das Aufräumen lässt sie für
//                              den nächsten Versuch stehen (bis zum nächsten erfolgreichen Stand, höchstens einige Tage).
//   prune.pending              Ein Aufräumen wurde wegen Lesern oder Platzmangel verschoben: beim nächsten Lauf nachholen.
//   index-rebuilt              Zeitpunkt des letzten automatischen Index-Neuaufbaus (nicht ständig wiederholen).
//   Ältere Versionen kennen die letzten drei nicht und lassen sie in Ruhe.
// Alle Zahlen little-endian, ChunkIds big-endian (wie ChunkId.Write).
internal static class RepoFormat
{
    public const int Version = 1;

    public const string ConfigFile = "gimbo-repo.json";
    public const string ConfigBackupFile = "gimbo-repo.json.bak";
    public const string LockFile = "lock";
    public const string ReadersDir = @"locks\readers";
    public const string ReaderExt = ".reader";
    public const string PacksDir = "packs";
    public const string IndexDir = "index";
    public const string SnapshotsDir = "snapshots";
    public const string VerifyStateFile = "verified.json";
    public const string UnfinishedDir = "unfinished";
    public const string UnfinishedExt = ".run";
    public const string PrunePendingFile = "prune.pending";
    public const string RebuildStateFile = "index-rebuilt";
    public const string PackExt = ".pack";
    public const string IndexExt = ".idx";
    public const string SnapshotExt = ".json";
    public const string TmpExt = ".tmp";

    public const int PackHeaderSize = 32;
    public const int EntryHeaderSize = 32;
    public const ushort EntryMagic = 0x4B43; // „CK“
    public const byte EntryVersion = 1;

    public const long MinPackSize = 64 * 1024;
    // Offsets im Index sind 32 Bit: deutlich darunter bleiben.
    public const long MaxPackSize = 1L << 30;
    public const long DefaultPackSize = 128L << 20;
    public const int MaxChunkSize = 64 << 20;

    public const int BlockListPartSize = 1 << 20;

    public static ReadOnlySpan<byte> PackMagic => "GIMBOPAK"u8;
    public static ReadOnlySpan<byte> IndexMagic => "GIMBOIDX"u8;
    public static ReadOnlySpan<byte> EnvelopeMagic => "GIMBOENC"u8;

    /// <summary>Zufälliger Dateiname (32 Hex-Zeichen) für Packs und Indexdateien.</summary>
    public static string NewName() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    public static bool IsName(ReadOnlySpan<char> s)
    {
        if (s.Length != 32) return false;
        foreach (char c in s)
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        return true;
    }

    /// <summary>„yyyyMMdd-HHmmss-xxxx“ – streng geprüft, damit aus einer Id nie ein fremder Pfad wird.</summary>
    public static bool IsSnapshotId(ReadOnlySpan<char> s)
    {
        if (s.Length != 20 || s[8] != '-' || s[15] != '-') return false;
        for (int i = 0; i < 20; i++)
        {
            if (i is 8 or 15) continue;
            char c = s[i];
            bool ok = i < 15 ? c is >= '0' and <= '9' : c is >= '0' and <= '9' or >= 'a' and <= 'f';
            if (!ok) return false;
        }
        return true;
    }

    public static string PackPath(string root, string name) => Path.Combine(root, PacksDir, name[..2], name + PackExt);

    public static string IndexPath(string root, string name) => Path.Combine(root, IndexDir, name + IndexExt);

    public static string SnapshotPath(string root, string id) => Path.Combine(root, SnapshotsDir, id + SnapshotExt);

    public static void WritePackHeader(Span<byte> d, string name, bool encrypted)
    {
        d[..PackHeaderSize].Clear();
        PackMagic.CopyTo(d);
        BinaryPrimitives.WriteUInt16LittleEndian(d[8..], Version);
        BinaryPrimitives.WriteUInt16LittleEndian(d[10..], (ushort)(encrypted ? 1 : 0));
        Convert.FromHexString(name).CopyTo(d[16..]);
    }

    /// <summary>Prüft den Pack-Kopf; null = in Ordnung, sonst der Grund.</summary>
    public static string? CheckPackHeader(ReadOnlySpan<byte> s, string name, bool encrypted)
    {
        if (s.Length < PackHeaderSize || !s[..8].SequenceEqual(PackMagic)) return L.T("kein Pack-Kopf", "no pack header");
        if (BinaryPrimitives.ReadUInt16LittleEndian(s[8..]) != Version) return L.T("unbekannte Pack-Version", "unknown pack version");
        bool enc = (BinaryPrimitives.ReadUInt16LittleEndian(s[10..]) & 1) != 0;
        if (enc != encrypted) return L.T("Verschlüsselung passt nicht zur Sicherung", "encryption does not match the backup");
        if (!s.Slice(16, 16).SequenceEqual(Convert.FromHexString(name))) return L.T("Pack-Name passt nicht", "pack name does not match");
        return null;
    }
}

[Flags]
internal enum EntryFlags : byte
{
    None = 0,
    Zstd = 1,
    Encrypted = 2,
}

/// <summary>Eintragskopf (32 Byte): Magic u16, Flags u8, Version u8, ChunkId 16 (verschlüsselt: Nullen, damit Inhaltsschlüssel nicht offen liegen), Rohlänge u32, gespeicherte Länge u32, XxHash32 der ersten 28 Byte (lässt RebuildIndex abgerissene Enden und Müll erkennen).</summary>
internal readonly record struct EntryHeader(ChunkId Id, int RawLength, int StoredLength, EntryFlags Flags)
{
    public bool Encrypted => (Flags & EntryFlags.Encrypted) != 0;

    public bool Compressed => (Flags & EntryFlags.Zstd) != 0;

    public void Write(Span<byte> d)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(d, RepoFormat.EntryMagic);
        d[2] = (byte)Flags;
        d[3] = RepoFormat.EntryVersion;
        if (Encrypted) d.Slice(4, 16).Clear();
        else Id.Write(d[4..]);
        BinaryPrimitives.WriteInt32LittleEndian(d[20..], RawLength);
        BinaryPrimitives.WriteInt32LittleEndian(d[24..], StoredLength);
        BinaryPrimitives.WriteUInt32LittleEndian(d[28..], XxHash32.HashToUInt32(d[..28]));
    }

    public static bool TryRead(ReadOnlySpan<byte> s, out EntryHeader h)
    {
        h = default;
        if (s.Length < RepoFormat.EntryHeaderSize) return false;
        if (BinaryPrimitives.ReadUInt16LittleEndian(s) != RepoFormat.EntryMagic || s[3] != RepoFormat.EntryVersion) return false;
        if (XxHash32.HashToUInt32(s[..28]) != BinaryPrimitives.ReadUInt32LittleEndian(s[28..])) return false;
        var flags = (EntryFlags)s[2];
        if ((flags & ~(EntryFlags.Zstd | EntryFlags.Encrypted)) != 0) return false;
        int raw = BinaryPrimitives.ReadInt32LittleEndian(s[20..]);
        int stored = BinaryPrimitives.ReadInt32LittleEndian(s[24..]);
        if (raw < 0 || stored < 0 || raw > RepoFormat.MaxChunkSize || stored > RepoFormat.MaxChunkSize + 1024) return false;
        h = new EntryHeader(ChunkId.Read(s[4..]), raw, stored, flags);
        return true;
    }
}

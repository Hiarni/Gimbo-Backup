using System.Buffers.Binary;
using System.IO.Hashing;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

internal readonly record struct IndexEntry(ChunkId Id, uint Offset, int StoredLength, int RawLength);

/// <summary>Ein fertiges Pack mit seinen Einträgen (für Indexdateien).</summary>
internal sealed record IndexPack(string Name, long Length, IReadOnlyList<IndexEntry> Entries);

/// <summary>
/// Indexdatei: „GIMBOIDX“, Version u16, Flags u16 (1 = verschlüsselt), dann der Inhalt (verschlüsselt: Nonce + Chiffrat +
/// Tag, Kopf als AAD), am Ende XxHash64 über alles davor. Inhalt: Anzahl Packs u32, je Pack Name (16 Byte), Länge u64,
/// Anzahl u32 und Einträge zu 28 Byte (ChunkId 16, Offset u32, gespeicherte Länge u32, Rohlänge u32).
/// Mehrere Packs je Datei: auf langsamen Zielen (NAS) sind wenige große Dateien viel schneller als viele kleine.
/// </summary>
internal static class IndexFile
{
    private const int HeaderSize = 12;
    private const int EntrySize = 28;
    private const int PackHeadSize = 16 + 8 + 4;

    /// <summary>Einträge je Datei beim Zusammenfassen (≈ 14 MB).</summary>
    public const int MaxEntriesPerFile = 500_000;

    public static byte[] Build(IReadOnlyList<IndexPack> packs, RepoKeys keys)
    {
        long bodyLen = 4;
        foreach (var p in packs) bodyLen += PackHeadSize + (long)p.Entries.Count * EntrySize;
        if (bodyLen > int.MaxValue / 2) throw new InvalidOperationException("Indexdatei zu groß");

        var body = new byte[bodyLen];
        var s = body.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(s, packs.Count);
        int pos = 4;
        foreach (var p in packs)
        {
            Convert.FromHexString(p.Name).CopyTo(s[pos..]);
            BinaryPrimitives.WriteInt64LittleEndian(s[(pos + 16)..], p.Length);
            BinaryPrimitives.WriteInt32LittleEndian(s[(pos + 24)..], p.Entries.Count);
            pos += PackHeadSize;
            foreach (var e in p.Entries)
            {
                e.Id.Write(s[pos..]);
                BinaryPrimitives.WriteUInt32LittleEndian(s[(pos + 16)..], e.Offset);
                BinaryPrimitives.WriteInt32LittleEndian(s[(pos + 20)..], e.StoredLength);
                BinaryPrimitives.WriteInt32LittleEndian(s[(pos + 24)..], e.RawLength);
                pos += EntrySize;
            }
        }

        int payloadLen = (int)bodyLen + (keys.Encrypted ? RepoCrypto.Overhead : 0);
        var file = new byte[HeaderSize + payloadLen + 8];
        RepoFormat.IndexMagic.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), RepoFormat.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(10), (ushort)(keys.Encrypted ? 1 : 0));
        if (keys.Encrypted)
            RepoCrypto.Encrypt(keys.DataKey!, body, file.AsSpan(0, HeaderSize), file.AsSpan(HeaderSize, payloadLen));
        else
            body.CopyTo(file, HeaderSize);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(file.Length - 8), XxHash64.HashToUInt64(file.AsSpan(0, file.Length - 8)));
        return file;
    }

    /// <summary>Liest eine Indexdatei vollständig; bei jedem Fehler InvalidDataException (nichts wird halb übernommen).</summary>
    public static List<IndexPack> Parse(ReadOnlySpan<byte> file, RepoKeys keys)
    {
        if (file.Length < HeaderSize + 8 + 4 || !file[..8].SequenceEqual(RepoFormat.IndexMagic))
            throw new InvalidDataException(L.T("Keine Indexdatei", "Not an index file"));
        if (XxHash64.HashToUInt64(file[..^8]) != BinaryPrimitives.ReadUInt64LittleEndian(file[^8..]))
            throw new InvalidDataException(L.T("Prüfsumme der Indexdatei falsch", "Index file checksum mismatch"));
        if (BinaryPrimitives.ReadUInt16LittleEndian(file[8..]) != RepoFormat.Version)
            throw new InvalidDataException(L.T("Unbekannte Version der Indexdatei", "Unknown index file version"));
        bool enc = (BinaryPrimitives.ReadUInt16LittleEndian(file[10..]) & 1) != 0;
        if (enc != keys.Encrypted)
            throw new InvalidDataException(L.T("Verschlüsselung der Indexdatei passt nicht", "Index file encryption does not match"));

        var payload = file[HeaderSize..^8];
        byte[] body;
        if (enc)
        {
            body = new byte[Math.Max(0, payload.Length - RepoCrypto.Overhead)];
            if (!RepoCrypto.TryDecrypt(keys.DataKey!, payload, file[..HeaderSize], body))
                throw new InvalidDataException(L.T("Indexdatei wurde verändert", "Index file was modified"));
        }
        else body = payload.ToArray();

        var s = new ReadOnlySpan<byte>(body);
        if (s.Length < 4) throw new InvalidDataException("Index zu kurz");
        int packCount = BinaryPrimitives.ReadInt32LittleEndian(s);
        if (packCount < 0) throw new InvalidDataException("Index: Anzahl ungültig");
        int pos = 4;
        var result = new List<IndexPack>(Math.Min(packCount, 100_000));
        for (int p = 0; p < packCount; p++)
        {
            if (pos + PackHeadSize > s.Length) throw new InvalidDataException("Index abgeschnitten");
            string name = Convert.ToHexStringLower(s.Slice(pos, 16));
            long length = BinaryPrimitives.ReadInt64LittleEndian(s[(pos + 16)..]);
            int n = BinaryPrimitives.ReadInt32LittleEndian(s[(pos + 24)..]);
            pos += PackHeadSize;
            if (n < 0 || length < RepoFormat.PackHeaderSize || (long)pos + (long)n * EntrySize > s.Length)
                throw new InvalidDataException("Index: Pack-Angaben ungültig");
            var entries = new IndexEntry[n];
            for (int i = 0; i < n; i++)
            {
                var id = ChunkId.Read(s[pos..]);
                uint off = BinaryPrimitives.ReadUInt32LittleEndian(s[(pos + 16)..]);
                int stored = BinaryPrimitives.ReadInt32LittleEndian(s[(pos + 20)..]);
                int raw = BinaryPrimitives.ReadInt32LittleEndian(s[(pos + 24)..]);
                // Grenzen wie im Eintragskopf: der Index kommt vielleicht von einem fremden NAS, riesige Längen ließen Puffer explodieren
                if (stored < 0 || raw < 0 || raw > RepoFormat.MaxChunkSize || stored > RepoFormat.MaxChunkSize + 1024 || off < RepoFormat.PackHeaderSize || off + (long)RepoFormat.EntryHeaderSize + stored > length)
                    throw new InvalidDataException("Index: Eintrag ungültig");
                entries[i] = new IndexEntry(id, off, stored, raw);
                pos += EntrySize;
            }
            result.Add(new IndexPack(name, length, entries));
        }
        if (pos != s.Length) throw new InvalidDataException("Index: überzählige Daten");
        return result;
    }

    /// <summary>Teilt Packs auf Dateien zu höchstens <see cref="MaxEntriesPerFile"/> Einträgen auf.</summary>
    public static List<List<IndexPack>> Group(IEnumerable<IndexPack> packs)
    {
        var groups = new List<List<IndexPack>>();
        var cur = new List<IndexPack>();
        long n = 0;
        foreach (var p in packs)
        {
            if (cur.Count > 0 && n + p.Entries.Count > MaxEntriesPerFile)
            {
                groups.Add(cur);
                cur = new List<IndexPack>();
                n = 0;
            }
            cur.Add(p);
            n += p.Entries.Count;
        }
        if (cur.Count > 0) groups.Add(cur);
        return groups;
    }
}

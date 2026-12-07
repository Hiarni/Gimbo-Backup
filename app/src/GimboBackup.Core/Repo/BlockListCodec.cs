using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>
/// Binäre Blockliste: „GBL1“, Anzahl (Varint), dann je Block Index-Abstand zum vorigen (Varint, der erste absolut), ChunkId
/// (16 Byte) und Länge (Varint). Teile höchstens 1 MiB; jeder Teil steht für sich und wird wie ein Block gespeichert, also
/// auch entdoppelt (unveränderte Partitionen kosten so fast nichts).
/// </summary>
internal static class BlockListCodec
{
    private static ReadOnlySpan<byte> Magic => "GBL1"u8;

    // Index-Abstand höchstens 10 Byte, Id 16, Länge höchstens 5
    private const int MaxEntry = 10 + 16 + 5;

    public static void Validate(IReadOnlyList<BlockRef> blocks)
    {
        long prev = -1;
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.Index <= prev)
                throw new ArgumentException(L.T("Blockliste muss streng aufsteigend sortiert sein (Index ", "Block list must be strictly ascending (index ")
                    + b.Index + ")", nameof(blocks));
            if (b.Length < 0) throw new ArgumentException("Negative Blocklänge", nameof(blocks));
            prev = b.Index;
        }
    }

    public static List<byte[]> Encode(IReadOnlyList<BlockRef> blocks, int partSize = RepoFormat.BlockListPartSize)
    {
        var parts = new List<byte[]>();
        int i = 0;
        var buf = new byte[partSize];
        Span<byte> head = stackalloc byte[9];
        do
        {
            // Anzahl erst am Ende bekannt: Einträge ab Position 4 + 5 sammeln, Kopf danach davor setzen
            int pos = 9;
            int start = i;
            long prev = 0;
            while (i < blocks.Count && pos + MaxEntry <= partSize)
            {
                var b = blocks[i];
                pos += WriteVarint(buf.AsSpan(pos), (ulong)(i == start ? b.Index : b.Index - prev));
                b.Id.Write(buf.AsSpan(pos));
                pos += 16;
                pos += WriteVarint(buf.AsSpan(pos), (uint)b.Length);
                prev = b.Index;
                i++;
            }
            Magic.CopyTo(head);
            int hl = 4 + WriteVarint(head[4..], (ulong)(i - start));
            var part = new byte[hl + pos - 9];
            head[..hl].CopyTo(part);
            buf.AsSpan(9, pos - 9).CopyTo(part.AsSpan(hl));
            parts.Add(part);
        }
        while (i < blocks.Count);
        return parts;
    }

    /// <summary>Hängt die Einträge eines Teils an; prüft Aufbau und aufsteigende Reihenfolge (auch über Teile hinweg).</summary>
    public static void Decode(ReadOnlySpan<byte> part, List<BlockRef> into)
    {
        if (part.Length < 5 || !part[..4].SequenceEqual(Magic))
            throw new ChunkDataException(L.T("Blockliste: unbekanntes Format", "Block list: unknown format"));
        int pos = 4;
        ulong count = ReadVarint(part, ref pos);
        if (count > (ulong)part.Length) throw new ChunkDataException("Blockliste: Anzahl ungültig");
        long prev = into.Count > 0 ? into[^1].Index : -1;
        for (ulong k = 0; k < count; k++)
        {
            ulong d = ReadVarint(part, ref pos);
            long index = k == 0 ? (long)d : prev + (long)d;
            if (d > long.MaxValue / 2 || index <= prev || (k > 0 && d == 0))
                throw new ChunkDataException("Blockliste: Reihenfolge ungültig");
            if (pos + 16 > part.Length) throw new ChunkDataException("Blockliste abgeschnitten");
            var id = ChunkId.Read(part[pos..]);
            pos += 16;
            ulong len = ReadVarint(part, ref pos);
            if (len > int.MaxValue) throw new ChunkDataException("Blockliste: Länge ungültig");
            into.Add(new BlockRef(index, id, (int)len));
            prev = index;
        }
        if (pos != part.Length) throw new ChunkDataException("Blockliste: überzählige Daten");
    }

    private static int WriteVarint(Span<byte> d, ulong v)
    {
        int n = 0;
        while (v >= 0x80)
        {
            d[n++] = (byte)(v | 0x80);
            v >>= 7;
        }
        d[n++] = (byte)v;
        return n;
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> s, ref int pos)
    {
        ulong v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (pos >= s.Length) throw new ChunkDataException("Blockliste abgeschnitten");
            byte b = s[pos++];
            v |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return v;
        }
        throw new ChunkDataException("Blockliste: Zahl ungültig");
    }
}

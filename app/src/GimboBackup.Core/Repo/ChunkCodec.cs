using System.Buffers;
using System.IO.Hashing;
using GimboBackup.Core.Util;
using ZstdSharp;

namespace GimboBackup.Core.Repo;

/// <summary>Daten eines Eintrags passen nicht (Prüfsumme, Länge, Entschlüsselung). Wird zu RepoCorruptException mit Ort.</summary>
internal sealed class ChunkDataException(string message) : Exception(message);

/// <summary>Inhaltsschlüssel, Kompression und Verschlüsselung; thread-sicher (zstd und AES-GCM je Thread).</summary>
internal sealed class ChunkCodec(RepoKeys keys)
{
    [ThreadStatic] private static Compressor? t_comp;
    [ThreadStatic] private static int t_compLevel;
    [ThreadStatic] private static Decompressor? t_dec;

    public RepoKeys Keys { get; } = keys;

    public bool Encrypted => Keys.Encrypted;

    /// <summary>Stufe der Oberfläche (0 schnell, 1 normal, 2 stark) → zstd-Stufe.</summary>
    public static int ZstdLevel(int compression) => compression switch
    {
        <= 0 => 1,
        1 => 3,
        _ => 9,
    };

    public ChunkId Hash(ReadOnlySpan<byte> data)
    {
        UInt128 h = XxHash128.HashToUInt128(data, Keys.HashSeed);
        return new ChunkId((ulong)(h >> 64), (ulong)h);
    }

    /// <summary>Kopf + Nutzdaten in einen ArrayPool.Shared-Puffer (Rückgabe durch den Aufrufer); unter 3 % Ersparnis roh.</summary>
    public byte[] Encode(ReadOnlySpan<byte> data, ChunkId id, int zstdLevel, out int length, out EntryHeader header)
    {
        int bound = Compressor.GetCompressBound(data.Length);
        const int H = RepoFormat.EntryHeaderSize;
        if (!Keys.Encrypted)
        {
            var buf = ArrayPool<byte>.Shared.Rent(H + Math.Max(bound, data.Length));
            int c = TryCompress(data, buf.AsSpan(H, bound), zstdLevel);
            if (Worth(c, data.Length))
                header = new EntryHeader(id, data.Length, c, EntryFlags.Zstd);
            else
            {
                data.CopyTo(buf.AsSpan(H));
                header = new EntryHeader(id, data.Length, data.Length, EntryFlags.None);
            }
            header.Write(buf);
            length = H + header.StoredLength;
            return buf;
        }

        var tmp = ArrayPool<byte>.Shared.Rent(Math.Max(bound, 1));
        try
        {
            ReadOnlySpan<byte> payload = data;
            var flags = EntryFlags.Encrypted;
            int c = TryCompress(data, tmp.AsSpan(0, bound), zstdLevel);
            if (Worth(c, data.Length))
            {
                payload = tmp.AsSpan(0, c);
                flags |= EntryFlags.Zstd;
            }
            int stored = payload.Length + RepoCrypto.Overhead;
            var buf = ArrayPool<byte>.Shared.Rent(H + stored);
            header = new EntryHeader(id, data.Length, stored, flags);
            header.Write(buf);
            // Kopf als zusätzliche authentifizierte Daten: Längen und Flags lassen sich nicht unbemerkt ändern.
            RepoCrypto.Encrypt(Keys.DataKey!, payload, buf.AsSpan(0, 28), buf.AsSpan(H, stored));
            length = H + stored;
            return buf;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(tmp);
        }
    }

    private static bool Worth(int compressed, int raw) => compressed > 0 && (long)compressed * 100 <= (long)raw * 97;

    private static int TryCompress(ReadOnlySpan<byte> src, Span<byte> dest, int level)
    {
        if (src.Length == 0) return -1;
        try
        {
            if (t_comp == null || t_compLevel != level)
            {
                t_comp?.Dispose();
                t_comp = new Compressor(level);
                t_compLevel = level;
            }
            return t_comp.Wrap(src, dest);
        }
        catch (Exception)
        {
            // Kompression ist nur eine Optimierung: im Zweifel roh speichern.
            return -1;
        }
    }

    /// <summary>Kopf lesen, gegen den Index abgleichen und den Eintrag geprüft entpacken; jeder Fehler als <see cref="ChunkDataException"/>.</summary>
    public EntryHeader DecodeEntry(ReadOnlySpan<byte> entry, int storedLength, int rawLength, ChunkId id, Span<byte> dest)
    {
        if (!EntryHeader.TryRead(entry, out var h))
            throw new ChunkDataException(L.T("Eintragskopf beschädigt", "Entry header damaged"));
        if (h.StoredLength != storedLength || h.RawLength != rawLength)
            throw new ChunkDataException(L.T("Eintrag passt nicht zum Index", "Entry does not match the index"));
        DecodeVerified(entry, h, id, dest);
        return h;
    }

    /// <summary>Entpackt nach <paramref name="dest"/> und liefert den Inhaltsschlüssel; expected null (RebuildIndex): nur berechnen, sonst prüfen.</summary>
    public ChunkId DecodeVerified(ReadOnlySpan<byte> entry, in EntryHeader h, ChunkId? expected, Span<byte> dest)
    {
        if (h.Encrypted != Keys.Encrypted)
            throw new ChunkDataException(L.T("Verschlüsselungs-Kennzeichen passt nicht zur Sicherung", "Encryption flag does not match the backup"));
        if (!h.Encrypted && expected is { } e0 && h.Id != e0)
            throw new ChunkDataException(L.T("Eintrag gehört zu einem anderen Block", "Entry belongs to a different block"));
        if (entry.Length < RepoFormat.EntryHeaderSize + h.StoredLength)
            throw new ChunkDataException(L.T("Eintrag ist abgeschnitten", "Entry is truncated"));
        if (dest.Length < h.RawLength)
            throw new ArgumentException("Zielpuffer zu klein", nameof(dest));

        var payload = entry.Slice(RepoFormat.EntryHeaderSize, h.StoredLength);
        var output = dest[..h.RawLength];
        byte[]? plainBuf = null;
        try
        {
            ReadOnlySpan<byte> plain = payload;
            if (h.Encrypted)
            {
                if (payload.Length < RepoCrypto.Overhead)
                    throw new ChunkDataException(L.T("Verschlüsselter Eintrag zu kurz", "Encrypted entry too short"));
                plainBuf = ArrayPool<byte>.Shared.Rent(Math.Max(1, payload.Length - RepoCrypto.Overhead));
                if (!RepoCrypto.TryDecrypt(Keys.DataKey!, payload, entry[..28], plainBuf))
                    throw new ChunkDataException(L.T("Verschlüsselte Daten wurden verändert oder sind beschädigt", "Encrypted data was modified or is damaged"));
                plain = plainBuf.AsSpan(0, payload.Length - RepoCrypto.Overhead);
            }

            if (h.Compressed)
            {
                int n;
                try
                {
                    t_dec ??= new Decompressor();
                    n = t_dec.Unwrap(plain, output);
                }
                catch (Exception ex)
                {
                    throw new ChunkDataException(L.T("Entpacken fehlgeschlagen: ", "Decompression failed: ") + ex.Message);
                }
                if (n != h.RawLength)
                    throw new ChunkDataException(L.T("Entpackte Länge passt nicht", "Decompressed length does not match"));
            }
            else
            {
                if (plain.Length != h.RawLength)
                    throw new ChunkDataException(L.T("Länge passt nicht", "Length does not match"));
                plain.CopyTo(output);
            }

            var actual = Hash(output);
            if (expected is { } e && actual != e)
                throw new ChunkDataException(L.T("Prüfsumme des Inhalts falsch", "Content checksum mismatch"));
            if (!h.Encrypted && actual != h.Id)
                throw new ChunkDataException(L.T("Prüfsumme des Inhalts falsch", "Content checksum mismatch"));
            return actual;
        }
        finally
        {
            if (plainBuf != null) ArrayPool<byte>.Shared.Return(plainBuf);
        }
    }
}

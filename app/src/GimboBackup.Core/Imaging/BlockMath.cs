using System.Numerics;
using GimboBackup.Core.Disks;

namespace GimboBackup.Core.Imaging;

/// <summary>
/// Abbildung zwischen Clustern eines Dateisystems und Blöcken einer Partition (reine Funktionen). Blöcke sind am
/// Partitionsanfang ausgerichtet, der letzte darf kürzer sein. Cluster beginnen bei DataOffset und müssen nicht auf
/// Blockgrenzen liegen (FAT: Datenbereich hinter den FAT-Tabellen); ein Cluster kann so zwei Blöcke berühren.
/// </summary>
public static class BlockMath
{
    public const int DefaultBlockSize = 1 << 20;

    public static long BlockCount(long length, int blockSize) => length <= 0 ? 0 : (length + blockSize - 1) / blockSize;

    public static int BlockLength(long index, long length, int blockSize)
    {
        long start = index * blockSize;
        if (index < 0 || start >= length) throw new ArgumentOutOfRangeException(nameof(index));
        return (int)Math.Min(blockSize, length - start);
    }

    /// <summary>Blöcke, die den Bytebereich [start, end) berühren (end exklusiv, nicht leer): erster und letzter Block.</summary>
    public static (long First, long Last) BlocksTouching(long start, long end, int blockSize)
    {
        if (end <= start) throw new ArgumentException("leerer Bereich");
        return (start / blockSize, (end - 1) / blockSize);
    }

    /// <summary>Cluster, die den Bytebereich [start, end) der Partition berühren, begrenzt auf [0, clusterCount): [First, End).</summary>
    public static (long First, long End) ClustersTouching(long start, long end, long dataOffset, int clusterSize, long clusterCount)
    {
        long s = Math.Max(start, dataOffset);
        long e = Math.Min(end, DataEnd(dataOffset, clusterSize, clusterCount));
        if (e <= s) return (0, 0);
        return ((s - dataOffset) / clusterSize, Math.Min(clusterCount, (e - dataOffset + clusterSize - 1) / clusterSize));
    }

    /// <summary>Erstes Byte hinter dem letzten Cluster (dahinter liegt z. B. der NTFS-Sicherungs-Bootsektor).</summary>
    public static long DataEnd(long dataOffset, int clusterSize, long clusterCount) => dataOffset + clusterCount * clusterSize;

    /// <summary>Passt die Belegung zur Partition? Sonst wird roh gesichert (lieber zu viel als zu wenig).</summary>
    public static bool FitsPartition(long partitionLength, long dataOffset, int clusterSize, long clusterCount) =>
        clusterSize > 0 && clusterCount >= 0 && dataOffset >= 0 && dataOffset <= partitionLength
        && clusterCount <= (partitionLength - dataOffset) / clusterSize;

    /// <summary>Blockgröße: Zweierpotenz zwischen 4 KiB und 64 MiB und Vielfaches der Sektorgröße.</summary>
    public static void ValidateBlockSize(int blockSize, int sectorSize)
    {
        if (blockSize < 4096 || blockSize > 64 << 20 || !BitOperations.IsPow2(blockSize))
            throw new ArgumentOutOfRangeException(nameof(blockSize), $"Blockgröße {blockSize}: Zweierpotenz zwischen 4 KiB und 64 MiB erwartet");
        if (sectorSize <= 0 || blockSize % sectorSize != 0)
            throw new ArgumentOutOfRangeException(nameof(blockSize), $"Blockgröße {blockSize} ist kein Vielfaches der Sektorgröße {sectorSize}");
    }
}

/// <summary>Menge von Blöcken als Bitfeld (1 Bit je Block: 16 TiB mit 1-MiB-Blöcken = 2 MiB Speicher).</summary>
public sealed class BlockSet
{
    private readonly ulong[] _bits;

    public BlockSet(long blockCount)
    {
        BlockCount = blockCount;
        _bits = new ulong[(blockCount + 63) / 64];
    }

    public long BlockCount { get; }

    public bool this[long block] => (_bits[block >> 6] & (1UL << (int)(block & 63))) != 0;

    public void Set(long block) => _bits[block >> 6] |= 1UL << (int)(block & 63);

    /// <summary>Blöcke [first, last] setzen.</summary>
    public void SetRange(long first, long last)
    {
        if (first < 0 || last >= BlockCount || last < first) throw new ArgumentOutOfRangeException(nameof(first), $"{first}..{last} von {BlockCount}");
        for (long b = first; b <= last;)
        {
            if ((b & 63) == 0 && b + 63 <= last)
            {
                _bits[b >> 6] = ulong.MaxValue;
                b += 64;
            }
            else
            {
                Set(b);
                b++;
            }
        }
    }

    /// <summary>Alle Blöcke setzen, die den Bytebereich [start, end) berühren.</summary>
    public void SetBytes(long start, long end, int blockSize)
    {
        if (end <= start) return;
        var (f, l) = BlockMath.BlocksTouching(start, end, blockSize);
        SetRange(f, Math.Min(l, BlockCount - 1));
    }

    public long Count
    {
        get
        {
            long n = 0;
            foreach (var w in _bits) n += BitOperations.PopCount(w);
            return n;
        }
    }

    /// <summary>Zusammenhängende gesetzte Blöcke in aufsteigender Reihenfolge.</summary>
    public IEnumerable<(long Start, long Count)> Runs()
    {
        long b = 0;
        while (b < BlockCount)
        {
            int wi = (int)(b >> 6);
            ulong w = _bits[wi] >> (int)(b & 63);
            if (w == 0)
            {
                b = ((long)wi + 1) << 6;
                continue;
            }
            b += BitOperations.TrailingZeroCount(w);
            if (b >= BlockCount) yield break;
            long start = b;
            while (b < BlockCount && this[b]) b++;
            yield return (start, b - start);
        }
    }
}

/// <summary>
/// Liest die Cluster-Bitmap eines Volumes in einem gleitenden Fenster (1 MiB Bitmap = 8 Mio. Cluster) statt ganz in den
/// Speicher, und zieht ausgeschlossene Bereiche (Auslagerungsdatei …) ab. Für fortlaufenden Zugriff gebaut; rückwärts geht,
/// lädt aber neu. Nicht thread-sicher (ein Cursor je Thread).
/// </summary>
public sealed class BitmapCursor
{
    private const int WindowBytes = 1 << 20;

    private readonly IVolumeAllocation _alloc;
    private readonly ClusterRange[] _excluded;
    private readonly byte[] _win;
    private long _start = -1;
    private long _valid;

    public BitmapCursor(IVolumeAllocation alloc, IEnumerable<ClusterRange>? excluded = null, int windowBytes = WindowBytes)
    {
        _alloc = alloc;
        _excluded = Merge(excluded ?? []);
        _win = new byte[Math.Max(8, windowBytes - windowBytes % 8)];
    }

    public long ClusterCount => _alloc.ClusterCount;

    /// <summary>Anzahl Bitmap-Abrufe (Tests).</summary>
    public int Loads { get; private set; }

    internal static ClusterRange[] Merge(IEnumerable<ClusterRange> ranges)
    {
        var sorted = ranges.Where(r => r.Count > 0).OrderBy(r => r.Start).ToList();
        var merged = new List<ClusterRange>();
        foreach (var r in sorted)
        {
            if (merged.Count > 0 && r.Start <= merged[^1].End)
            {
                var last = merged[^1];
                merged[^1] = new ClusterRange(last.Start, Math.Max(last.End, r.End) - last.Start);
            }
            else
            {
                merged.Add(r);
            }
        }
        return merged.ToArray();
    }

    private bool Ensure(long c)
    {
        if (_start >= 0 && c >= _start && c < _start + _valid) return true;
        long start = c & ~7L;
        _valid = _alloc.ReadBitmap(start, _win);
        _start = start;
        Loads++;
        ApplyExclusions();
        return c < _start + _valid;
    }

    private void ApplyExclusions()
    {
        long ws = _start, we = _start + _valid;
        // erster Bereich, der hinter ws endet
        int lo = 0, hi = _excluded.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_excluded[mid].End <= ws) lo = mid + 1;
            else hi = mid;
        }
        for (int i = lo; i < _excluded.Length && _excluded[i].Start < we; i++)
            ClearBits(_win, Math.Max(ws, _excluded[i].Start) - ws, Math.Min(we, _excluded[i].End) - ws);
    }

    private static void ClearBits(byte[] b, long from, long to)
    {
        long i = from;
        while (i < to && (i & 7) != 0) b[i >> 3] &= (byte)~(1 << (int)(i++ & 7));
        if (to - i >= 8)
        {
            long bytes = (to - i) / 8;
            Array.Clear(b, (int)(i >> 3), (int)bytes);
            i += bytes * 8;
        }
        while (i < to) b[i >> 3] &= (byte)~(1 << (int)(i++ & 7));
    }

    public bool IsUsed(long c)
    {
        if (c < 0 || c >= _alloc.ClusterCount) return false;
        if (!Ensure(c)) return false;
        long i = c - _start;
        return ((_win[i >> 3] >> (int)(i & 7)) & 1) != 0;
    }

    /// <summary>Ende des Laufs gleichen Zustands ab Cluster c (exklusiv), höchstens <paramref name="limit"/> (≤ ClusterCount).</summary>
    public long RunEnd(long c, long limit)
    {
        limit = Math.Min(limit, _alloc.ClusterCount);
        if (c >= limit) return limit;
        bool state = IsUsed(c);
        byte full = state ? (byte)0xFF : (byte)0x00;
        long pos = c + 1;
        while (pos < limit)
        {
            if (!Ensure(pos)) return limit;
            long winEnd = Math.Min(_start + _valid, limit);
            while (pos < winEnd)
            {
                long i = pos - _start;
                if ((i & 7) == 0 && pos + 8 <= winEnd)
                {
                    // ganze Bytes überspringen
                    if (_win[i >> 3] == full)
                    {
                        pos += 8;
                        continue;
                    }
                }
                bool s = ((_win[i >> 3] >> (int)(i & 7)) & 1) != 0;
                if (s != state) return pos;
                pos++;
            }
        }
        return limit;
    }
}

/// <summary>Welche Blöcke einer Partition gesichert werden und welche Bytes darin zu nullen sind.</summary>
public static class SaveMap
{
    /// <summary>
    /// Zu sichernde Blöcke: alles vor Cluster 0, alles hinter dem letzten Cluster, jeder Block mit einem belegten Cluster und
    /// die Blöcke der Bytes in <paramref name="forcedOffsets"/> (z. B. Anfang der ausgelassenen Ruhezustandsdatei, damit dort
    /// nach dem Wiederherstellen Nullen statt alter Daten stehen). Ohne Belegung: alle Blöcke.
    /// </summary>
    public static BlockSet Compute(long length, int blockSize, IVolumeAllocation? alloc, BitmapCursor? cursor,
        IEnumerable<long>? forcedOffsets, CancellationToken ct, out long usedClusters)
    {
        usedClusters = 0;
        var set = new BlockSet(BlockMath.BlockCount(length, blockSize));
        if (alloc == null || cursor == null)
        {
            if (set.BlockCount > 0) set.SetRange(0, set.BlockCount - 1);
            return set;
        }
        long d = alloc.DataOffset, s = alloc.ClusterSize, count = alloc.ClusterCount;
        long dataEnd = BlockMath.DataEnd(d, alloc.ClusterSize, count);
        set.SetBytes(0, d, blockSize);
        set.SetBytes(dataEnd, length, blockSize);
        long c = 0;
        int n = 0;
        while (c < count)
        {
            if ((++n & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
            long end = cursor.RunEnd(c, count);
            if (cursor.IsUsed(c))
            {
                set.SetBytes(d + c * s, d + end * s, blockSize);
                usedClusters += end - c;
            }
            c = end;
        }
        if (forcedOffsets != null)
            foreach (var o in forcedOffsets)
                if (o >= 0 && o < length) set.Set(o / blockSize);
        return set;
    }

    /// <summary>
    /// Berührt der Bytebereich [start, end) der Partition gesicherte Daten: Bytes vor Cluster 0 oder hinter dem letzten Cluster
    /// oder einen belegten (nicht ausgeschlossenen) Cluster? Sonst liegt er nur in freiem Platz, der ohnehin genullt wird.
    /// </summary>
    public static bool TouchesSavedData(long start, long end, IVolumeAllocation alloc, BitmapCursor cursor)
    {
        if (end <= start) return false;
        long d = alloc.DataOffset;
        if (start < d || end > BlockMath.DataEnd(d, alloc.ClusterSize, alloc.ClusterCount)) return true;
        var (c, c1) = BlockMath.ClustersTouching(start, end, d, alloc.ClusterSize, alloc.ClusterCount);
        if (c >= c1) return true; // kann nicht vorkommen; im Zweifel zählen
        return cursor.IsUsed(c) || cursor.RunEnd(c, c1) < c1;
    }

    /// <summary>
    /// Bytebereiche (relativ zum Block) freier bzw. ausgeschlossener Cluster im Block [blockStart, blockStart + blockLength):
    /// diese werden vor dem Speichern genullt (spart Platz, keine gelöschten Daten im Abbild).
    /// </summary>
    public static void FreeRanges(long blockStart, int blockLength, IVolumeAllocation alloc, BitmapCursor cursor, List<(int Offset, int Length)> output)
    {
        output.Clear();
        long d = alloc.DataOffset;
        int s = alloc.ClusterSize;
        long blockEnd = blockStart + blockLength;
        long ds = Math.Max(blockStart, d);
        long de = Math.Min(blockEnd, BlockMath.DataEnd(d, s, alloc.ClusterCount));
        if (de <= ds) return;
        var (c, c1) = BlockMath.ClustersTouching(ds, de, d, s, alloc.ClusterCount);
        while (c < c1)
        {
            long end = cursor.RunEnd(c, c1);
            if (!cursor.IsUsed(c))
            {
                long bs = Math.Max(d + c * s, ds);
                long be = Math.Min(d + end * s, de);
                if (be > bs)
                {
                    int off = (int)(bs - blockStart);
                    int len = (int)(be - bs);
                    // an den vorigen Bereich anhängen, wenn er direkt davor endet
                    if (output.Count > 0 && output[^1].Offset + output[^1].Length == off) output[^1] = (output[^1].Offset, output[^1].Length + len);
                    else output.Add((off, len));
                }
            }
            c = end;
        }
    }
}

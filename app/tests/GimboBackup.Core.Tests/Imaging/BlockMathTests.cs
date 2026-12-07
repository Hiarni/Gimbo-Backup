using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;

namespace GimboBackup.Core.Tests.Imaging;

public class BlockMathTests
{
    [Theory]
    [InlineData(0, 1 << 20, 0)]
    [InlineData(1, 1 << 20, 1)]
    [InlineData(1 << 20, 1 << 20, 1)]
    [InlineData((1 << 20) + 512, 1 << 20, 2)]
    [InlineData(10L << 40, 1 << 20, 10L << 20)]
    public void BlockCount(long length, int bs, long expected) => Assert.Equal(expected, BlockMath.BlockCount(length, bs));

    [Fact]
    public void LastBlockIsShort()
    {
        long len = 3L * 65536 + 4096;
        Assert.Equal(65536, BlockMath.BlockLength(0, len, 65536));
        Assert.Equal(4096, BlockMath.BlockLength(3, len, 65536));
        Assert.Throws<ArgumentOutOfRangeException>(() => BlockMath.BlockLength(4, len, 65536));
    }

    [Fact]
    public void BlocksAndClustersTouching()
    {
        Assert.Equal((0L, 0L), BlockMath.BlocksTouching(0, 1, 4096));
        Assert.Equal((0L, 1L), BlockMath.BlocksTouching(4095, 4097, 4096));
        Assert.Equal((1L, 1L), BlockMath.BlocksTouching(4096, 8192, 4096));
        // FAT: Cluster 0 bei 0x4400, Cluster 4096 → Block 0 (bis 64 KiB) berührt Cluster 0..12 (Cluster 12 beginnt bei 0x10400)
        Assert.Equal((0L, 12L), BlockMath.ClustersTouching(0, 65536, 0x4400, 4096, 1000));
        Assert.Equal((11L, 28L), BlockMath.ClustersTouching(65536, 131072, 0x4400, 4096, 1000));
        // hinter dem letzten Cluster: nichts
        Assert.Equal((0L, 0L), BlockMath.ClustersTouching(10 * 4096, 11 * 4096, 0, 4096, 10));
        Assert.Equal((9L, 10L), BlockMath.ClustersTouching(9 * 4096, 11 * 4096, 0, 4096, 10));
    }

    [Fact]
    public void FitsPartition()
    {
        Assert.True(BlockMath.FitsPartition(10 * 4096, 0, 4096, 10));
        Assert.False(BlockMath.FitsPartition(10 * 4096, 512, 4096, 10));
        Assert.True(BlockMath.FitsPartition(10 * 4096, 512, 4096, 9));
        Assert.False(BlockMath.FitsPartition(4096, 8192, 4096, 0));
    }

    [Theory]
    [InlineData(4096, 512, true)]
    [InlineData(1 << 20, 4096, true)]
    [InlineData(2048, 512, false)]
    [InlineData(3 << 20, 512, false)]
    [InlineData(4096, 8192, false)]
    public void ValidateBlockSize(int bs, int sector, bool ok)
    {
        if (ok) BlockMath.ValidateBlockSize(bs, sector);
        else Assert.Throws<ArgumentOutOfRangeException>(() => BlockMath.ValidateBlockSize(bs, sector));
    }

    [Fact]
    public void BlockSetRuns()
    {
        var s = new BlockSet(200);
        s.SetRange(0, 0);
        s.SetRange(5, 70);
        s.SetRange(64, 130);
        s.Set(199);
        Assert.Equal(new[] { (0L, 1L), (5L, 126L), (199L, 1L) }, s.Runs().ToArray());
        Assert.Equal(1 + 126 + 1, s.Count);
        Assert.True(s[199]);
        Assert.False(s[4]);
    }

    private static BitmapAllocation RandomBitmap(int seed, long clusters, int cluster = 4096, long dataOffset = 0)
    {
        var a = new BitmapAllocation(cluster, clusters, dataOffset);
        var rnd = new Random(seed);
        long c = 0;
        while (c < clusters)
        {
            long n = Math.Min(clusters - c, rnd.Next(1, rnd.Next(2) == 0 ? 5 : 200));
            if (rnd.Next(2) == 0) a.Set(c, n);
            c += n;
        }
        return a;
    }

    [Theory]
    [InlineData(1, 1000, 16)]
    [InlineData(2, 100_003, 1024)]
    [InlineData(3, 77, 8)]
    public void CursorMatchesNaive(int seed, long clusters, int window)
    {
        var a = RandomBitmap(seed, clusters);
        var excl = new[] { new ClusterRange(10, 5), new ClusterRange(12, 30), new ClusterRange(clusters - 3, 3) };
        var cur = new BitmapCursor(a, excl, window);
        bool Naive(long c) => a.IsUsed(c) && !excl.Any(e => c >= e.Start && c < e.End);
        for (long c = 0; c < clusters; c++) Assert.Equal(Naive(c), cur.IsUsed(c));
        // Läufe
        long pos = 0;
        while (pos < clusters)
        {
            long end = cur.RunEnd(pos, clusters);
            Assert.True(end > pos);
            for (long c = pos; c < end; c++) Assert.Equal(Naive(pos), Naive(c));
            if (end < clusters) Assert.NotEqual(Naive(pos), Naive(end));
            pos = end;
        }
        Assert.True(window >= clusters / 8 || cur.Loads > 1, "Bitmap wird stückweise gelesen");
    }

    [Theory]
    [InlineData(512, 0x4400, 4096)]
    [InlineData(4096, 0, 65536)]
    [InlineData(65536, 4096, 4096)]
    [InlineData(4096, 512 * 7, 1 << 20)]
    public void SaveMapAndFreeRangesMatchNaive(int cluster, long dataOffset, int blockSize)
    {
        long length = 9L * 1024 * 1024 + 3 * 512;
        long clusters = (length - dataOffset) / cluster - 1;
        var a = RandomBitmap(cluster + blockSize, clusters, cluster, dataOffset);
        var excl = new[] { new ClusterRange(clusters / 3, clusters / 10) };
        var set = SaveMap.Compute(length, blockSize, a, new BitmapCursor(a, excl, 64), [dataOffset + (clusters / 3 + 2) * (long)cluster], default, out long used);

        // naiv: Byte muss gesichert werden?
        var must = new bool[length];
        long dataEnd = dataOffset + clusters * cluster;
        for (long i = 0; i < length; i++)
        {
            if (i < dataOffset || i >= dataEnd) { must[i] = true; continue; }
            long c = (i - dataOffset) / cluster;
            must[i] = a.IsUsed(c) && !(c >= excl[0].Start && c < excl[0].End);
        }
        long naiveUsed = 0;
        for (long c = 0; c < clusters; c++) if (a.IsUsed(c) && !(c >= excl[0].Start && c < excl[0].End)) naiveUsed++;
        Assert.Equal(naiveUsed, used);

        var cursor = new BitmapCursor(a, excl, 64);
        var ranges = new List<(int Offset, int Length)>();
        long forcedBlock = (dataOffset + (clusters / 3 + 2) * (long)cluster) / blockSize;
        for (long b = 0; b < set.BlockCount; b++)
        {
            long start = b * blockSize;
            int len = BlockMath.BlockLength(b, length, blockSize);
            bool any = false;
            for (long i = start; i < start + len && !any; i++) any = must[i];
            Assert.Equal(any || b == forcedBlock, set[b]);
            if (!set[b]) continue;
            SaveMap.FreeRanges(start, len, a, cursor, ranges);
            var zero = new bool[len];
            foreach (var (o, l) in ranges)
            {
                Assert.True(o >= 0 && o + l <= len);
                for (int k = o; k < o + l; k++) zero[k] = true;
            }
            for (int k = 0; k < len; k++) Assert.Equal(!must[start + k], zero[k]);
        }
    }

    [Fact]
    public void NoAllocationMeansAllBlocks()
    {
        var set = SaveMap.Compute(5L * 4096 + 512, 4096, null, null, null, default, out _);
        Assert.Equal(6, set.Count);
    }

    [Fact]
    public void BitmapReadIsChunkedForHugeVolumes()
    {
        // mehr als 2^32 Cluster gehen nicht in den Speicher eines Tests; der Cursor arbeitet nur mit Fenstern
        var a = new HugeAllocation((1L << 32) + 1000);
        var cur = new BitmapCursor(a);
        // 2^32 mod 10 = 6, also ist 2^32 + 4 der erste belegte Cluster dahinter
        Assert.True(cur.IsUsed((1L << 32) + 4));
        Assert.False(cur.IsUsed((1L << 32) + 3));
        Assert.Equal((1L << 32) + 5, cur.RunEnd((1L << 32) + 4, a.ClusterCount));
        Assert.Equal((1L << 32) + 14, cur.RunEnd((1L << 32) + 5, a.ClusterCount));
    }

    /// <summary>Nur Cluster mit durch 10 teilbarem Rest belegt, ohne Speicher für die ganze Bitmap.</summary>
    private sealed class HugeAllocation(long count) : IVolumeAllocation
    {
        public int ClusterSize => 4096;
        public long ClusterCount => count;
        public long DataOffset => 0;
        public long ReadBitmap(long start, Span<byte> dest)
        {
            long valid = Math.Clamp(count - start, 0, (long)dest.Length * 8);
            dest.Clear();
            for (long i = 0; i < valid; i++)
                if ((start + i) % 10 == 0) dest[(int)(i >> 3)] |= (byte)(1 << (int)(i & 7));
            return valid;
        }
    }
}

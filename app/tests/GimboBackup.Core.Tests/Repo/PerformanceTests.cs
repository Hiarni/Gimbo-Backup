using System.Buffers.Binary;
using System.Diagnostics;
using GimboBackup.Core.Repo;
using Xunit.Abstractions;

namespace GimboBackup.Core.Tests.Repo;

public class PerformanceTests(ITestOutputHelper output)
{
    private const int BlockSize = 1 << 20;

    // 1 GiB gemischt: ¼ zufällig, ¼ komprimierbar, ¼ Nullen, ¼ Wiederholungen
    private static void Fill(int i, Span<byte> dest, byte[] template)
    {
        switch (i % 4)
        {
            case 0:
            case 3:
                new Random(i - i % 4).NextBytes(dest);
                break;
            case 1:
                template.CopyTo(dest);
                for (int k = 0; k < dest.Length; k += 4096) BinaryPrimitives.WriteInt32LittleEndian(dest[k..], i * 7919 + k);
                break;
            default:
                dest.Clear();
                break;
        }
    }

    [Theory]
    [Trait("Category", "Performance")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneGibMixedWriteAndRead(bool encrypted)
    {
        const int blocks = 1024;
        using var tmp = new TempDir();
        var template = Kit.TextBytes(BlockSize, 42);
        using var repo = Repository.Create(tmp.Path, new RepoCreateOptions { Password = encrypted ? Kit.Password : null, KdfIterations = 1000 });

        var refs = new BlockRef[blocks];
        var sw = Stopwatch.StartNew();
        string id;
        using (var w = repo.BeginWrite())
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, blocks), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (i, ct) =>
            {
                var buf = new byte[BlockSize];
                Fill(i, buf, template);
                var r = await w.PutAsync(buf, ct);
                refs[i] = new BlockRef(i, r.Id, r.Length);
            });
            var list = await w.PutBlockListAsync(refs);
            id = w.Commit(Kit.Manifest(list, blocks, (long)blocks * BlockSize));
        }
        double writeSec = sw.Elapsed.TotalSeconds;
        var m = repo.LoadSnapshot(id);

        sw.Restart();
        using (var reader = repo.OpenReader())
        {
            var back = await reader.ReadBlockListAsync(m.Disks[0].Partitions[0].BlockList);
            await Parallel.ForEachAsync(back, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (b, ct) =>
            {
                var got = new byte[BlockSize];
                var want = new byte[BlockSize];
                await reader.ReadAsync(new ChunkRef(b.Id, b.Length), got, ct);
                Fill((int)b.Index, want, template);
                if (!got.AsSpan().SequenceEqual(want)) Assert.Fail("Block " + b.Index + " weicht ab");
            });
        }
        double readSec = sw.Elapsed.TotalSeconds;

        double mib = blocks * (double)BlockSize / (1 << 20);
        string line = $"{(encrypted ? "verschlüsselt" : "unverschlüsselt")}: 1 GiB schreiben {mib / writeSec:F0} MB/s ({writeSec:F2} s), " +
                      $"lesen+prüfen {mib / readSec:F0} MB/s ({readSec:F2} s), gespeichert {m.StoredBytes / (1 << 20)} MiB, neu {m.NewBytes / (1 << 20)} MiB";
        output.WriteLine(line);

        Assert.True(m.NewBytes < 600L << 20, "Entdoppelung: " + m.NewBytes);
        Assert.True(m.StoredBytes < 340L << 20, "Kompression: " + m.StoredBytes);
    }
}

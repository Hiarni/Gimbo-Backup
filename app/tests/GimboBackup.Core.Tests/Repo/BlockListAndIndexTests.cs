using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Tests.Repo;

public class BlockListAndIndexTests
{
    [Fact]
    public async Task MillionEntryBlockListRoundTripsAndDeduplicates()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 8 << 20);
        using var w = repo.BeginWrite();
        var chunks = new List<ChunkRef>();
        for (int i = 0; i < 1000; i++) chunks.Add(await w.PutAsync(Kit.RandomBytes(64 + i % 50, i)));

        var rnd = new Random(5);
        var blocks = new List<BlockRef>(1_000_000);
        long index = 0;
        for (int i = 0; i < 1_000_000; i++)
        {
            index += 1 + (rnd.Next(10) == 0 ? rnd.Next(1, 100_000) : 0);
            var c = chunks[rnd.Next(chunks.Count)];
            blocks.Add(new BlockRef(index, c.Id, c.Length));
        }
        var parts = await w.PutBlockListAsync(blocks);
        Assert.True(parts.Count > 10, "Teile: " + parts.Count);
        Assert.All(parts, p => Assert.True(p.Length <= 1 << 20));

        long before = w.StoredBytes;
        var again = await w.PutBlockListAsync(blocks);
        Assert.Equal(parts, again);
        Assert.Equal(before, w.StoredBytes);

        var m = Kit.Manifest(parts, blocks.Count, 0);
        var id = w.Commit(m);

        using var reader = repo.OpenReader();
        var back = await reader.ReadBlockListAsync(repo.LoadSnapshot(id).Disks[0].Partitions[0].BlockList);
        Assert.Equal(blocks.Count, back.Count);
        for (int i = 0; i < blocks.Count; i++)
            if (blocks[i] != back[i]) Assert.Fail($"Eintrag {i}: {blocks[i]} != {back[i]}");
    }

    [Fact]
    public void BlockListCodecRejectsGarbage()
    {
        var blocks = Enumerable.Range(0, 5000).Select(i => new BlockRef(i * 3L, new ChunkId((ulong)i, 7), 1 << 20)).ToList();
        var parts = BlockListCodec.Encode(blocks, partSize: 4096);
        Assert.True(parts.Count > 10);
        var list = new List<BlockRef>();
        foreach (var p in parts) BlockListCodec.Decode(p, list);
        Assert.Equal(blocks, list);

        var bad = (byte[])parts[0].Clone();
        bad[0] ^= 1;
        Assert.Throws<ChunkDataException>(() => BlockListCodec.Decode(bad, new List<BlockRef>()));
        Assert.Throws<ChunkDataException>(() => BlockListCodec.Decode(parts[0].AsSpan(0, parts[0].Length - 3), new List<BlockRef>()));
        // Teile in falscher Reihenfolge
        var wrong = new List<BlockRef>();
        BlockListCodec.Decode(parts[1], wrong);
        Assert.Throws<ChunkDataException>(() => BlockListCodec.Decode(parts[0], wrong));
        // leere Liste
        var empty = BlockListCodec.Encode([]);
        Assert.Single(empty);
        var e = new List<BlockRef>();
        BlockListCodec.Decode(empty[0], e);
        Assert.Empty(e);
    }

    [Fact]
    public void ChunkIndexIsCompactAndKeepsFirstAsCanonical()
    {
        var idx = new ChunkIndex();
        int p0 = idx.AddPack("00000000000000000000000000000000", 1000);
        int p1 = idx.AddPack("11111111111111111111111111111111", 1000);
        Assert.Equal(p0, idx.AddPack("00000000000000000000000000000000", 1000));
        var rnd = new Random(1);
        var ids = new ChunkId[300_000];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = new ChunkId((ulong)rnd.NextInt64(), (ulong)rnd.NextInt64());
            idx.Add(ids[i], new ChunkLocation(p0, (uint)(i + 32), i % 1000, i));
        }
        idx.Add(ids[7], new ChunkLocation(p1, 99, 1, 7));
        Assert.Equal(ids.Length + 1, idx.Count);
        Assert.Equal(ids.Length, idx.UniqueCount);
        for (int i = 0; i < ids.Length; i += 997)
        {
            Assert.True(idx.TryGet(ids[i], out var loc));
            Assert.Equal((uint)(i + 32), loc.Offset);
            Assert.Equal(p0, loc.Pack);
        }
        Assert.False(idx.Contains(new ChunkId(1, 1)));
        int canonical = 0, dup = 0;
        idx.ForEach((_, loc, c) =>
        {
            if (c) canonical++;
            else
            {
                dup++;
                Assert.Equal(p1, loc.Pack);
            }
        });
        Assert.Equal(ids.Length, canonical);
        Assert.Equal(1, dup);
    }

    [Fact]
    public void IndexFileRoundTripAndTamperDetection()
    {
        foreach (var keys in new[] { new RepoKeys { HashSeed = 1 }, new RepoKeys { HashSeed = 2, DataKey = new byte[32] } })
        {
            var packs = new List<IndexPack>
            {
                new("0123456789abcdef0123456789abcdef", 5000, [new IndexEntry(new ChunkId(1, 2), 32, 100, 200), new IndexEntry(new ChunkId(3, 4), 164, 10, 10)]),
                new("fedcba9876543210fedcba9876543210", 64, []),
            };
            var file = IndexFile.Build(packs, keys);
            var back = IndexFile.Parse(file, keys);
            Assert.Equal(2, back.Count);
            Assert.Equal(packs[0].Name, back[0].Name);
            Assert.Equal(packs[0].Entries, back[0].Entries);
            for (int i = 0; i < file.Length; i += 7)
            {
                var t = (byte[])file.Clone();
                t[i] ^= 0x01;
                Assert.Throws<InvalidDataException>(() => IndexFile.Parse(t, keys));
            }
        }
    }

    [Fact]
    public void EntryHeaderDetectsDamage()
    {
        var h = new EntryHeader(new ChunkId(5, 6), 1000, 400, EntryFlags.Zstd);
        var b = new byte[32];
        h.Write(b);
        Assert.True(EntryHeader.TryRead(b, out var back));
        Assert.Equal(h, back);
        for (int i = 0; i < 32; i++)
        {
            var t = (byte[])b.Clone();
            t[i] ^= 0x40;
            Assert.False(EntryHeader.TryRead(t, out _));
        }
    }

    [Fact]
    public void UntrustedNumbersFromTheTargetAreRejected()
    {
        // Index mit riesiger Länge (z. B. von einem fremden NAS) und Schlüsseldaten mit absurd vielen Runden: beschädigt
        var keys = new RepoKeys { HashSeed = 1 };
        var huge = new List<IndexPack> { new("0123456789abcdef0123456789abcdef", 1L << 40, [new IndexEntry(new ChunkId(1, 2), 32, 100, int.MaxValue)]) };
        Assert.Throws<InvalidDataException>(() => IndexFile.Parse(IndexFile.Build(huge, keys), keys));

        var enc = RepoCrypto.Create("geheim", "repo", 1000, out _);
        enc.Iterations = 20_000_000;
        Assert.Throws<RepoCorruptException>(() => RepoCrypto.Unlock(enc, "geheim", "repo"));
    }
}

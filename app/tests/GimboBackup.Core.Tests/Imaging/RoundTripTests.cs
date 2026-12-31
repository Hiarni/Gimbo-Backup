using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Imaging;

public class RoundTripTests
{
    private const long MiB = 1 << 20;

    /// <summary>Platte im Stil einer Windows-Systemplatte, verkleinert: EFI (FAT, versetzter Datenbereich), MSR (roh), NTFS, Wiederherstellung.</summary>
    internal static List<TestPartition> SystemLike(int sector, int cluster, int fatCluster)
    {
        long efiOffset = sector == 512 ? 63 * 512 : 6 * 4096; // nicht auf 1 MiB ausgerichtet
        return
        [
            new TestPartition { Offset = efiOffset, Length = 3 * MiB, ClusterSize = fatCluster, DataOffset = sector * 37L, Role = PartitionRole.Efi, FileSystem = "FAT32", UsedFraction = 0.3 },
            new TestPartition { Offset = 4 * MiB, Length = MiB + sector * 3L, Raw = true, Role = PartitionRole.Msr },
            new TestPartition { Offset = 6 * MiB, Length = 20 * MiB + sector * 5L, ClusterSize = cluster, UsedFraction = 0.5 },
            new TestPartition { Offset = 28 * MiB, Length = 7 * MiB - sector, ClusterSize = cluster, Role = PartitionRole.Recovery, UsedFraction = 0.6 },
        ];
    }

    internal static async Task<(ImageBackupResult Result, MemoryChunkStore Store)> Backup(TestDisk disk, ImageBackupOptions? o = null,
        IImageSourceProvider? provider = null, MemoryRunLog? log = null, ImagePlan? plan = null, MemoryChunkStore? store = null,
        CancellationToken ct = default, PauseGate? pause = null, IProgress<RunProgress>? progress = null)
    {
        store ??= new MemoryChunkStore();
        var engine = new ImageBackupEngine(store, provider ?? new TestSourceProvider(disk), o ?? new ImageBackupOptions());
        var r = await engine.RunAsync(plan ?? disk.WholePlan(), progress, pause, log, ct);
        return (r, store);
    }

    internal static void AssertRestored(TestDisk disk, IBlockDevice target, Func<int, long>? targetOffset = null, int[]? only = null)
    {
        for (int i = 0; i < disk.Partitions.Count; i++)
        {
            if (only != null && !only.Contains(i)) continue;
            var orig = disk.ReadPartition(disk.Device, i);
            var restored = disk.ReadPartition(target, i, targetOffset?.Invoke(i) ?? -1);
            var must = disk.MustMatch(i);
            for (long k = 0; k < orig.Length; k++)
            {
                byte want = must[k] ? orig[k] : (byte)0;
                if (restored[k] != want)
                    Assert.Fail($"Partition {i}: Byte {k} ist {restored[k]:X2}, erwartet {want:X2} (gesichert: {must[k]})");
            }
        }
    }

    private static void AssertNoDeletedData(MemoryChunkStore store)
    {
        foreach (var c in store.AllChunks)
            Assert.True(c.AsSpan().IndexOf(TestDisk.DeletedMarker) < 0, "gelöschte Daten im Abbild gefunden");
    }

    [Theory]
    [InlineData(512, 4096, 512, 1 << 20)]
    [InlineData(512, 512, 4096, 1 << 20)]
    [InlineData(512, 65536, 2048, 64 * 1024)]
    [InlineData(4096, 4096, 4096, 1 << 20)]
    [InlineData(4096, 65536, 4096, 4096)]
    [InlineData(512, 4096, 1024, 8192)]
    public async Task WholeDiskRoundTrip(int sector, int cluster, int fatCluster, int blockSize)
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, sector, SystemLike(sector, cluster, fatCluster), seed: cluster + blockSize);
        var log = new MemoryRunLog();
        var (r, store) = await Backup(disk, new ImageBackupOptions { BlockSize = blockSize, Workers = 3 }, log: log);

        Assert.Equal(RunOutcome.Success, r.Outcome);
        var di = Assert.Single(r.Manifest.Disks);
        Assert.Equal(4, di.Partitions.Count);
        Assert.False(di.Partial);
        Assert.Equal("GPT", di.Style);
        Assert.Equal(disk.Info.DiskId, di.DiskId);
        Assert.Equal(sector, di.SectorSize);
        Assert.Equal(new[] { "Efi", "Msr", "Basic", "Recovery" }, di.Partitions.Select(p => p.Role));
        Assert.False(di.Partitions[1].UsedOnly);
        Assert.True(di.Partitions[2].UsedOnly);
        Assert.Equal(r.Manifest.TotalBytes, r.BytesRead);
        Assert.True(r.Manifest.Machine.Length > 0);
        AssertNoDeletedData(store);

        // Wiederherstellen (alte IDs), freie Blöcke werden nicht geschrieben
        var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, sector);
        using (target)
        {
            var t = new FileDiskTarget(target);
            var rr = await new ImageRestoreEngine(store, new RestoreOptions { NewIds = false, Verify = true, Workers = 4 })
                .RestoreDiskAsync(r.Manifest, di, t, log: log);
            Assert.Equal(RunOutcome.Success, rr.Outcome);
            Assert.Equal(0, rr.VerifyErrors);
            Assert.True(t.Prepared && t.Completed);
            Assert.Equal(disk.Info.DiskId, t.AppliedLayout!.DiskId);
            Assert.Equal(disk.Info.Partitions.Select(p => p.Id), t.AppliedLayout.Partitions.Select(p => p.Id));
            Assert.Equal(disk.Info.Partitions.Select(p => p.Offset), t.AppliedLayout.Partitions.Select(p => p.Offset));
            Assert.Equal(r.Manifest.TotalBytes, target.BytesWritten);
            Assert.Equal(target.BytesWritten, rr.BytesWritten);
            AssertRestored(disk, target);
        }
    }

    [Fact]
    public async Task ZeroFreeWritesEverythingAndOverwritesOldData()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        // Partition 2: Cluster 1024..1535 (4–6 MiB) frei, damit es sicher freie Blöcke gibt
        disk.Partitions[2].Allocation!.Set(1024, 512, false);
        var (r, store) = await Backup(disk);
        var di = r.Manifest.Disks[0];

        // Ziel voller Altdaten
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 48 * MiB, 512);
        var junk = new byte[48 * MiB];
        Array.Fill(junk, (byte)0xEE);
        target.Write(0, junk);
        long before = target.BytesWritten;

        // ohne Nullen: freie Blöcke behalten die Altdaten, gesicherte stimmen
        var rr = await new ImageRestoreEngine(store, new RestoreOptions { NewIds = true }).RestoreDiskAsync(r.Manifest, di, new FileDiskTarget(target));
        Assert.Equal(r.Manifest.TotalBytes, target.BytesWritten - before);
        var p2 = disk.ReadPartition(target, 2);
        var map = SaveMap.Compute(disk.Partitions[2].Length, di.Partitions[2].BlockSize, disk.Partitions[2].Allocation, new BitmapCursor(disk.Partitions[2].Allocation!), null, default, out _);
        long firstFree = Enumerable.Range(0, (int)map.BlockCount).First(b => !map[b]);
        Assert.Equal(0xEE, p2[firstFree * di.Partitions[2].BlockSize]);

        // mit Nullen: alles beschrieben, Ergebnis wie auf leerem Ziel
        before = target.BytesWritten;
        rr = await new ImageRestoreEngine(store, new RestoreOptions { NewIds = true, ZeroFree = true }).RestoreDiskAsync(r.Manifest, di, new FileDiskTarget(target));
        Assert.Equal(di.Partitions.Sum(p => p.Length), target.BytesWritten - before);
        AssertRestored(disk, target);
    }

    [Fact]
    public async Task NewIdsDifferFromOriginal()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 64 * MiB, 512); // größer: Rest bleibt frei
        var t = new FileDiskTarget(target);
        var rr = await new ImageRestoreEngine(store, new RestoreOptions { NewIds = true }).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], t);
        Assert.NotEqual(disk.Info.DiskId, t.AppliedLayout!.DiskId);
        Assert.All(t.AppliedLayout.Partitions, p => Assert.DoesNotContain(p.Id, disk.Info.Partitions.Select(x => x.Id)));
        Assert.Equal(t.AppliedLayout.Partitions.Count, t.AppliedLayout.Partitions.Select(p => p.Id).Distinct().Count());
        Assert.Equal(disk.Info.Partitions.Select(p => (p.Offset, p.Length, p.Type, p.Attributes)), t.AppliedLayout.Partitions.Select(p => (p.Offset, p.Length, p.Type, p.Attributes)));
        AssertRestored(disk, target);
    }

    [Fact]
    public async Task SmallerTargetOnlyIfLastPartitionFits()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        var di = r.Manifest.Disks[0];
        long need = RestoreLayout.RequiredSize(di);
        Assert.Equal(35 * MiB - 512 + 33 * 512, need);

        using (var fits = FileBlockDevice.Create(tmp.File("fits.img"), need, 512))
        {
            await new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, di, new FileDiskTarget(fits));
            AssertRestored(disk, fits);
        }
        using var small = FileBlockDevice.Create(tmp.File("small.img"), need - 512, 512);
        var t = new FileDiskTarget(small);
        var ex = await Assert.ThrowsAsync<RestoreLayoutException>(() => new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, di, t));
        Assert.Equal("too-small", ex.Code);
        Assert.False(t.Prepared);
        Assert.Equal(0, small.BytesWritten);
    }

    [Fact]
    public async Task ResultIndependentOfWorkerCount()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        string? first = null;
        foreach (int w in new[] { 1, 2, 7, 16 })
        {
            var (r, store) = await Backup(disk, new ImageBackupOptions { Workers = w, BlockSize = 64 * 1024, ReadSize = 256 * 1024 });
            var lists = new List<string>();
            foreach (var p in r.Manifest.Disks[0].Partitions)
            {
                var blocks = await store.ReadBlockListAsync(p.BlockList);
                lists.Add(string.Join(",", blocks.Select(b => $"{b.Index}:{b.Id}:{b.Length}")) + "|" + string.Join(",", p.BlockList.Select(c => c.Id)));
            }
            string all = string.Join("\n", lists);
            first ??= all;
            Assert.Equal(first, all);
        }
    }

    [Theory]
    [InlineData(23)] // CRC
    [InlineData(1117)] // E/A-Gerätefehler: einzelne Stellen bleiben eine Warnung
    public async Task BadSectorsAreZeroedAndReported(int error)
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var faulty = new FaultyDevice(disk.Device) { BadSectorError = error };
        // zwei defekte Sektoren in belegten Clustern der NTFS-Partition und einer im Kopf der EFI-Partition
        var p2 = disk.Partitions[2];
        long used1 = Enumerable.Range(0, (int)p2.ClusterCount).First(c => p2.Allocation!.IsUsed(c) && c > 100);
        long bad1 = (p2.Offset + used1 * p2.ClusterSize) / 512 + 3;
        long bad2 = bad1 + 1;
        long bad3 = disk.Partitions[0].Offset / 512 + 5;
        faulty.BadSectors.UnionWith([bad1, bad2, bad3]);
        var log = new MemoryRunLog();
        var (r, store) = await Backup(disk, provider: new TestSourceProvider(disk, faulty), log: log);

        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.Equal(3, r.UnreadableRanges);
        Assert.Equal(3 * 512, r.UnreadableBytes);
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains($"{bad3 * 512:N0}"));
        Assert.True(r.Manifest.Meta.ContainsKey(ImageMeta.UnreadableKey));

        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        await new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target));
        var orig = new byte[512];
        var got = new byte[512];
        foreach (var s in new[] { bad1, bad2, bad3 })
        {
            target.Read(s * 512, got);
            Assert.All(got, b => Assert.Equal(0, b));
        }
        // Nachbarsektor unversehrt
        disk.Device.Read((bad2 + 1) * 512, orig);
        target.Read((bad2 + 1) * 512, got);
        Assert.Equal(orig, got);
    }

    [Fact]
    public async Task BadSectorsInFreeSpaceDoNotCount()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var faulty = new FaultyDevice(disk.Device);
        // defekter Sektor in einem freien Cluster eines Blocks, der wegen belegter Nachbarn gesichert wird
        var p2 = disk.Partitions[2];
        var a = p2.Allocation!;
        long BlockOf(long c) => (p2.DataOffset + c * p2.ClusterSize) / MiB;
        long free = Enumerable.Range(0, (int)p2.ClusterCount).First(c => !a.IsUsed(c)
            && Enumerable.Range(0, (int)p2.ClusterCount).Any(u => a.IsUsed(u) && BlockOf(u) == BlockOf(c)));
        long bad = (p2.Offset + p2.DataOffset + free * p2.ClusterSize) / 512 + 2;
        faulty.BadSectors.Add(bad);
        var log = new MemoryRunLog();
        var (r, store) = await Backup(disk, provider: new TestSourceProvider(disk, faulty), log: log);

        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(0, r.UnreadableRanges);
        Assert.False(r.Manifest.Meta.ContainsKey(ImageMeta.UnreadableKey));
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        await new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target));
        AssertRestored(disk, target);
    }

    [Fact]
    public void TouchesSavedDataChecksUsedClustersAndEdges()
    {
        var a = new BitmapAllocation(4096, 100, dataOffset: 8192);
        a.Set(10, 5);
        var cursor = new BitmapCursor(a, [new ClusterRange(12, 1)]);
        long C(long c) => 8192 + c * 4096;
        Assert.True(SaveMap.TouchesSavedData(0, 512, a, cursor)); // vor Cluster 0
        Assert.True(SaveMap.TouchesSavedData(C(100), C(100) + 512, a, cursor)); // hinter dem letzten Cluster
        Assert.True(SaveMap.TouchesSavedData(C(10), C(10) + 512, a, cursor)); // belegt
        Assert.True(SaveMap.TouchesSavedData(C(9) + 3584, C(10) + 512, a, cursor)); // reicht in den belegten hinein
        Assert.False(SaveMap.TouchesSavedData(C(9), C(9) + 512, a, cursor)); // frei
        Assert.False(SaveMap.TouchesSavedData(C(12), C(12) + 4096, a, cursor)); // ausgeschlossen
        Assert.False(SaveMap.TouchesSavedData(C(20), C(30), a, cursor));
    }

    [Fact]
    public async Task LostDeviceFailsTheBackup()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var faulty = new FaultyDevice(disk.Device) { LoseAfterReads = 3 };
        var ex = await Assert.ThrowsAsync<IOException>(() => Backup(disk, provider: new TestSourceProvider(disk, faulty)));
        Assert.Contains("1167", ex.Message + ex.InnerException?.Message);
    }

    [Fact]
    public async Task LostDiskStopsTheOtherDisksToo()
    {
        using var tmp = new TempDir();
        TestPartition[] parts = [new() { Offset = MiB, Length = 36 * MiB, ClusterSize = 4096, UsedFraction = 1.0 }];
        using var a = new TestDisk(tmp.File("a.img"), 40 * MiB, 512, parts, seed: 1);
        using var b = new TestDisk(tmp.File("b.img"), 40 * MiB, 512, [new() { Offset = MiB, Length = 36 * MiB, ClusterSize = 4096, UsedFraction = 1.0 }], seed: 2);
        b.Info.Number = 8;
        var o = new ImageBackupOptions { BlockSize = 64 * 1024 };
        var plan = a.WholePlan();
        plan.Disks.AddRange(b.WholePlan().Disks);

        var count = new SlowDevice(b.Device, TimeSpan.Zero);
        await Backup(b, o, provider: new TestSourceProvider(b, count));
        int all = count.Reads;
        Assert.True(all > 6, "Lesevorgänge: " + all);

        var slow = new SlowDevice(b.Device, TimeSpan.FromMilliseconds(300));
        var both = new TwoDisks(a.Info, new TestSourceProvider(a, new FaultyDevice(a.Device) { LoseAfterReads = 0 }), new TestSourceProvider(b, slow));
        var ex = await Assert.ThrowsAsync<IOException>(() => Backup(a, o, provider: both, plan: plan));
        Assert.Contains("1167", ex.Message + ex.InnerException?.Message);
        Assert.True(slow.Reads <= 3, $"{slow.Reads} von {all} gelesen");
    }

    private sealed class TwoDisks(DiskInfo first, IImageSourceProvider a, IImageSourceProvider b) : IImageSourceProvider
    {
        public Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;

        public PartitionSource Open(PlannedPartition partition, ImageBackupOptions options, IRunLog? log) => (partition.Disk == first ? a : b).Open(partition, options, log);

        public byte[]? ReadDiskHead(DiskInfo disk, int length) => (disk == first ? a : b).ReadDiskHead(disk, length);
    }

    private sealed class SlowDevice(IBlockDevice inner, TimeSpan delay) : IBlockDevice
    {
        private int _reads;

        public int Reads => _reads;
        public string Name => inner.Name;
        public long Length => inner.Length;
        public int SectorSize => inner.SectorSize;
        public bool CanWrite => false;

        public void Read(long offset, Span<byte> dest)
        {
            Interlocked.Increment(ref _reads);
            Thread.Sleep(delay);
            inner.Read(offset, dest);
        }

        public void Write(long offset, ReadOnlySpan<byte> data) => throw new NotSupportedException();
        public void Flush() { }
        public void Dispose() { }
    }

    [Fact]
    public async Task CancelBeforeWritingSaysNothingWasChanged()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var before = new byte[MiB];
        Array.Fill(before, (byte)0xAB);
        target.Write(0, before);
        await Assert.ThrowsAsync<RestoreUntouchedException>(() => new ImageRestoreEngine(new CancelledLists(store))
            .RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target)));
        var now = new byte[MiB];
        target.Read(0, now);
        Assert.Equal(before, now);
    }

    /// <summary>Der Benutzer bricht ab, während die Blocklisten vom NAS geladen werden.</summary>
    private sealed class CancelledLists(IChunkSource inner) : IChunkSource
    {
        public ValueTask ReadAsync(ChunkRef chunk, Memory<byte> dest, CancellationToken ct = default) => inner.ReadAsync(chunk, dest, ct);

        public ValueTask<IReadOnlyList<BlockRef>> ReadBlockListAsync(IReadOnlyList<ChunkRef> parts, CancellationToken ct = default) => throw new OperationCanceledException();

        public bool Has(ChunkId id) => inner.Has(id);
    }

    [Fact]
    public async Task DiskThatFailsEveryReadAbortsInsteadOfZeroFilling()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        // ab der NTFS-Partition antwortet der Adapter auf alles mit 1117: Abbruch, kein Stand aus Nullen mit Warnung
        var faulty = new FaultyDevice(disk.Device) { FailFrom = disk.Partitions[2].Offset };
        await Assert.ThrowsAsync<IOException>(() => Backup(disk, new ImageBackupOptions { MaxDeadBytes = 1 }, provider: new TestSourceProvider(disk, faulty)));
    }

    [Fact]
    public async Task FailureWhileWritingSaysTheTargetIsPartlyWritten()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk, new ImageBackupOptions { BlockSize = 64 * 1024 });
        // ein Datenblock wird erst beim Schreiben gelesen: die Blocklisten sind heil, das Ziel ist schon verändert
        var data = store.AllChunks.OrderByDescending(c => c.Length).First();
        data[0] ^= 0xFF;
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var ex = await Assert.ThrowsAnyAsync<IOException>(() => new ImageRestoreEngine(store, new RestoreOptions { Workers = 2 })
            .RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target)));
        Assert.True(ex.Message.Contains("teilweise") || ex.Message.Contains("partly"), ex.Message);
    }

    [Fact]
    public async Task CancelStopsQuickly()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var store = new MemoryChunkStore { PutDelay = TimeSpan.FromMilliseconds(20) };
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p.Phase == RunPhase.Backup && p.Items >= 5) cts.Cancel(); });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Backup(disk, new ImageBackupOptions { Workers = 2, BlockSize = 64 * 1024 }, store: store, ct: cts.Token, progress: progress));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10));
        Assert.True(store.Puts < 200);
    }

    [Fact]
    public async Task PauseHoldsAndResumeFinishes()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var store = new MemoryChunkStore();
        var pause = new PauseGate();
        pause.Pause();
        var task = Backup(disk, new ImageBackupOptions { Workers = 2 }, store: store, pause: pause);
        await Task.Delay(400);
        Assert.False(task.IsCompleted);
        Assert.Equal(0, store.Puts);
        pause.Resume();
        var (r, _) = await task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(RunOutcome.Success, r.Outcome);
    }

    [Fact]
    public async Task ProgressCountsBytes()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var reports = new List<RunProgress>();
        var (r, _) = await Backup(disk, progress: new SyncProgress(p => { lock (reports) reports.Add(p); }));
        var last = reports.Last();
        Assert.Equal(RunPhase.Done, last.Phase);
        Assert.Equal(r.BytesRead, last.Done);
        Assert.Equal(last.Total, last.Done);
        Assert.Contains(reports, p => p.Phase == RunPhase.Scan);
    }

    [Fact]
    public async Task ExcludedFilesAreZeroedButFirstBlockKept()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition> { new() { Offset = MiB, Length = 16 * MiB, ClusterSize = 4096, UsedFraction = 1.0 } };
        using var disk = new TestDisk(tmp.File("src.img"), 20 * MiB, 512, parts);
        // „hiberfil.sys“: Cluster 1024..2047 (4 MiB ab Byte 4 MiB), komplett belegt
        var provider = new TestSourceProvider(disk);
        var skip = new PartitionSource(disk.Device, parts[0].Offset, parts[0].Length, parts[0].Allocation);
        GimboBackup.Core.Disks.Vss.ShadowImageSourceProvider.Exclude(skip, parts[0].Allocation!, [new ClusterRange(1024, 1024)]); // wie Auslagerungsdatei und Schattenkopien
        provider.Excluded.AddRange(skip.Excluded);
        provider.Forced.AddRange(skip.ForcedOffsets);
        var (r, store) = await Backup(disk, provider: provider);
        var p = r.Manifest.Disks[0].Partitions[0];
        var blocks = await store.ReadBlockListAsync(p.BlockList);
        // Blöcke 4..7 (4–8 MiB) sind ausgelassen, außer Block 4 (erster Block der Datei, genullt)
        Assert.Contains(blocks, b => b.Index == 4);
        Assert.DoesNotContain(blocks, b => b.Index is 5 or 6 or 7);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 20 * MiB, 512);
        var junk = new byte[20 * MiB];
        Array.Fill(junk, (byte)0xAB);
        target.Write(0, junk);
        await new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target));
        var head = new byte[4096];
        target.Read(MiB + 4 * MiB, head);
        Assert.All(head, b => Assert.Equal(0, b));
        var orig = new byte[4096];
        disk.Device.Read(MiB + 8 * MiB, orig);
        target.Read(MiB + 8 * MiB, head);
        Assert.Equal(orig, head);
    }

    private sealed class HookedPartition(DeviceRegionTarget inner, IBlockDevice device, Action prepare) : IRestorePartitionTarget
    {
        public string Name => inner.Name;
        public IBlockDevice Device => device;
        public long Offset => inner.Offset;
        public long Length => inner.Length;
        public void Prepare(IRunLog? log) => prepare();
        public void Complete(IRunLog? log) => inner.Complete(log);
        public void Dispose() => inner.Dispose();
    }

    [Fact]
    public async Task PartitionFailureSaysWhetherTheTargetWasTouched()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        var di = r.Manifest.Disks[0];
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 64 * MiB, 512);
        var region = new DeviceRegionTarget(target, 10 * MiB, 30 * MiB);
        Task<IOException> Fail(IBlockDevice device, Action prepare) => Assert.ThrowsAsync<IOException>(() =>
            new ImageRestoreEngine(store).RestorePartitionAsync(di, di.Partitions[2], new HookedPartition(region, device, prepare)));
        static bool Partly(Exception ex) => ex.Message.Contains("teilweise") || ex.Message.Contains("partly");

        // Sperren scheitert (Laufwerk in Benutzung): das Ziel ist unversehrt, die Meldung darf nichts anderes behaupten
        var busy = await Fail(target, () => throw new IOException("Laufwerk wird noch benutzt"));
        Assert.False(Partly(busy), busy.Message);
        // schon das erste Schreiben scheitert: ab da gilt es als beschrieben
        var broken = await Fail(new ReadOnlyDevice(target), () => { });
        Assert.True(Partly(broken), broken.Message);
    }

    private sealed class ReadOnlyDevice(IBlockDevice inner) : IBlockDevice
    {
        public string Name => inner.Name;
        public long Length => inner.Length;
        public int SectorSize => inner.SectorSize;
        public bool CanWrite => true;
        public void Read(long offset, Span<byte> dest) => inner.Read(offset, dest);
        public void Write(long offset, ReadOnlySpan<byte> data) => throw new IOException("Gerät nicht bereit");
        public void Flush() { }
        public void Dispose() { }
    }

    [Fact]
    public async Task CancelWhileLockingLeavesTheTargetUntouched()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        var di = r.Manifest.Disks[0];
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 64 * MiB, 512);
        var before = new byte[64 * MiB];
        Array.Fill(before, (byte)0xAB);
        target.Write(0, before);

        using var a = new CancellationTokenSource();
        await Assert.ThrowsAsync<RestoreUntouchedException>(() => new ImageRestoreEngine(store).RestorePartitionAsync(di, di.Partitions[2],
            new HookedPartition(new DeviceRegionTarget(target, 10 * MiB, 30 * MiB), target, a.Cancel), ct: a.Token));
        using var b = new CancellationTokenSource();
        var whole = new HookedDisk(target, b.Cancel);
        await Assert.ThrowsAsync<RestoreUntouchedException>(() => new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, di, whole, ct: b.Token));
        Assert.False(whole.LayoutWritten);

        var now = new byte[64 * MiB];
        target.Read(0, now);
        Assert.True(before.AsSpan().SequenceEqual(now));
    }

    private sealed class HookedDisk(IBlockDevice device, Action prepare) : IRestoreDiskTarget
    {
        public bool LayoutWritten { get; private set; }
        public string Name => device.Name;
        public IBlockDevice Device => device;
        public bool AllowPartial => false;
        public void Prepare(IRunLog? log) => prepare();
        public void ApplyLayout(DiskLayout layout, IRunLog? log) => LayoutWritten = true;
        public void Complete(IRunLog? log) { }
        public void Dispose() { }
    }

    [Fact]
    public async Task PartitionRestoreIntoBiggerPartition()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        var di = r.Manifest.Disks[0];
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 64 * MiB, 512);
        long offset = 10 * MiB + 512 * 9;
        var t = new DeviceRegionTarget(target, offset, 30 * MiB);
        var rr = await new ImageRestoreEngine(store).RestorePartitionAsync(di, di.Partitions[2], t);
        Assert.Equal(RunOutcome.Success, rr.Outcome);
        AssertRestored(disk, target, _ => offset, only: [2]);

        var tooSmall = new DeviceRegionTarget(target, offset, di.Partitions[2].Length - 512);
        var ex = await Assert.ThrowsAsync<RestoreRefusedException>(() => new ImageRestoreEngine(store).RestorePartitionAsync(di, di.Partitions[2], tooSmall));
        Assert.Equal("partition-too-small", ex.Issues[0].Code);
    }

    [Fact]
    public async Task PartialImageOnlyToNewVhdx()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var plan = new ImagePlan();
        var pd = new PlannedDisk { Disk = disk.Info, Whole = false };
        pd.Partitions.Add(disk.Planned(2));
        plan.Disks.Add(pd);
        var (r, store) = await Backup(disk, plan: plan);
        var di = r.Manifest.Disks[0];
        Assert.True(di.Partial);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        await Assert.ThrowsAsync<RestoreRefusedException>(() => new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, di, new FileDiskTarget(target)));
        Assert.Equal(0, target.BytesWritten);
        var t = new FileDiskTarget(target, allowPartial: true);
        await new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, di, t);
        Assert.Single(t.AppliedLayout!.Partitions);
        AssertRestored(disk, target, only: [2]);
    }

    [Fact]
    public async Task MissingChunkFailsBeforeAnythingIsWritten()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        var di = r.Manifest.Disks[0];
        // Blockliste einer Partition entfernen: Fehler vor dem ersten Schreiben
        store.Remove(di.Partitions[3].BlockList[0].Id);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var t = new FileDiskTarget(target);
        await Assert.ThrowsAsync<RepoCorruptException>(() => new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, di, t));
        Assert.False(t.Prepared);
        Assert.Equal(0, target.BytesWritten);
    }

    [Fact]
    public async Task MissingDataChunkStopsRestore()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        var di = r.Manifest.Disks[0];
        var blocks = await store.ReadBlockListAsync(di.Partitions[2].BlockList);
        store.Remove(blocks[blocks.Count / 2].Id);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var t = new FileDiskTarget(target);
        // Vorprüfung: nichts schreiben, solange ein Block fehlt
        await Assert.ThrowsAsync<RepoCorruptException>(() => new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, di, t));
        Assert.False(t.Prepared);
        Assert.Equal(0, target.BytesWritten);
    }

    [Fact]
    public async Task MissingPackInRepositoryFailsBeforeAnythingIsWritten()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        using var repo = Tests.Repo.Kit.Create(tmp.File("repo"), packSize: 64 * 1024);
        SnapshotManifest m;
        using (var w = repo.BeginWrite())
        {
            m = (await new ImageBackupEngine(w, new TestSourceProvider(disk), new ImageBackupOptions()).RunAsync(disk.WholePlan())).Manifest;
            w.Commit(m);
        }
        var di = m.Disks[0];
        string PackOf(ChunkId id) => repo.Index.TryGet(id, out var loc) ? repo.Index.GetPack(loc.Pack).Name : "";
        using var reader = repo.OpenReader();
        // ein Pack nur mit Inhalt (ohne Blocklisten) verschwindet
        var listPacks = di.Partitions.SelectMany(p => p.BlockList).Select(c => PackOf(c.Id)).ToHashSet();
        var blocks = await reader.ReadBlockListAsync(di.Partitions[2].BlockList);
        File.Delete(RepoFormat.PackPath(repo.Folder, blocks.Select(b => PackOf(b.Id)).First(p => !listPacks.Contains(p))));

        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var t = new FileDiskTarget(target);
        await Assert.ThrowsAsync<RepoCorruptException>(() => new ImageRestoreEngine(reader).RestoreDiskAsync(m, di, t));
        Assert.False(t.Prepared);
        Assert.Equal(0, target.BytesWritten);
    }

    [Fact]
    public async Task VerifyDetectsBadWrite()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var faulty = new FaultyDevice(target) { CorruptWriteAt = disk.Partitions[2].Offset + 100 };
        var log = new MemoryRunLog();
        var rr = await new ImageRestoreEngine(store, new RestoreOptions { Verify = true }).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(faulty), log: log);
        Assert.Equal(RunOutcome.Failed, rr.Outcome);
        Assert.Equal(1, rr.VerifyErrors);
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Error);
    }

    [Fact]
    public async Task MbrDiskKeepsBootCode()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition>
        {
            new() { Offset = MiB, Length = 8 * MiB, ClusterSize = 4096 },
            new() { Offset = 9 * MiB, Length = 8 * MiB, ClusterSize = 4096 },
        };
        using var disk = new TestDisk(tmp.File("src.img"), 20 * MiB, 512, parts, style: DiskStyle.Mbr);
        var mbr = new byte[512];
        new Random(5).NextBytes(mbr);
        disk.Device.Write(0, mbr);
        var (r, store) = await Backup(disk);
        Assert.Equal("MBR", r.Manifest.Disks[0].Style);
        Assert.True(r.Manifest.Meta.ContainsKey(ImageMeta.MbrCodeKey(7)));
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 20 * MiB, 512);
        var t = new FileDiskTarget(target);
        await new ImageRestoreEngine(store, new RestoreOptions { NewIds = true }).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], t);
        var got = new byte[512];
        target.Read(0, got);
        Assert.Equal(mbr.AsSpan(0, 440).ToArray(), got.AsSpan(0, 440).ToArray());
        Assert.NotEqual(disk.Info.Signature, t.AppliedLayout!.Signature);
        Assert.NotEqual(0u, t.AppliedLayout.Signature);
        AssertRestored(disk, target);
    }

    [Fact]
    public async Task MbrWithExtendedPartitionsIsNotRestoredAsDisk()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition> { new() { Offset = MiB, Length = 8 * MiB, ClusterSize = 4096 } };
        using var disk = new TestDisk(tmp.File("src.img"), 20 * MiB, 512, parts, style: DiskStyle.Mbr);
        disk.Info.Partitions[0].IsLogical = true;
        var (r, store) = await Backup(disk);
        Assert.Equal("1", r.Manifest.Meta[ImageMeta.ExtendedKey(7)]);
        Assert.Equal(RunOutcome.Warning, r.Outcome); // schon beim Sichern sagen, nicht erst, wenn die Platte kaputt ist
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 20 * MiB, 512);
        var ex = await Assert.ThrowsAsync<RestoreLayoutException>(() => new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target)));
        Assert.Equal("mbr-extended", ex.Code);
        // partitionsweise geht
        var di = r.Manifest.Disks[0];
        await new ImageRestoreEngine(store).RestorePartitionAsync(di, di.Partitions[0], new DeviceRegionTarget(target, MiB, 8 * MiB));
        AssertRestored(disk, target);
    }

    [Fact]
    public async Task SectorSizeMismatchIsRefused()
    {
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, SystemLike(512, 4096, 512));
        var (r, store) = await Backup(disk);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 4096);
        var ex = await Assert.ThrowsAsync<RestoreLayoutException>(() => new ImageRestoreEngine(store).RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target)));
        Assert.Equal("sector-size", ex.Code);
    }

    [Fact]
    public async Task AllocationThatDoesNotFitFallsBackToRaw()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition> { new() { Offset = MiB, Length = 4 * MiB, ClusterSize = 4096 } };
        using var disk = new TestDisk(tmp.File("src.img"), 8 * MiB, 512, parts);
        var provider = new WrongAllocationProvider(disk);
        var log = new MemoryRunLog();
        var (r, _) = await Backup(disk, provider: provider, log: log);
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.False(r.Manifest.Disks[0].Partitions[0].UsedOnly);
        Assert.Equal(4 * MiB, r.BytesRead);
    }

    private sealed class WrongAllocationProvider(TestDisk disk) : IImageSourceProvider
    {
        public Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;
        public PartitionSource Open(PlannedPartition p, ImageBackupOptions o, IRunLog? log) =>
            new(disk.Device, p.Partition.Offset, p.Partition.Length, new BitmapAllocation(4096, 2000, 0));
        public byte[]? ReadDiskHead(DiskInfo d, int length) => null;
    }
}

/// <summary>Progress ohne SynchronizationContext-Umweg: ruft sofort auf.</summary>
public sealed class SyncProgress(Action<RunProgress> action) : IProgress<RunProgress>
{
    public void Report(RunProgress value) => action(value);
}

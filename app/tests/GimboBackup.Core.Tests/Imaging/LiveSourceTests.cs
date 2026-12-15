using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Imaging;

/// <summary>Direkt gelesene Volumes ohne Schattenkopie, festgehaltene Belegung, fehlender MBR-Bootcode.</summary>
public class LiveSourceTests
{
    private const long MiB = 1 << 20;

    /// <summary>Wie <see cref="TestSourceProvider"/>, aber mit Warnungen je Quelle und wahlweise ohne lesbaren MBR.</summary>
    private sealed class WarningProvider(TestDisk disk, string? warning, bool headReadable, string? recheck = null) : IImageSourceProvider
    {
        private readonly TestSourceProvider _inner = new(disk);

        public Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;

        public PartitionSource Open(PlannedPartition p, ImageBackupOptions o, IRunLog? log)
        {
            var src = _inner.Open(p, o, log);
            if (warning != null) src.Warnings.Add(warning);
            src.Recheck = () => recheck;
            return src;
        }

        public byte[]? ReadDiskHead(DiskInfo d, int length) => headReadable ? _inner.ReadDiskHead(d, length) : null;
    }

    [Fact]
    public async Task SourceWarningMakesRunAWarning()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition> { new() { Offset = MiB, Length = 8 * MiB, ClusterSize = 4096, FileSystem = "exFAT" } };
        using var disk = new TestDisk(tmp.File("src.img"), 12 * MiB, 512, parts);
        var log = new MemoryRunLog();
        var (r, _) = await RoundTripTests.Backup(disk, provider: new WarningProvider(disk, "ohne Schattenkopie gesichert", true), log: log);
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains("ohne Schattenkopie"));

        var (ok, _) = await RoundTripTests.Backup(disk, provider: new WarningProvider(disk, null, true));
        Assert.Equal(RunOutcome.Success, ok.Outcome);
    }

    [Fact]
    public async Task AllocationGrownDuringReadIsAWarning()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition> { new() { Offset = MiB, Length = 8 * MiB, ClusterSize = 4096, FileSystem = "FAT32" } };
        using var disk = new TestDisk(tmp.File("src.img"), 12 * MiB, 512, parts);
        var log = new MemoryRunLog();
        var (r, _) = await RoundTripTests.Backup(disk, provider: new WarningProvider(disk, null, true, "während der Sicherung beschrieben"), log: log);
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains("während der Sicherung"));

        // Neu belegte Cluster zählen, frei gewordene nicht
        var before = new BitmapAllocation(4096, 20);
        before.Set(0, 4);
        var after = new BitmapAllocation(4096, 20);
        after.Set(2, 2);
        Assert.Equal(0, after.NewlyUsed(before));
        after.Set(9, 3);
        after.Set(19, 1);
        Assert.Equal(4, after.NewlyUsed(before));
    }

    [Fact]
    public async Task ContentChangedDuringReadIsAWarning()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition> { new() { Offset = MiB, Length = 8 * MiB, ClusterSize = 4096, FileSystem = "FAT32", Role = PartitionRole.Efi } };
        using var disk = new TestDisk(tmp.File("src.img"), 12 * MiB, 512, parts);
        var log = new MemoryRunLog();
        // Cluster 0 ist immer belegt: nach dem Lesen, aber vor der Nachprüfung überschrieben
        var (r, _) = await RoundTripTests.Backup(disk, provider: new ChangingProvider(disk, () => disk.Device.Write(MiB, new byte[4096])), log: log);
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        // Sprache je nach Testrechner: die Warnung zählt, nicht ihr Wortlaut
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Warning && (l.Text.Contains("verändert") || l.Text.Contains("changed")));

        // unverändert: keine Warnung
        var (ok, _) = await RoundTripTests.Backup(disk, provider: new ChangingProvider(disk, () => { }));
        Assert.Equal(RunOutcome.Success, ok.Outcome);
    }

    private sealed class ChangingProvider(TestDisk disk, Action change) : IImageSourceProvider
    {
        private readonly TestSourceProvider _inner = new(disk);

        public Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;

        public PartitionSource Open(PlannedPartition p, ImageBackupOptions o, IRunLog? log)
        {
            var src = _inner.Open(p, o, log);
            src.Recheck = () =>
            {
                change();
                return null;
            };
            return src;
        }

        public byte[]? ReadDiskHead(DiskInfo d, int length) => _inner.ReadDiskHead(d, length);
    }

    [Fact]
    public async Task MissingMbrBootCodeIsAWarning()
    {
        using var tmp = new TempDir();
        var parts = new List<TestPartition> { new() { Offset = MiB, Length = 8 * MiB, ClusterSize = 4096 } };
        using var disk = new TestDisk(tmp.File("src.img"), 12 * MiB, 512, parts, style: DiskStyle.Mbr);
        var log = new MemoryRunLog();
        var (r, _) = await RoundTripTests.Backup(disk, provider: new WarningProvider(disk, null, false), log: log);
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.False(r.Manifest.Meta.ContainsKey(ImageMeta.MbrCodeKey(disk.Info.Number)));
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains("MBR"));
    }

    /// <summary>Belegung, die nur Stücke liefert und sich nach dem Festhalten ändert.</summary>
    private sealed class ChoppyAllocation(BitmapAllocation inner, int maxClusters) : IVolumeAllocation
    {
        public int ClusterSize => inner.ClusterSize;
        public long ClusterCount => inner.ClusterCount;
        public long DataOffset => inner.DataOffset;

        public long ReadBitmap(long startCluster, Span<byte> dest)
        {
            int bytes = Math.Min(dest.Length, maxClusters / 8);
            long valid = inner.ReadBitmap(startCluster, dest[..bytes]);
            dest[bytes..].Clear();
            return valid;
        }
    }

    [Fact]
    public void CaptureCopiesWholeBitmapAndStaysFixed()
    {
        var live = new BitmapAllocation(4096, 100_003, 8192);
        var rnd = new Random(3);
        for (long c = 0; c < live.ClusterCount; c += rnd.Next(1, 40)) live.Set(c, rnd.Next(1, 9) > 4 && c + 3 < live.ClusterCount ? 3 : 1);

        var orig = Enumerable.Range(0, (int)live.ClusterCount).Select(c => live.IsUsed(c)).ToArray();

        // die Quelle liefert nur Stücke (wie FSCTL_GET_VOLUME_BITMAP bei großen Volumes)
        var frozen = BitmapAllocation.Capture(new ChoppyAllocation(live, 8 * 1000))!;
        Assert.Equal(live.ClusterCount, frozen.ClusterCount);
        Assert.Equal(live.DataOffset, frozen.DataOffset);
        Assert.Equal(live.ClusterSize, frozen.ClusterSize);

        // spätere Änderungen am Volume sieht die festgehaltene Belegung nicht (Durchsicht und Lesen bleiben gleich)
        live.Set(0, 50, used: false);
        live.Set(100_000, 3, used: true);
        var cursor = new BitmapCursor(frozen, null, 64);
        for (int c = 0; c < orig.Length; c++)
        {
            Assert.Equal(orig[c], frozen.IsUsed(c));
            Assert.Equal(orig[c], cursor.IsUsed(c));
        }

        Assert.Null(BitmapAllocation.Capture(live, maxBytes: 100));
    }

    [Fact]
    public void OnlyFatDataVolumesAreTreatedAsLive()
    {
        static PlannedPartition P(PartitionRole role, string fs) => new()
        {
            Disk = new DiskInfo { Number = 1, Model = "USB", Serial = "", Size = 1L << 30 },
            Partition = new PartitionInfo
            {
                Offset = MiB,
                Length = 100 * MiB,
                Role = role,
                Volume = new VolumeInfo { GuidPath = $@"\\?\Volume{{{Guid.NewGuid()}}}\", FileSystem = fs },
            },
            Method = ImagePlanner.ChooseMethod(new PartitionInfo { Role = role, Volume = new VolumeInfo { FileSystem = fs } }),
        };
        Assert.True(ImagePlanner.IsLiveDataVolume(P(PartitionRole.Basic, "exFAT")));
        Assert.True(ImagePlanner.IsLiveDataVolume(P(PartitionRole.Basic, "FAT32")));
        Assert.False(ImagePlanner.IsLiveDataVolume(P(PartitionRole.Efi, "FAT32")));
        Assert.False(ImagePlanner.IsLiveDataVolume(P(PartitionRole.Basic, "NTFS")));
        Assert.False(ImagePlanner.IsLiveDataVolume(P(PartitionRole.Recovery, "NTFS")));
    }
}

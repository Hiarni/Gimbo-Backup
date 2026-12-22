using System.Diagnostics;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Disks.Vss;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using Xunit.Abstractions;

namespace GimboBackup.Core.Tests.Imaging;

public class PlannerTests
{
    private static PartitionInfo Part(long off, PartitionRole role, string fs, string? letter = null, bool windows = false) => new()
    {
        Offset = off,
        Length = 100 << 20,
        Role = role,
        Volume = fs.Length == 0 && letter == null ? null : new VolumeInfo
        {
            GuidPath = $@"\\?\Volume{{{Guid.NewGuid()}}}\",
            FileSystem = fs,
            MountPoints = letter != null ? [letter + "\\"] : [],
            IsWindows = windows,
        },
    };

    private static DiskCatalogSnapshot Catalog()
    {
        var sys = new DiskInfo { Number = 0, Model = "NVMe A", Serial = "AAA", Size = 1L << 40, Style = DiskStyle.Gpt, DiskId = Guid.NewGuid(), LayoutKnown = true, IsSystem = true };
        sys.Partitions.AddRange([
            Part(1 << 20, PartitionRole.Efi, "FAT32"),
            Part(101 << 20, PartitionRole.Msr, ""),
            Part(201 << 20, PartitionRole.Basic, "NTFS", "C:", windows: true),
            Part(901 << 20, PartitionRole.Recovery, "NTFS"),
        ]);
        var data = new DiskInfo { Number = 1, Model = "HDD B", Serial = "", Size = 2L << 40, Style = DiskStyle.Mbr, Signature = 0xAB, LayoutKnown = true };
        data.Partitions.AddRange([Part(1 << 20, PartitionRole.Basic, "NTFS", "D:"), Part(500 << 20, PartitionRole.Basic, "exFAT", "E:"), Part(900 << 20, PartitionRole.Extended, "")]);
        var dyn = new DiskInfo { Number = 2, Model = "Dyn", Serial = "DDD", Size = 1L << 40, LayoutKnown = true, Style = DiskStyle.Gpt, Unsupported = "Dynamischer Datenträger" };
        var cat = new DiskCatalogSnapshot { Disks = [sys, data, dyn] };
        cat.Volumes = cat.Disks.SelectMany(d => d.Partitions).Select(p => p.Volume).OfType<VolumeInfo>().ToList();
        return cat;
    }

    [Fact]
    public void SystemPlanTakesWholeSystemDisk()
    {
        var plan = ImagePlanner.Plan([new ImageSource { Kind = ImageSourceKind.System }], Catalog());
        Assert.Empty(plan.Problems);
        var d = Assert.Single(plan.Disks);
        Assert.True(d.Whole);
        Assert.Equal(new[] { ReadMethod.DirectUsed, ReadMethod.Raw, ReadMethod.ShadowCopy, ReadMethod.DirectUsed }, d.Partitions.Select(p => p.Method));
        Assert.Single(plan.ShadowVolumes);
    }

    [Fact]
    public void DiskAndVolumeSourcesMerge()
    {
        var cat = Catalog();
        var plan = ImagePlanner.Plan([
            new ImageSource { Kind = ImageSourceKind.Volume, Id = "D:" },
            new ImageSource { Kind = ImageSourceKind.Disk, Id = "HDD B|" + (2L << 40) },
            new ImageSource { Kind = ImageSourceKind.Volume, Id = cat.Disks[0].Partitions[2].Volume!.GuidPath },
        ], cat);
        Assert.Empty(plan.Problems);
        Assert.Equal(2, plan.Disks.Count);
        var hdd = plan.Disks.Single(d => d.Disk.Number == 1);
        Assert.True(hdd.Whole);
        Assert.Equal(2, hdd.Partitions.Count); // erweiterte Partition (Behälter) fehlt
        Assert.Equal(ReadMethod.DirectUsed, hdd.Partitions[1].Method); // exFAT
        var sys = plan.Disks.Single(d => d.Disk.Number == 0);
        Assert.False(sys.Whole);
        Assert.Single(sys.Partitions);
    }

    [Fact]
    public void ProblemsForMissingAndUnsupported()
    {
        var plan = ImagePlanner.Plan([
            new ImageSource { Kind = ImageSourceKind.Disk, Id = "DDD" },
            new ImageSource { Kind = ImageSourceKind.Disk, Id = "nicht-da", Label = "USB-Platte" },
            new ImageSource { Kind = ImageSourceKind.Volume, Id = "Q:" },
        ], Catalog());
        Assert.True(plan.IsEmpty);
        Assert.Equal(3, plan.Problems.Count);
        Assert.Contains(plan.Problems, p => p.Contains("USB-Platte"));
        var none = ImagePlanner.Plan([new ImageSource()], new DiskCatalogSnapshot());
        Assert.Single(none.Problems);
    }

    [Fact]
    public void FindDiskByIds()
    {
        var cat = Catalog();
        Assert.Equal(0, cat.FindDisk("AAA")!.Number);
        Assert.Equal(0, cat.FindDisk(cat.Disks[0].DiskId.ToString("B"))!.Number);
        Assert.Equal(1, cat.FindDisk("sig:000000AB")!.Number);
        Assert.Equal("AAA", cat.Disks[0].StableId);
        Assert.Equal("HDD B|" + (2L << 40), cat.Disks[1].StableId);
        Assert.Null(cat.FindDisk(""));
    }

    /// <summary>Windows auf Platte 0 (ohne EFI), Startpartition (EFI) auf der alten Platte 1.</summary>
    private static DiskCatalogSnapshot BootElsewhere(string? oldDiskUnsupported = null)
    {
        var sys = new DiskInfo { Number = 0, Model = "NVMe neu", Serial = "NEU", Size = 1L << 40, Style = DiskStyle.Gpt, DiskId = Guid.NewGuid(), LayoutKnown = true, IsSystem = true };
        sys.Partitions.AddRange([Part(1 << 20, PartitionRole.Msr, ""), Part(101 << 20, PartitionRole.Basic, "NTFS", "C:", windows: true)]);
        var old = new DiskInfo { Number = 1, Model = "HDD alt", Serial = "ALT", Size = 2L << 40, Style = DiskStyle.Gpt, DiskId = Guid.NewGuid(), LayoutKnown = true, HasBootPartition = true, Unsupported = oldDiskUnsupported };
        old.Partitions.AddRange([Part(1 << 20, PartitionRole.Efi, "FAT32"), Part(201 << 20, PartitionRole.Basic, "NTFS", "D:")]);
        old.Partitions[0].Volume!.IsBoot = true;
        var cat = new DiskCatalogSnapshot { Disks = [sys, old] };
        cat.Volumes = cat.Disks.SelectMany(d => d.Partitions).Select(p => p.Volume).OfType<VolumeInfo>().ToList();
        return cat;
    }

    [Fact]
    public void SystemPlanAddsBootPartitionFromOtherDisk()
    {
        var plan = ImagePlanner.Plan([new ImageSource { Kind = ImageSourceKind.System }], BootElsewhere());
        Assert.Empty(plan.Problems);
        Assert.Single(plan.Notes);
        Assert.Equal(2, plan.Disks.Count);
        Assert.True(plan.Disks.Single(d => d.Disk.Number == 0).Whole);
        var old = plan.Disks.Single(d => d.Disk.Number == 1);
        Assert.False(old.Whole); // nur die Startpartition, nicht die ganze alte Platte
        var efi = Assert.Single(old.Partitions);
        Assert.Equal(PartitionRole.Efi, efi.Partition.Role);
        Assert.Equal(ReadMethod.DirectUsed, efi.Method);
        Assert.Single(plan.ShadowVolumes); // nur C:
    }

    [Fact]
    public void BootPartitionOnUnusableDiskIsReported()
    {
        var plan = ImagePlanner.Plan([new ImageSource { Kind = ImageSourceKind.System }], BootElsewhere("Dynamischer Datenträger"));
        Assert.Equal(0, Assert.Single(plan.Disks).Disk.Number);
        Assert.Contains("Dynamischer Datenträger", Assert.Single(plan.Problems));
        Assert.Empty(plan.Notes);
    }

    [Fact]
    public void BootPartitionOnSystemDiskAddsNothing()
    {
        var cat = Catalog();
        cat.Disks[0].Partitions[0].Volume!.IsBoot = true;
        var plan = ImagePlanner.Plan([new ImageSource { Kind = ImageSourceKind.System }], cat);
        Assert.Empty(plan.Problems);
        Assert.Empty(plan.Notes);
        Assert.Equal(4, Assert.Single(plan.Disks).Partitions.Count);
    }

    [Fact]
    public void RemovableNtfsIsReadDirectlyWithLock()
    {
        var stick = new DiskInfo { Number = 3, Model = "USB-Stick", Serial = "STICK", Size = 64L << 30, Style = DiskStyle.Mbr, Signature = 0x55, LayoutKnown = true, IsRemovable = true, Bus = "USB" };
        stick.Partitions.Add(Part(1 << 20, PartitionRole.Basic, "NTFS", "F:"));
        var cat = new DiskCatalogSnapshot { Disks = [stick], Volumes = [stick.Partitions[0].Volume!] };
        var plan = ImagePlanner.Plan([new ImageSource { Kind = ImageSourceKind.Disk, Id = "STICK" }], cat);
        var p = Assert.Single(plan.Partitions);
        Assert.Equal(ReadMethod.DirectUsed, p.Method);
        Assert.True(ImagePlanner.IsLiveDataVolume(p));
        Assert.Empty(plan.ShadowVolumes); // keine Schattenkopie, die an Wechselmedien scheitern würde
        Assert.Equal(ReadMethod.DirectUsed, ImagePlanner.ChooseMethod(stick.Partitions[0], removableMedia: true));
        Assert.Equal(ReadMethod.ShadowCopy, ImagePlanner.ChooseMethod(stick.Partitions[0]));
    }

    [Theory]
    [InlineData("NTFS", true)]
    [InlineData("ReFS", true)]
    [InlineData("FAT32", false)]
    [InlineData("exFAT", false)]
    [InlineData(null, false)]
    public void ClusterZeroFallbackOnlyForNtfsAndRefs(string? fs, bool expected) =>
        Assert.Equal(expected, WindowsVolumeAllocation.ClusterZeroAtVolumeStart(fs));
}

public class PartitionSourceTests
{
    [Fact]
    public void TailComesFromDiskWhenShadowIsShorter()
    {
        using var tmp = new TempDir();
        using var dev = FileBlockDevice.Create(tmp.File("d.img"), 1 << 20, 512);
        var data = new byte[1 << 20];
        new Random(3).NextBytes(data);
        dev.Write(0, data);
        // „Schattenkopie“ der Partition bei 64 KiB, 256 KiB lang, aber nur 255 KiB lesbar
        var shadow = new SliceDevice(dev, 65536, 255 * 1024);
        var src = new PartitionSource(shadow, 0, 256 * 1024, null) { TailDevice = dev, TailDeviceOffset = 65536 };
        var buf = new byte[256 * 1024];
        src.Read(0, buf);
        Assert.Equal(data.AsSpan(65536, 256 * 1024).ToArray(), buf);
    }

    [Fact]
    public void TailFallbackOnErrorBehindFileSystem()
    {
        using var tmp = new TempDir();
        using var dev = FileBlockDevice.Create(tmp.File("d.img"), 1 << 20, 512);
        var data = new byte[1 << 20];
        new Random(4).NextBytes(data);
        dev.Write(0, data);
        var shadow = new SliceDevice(dev, 65536, 256 * 1024);
        shadow.FailFrom.Add(255 * 1024); // letzter Sektor über das Volume nicht lesbar
        var alloc = new BitmapAllocation(4096, 63); // Dateisystem endet bei 252 KiB
        var src = new PartitionSource(shadow, 0, 256 * 1024, alloc) { TailDevice = dev, TailDeviceOffset = 65536 };
        var buf = new byte[64 * 1024];
        src.Read(192 * 1024, buf);
        Assert.Equal(data.AsSpan(65536 + 192 * 1024, 64 * 1024).ToArray(), buf);
        // ohne Ausweichgerät: Fehler
        var bare = new PartitionSource(shadow, 0, 256 * 1024, alloc);
        Assert.Throws<BlockDeviceException>(() => bare.Read(192 * 1024, buf));
    }

    [Fact]
    public void FileDeviceIsStrictAboutAlignment()
    {
        using var tmp = new TempDir();
        using var dev = FileBlockDevice.Create(tmp.File("d.img"), 1 << 20, 4096);
        Assert.Throws<ArgumentOutOfRangeException>(() => dev.Read(512, new byte[4096]));
        Assert.Throws<ArgumentOutOfRangeException>(() => dev.Read(0, new byte[512]));
        Assert.Throws<ArgumentOutOfRangeException>(() => dev.Read((1 << 20) - 4096, new byte[8192]));
    }

    [Fact]
    public async Task BufferPoolBlocksWhenEmpty()
    {
        using var pool = new AlignedBufferPool(2, 8192);
        var a = pool.Rent(default);
        var b = await pool.RentAsync(default);
        Assert.Equal(0, Address(a) % 4096);
        var c = pool.RentAsync(default).AsTask();
        await Task.Delay(50);
        Assert.False(c.IsCompleted);
        pool.Return(a);
        Assert.Same(a, await c.WaitAsync(TimeSpan.FromSeconds(2)));
        pool.Return(b);
        pool.Return(a);
    }

    private static unsafe long Address(AlignedBuffer b) => (long)b.Pointer;
}

public class ShadowJournalTests
{
    [Fact]
    public void FormatParseAddRemove()
    {
        using var tmp = new TempDir();
        var e1 = new ShadowJournalEntry("{AAA}", @"\\?\Volume{1}\", new DateTime(2026, 12, 7, 3, 15, 0, DateTimeKind.Utc), 1234, 5678);
        Assert.Equal(e1, ShadowJournal.Parse(ShadowJournal.Format(e1)));
        Assert.Null(ShadowJournal.Parse("kaputt"));
        ShadowJournal.Add(tmp.Path, e1);
        ShadowJournal.Add(tmp.Path, e1 with { Id = "{BBB}" });
        Assert.Equal(2, ShadowJournal.Read(tmp.Path).Count);
        ShadowJournal.Remove(tmp.Path, ["{aaa}"]);
        Assert.Equal("{BBB}", Assert.Single(ShadowJournal.Read(tmp.Path)).Id);
    }

    [Fact]
    public void OwnerAliveOnlyForSameProcessStart()
    {
        int pid = Environment.ProcessId;
        long start = ShadowJournal.CurrentProcessStartTicks();
        Assert.True(ShadowJournal.IsOwnerAlive(new ShadowJournalEntry("x", "v", DateTime.UtcNow, pid, start)));
        Assert.False(ShadowJournal.IsOwnerAlive(new ShadowJournalEntry("x", "v", DateTime.UtcNow, pid, start - 1)));
        Assert.False(ShadowJournal.IsOwnerAlive(new ShadowJournalEntry("x", "v", DateTime.UtcNow, int.MaxValue - 7, start)));
    }

    [Theory]
    [InlineData(@"C:\Users\x\a.pst", @"C:\", @"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy12\Users\x\a.pst")]
    [InlineData(@"c:\", @"C:\", @"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy12\")]
    [InlineData(@"D:\Mount\Data\f.txt", @"D:\Mount\", @"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy12\Data\f.txt")]
    [InlineData(@"\\?\C:\lang\pfad.txt", @"C:\", @"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy12\lang\pfad.txt")]
    public void MapPath(string path, string root, string expected) =>
        Assert.Equal(expected, ShadowCopySet.MapPath(path, root, @"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy12"));

    [Fact]
    public void MapPathOutsideRootThrows() =>
        Assert.Throws<ArgumentException>(() => ShadowCopySet.MapPath(@"E:\x", @"C:\", @"\\?\GLOBALROOT\Device\X"));
}

/// <summary>Liest den echten Katalog ohne Administratorrechte (nur Abfragen, nichts wird geöffnet zum Schreiben).</summary>
public class CatalogLiveTests(ITestOutputHelper output)
{
    [Fact]
    public void AdminShareOfThisPcLiesOnTheLocalDisk()
    {
        // ein Speicher unter „\\localhost\C$\…“ muss beim Wiederherstellen als Platte von C: gelten
        var cat = DiskCatalog.Read();
        char drive = Environment.GetFolderPath(Environment.SpecialFolder.Windows)[0];
        var local = DiskCatalog.ExtentsForPath($@"{drive}:\GimboTest", cat);
        if (local.Count == 0) return; // Lage des Systemlaufwerks hier unbekannt
        Assert.Equal(local, DiskCatalog.ExtentsForPath($@"\\localhost\{drive}$\GimboTest", cat));
        Assert.Equal(local, DiskCatalog.ExtentsForPath($@"\\{Environment.MachineName}\{drive}$\GimboTest", cat));
    }

    [Fact]
    public void ReadsWithoutAdminAndFindsWindows()
    {
        var sw = Stopwatch.StartNew();
        var cat = DiskCatalog.Read();
        output.WriteLine($"Katalog in {sw.ElapsedMilliseconds} ms, Admin: {cat.IsAdmin}");
        foreach (var n in cat.Notes) output.WriteLine("Hinweis: " + n);
        foreach (var d in cat.Disks)
        {
            output.WriteLine($"Platte {d.Number}: {d.Display} · Serie „{d.Serial}“ · {d.Style} · Sektor {d.SectorSize}/{d.PhysicalSectorSize} · System {d.IsSystem} · Auslagerung {d.HasPageFile} · Layout {d.LayoutKnown} · {d.Unsupported}");
            foreach (var p in d.Partitions)
                output.WriteLine($"   #{p.Number} {p.Offset,15:N0} +{p.Length,17:N0} {p.Role,-9} {p.Name} {p.Volume?.Display}");
        }
        Assert.NotEmpty(cat.Volumes);
        Assert.Contains(cat.Volumes, v => v.IsWindows);
        if (cat.Disks.Count > 0) Assert.Contains(cat.Disks, d => d.IsSystem);
    }
}

/// <summary>Leistung mit einem 4 GiB großen, sparsamen Testgerät (gibt MB/s aus).</summary>
public class PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public async Task FourGiBSparseDevice()
    {
        using var tmp = new TempDir();
        const long size = 4L << 30;
        const int cluster = 4096;
        using var dev = FileBlockDevice.Create(tmp.File("perf.img"), size, 512);
        // 256 MiB echte Zufallsdaten (verteilt), der Rest bleibt sparsam (liest sich als Nullen)
        var chunk = new byte[16 << 20];
        var rnd = new Random(9);
        for (int i = 0; i < 16; i++)
        {
            rnd.NextBytes(chunk);
            dev.Write(i * (size / 16), chunk);
        }
        long clusters = size / cluster - 1;
        var alloc = new BitmapAllocation(cluster, clusters);
        // etwa 50 % belegt: große Läufe und dazwischen zersplitterte Bereiche
        long c = 0;
        while (c < clusters)
        {
            long run = rnd.Next(1, 2000);
            if (rnd.Next(2) == 0) alloc.Set(c, Math.Min(run, clusters - c));
            c += run;
        }
        var disk = new DiskInfo { Number = 9, Size = size, SectorSize = 512, Style = DiskStyle.Gpt, LayoutKnown = true };
        var part = new PartitionInfo { Number = 1, Offset = 0, Length = size, Role = PartitionRole.Basic };
        disk.Partitions.Add(part);
        var plan = new ImagePlan();
        var pd = new PlannedDisk { Disk = disk, Whole = true };
        pd.Partitions.Add(new PlannedPartition { Disk = disk, Partition = part, Method = ReadMethod.DirectUsed });
        plan.Disks.Add(pd);

        var store = new MemoryChunkStore { HashOnly = true };
        var sw = Stopwatch.StartNew();
        var r = await new ImageBackupEngine(store, new PerfProvider(dev, alloc)).RunAsync(plan);
        sw.Stop();
        double mbps = r.BytesRead / (1024.0 * 1024) / sw.Elapsed.TotalSeconds;
        output.WriteLine($"{r.BytesRead / (1 << 20):N0} MiB von {size >> 20:N0} MiB in {sw.Elapsed.TotalSeconds:F2} s = {mbps:F0} MiB/s, {store.Puts:N0} Blöcke, Arbeiter {Environment.ProcessorCount}");
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.InRange(r.BytesRead, size / 3, size * 3 / 4);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(90), $"zu langsam: {sw.Elapsed}");
    }

    private sealed class PerfProvider(IBlockDevice dev, IVolumeAllocation alloc) : IImageSourceProvider
    {
        public Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;
        public PartitionSource Open(PlannedPartition p, ImageBackupOptions o, IRunLog? log) => new(dev, 0, p.Partition.Length, alloc);
        public byte[]? ReadDiskHead(DiskInfo d, int length) => null;
    }
}

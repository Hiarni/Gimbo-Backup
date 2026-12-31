using System.Diagnostics;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Disks.Vss;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Imaging.Vhdx;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Imaging;

public class ImageFolderTests
{
    [Theory]
    [InlineData(@"Users\Alex\Downloads", ImageFolders.Verdict.Ok)]
    [InlineData(@"Program Files (x86)\Steam\steamapps\common", ImageFolders.Verdict.Ok)]
    [InlineData(@"Users\Alex\AppData\Local\Temp", ImageFolders.Verdict.Ok)]
    [InlineData(@"Users\Alex\AppData\Local\Microsoft\Outlook", ImageFolders.Verdict.Ok)]
    [InlineData("Windows.old", ImageFolders.Verdict.Ok)]
    [InlineData("Windowsspiele", ImageFolders.Verdict.Ok)]
    [InlineData("", ImageFolders.Verdict.Root)]
    [InlineData(@"\", ImageFolders.Verdict.Root)]
    [InlineData("WINDOWS", ImageFolders.Verdict.Locked)]
    [InlineData(@"Windows\Temp", ImageFolders.Verdict.Locked)]
    [InlineData(@"Program Files\Windows Defender", ImageFolders.Verdict.Locked)]
    [InlineData(@"Program Files\WindowsApps\Spiel", ImageFolders.Verdict.Locked)]
    [InlineData("$Recycle.Bin", ImageFolders.Verdict.Locked)]
    [InlineData(@"ProgramData\Microsoft\Windows", ImageFolders.Verdict.Locked)]
    [InlineData(@"Users\Alex\AppData\Local\Microsoft\Windows", ImageFolders.Verdict.Locked)]
    [InlineData(@"Users\Alex\OneDrive", ImageFolders.Verdict.Cloud)]
    [InlineData(@"Users\Alex\OneDrive - Firma\Videos", ImageFolders.Verdict.Cloud)]
    [InlineData("Program Files", ImageFolders.Verdict.OnlyInside)]
    [InlineData("Users", ImageFolders.Verdict.OnlyInside)]
    [InlineData(@"Users\Alex", ImageFolders.Verdict.OnlyInside)]
    [InlineData(@"Users\Alex\AppData\Roaming", ImageFolders.Verdict.OnlyInside)]
    [InlineData(@"Spiele\..\Windows", ImageFolders.Verdict.Invalid)]
    [InlineData(@"Windows.", ImageFolders.Verdict.Invalid)]
    [InlineData(@"C:\Spiele", ImageFolders.Verdict.Invalid)]
    [InlineData(@"\\nas\Spiele", ImageFolders.Verdict.Invalid)]
    public void WindowsFoldersAreLocked(string relative, ImageFolders.Verdict expected)
    {
        Assert.Equal(expected, ImageFolders.Judge(relative));
        Assert.Equal(expected == ImageFolders.Verdict.Ok, ImageFolders.Problem("X", expected) == null);
    }

    [Fact]
    public void WindowsUnderAnotherNameIsLockedToo()
    {
        Assert.Equal(ImageFolders.Verdict.Locked, ImageFolders.Judge(@"System\WINNT\Temp", @"System\WINNT"));
        Assert.Equal(ImageFolders.Verdict.Locked, ImageFolders.Judge("System", @"System\WINNT"));
        Assert.Equal(ImageFolders.Verdict.Ok, ImageFolders.Judge("System2", @"System\WINNT"));
    }

    private static VolumeInfo Vol(string id, params string[] mounts) => new() { GuidPath = $@"\\?\Volume{{{id}}}\", MountPoints = [.. mounts], FileSystem = "NTFS" };

    [Fact]
    public void FolderFollowsItsVolumeNotTheLetter()
    {
        VolumeInfo a = Vol("a", @"F:\"), b = Vol("b", @"E:\");
        var problems = new List<string>();
        // beim Wählen war „a“ noch E:, inzwischen sind die Buchstaben getauscht
        var r = ImageFolders.Resolve([new ImageFolder { Path = @"E:\Fotos", VolumeId = a.GuidPath }], [a, b], problems, []);
        Assert.Equal(["Fotos"], r[a.GuidPath]);
        Assert.Single(r);
        // Aufgabe nennt ihre Laufwerke einzeln und dieses ist abgesteckt: nicht das nächste mit seinem Buchstaben treffen
        Assert.Empty(ImageFolders.Resolve([new ImageFolder { Path = @"E:\Fotos", VolumeId = a.GuidPath }], [b], problems, [], byLetter: false));
        Assert.Single(problems);
        problems.Clear();
        // Windows-System und das Volume gibt es nicht mehr (auf neue Platte wiederhergestellt): der Buchstabe zählt
        r = ImageFolders.Resolve([new ImageFolder { Path = @"E:\Fotos", VolumeId = @"\\?\Volume{weg}\" }], [a, b], problems, []);
        Assert.Equal(["Fotos"], r[b.GuidPath]);
        // im Ordner eingehängtes Laufwerk
        var m = Vol("m", @"E:\Daten\Platte\");
        r = ImageFolders.Resolve([new ImageFolder { Path = @"E:\Daten\Platte\Alt" }], [b, m], problems, []);
        Assert.Equal(["Alt"], r[m.GuidPath]);
        Assert.Empty(problems);
    }

    [Fact]
    public void LockedAndMissingFoldersAreReportedAndNestedOnesMerged()
    {
        var c = Vol("c", @"C:\");
        var problems = new List<string>();
        var r = ImageFolders.Resolve([
            new ImageFolder { Path = @"C:\Spiele\A" }, new ImageFolder { Path = @"C:\Spiele" }, new ImageFolder { Path = @"C:\Spiele\B\C" },
            new ImageFolder { Path = @"C:\Windows\Temp" }, new ImageFolder { Path = @"Q:\Weg" }], [c], problems, []);
        Assert.Equal(["Spiele"], r[c.GuidPath]);
        Assert.Equal(2, problems.Count);
    }

    [Fact]
    public void SettingsSurviveSavingAndBadEntriesAreDropped()
    {
        var j = new BackupJob { Kind = JobKind.Image };
        j.Image.SkipFolders = [new ImageFolder { Path = @"C:\Spiele\", VolumeId = "v" }, new ImageFolder { Path = @"c:\spiele" }, new ImageFolder { Path = "nur\\relativ" }, null!];
        JobStore.Normalize(j);
        var copy = JobStore.Clone(j);
        var f = Assert.Single(copy.Image.SkipFolders);
        Assert.Equal((@"C:\Spiele", "v"), (f.Path, f.VolumeId));
        j.Image.SkipFolders = null!;
        JobStore.Normalize(j);
        Assert.Empty(j.Image.SkipFolders);
    }

    private sealed class SkippingProvider(TestDisk disk, bool skip, bool keepAllocation) : IImageSourceProvider
    {
        private readonly TestSourceProvider _inner = new(disk);

        public Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;

        public PartitionSource Open(PlannedPartition p, ImageBackupOptions o, IRunLog? log)
        {
            var src = _inner.Open(p, o, log);
            if (skip) src.SkippedFolders.Add(new SkippedFolder { Path = "Spiele", Bytes = 5 << 20 });
            if (!keepAllocation) src.Allocation = null;
            return src;
        }

        public byte[]? ReadDiskHead(DiskInfo d, int length) => _inner.ReadDiskHead(d, length);
    }

    [Fact]
    public async Task ManifestNamesSkippedFoldersAndOlderVersionsRefuseIt()
    {
        const long MiB = 1 << 20;
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 12 * MiB, 512, [new() { Offset = MiB, Length = 8 * MiB }]);
        var (with, _) = await RoundTripTests.Backup(disk, provider: new SkippingProvider(disk, true, true));
        Assert.Equal(2, with.Manifest.Format);
        Assert.Equal("Spiele", Assert.Single(with.Manifest.Disks[0].Partitions[0].SkippedFolders!).Path);
        Assert.Equal(RunOutcome.Success, with.Outcome);

        // ohne Ausnahmen bleibt das Format, das auch ältere Versionen und Rettungssticks lesen
        var (without, _) = await RoundTripTests.Backup(disk, provider: new SkippingProvider(disk, false, true));
        Assert.Equal(1, without.Manifest.Format);
        Assert.Null(without.Manifest.Disks[0].Partitions[0].SkippedFolders);

        // jeder Sektor gesichert: es fehlt nichts, also darf danach auch nichts gelöscht werden
        var (raw, _) = await RoundTripTests.Backup(disk, provider: new SkippingProvider(disk, true, false));
        Assert.Null(raw.Manifest.Disks[0].Partitions[0].SkippedFolders);
        Assert.Equal(1, raw.Manifest.Format);
    }

    [Fact]
    public void NoticeNamesTheFolders()
    {
        var c = new PartitionImage { Letter = "C:", SkippedFolders = [new SkippedFolder { Path = @"Users\Alex\Downloads" }] };
        var d = new PartitionImage { Letter = "D:" };
        var disk = new DiskImage { Partitions = [c, d] };
        Assert.Contains(@"C:\Users\Alex\Downloads", ImageFolders.Notice(disk, null));
        Assert.Contains(@"C:\Users\Alex\Downloads", ImageFolders.Notice(disk, c));
        Assert.Null(ImageFolders.Notice(disk, d));
    }

    private static string Junction(string at, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{at}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        return at;
    }

    [Fact]
    public void OnlyTheFolderItselfIsFoundAndEmptied()
    {
        using var tmp = new TempDir();
        string root = @"\\?\" + tmp.Path;
        string skip = tmp.File("weg"), keep = tmp.File("bleibt");
        Directory.CreateDirectory(Path.Combine(skip, "unter", "tief"));
        Directory.CreateDirectory(keep);
        var data = new byte[256 << 10];
        Random.Shared.NextBytes(data);
        File.WriteAllBytes(Path.Combine(skip, "gross.bin"), data);
        File.WriteAllBytes(Path.Combine(skip, "unter", "tief", "schreibgeschützt.bin"), data);
        File.SetAttributes(Path.Combine(skip, "unter", "tief", "schreibgeschützt.bin"), FileAttributes.ReadOnly | FileAttributes.Hidden);
        File.WriteAllBytes(Path.Combine(keep, "wichtig.bin"), data);
        File.WriteAllBytes(Path.Combine(keep, "zwei-namen.bin"), data);
        Assert.True(Core.Sync.SyncNative.CreateHardLink(Path.Combine(skip, "zwei-namen.bin"), Path.Combine(keep, "zwei-namen.bin"), 0));
        Junction(Path.Combine(skip, "sprung"), keep);

        Assert.Null(ImageFolderFiles.Unusable(root, "weg"));
        Assert.NotNull(ImageFolderFiles.Unusable(root, @"weg\sprung")); // Verknüpfung
        Assert.NotNull(ImageFolderFiles.Unusable(root, @"weg\gross.bin")); // Datei
        Assert.Equal(2, ImageFolderFiles.Unusable(root, "fehlt"));

        var found = ImageFolderFiles.Find(root, "weg", default);
        Assert.Equal((2, 1, 0), (found.Files, found.Linked, found.Unknown));
        var inside = found.Extents;
        Assert.NotEmpty(inside);
        // kein Cluster einer Datei außerhalb: dort fehlte sonst der Inhalt
        foreach (var name in new[] { "wichtig.bin", "zwei-namen.bin" })
            foreach (var e in FileExtents.Query(Path.Combine(keep, name))!)
                Assert.DoesNotContain(inside, x => x.Start < e.End && e.Start < x.End);

        Assert.Equal(0, ImageFolderFiles.Empty(root, "weg", null, default));
        Assert.True(Directory.Exists(skip));
        Assert.Empty(Directory.EnumerateFileSystemEntries(skip));
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(keep, "wichtig.bin")));
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(keep, "zwei-namen.bin")));
    }

    [Theory]
    [InlineData(0x9000001Au, true)]
    [InlineData(0x9000701Au, true)]
    [InlineData(0xA0000003u, false)] // Junction
    [InlineData(0x80000017u, false)] // WOF
    public void CloudTagIsRecognized(uint tag, bool cloud) => Assert.Equal(cloud, ImageFolderFiles.IsCloudTag(tag));

    [Theory]
    [InlineData(@"D:\Daten\Wolke", true)]
    [InlineData(@"d:\daten\wolke\Videos", true)]
    [InlineData(@"D:\Daten", true)] // Cloud-Ordner liegt darin
    [InlineData(@"D:\Daten\Wolken", false)]
    [InlineData(@"D:\Spiele", false)]
    public void FolderAroundOrInACloudFolderIsRecognized(string folder, bool cloud) =>
        Assert.Equal(cloud, ImageFolders.TouchesCloud(folder, [@"D:\Daten\Wolke"]));

    [Fact]
    public void CloudFolderIsFoundAfterTheDriveLetterChanged()
    {
        var a = Vol("a", @"E:\");
        var problems = new List<string>();
        // gewählt als D:\Daten, das Laufwerk heißt jetzt E: und hat inzwischen einen Cloud-Ordner darin
        var r = ImageFolders.Resolve([new ImageFolder { Path = @"D:\Daten", VolumeId = a.GuidPath }, new ImageFolder { Path = @"D:\Spiele", VolumeId = a.GuidPath }],
            [a], problems, [@"E:\Daten\Wolke"]);
        Assert.Equal(["Spiele"], r[a.GuidPath]);
        Assert.Single(problems);
    }

    [Fact]
    public void FolderOnAMountedDriveIsFoundAfterItGetsALetter()
    {
        // gewählt, als das Laufwerk unter C:\Mount hing, jetzt ist es E:
        var c = Vol("c", @"C:\");
        var e = Vol("e", @"E:\");
        var chosen = Assert.Single(ImageFolders.Clean([new ImageFolder { Path = @"C:\Mount\Foo", VolumeId = e.GuidPath, InVolume = "Foo" }]));
        var problems = new List<string>();
        Assert.Equal(["Foo"], ImageFolders.Resolve([chosen], [c, e], problems, [])[e.GuidPath]);
        Assert.Empty(problems);
        string temp = Path.GetTempPath().TrimEnd('\\');
        Assert.EndsWith(ImageFolders.InVolume(temp)!, temp);
    }

    [Fact]
    public void SamePathOnTwoDrivesStaysTwoEntries()
    {
        Assert.Equal(2, ImageFolders.Clean([new ImageFolder { Path = @"E:\Fotos", VolumeId = "a" }, new ImageFolder { Path = @"E:\Fotos", VolumeId = "b" }]).Count);
        Assert.Single(ImageFolders.Clean([new ImageFolder { Path = @"E:\Fotos", VolumeId = "a" }, new ImageFolder { Path = @"E:\Fotos" }]));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CancelWhileVerifyingLeavesNoMountableVolume(bool skipped, bool wholeDisk)
    {
        const long MiB = 1 << 20;
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, [new() { Offset = MiB, Length = 32 * MiB, UsedFraction = 0.9 }]);
        var (b, store) = await RoundTripTests.Backup(disk, provider: new SkippingProvider(disk, skipped, true));
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        using var cts = new CancellationTokenSource();
        bool verifying = false;
        var progress = new Direct(p =>
        {
            if (p.Phase != RunPhase.Verify || verifying) return;
            verifying = true;
            // Strom weg genau jetzt: mit ausgelassenen Ordnern darf Windows die Partition noch nicht einhängen können
            var now = new byte[512];
            target.Read(MiB, now);
            Assert.Equal(skipped, now.All(x => x == 0));
            cts.Cancel();
        });
        var engine = new ImageRestoreEngine(store, new RestoreOptions { Verify = true });
        var img = b.Manifest.Disks[0];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wholeDisk
            ? engine.RestoreDiskAsync(b.Manifest, img, new FileDiskTarget(target), progress, ct: cts.Token)
            : engine.RestorePartitionAsync(img, img.Partitions[0], new DeviceRegionTarget(target, MiB, 32 * MiB), progress, ct: cts.Token));
        Assert.True(verifying);
        var start = new byte[512];
        target.Read(MiB, start);
        // ohne ausgelassene Ordner ist zu diesem Zeitpunkt alles richtig geschrieben und bleibt
        Assert.Equal(skipped, start.All(x => x == 0));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task RestoreWithSkippedFoldersWritesEverythingOverOldContent(bool wholeDisk, bool verify)
    {
        const long MiB = 1 << 20;
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, [new() { Offset = MiB, Length = 32 * MiB, UsedFraction = 0.9 }]);
        var (b, store) = await RoundTripTests.Backup(disk, provider: new SkippingProvider(disk, true, true));
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var old = new byte[MiB];
        Array.Fill(old, (byte)0xEE);
        for (long o = MiB; o < 33 * MiB; o += MiB) target.Write(o, old);
        var engine = new ImageRestoreEngine(store, new RestoreOptions { Verify = verify });
        var img = b.Manifest.Disks[0];
        Assert.NotEmpty(img.Partitions[0].SkippedFolders!);
        var r = wholeDisk
            ? await engine.RestoreDiskAsync(b.Manifest, img, new FileDiskTarget(target))
            : await engine.RestorePartitionAsync(img, img.Partitions[0], new DeviceRegionTarget(target, MiB, 32 * MiB));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(verify ? r.BytesWritten : 0, r.VerifiedBytes);
        byte[] want = new byte[512], got = new byte[512];
        disk.Device.Read(MiB, want);
        target.Read(MiB, got);
        Assert.Contains(want, x => x != 0);
        Assert.Equal(want, got); // Startsektor steht am Ende da
        RoundTripTests.AssertRestored(disk, target);
    }

    private sealed class Direct(Action<RunProgress> on) : IProgress<RunProgress>
    {
        public void Report(RunProgress value) => on(value);
    }

    [Fact]
    public void FailedVerifyStaysFailedAndNamesTheFolder()
    {
        var part = new PartitionImage { Number = 1, Letter = "D:", SkippedFolders = [new SkippedFolder { Path = "Spiele" }] };
        using var cts = new CancellationTokenSource();
        var r = ImageFolderFiles.CleanUp(new RestoreResult { Outcome = RunOutcome.Failed, Summary = "1 Block weicht ab" }, 9999, [(part, 0)], null, null, cts.Token);
        Assert.Equal(RunOutcome.Failed, r.Outcome);
        Assert.Contains(@"D:\Spiele", r.Summary);
    }

    [Fact]
    public void LockedFileInTheFolderIsCounted()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(tmp.File("weg"));
        File.WriteAllText(tmp.File(@"weg\offen.txt"), "x");
        File.WriteAllText(tmp.File(@"weg\frei.txt"), "x");
        using (new FileStream(tmp.File(@"weg\offen.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(1, ImageFolderFiles.Empty(@"\\?\" + tmp.Path, "weg", null, default));
        Assert.Equal(["offen.txt"], Directory.GetFiles(tmp.File("weg")).Select(Path.GetFileName));
    }
}

/// <summary>Echter Durchlauf auf eigenen VHDX: sichern mit ausgelassenem Ordner, wiederherstellen, vergleichen (nur erhöht, wie auf GitHub; sonst übersprungen).</summary>
[Collection("Schattenkopie")]
public class ImageFolderDiskTests
{
    private static void Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"{exe} {args}: {p.ExitCode}\n{output}");
    }

    private static async Task<(int Disk, string Root)> VolumeAsync(VirtualDisk vd)
    {
        for (int i = 0; i < 80; i++)
        {
            if (DiskCatalog.ReadVolumesOnly().FirstOrDefault(v => v.Label == "GIMBOTEST" && v.Extents.Any(e => e.Disk == vd.DiskNumber)) is { } v) return (vd.DiskNumber, v.GuidPath);
            await Task.Delay(250);
        }
        throw new IOException("Volume der VHDX erscheint nicht");
    }

    [Fact(Timeout = 600_000)]
    public async Task SkippedFolderIsNotStoredAndEmptyAfterRestore()
    {
        if (!Environment.IsPrivilegedProcess) return;
        using var tmp = new TempDir();
        string a = tmp.File("quelle.vhdx"), b = tmp.File("ziel.vhdx");
        using (VirtualDisk.Create(a, 1200L << 20, 512, 4096)) { }
        File.WriteAllLines(tmp.File("dp.txt"), [$"select vdisk file=\"{a}\"", "attach vdisk", "convert gpt", "create partition primary", "format fs=ntfs quick label=GIMBOTEST", "detach vdisk"]);
        Run("diskpart.exe", $"/s \"{tmp.File("dp.txt")}\"");

        byte[] secret = new byte[40 << 20], keep = new byte[5 << 20], twice = new byte[3 << 20];
        foreach (var x in new[] { secret, keep, twice }) Random.Shared.NextBytes(x);
        var log = new MemoryRunLog();
        var store = new MemoryChunkStore();
        SnapshotManifest m;
        using (var vd = VirtualDisk.Open(a, readOnly: false))
        {
            vd.Attach(readOnly: false, assignLetters: false);
            var (number, root) = await VolumeAsync(vd);
            Directory.CreateDirectory(root + @"weg\unter");
            Directory.CreateDirectory(root + "bleibt");
            File.WriteAllBytes(root + @"weg\gross.bin", secret);
            File.WriteAllText(root + @"weg\unter\klein.txt", "resident im MFT-Eintrag");
            File.WriteAllBytes(root + @"bleibt\wichtig.bin", keep);
            File.WriteAllBytes(root + @"bleibt\zwei-namen.bin", twice);
            Assert.True(Core.Sync.SyncNative.CreateHardLink(root + @"weg\zwei-namen.bin", root + @"bleibt\zwei-namen.bin", 0));
            WindowsVolumeAllocation.Flush(root);

            var catalog = DiskCatalog.Read();
            var settings = new ImageSettings
            {
                Sources = [new ImageSource { Kind = ImageSourceKind.Disk, Id = catalog.Disk(number)!.StableId }],
                SkipFolders = [new ImageFolder { Path = @"X:\weg", VolumeId = root }],
            };
            var r = await LiveImageBackup.RunAsync(settings, store, tmp.Path, log: log, catalog: catalog);
            Assert.True(r.Outcome == RunOutcome.Success, string.Join("\n", log.Lines.Select(l => l.Text)));
            m = r.Manifest;
        }
        var skipped = Assert.Single(m.Disks[0].Partitions.SelectMany(p => p.SkippedFolders ?? []));
        Assert.Equal("weg", skipped.Path);
        Assert.InRange(skipped.Bytes, secret.Length, secret.Length + (1 << 20));
        Assert.Equal(SnapshotManifest.FormatWithSkippedFolders, m.Format);
        // Stichproben aus der ausgelassenen Datei stehen in keinem Block
        for (int at = 0; at < secret.Length; at += 8 << 20)
            Assert.DoesNotContain(store.AllChunks, c => c.AsSpan().IndexOf(secret.AsSpan(at, 64)) >= 0);

        var restored = await VhdxImaging.RestoreToNewVhdxAsync(b, new SnapshotManifestRef(m, m.Disks[0]), store, new RestoreOptions { RepairBoot = false }, log: log);
        Assert.True(restored.Outcome == RunOutcome.Success, restored.Summary + "\n" + string.Join("\n", log.Lines.Select(l => l.Text)));
        using (var vd = VirtualDisk.Open(b, readOnly: false))
        {
            vd.Attach(readOnly: false, assignLetters: false);
            var (_, root) = await VolumeAsync(vd);
            Assert.True(Directory.Exists(root + "weg"));
            Assert.Empty(Directory.EnumerateFileSystemEntries(root + "weg"));
            Assert.Equal(keep, File.ReadAllBytes(root + @"bleibt\wichtig.bin"));
            Assert.Equal(twice, File.ReadAllBytes(root + @"bleibt\zwei-namen.bin"));
            Run("chkdsk.exe", root.TrimEnd('\\'));
        }
    }
}

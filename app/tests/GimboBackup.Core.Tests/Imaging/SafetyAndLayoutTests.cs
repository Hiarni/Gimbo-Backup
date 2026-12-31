using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Imaging.Vhdx;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Imaging;

public class RestoreSafetyTests
{
    private const long GiB = 1L << 30;

    [Fact]
    public void RepositoryBehindJunctionResolvesToTargetVolume()
    {
        // D:\Sicherung als Verknüpfung auf E:\Ordner: geschützt werden muss E:; am liebsten auf einen vorhandenen Ordner eines anderen Volumes (nur lesen), sonst auf einen hier
        string root = Path.Combine(Path.GetTempPath(), "gimbo-junction-" + Guid.NewGuid().ToString("N"));
        string link = Path.Combine(root, "Sicherung");
        string? tempVol = Native.VolumeGuidForPath(Path.GetTempPath());
        Assert.NotNull(tempVol);
        static IEnumerable<string> Folders(string vol)
        {
            try { return Directory.GetDirectories(vol).Where(d => (File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) == 0).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        }
        string target = DiskCatalog.ReadVolumesOnly().Select(v => v.GuidPath)
            .Where(g => !g.Equals(tempVol, StringComparison.OrdinalIgnoreCase) && Directory.Exists(g))
            .SelectMany(Folders).FirstOrDefault() ?? Path.Combine(root, "ziel");
        try
        {
            Directory.CreateDirectory(root);
            if (!target.StartsWith(@"\\?\", StringComparison.Ordinal)) Directory.CreateDirectory(target);
            if (!Tests.Rescue.RescueSafetyTests.MakeJunction(link, target)) return; // ohne mklink nicht prüfbar
            string? expected = Native.VolumeGuidForPath(target);
            Assert.NotNull(expected);
            Assert.Equal(expected, Native.VolumeGuidForPath(link), StringComparer.OrdinalIgnoreCase);
            // Symbolische Verknüpfung (der Fall, den GetVolumePathName nicht auflöst); braucht Recht oder Entwicklermodus
            try { Directory.CreateSymbolicLink(Path.Combine(root, "Symlink"), target); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            Assert.Equal(expected, Native.VolumeGuidForPath(Path.Combine(root, "Symlink")), StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            try { Directory.Delete(Path.Combine(root, "Symlink")); } catch { }
            try { Directory.Delete(link); } catch { } // nur die Verknüpfung
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static DiskImage Image(string style = "GPT", int sector = 512, bool partial = false) => new()
    {
        Number = 0,
        Model = "Samsung SSD 990 PRO 1TB",
        Serial = "S1",
        Size = 100 * GiB,
        SectorSize = sector,
        Style = style,
        DiskId = new Guid("11111111-1111-1111-1111-111111111111"),
        Signature = style == "MBR" ? 0xCAFEu : 0,
        Partial = partial,
        Partitions =
        [
            new PartitionImage { Number = 1, Offset = 1 << 20, Length = 100 << 20, Role = "Efi", Id = new Guid("22222222-2222-2222-2222-222222222222"), MbrType = 0xEF },
            new PartitionImage { Number = 2, Offset = 101 << 20, Length = 50 * GiB, Role = "Basic", Id = new Guid("33333333-3333-3333-3333-333333333333"), MbrType = 0x07 },
        ],
    };

    private static DiskInfo Disk(int n, long size = 200 * GiB, int sector = 512, Action<DiskInfo>? tweak = null)
    {
        var d = new DiskInfo
        {
            Number = n,
            Model = "Disk " + n,
            Serial = "SER" + n,
            Size = size,
            SectorSize = sector,
            Style = DiskStyle.Gpt,
            DiskId = Guid.NewGuid(),
            LayoutKnown = true,
        };
        d.Partitions.Add(new PartitionInfo
        {
            Number = 1,
            Offset = 1 << 20,
            Length = 150 * GiB,
            Role = PartitionRole.Basic,
            Id = Guid.NewGuid(),
            Volume = new VolumeInfo { GuidPath = $@"\\?\Volume{{{Guid.NewGuid()}}}\", MountPoints = ["E:\\"], FileSystem = "NTFS", Label = "Daten", Size = 150 * GiB, Free = 50 * GiB },
        });
        tweak?.Invoke(d);
        return d;
    }

    private static DiskCatalogSnapshot Catalog(params DiskInfo[] disks) => new() { Disks = disks.ToList(), Volumes = disks.SelectMany(d => d.Partitions).Select(p => p.Volume).OfType<VolumeInfo>().ToList() };

    private static IReadOnlyList<SafetyIssue> Check(DiskInfo? target, DiskCatalogSnapshot cat, DiskImage? img = null, bool keepIds = false,
        int[]? repo = null, PartitionImage? part = null, PartitionInfo? targetPart = null, bool vhdx = false, bool extended = false,
        VolumeExtent[]? repoExtents = null, VolumeExtent[]? program = null) =>
        RestoreSafety.Check(new RestoreSafetyRequest
        {
            Image = img ?? Image(),
            TargetDisk = target,
            Partition = part,
            TargetPartition = targetPart,
            KeepIds = keepIds,
            RepositoryDisks = repo ?? [],
            RepositoryExtents = repoExtents ?? [],
            ProgramExtents = program ?? [],
            TargetIsNewVhdx = vhdx,
            MbrExtended = extended,
        }, cat);

    [Theory]
    [InlineData("Mbr", true, true)]
    [InlineData("Mbr", false, false)]
    [InlineData("Gpt", false, true)]
    [InlineData("Gpt", true, false)]
    [InlineData("Mbr", null, false)] // im normalen Windows: die Platte kann für einen anderen PC sein
    public void RestoringForTheOtherStartModeWarns(string style, bool? uefi, bool warns)
    {
        var target = new DiskInfo { Number = 3, Size = 1L << 40, SectorSize = 512, LayoutKnown = true };
        var img = new DiskImage { Style = style, SectorSize = 512, Size = 1L << 38, IsSystem = true };
        var issues = RestoreSafety.Check(new RestoreSafetyRequest { Image = img, TargetDisk = target, Uefi = uefi }, new DiskCatalogSnapshot { Disks = [target] });
        Assert.Equal(warns, issues.Any(i => i.Code == "firmware-mismatch" && i.Severity == SafetySeverity.Warning));
    }

    [Fact]
    public void OriginalDiskStillConnectedWarnsToUnplugIt()
    {
        var id = Guid.NewGuid();
        var target = new DiskInfo { Number = 3, Size = 1L << 40, SectorSize = 512, LayoutKnown = true };
        var old = new DiskInfo { Number = 0, Size = 1L << 38, SectorSize = 512, LayoutKnown = true, Style = DiskStyle.Gpt, DiskId = id };
        bool Warned(bool windows, params DiskInfo[] disks) => RestoreSafety.Check(new RestoreSafetyRequest
        {
            Image = new DiskImage { Style = "Gpt", SectorSize = 512, Size = 1L << 38, DiskId = id, IsSystem = windows }, TargetDisk = target,
        }, new DiskCatalogSnapshot { Disks = [.. disks] }).Any(i => i.Code == "original-connected");
        Assert.True(Warned(true, old, target));
        Assert.False(Warned(true, target));
        Assert.False(Warned(false, old, target)); // reine Datenplatte: kein Windows, das Buchstaben verwechselt
    }

    public static TheoryData<string, string> BlockerCases => new()
    {
        { "system", "target-system" },
        { "repository", "target-repository" },
        { "pagefile", "target-pagefile" },
        { "unsupported", "target-unsupported" },
        { "unknown", "target-unknown-layout" },
        { "writeprotect", "target-write-protected" },
        { "sector", "sector-size" },
        { "small", "too-small" },
        { "partial", "partial" },
        { "missing", "target-missing" },
        { "collision", "id-collision" },
        { "mbr-extended", "mbr-extended" },
    };

    [Theory]
    [MemberData(nameof(BlockerCases))]
    public void Blockers(string scenario, string code)
    {
        var sys = Disk(0, tweak: d => d.IsSystem = true);
        DiskInfo target = scenario switch
        {
            "system" => sys,
            "pagefile" => Disk(1, tweak: d => d.HasPageFile = true),
            "unsupported" => Disk(1, tweak: d => d.Unsupported = "Dynamischer Datenträger"),
            "unknown" => Disk(1, tweak: d => d.LayoutKnown = false),
            "writeprotect" => Disk(1, tweak: d => d.IsWriteProtected = true),
            "sector" => Disk(1, sector: 4096),
            "small" => Disk(1, size: 50 * GiB),
            _ => Disk(1),
        };
        var others = new List<DiskInfo> { sys };
        if (scenario == "collision") others.Add(Disk(2, tweak: d => d.DiskId = Image().DiskId));
        if (target != sys) others.Add(target);
        var cat = Catalog(others.ToArray());
        var issues = Check(scenario == "missing" ? null : target, cat,
            img: scenario switch { "partial" => Image(partial: true), "mbr-extended" => Image("MBR"), _ => null },
            keepIds: scenario == "collision",
            repo: scenario == "repository" ? [1] : null,
            extended: scenario == "mbr-extended");
        Assert.Contains(issues, i => i.Code == code && i.Severity == SafetySeverity.Blocker);
        Assert.False(RestoreSafety.IsAllowed(issues));
        Assert.All(issues, i => Assert.False(string.IsNullOrWhiteSpace(i.Text)));
    }

    [Fact]
    public void CleanTargetIsAllowedWithDataLossWarning()
    {
        var target = Disk(1);
        var issues = Check(target, Catalog(Disk(0, tweak: d => d.IsSystem = true), target));
        Assert.True(RestoreSafety.IsAllowed(issues));
        var w = Assert.Single(issues, i => i.Severity == SafetySeverity.Warning);
        Assert.Equal("data-loss", w.Code);
        Assert.Contains("E:", w.Text);
    }

    [Fact]
    public void ExactSizeFitsGpt()
    {
        var img = Image();
        long need = img.Partitions[1].Offset + img.Partitions[1].Length + 33 * 512;
        Assert.True(RestoreSafety.IsAllowed(Check(Disk(1, size: need), Catalog(Disk(1, size: need)), img)));
        Assert.False(RestoreSafety.IsAllowed(Check(Disk(1, size: need - 512), Catalog(Disk(1, size: need - 512)), img)));
    }

    [Fact]
    public void PartialAllowedForNewVhdx()
    {
        var target = Disk(1);
        target.Partitions.Clear();
        var issues = Check(target, Catalog(target), Image(partial: true), vhdx: true);
        Assert.True(RestoreSafety.IsAllowed(issues));
        Assert.Empty(issues);
    }

    [Fact]
    public void OriginalDiskIsInfoAndKeepIdsAllowedThere()
    {
        var target = Disk(1, tweak: d => d.DiskId = Image().DiskId);
        var issues = Check(target, Catalog(target), keepIds: true);
        Assert.True(RestoreSafety.IsAllowed(issues));
        Assert.Contains(issues, i => i.Code == "target-original" && i.Severity == SafetySeverity.Info);
        Assert.True(RestoreSafety.SuggestKeepIds(Image(), Catalog(target), 1));
        Assert.False(RestoreSafety.SuggestKeepIds(Image(), Catalog(target, Disk(2)), 2));
    }

    [Fact]
    public void ReadOnlyAndOfflineAreInfos()
    {
        var target = Disk(1, tweak: d => { d.IsReadOnly = true; d.IsOffline = true; });
        var issues = Check(target, Catalog(target));
        Assert.True(RestoreSafety.IsAllowed(issues));
        Assert.Contains(issues, i => i.Code == "target-readonly");
        Assert.Contains(issues, i => i.Code == "target-offline");
    }

    [Fact]
    public void PartitionChecks()
    {
        var img = Image();
        var target = Disk(1);
        var tp = target.Partitions[0];
        var cat = Catalog(Disk(0, tweak: d => d.IsSystem = true), target);
        // passt (150 GiB ≥ 50 GiB)
        var ok = Check(target, cat, img, part: img.Partitions[1], targetPart: tp);
        Assert.True(RestoreSafety.IsAllowed(ok));
        Assert.Contains(ok, i => i.Code == "data-loss");
        // zu klein
        var small = new PartitionInfo { Number = 2, Offset = 160 * GiB, Length = 10 * GiB, Role = PartitionRole.Basic };
        target.Partitions.Add(small);
        Assert.Contains(Check(target, cat, img, part: img.Partitions[1], targetPart: small), i => i.Code == "partition-too-small");
        // gibt es nicht
        Assert.Contains(Check(target, cat, img, part: img.Partitions[1], targetPart: new PartitionInfo { Offset = 5, Length = 5 }), i => i.Code == "partition-missing");
        // Windows-Partition
        tp.Volume!.IsWindows = true;
        Assert.Contains(Check(target, cat, img, part: img.Partitions[1], targetPart: tp), i => i.Code == "partition-windows");
        // Behälter
        var ext = new PartitionInfo { Offset = 170 * GiB, Length = 20 * GiB, Role = PartitionRole.Extended, MbrType = 0x0F };
        target.Partitions.Add(ext);
        Assert.Contains(Check(target, cat, img, part: img.Partitions[1], targetPart: ext), i => i.Code == "partition-container");
    }

    [Fact]
    public void PartitionWithKeepIdsIsAllowedNextToOriginal()
    {
        // Original-Platte samt Originalpartition steckt noch; beim Zurückschreiben einer Partition werden keine GUIDs geschrieben
        var img = Image();
        var original = Disk(2, tweak: d => { d.DiskId = img.DiskId; d.Partitions[0].Id = img.Partitions[1].Id; });
        var target = Disk(1);
        var issues = Check(target, Catalog(original, target), img, keepIds: true, part: img.Partitions[1], targetPart: target.Partitions[0]);
        Assert.True(RestoreSafety.IsAllowed(issues));
        Assert.DoesNotContain(issues, i => i.Code == "id-collision");
        // die ganze Platte mit alten IDs weiterhin nicht
        Assert.Contains(Check(target, Catalog(original, target), img, keepIds: true), i => i.Code == "id-collision" && i.Severity == SafetySeverity.Blocker);
    }

    [Fact]
    public void FailedBootRepairTurnsSuccessIntoWarning()
    {
        var ok = new RestoreResult { Outcome = RunOutcome.Success, BytesWritten = 42, VerifiedBytes = 42, Summary = "42 B geschrieben" };
        Assert.Same(ok, BootRepair.Apply(ok, BootRepairOutcome.Repaired));
        Assert.Same(ok, BootRepair.Apply(ok, BootRepairOutcome.NotNeeded));
        var warned = BootRepair.Apply(ok, BootRepairOutcome.Failed);
        Assert.Equal(RunOutcome.Warning, warned.Outcome);
        Assert.StartsWith(ok.Summary, warned.Summary);
        Assert.True(warned.Summary.Length > ok.Summary.Length);
        Assert.Equal(42, warned.BytesWritten);
        Assert.Equal(42, warned.VerifiedBytes);
        Assert.NotEqual(warned.Summary, BootRepair.Apply(ok, BootRepairOutcome.Failed, vhdx: true).Summary);
        var second = BootRepair.Apply(ok, BootRepairOutcome.OnlyFirst);
        Assert.Equal(RunOutcome.Warning, second.Outcome);
        Assert.NotEqual(warned.Summary, second.Summary);
        // ein schon gescheiterter Lauf bleibt gescheitert
        var failed = new RestoreResult { Outcome = RunOutcome.Failed, Summary = "x" };
        Assert.Same(failed, BootRepair.Apply(failed, BootRepairOutcome.Failed));
    }

    [Fact]
    public void PartitionOnSystemDiskOnlyRefusedForWindowsItself()
    {
        // Datenpartition neben Windows (z. B. D: auf derselben Platte): erlaubt, die Plattenregeln gelten nur für ganze Platten
        var sys = Disk(0, tweak: d => { d.IsSystem = true; d.HasPageFile = true; d.HasBootPartition = true; });
        var img = Image();
        var ok = Check(sys, Catalog(sys), img, part: img.Partitions[1], targetPart: sys.Partitions[0], repo: [0]);
        Assert.True(RestoreSafety.IsAllowed(ok));
        Assert.DoesNotContain(ok, i => i.Code is "target-system" or "target-boot" or "target-pagefile" or "target-repository");
        // die Windows-Partition selbst bzw. die mit der Auslagerungsdatei nicht
        sys.Partitions[0].Volume!.IsWindows = true;
        Assert.Contains(Check(sys, Catalog(sys), img, part: img.Partitions[1], targetPart: sys.Partitions[0]), i => i.Code == "partition-windows");
        sys.Partitions[0].Volume!.IsWindows = false;
        sys.Partitions[0].Volume!.HasPageFile = true;
        Assert.Contains(Check(sys, Catalog(sys), img, part: img.Partitions[1], targetPart: sys.Partitions[0]), i => i.Code == "target-pagefile");
        // die ganze Platte weiterhin nicht
        Assert.Contains(Check(sys, Catalog(sys), img), i => i.Code == "target-system");
    }

    [Fact]
    public void BootDiskOfRunningWindowsIsRefused()
    {
        // Windows auf Platte 0, gestartet aber von der EFI-Partition auf Platte 1
        var sys = Disk(0, tweak: d => d.IsSystem = true);
        var boot = Disk(1, tweak: d => d.HasBootPartition = true);
        var issues = Check(boot, Catalog(sys, boot));
        Assert.Contains(issues, i => i.Code == "target-boot" && i.Severity == SafetySeverity.Blocker);
        // Partition daneben: erlaubt; die Startpartition selbst nicht
        var img = Image();
        Assert.True(RestoreSafety.IsAllowed(Check(boot, Catalog(sys, boot), img, part: img.Partitions[1], targetPart: boot.Partitions[0])));
        boot.Partitions[0].Volume!.IsBoot = true;
        Assert.Contains(Check(boot, Catalog(sys, boot), img, part: img.Partitions[1], targetPart: boot.Partitions[0]), i => i.Code == "partition-boot");
    }

    [Fact]
    public void RepositoryAndProgramPlacesAreProtected()
    {
        var target = Disk(1);
        var second = new PartitionInfo { Number = 2, Offset = 160 * GiB, Length = 20 * GiB, Role = PartitionRole.Basic, Id = Guid.NewGuid() };
        target.Partitions.Add(second);
        var cat = Catalog(target);
        var img = Image();
        var onFirst = new VolumeExtent(1, target.Partitions[0].Offset, target.Partitions[0].Length);
        // ganze Platte: Sicherung bzw. Programm irgendwo darauf → abgelehnt
        Assert.Contains(Check(target, cat, repoExtents: [onFirst]), i => i.Code == "target-repository");
        Assert.Contains(Check(target, cat, program: [onFirst]), i => i.Code == "target-program");
        // Partition: nur die, auf der sie liegen
        Assert.Contains(Check(target, cat, img, part: img.Partitions[1], targetPart: target.Partitions[0], repoExtents: [onFirst]), i => i.Code == "target-repository");
        Assert.Contains(Check(target, cat, img, part: img.Partitions[1], targetPart: target.Partitions[0], program: [onFirst]), i => i.Code == "target-program");
        var other = Check(target, cat, img, part: img.Partitions[1], targetPart: second, repoExtents: [onFirst], program: [onFirst]);
        Assert.DoesNotContain(other, i => i.Code is "target-repository" or "target-program");
        // auf einer anderen Platte: egal
        Assert.True(RestoreSafety.IsAllowed(Check(target, cat, repoExtents: [new VolumeExtent(0, 0, 100 * GiB)], program: [new VolumeExtent(2, 0, GiB)])));
    }

    [Fact]
    public void IdentityRecognisesRenumberedDisk()
    {
        var chosen = Disk(1);
        var id = chosen.Identity;
        Assert.True(id.Describes(chosen));
        // andere Platte unter derselben Nummer (Platte abgesteckt, andere rückt nach)
        Assert.False(id.Describes(Disk(1, tweak: d => d.Serial = "ANDERE")));
        Assert.False(id.Describes(Disk(1, size: 300 * GiB, tweak: d => { d.Serial = chosen.Serial; d.Model = chosen.Model; })));
        // gleiches Modell ohne Seriennummer (typisch bei USB): unterscheidbar an der Datenträger-GUID
        var twin = Disk(1, tweak: d => { d.Serial = chosen.Serial; d.Model = chosen.Model; });
        Assert.False(id.Describes(twin));
        twin.DiskId = chosen.DiskId;
        Assert.True(id.Describes(twin));
        // die gewählte Platte unter neuer Nummer: passt nicht mehr zur alten Nummer
        Assert.False(id.Describes(Disk(2, tweak: d => { d.Serial = chosen.Serial; d.Model = chosen.Model; d.DiskId = chosen.DiskId; })));
        // leer gewählt: eine baugleiche Platte mit Partitionen ist eine andere
        var raw = id with { Style = DiskStyle.Raw };
        Assert.False(raw.Describes(twin));
        twin.Style = DiskStyle.Raw;
        Assert.True(raw.Describes(twin));
    }

    [Fact]
    public void BackupInUnknownPlaceBlocksDiskAndPartition()
    {
        var disk = Disk(1);
        var cat = Catalog(Disk(0), disk);
        var img = Image();
        SafetyIssue? Find(PartitionImage? part) => RestoreSafety.Check(new RestoreSafetyRequest
        {
            Image = img, Partition = part, TargetDisk = disk, TargetPartition = part == null ? null : disk.Partitions[0], RepositoryPlacementUnknown = true,
        }, cat).FirstOrDefault(i => i.Code == "repository-unknown");
        Assert.Equal(SafetySeverity.Blocker, Find(null)?.Severity);
        Assert.Equal(SafetySeverity.Blocker, Find(img.Partitions[1])?.Severity);
        Assert.DoesNotContain(Check(disk, cat), i => i.Code == "repository-unknown");

        // Netzwerk ist kein unbekannter Ort; ein lokaler Pfad, den der Katalog keiner Platte zuordnet, schon
        Assert.False(DiskCatalog.PlacementUnknown(@"\\nas\sicherung", cat));
        Assert.True(DiskCatalog.PlacementUnknown(Path.GetTempPath(), new DiskCatalogSnapshot()));
        Assert.False(DiskCatalog.PlacementUnknown("", cat));

        // und so kommt es beim Wiederherstellen auch an
        var src = new SnapshotManifestRef(new SnapshotManifest { Disks = [img] }, img);
        Assert.Contains(WindowsRestore.Check(src, disk.Identity, null, keepIds: false, [Path.GetTempPath()], cat), i => i.Code == "repository-unknown");
        Assert.DoesNotContain(WindowsRestore.Check(src, disk.Identity, null, keepIds: false, [@"\\nas\sicherung"], cat), i => i.Code == "repository-unknown");
    }

    [Fact]
    public void BitLockerTargetIsAnnounced()
    {
        var disk = Disk(1);
        var img = Image();
        var issues = RestoreSafety.Check(new RestoreSafetyRequest
        {
            Image = img, Partition = img.Partitions[1], TargetDisk = disk, TargetPartition = disk.Partitions[0], TargetBitLocker = true,
        }, Catalog(Disk(0), disk));
        Assert.Contains(issues, i => i.Code == "target-bitlocker" && i.Severity == SafetySeverity.Warning);
        Assert.DoesNotContain(issues, i => i.Code.StartsWith("skipped-folders", StringComparison.Ordinal));

        // mit ausgelassenen Ordnern verboten: vor dem Neustart ließen sie sich nicht leeren
        img.Partitions[1].SkippedFolders = [new SkippedFolder { Path = "Spiele" }];
        issues = RestoreSafety.Check(new RestoreSafetyRequest
        {
            Image = img, Partition = img.Partitions[1], TargetDisk = disk, TargetPartition = disk.Partitions[0], TargetBitLocker = true,
        }, Catalog(Disk(0), disk));
        Assert.Contains(issues, i => i.Code == "skipped-folders-bitlocker" && i.Severity == SafetySeverity.Blocker);
        Assert.Contains(Check(disk, Catalog(Disk(0), disk), img), i => i.Code == "skipped-folders" && i.Severity == SafetySeverity.Warning);
    }

    [Fact]
    public void DiskBroughtOnlineKeepsItsIdentityWithTheNewId()
    {
        var id = Disk(1).Identity;
        var now = new DiskLayout { Style = DiskStyle.Gpt, DiskId = Guid.NewGuid() };
        Assert.Equal(id with { DiskId = now.DiskId }, PhysicalDiskTarget.WithNewId(id, now));
        Assert.Equal(id, PhysicalDiskTarget.WithNewId(id, null));
        Assert.Equal(id, PhysicalDiskTarget.WithNewId(id, new DiskLayout { Style = DiskStyle.Mbr, Signature = 5 })); // anderer Stil: die Prüfung danach lehnt ab
    }

    [Fact]
    public void RestoreToRenumberedDiskIsRefused()
    {
        // Beim Bestätigen war Platte 1 die gewählte; jetzt steckt unter Nummer 1 eine andere Platte
        var chosen = Disk(1);
        var now = Disk(1, tweak: d => d.Serial = "ANDERE");
        var img = Image();
        var snap = new SnapshotManifest { Disks = [img] };
        var issues = WindowsRestore.Check(new SnapshotManifestRef(snap, img), chosen.Identity, null, keepIds: false, [], Catalog(Disk(0), now));
        Assert.Contains(issues, i => i.Code == "target-missing" && i.Severity == SafetySeverity.Blocker);
        Assert.True(RestoreSafety.IsAllowed(WindowsRestore.Check(new SnapshotManifestRef(snap, img), chosen.Identity, null, keepIds: false, [], Catalog(Disk(0), chosen))));
    }

    [Fact]
    public void BootVolumeIsMarkedOnItsDisk()
    {
        var sys = Disk(0);
        var other = Disk(1);
        var esp = new VolumeInfo { GuidPath = @"\\?\Volume{eeeeeeee-0000-0000-0000-000000000001}\", FileSystem = "FAT32", Extents = [new VolumeExtent(1, 1 << 20, 100 << 20)] };
        other.Partitions.Add(new PartitionInfo { Number = 2, Offset = 1 << 20, Length = 100 << 20, Role = PartitionRole.Efi, Volume = esp });
        sys.Partitions[0].Volume!.Extents = [new VolumeExtent(0, 1 << 20, 150 * GiB)];
        var cat = Catalog(sys, other);
        DiskCatalog.MarkSystem(cat, sys.Partitions[0].Volume!.GuidPath, [], esp.GuidPath);
        Assert.True(sys.IsSystem);
        Assert.False(sys.HasBootPartition);
        Assert.True(other.HasBootPartition);
        Assert.False(other.IsSystem);
        Assert.True(esp.IsBoot);
        // ohne Angabe (z. B. Rettungsumgebung) bleibt nichts markiert
        var cat2 = Catalog(Disk(0), Disk(1));
        DiskCatalog.MarkSystem(cat2, null, [], null);
        Assert.DoesNotContain(cat2.Disks, d => d.HasBootPartition || d.IsSystem);
    }
}

public class RestoreLayoutTests
{
    private const long MiB = 1 << 20;

    private static DiskImage Img(string style, int sector, params (long Off, long Len)[] parts) => new()
    {
        Style = style,
        SectorSize = sector,
        Size = 100 * MiB,
        DiskId = Guid.NewGuid(),
        Signature = 0xABCD,
        Partitions = parts.Select((p, i) => new PartitionImage { Number = i + 1, Offset = p.Off, Length = p.Len, Id = Guid.NewGuid(), Type = PartitionTypes.BasicData, MbrType = 7 }).ToList(),
    };

    [Theory]
    [InlineData(512, 17408, 16896)]
    [InlineData(4096, 24576, 20480)]
    public void GptReservedAreas(int sector, long head, long tail)
    {
        Assert.Equal(head, RestoreLayout.GptHead(sector));
        Assert.Equal(tail, RestoreLayout.GptTail(sector));
    }

    [Fact]
    public void BiggerTargetKeepsOffsets()
    {
        var img = Img("GPT", 512, (MiB, 10 * MiB), (11 * MiB, 50 * MiB));
        var l = RestoreLayout.Plan(img, 1000 * MiB, 512, newIds: false);
        Assert.Equal(img.DiskId, l.DiskId);
        Assert.Equal(img.Partitions.Select(p => (p.Offset, p.Length, p.Id)), l.Partitions.Select(p => (p.Offset, p.Length, p.Id)));
        Assert.Equal(1000 * MiB - 17408 - 16896, l.GptUsableLength);
    }

    [Fact]
    public void NewIdsAreFreshAndDeterministicWithGenerator()
    {
        var img = Img("GPT", 4096, (MiB, 10 * MiB));
        int n = 0;
        var l = RestoreLayout.Plan(img, 100 * MiB, 4096, newIds: true, newGuid: () => new Guid(++n, 0, 0, new byte[8]));
        Assert.Equal(new Guid(1, 0, 0, new byte[8]), l.DiskId);
        Assert.Equal(new Guid(2, 0, 0, new byte[8]), l.Partitions[0].Id);
        var mbr = RestoreLayout.Plan(Img("MBR", 512, (MiB, 10 * MiB)), 100 * MiB, 512, newIds: true, newSignature: () => 42);
        Assert.Equal(42u, mbr.Signature);
        Assert.Equal(0xABCDu, RestoreLayout.Plan(Img("MBR", 512, (MiB, 10 * MiB)), 100 * MiB, 512, newIds: false).Signature);
    }

    [Theory]
    [InlineData("GPT", 512, 61 * MiB + 16896, true)]
    [InlineData("GPT", 512, 61 * MiB + 16896 - 512, false)]
    [InlineData("MBR", 512, 61 * MiB, true)]
    [InlineData("MBR", 512, 61 * MiB - 512, false)]
    public void SmallerTarget(string style, int sector, long size, bool fits)
    {
        var img = Img(style, sector, (MiB, 10 * MiB), (11 * MiB, 50 * MiB));
        if (fits) Assert.NotNull(RestoreLayout.Plan(img, size, sector, true));
        else Assert.Equal("too-small", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(img, size, sector, true)).Code);
    }

    [Fact]
    public void Refusals()
    {
        Assert.Equal("sector-size", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(Img("GPT", 512, (MiB, MiB)), 100 * MiB, 4096, true)).Code);
        Assert.Equal("raw-style", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(Img("RAW", 512, (MiB, MiB)), 100 * MiB, 512, true)).Code);
        Assert.Equal("mbr-extended", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(Img("MBR", 512, (MiB, MiB)), 100 * MiB, 512, true, mbrExtended: true)).Code);
        Assert.Equal("mbr-extended", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(Img("MBR", 512, (MiB, MiB), (2 * MiB, MiB), (3 * MiB, MiB), (4 * MiB, MiB), (5 * MiB, MiB)), 100 * MiB, 512, true)).Code);
        Assert.Equal("overlap", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(Img("GPT", 512, (MiB, 2 * MiB), (2 * MiB, MiB)), 100 * MiB, 512, true)).Code);
        Assert.Equal("alignment", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(Img("GPT", 4096, (MiB + 512, MiB)), 100 * MiB, 4096, true)).Code);
        Assert.Equal("alignment", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(Img("GPT", 512, (1024, MiB)), 100 * MiB, 512, true)).Code);
        // MBR über 2 TiB
        var big = Img("MBR", 512, (MiB, 3L << 40));
        Assert.Equal("mbr-limit", Assert.Throws<RestoreLayoutException>(() => RestoreLayout.Plan(big, 4L << 40, 512, true)).Code);
        // GPT über 2 TiB geht
        var gptBig = Img("GPT", 512, (MiB, 3L << 40));
        Assert.Equal(3L << 40, RestoreLayout.Plan(gptBig, 4L << 40, 512, true).Partitions[0].Length);
    }

    [Fact]
    public void CompareFindsDifferences()
    {
        var img = Img("GPT", 512, (MiB, 10 * MiB), (11 * MiB, 50 * MiB));
        var l = RestoreLayout.Plan(img, 100 * MiB, 512, true);
        var same = DiskStructs.ParseLayout(DiskStructs.BuildLayout(l, 512));
        Assert.Null(RestoreLayout.Compare(l, same));
        same.Partitions[1].Length -= 512;
        Assert.NotNull(RestoreLayout.Compare(l, same));
        var other = DiskStructs.ParseLayout(DiskStructs.BuildLayout(l, 512));
        other.DiskId = Guid.NewGuid();
        Assert.NotNull(RestoreLayout.Compare(l, other));
    }
}

public class DiskStructsTests
{
    [Fact]
    public void GptLayoutRoundTrip()
    {
        var l = new DiskLayout
        {
            Style = DiskStyle.Gpt,
            DiskId = Guid.NewGuid(),
            GptUsableStart = 17408,
            GptUsableLength = 1_000_000_000,
            Partitions =
            [
                new LayoutPartition { Offset = 1 << 20, Length = 100 << 20, Type = PartitionTypes.Efi, Id = Guid.NewGuid(), Name = "EFI system partition", Attributes = 0x8000000000000000 },
                new LayoutPartition { Offset = 101 << 20, Length = 16 << 20, Type = PartitionTypes.Msr, Id = Guid.NewGuid(), Name = "Microsoft reserved partition" },
                new LayoutPartition { Offset = 117 << 20, Length = 500 << 20, Type = PartitionTypes.Recovery, Id = Guid.NewGuid(), Name = new string('x', 40), Attributes = 0x8000000000000001 },
            ],
        };
        var buf = DiskStructs.BuildLayout(l, 512);
        Assert.Equal(48 + 3 * 144, buf.Length);
        var p = DiskStructs.ParseLayout(buf);
        Assert.Equal(DiskStyle.Gpt, p.Style);
        Assert.Equal(l.DiskId, p.DiskId);
        Assert.Equal(17408, p.GptUsableStart);
        Assert.Equal(128, p.GptMaxPartitions);
        Assert.Equal(3, p.Partitions.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(l.Partitions[i].Offset, p.Partitions[i].Offset);
            Assert.Equal(l.Partitions[i].Length, p.Partitions[i].Length);
            Assert.Equal(l.Partitions[i].Type, p.Partitions[i].Type);
            Assert.Equal(l.Partitions[i].Id, p.Partitions[i].Id);
            Assert.Equal(l.Partitions[i].Attributes, p.Partitions[i].Attributes);
            Assert.Equal(i + 1, p.Partitions[i].Number);
        }
        Assert.Equal(new string('x', 36), p.Partitions[2].Name); // GPT-Namen haben höchstens 36 Zeichen
        Assert.Equal(1, buf[48 + 28]); // RewritePartition
    }

    [Fact]
    public void MbrLayoutHasFourEntries()
    {
        var l = new DiskLayout
        {
            Style = DiskStyle.Mbr,
            Signature = 0xDEADBEEF,
            Partitions = [new LayoutPartition { Offset = 1 << 20, Length = 50 << 20, MbrType = 0x07, MbrActive = true }],
        };
        var buf = DiskStructs.BuildLayout(l, 512);
        Assert.Equal(48 + 4 * 144, buf.Length);
        Assert.Equal(4, BitConverter.ToInt32(buf, 4));
        Assert.Equal(1, buf[48 + 144 * 3 + 28]); // auch leere Einträge werden geschrieben
        Assert.Equal(2048u, BitConverter.ToUInt32(buf, 48 + 32 + 4)); // HiddenSectors
        var p = DiskStructs.ParseLayout(buf);
        Assert.Equal(0xDEADBEEFu, p.Signature);
        var e = Assert.Single(p.Partitions);
        Assert.True(e.MbrActive);
        Assert.Equal(0x07, e.MbrType);
        Assert.False(e.IsLogical);
        l.Partitions[0].IsLogical = true;
        Assert.Throws<NotSupportedException>(() => DiskStructs.BuildLayout(l, 512));
    }

    [Fact]
    public void MbrLogicalEntriesAreMarked()
    {
        // 8 Einträge: 4 primär (1 Daten, 1 Behälter), dann EBR-Gruppe mit einem logischen Laufwerk
        var buf = new byte[48 + 8 * 144];
        BitConverter.GetBytes(0).CopyTo(buf, 0);
        BitConverter.GetBytes(8).CopyTo(buf, 4);
        void Entry(int i, long off, long len, byte type)
        {
            int o = 48 + i * 144;
            BitConverter.GetBytes(off).CopyTo(buf, o + 8);
            BitConverter.GetBytes(len).CopyTo(buf, o + 16);
            buf[o + 32] = type;
        }
        Entry(0, 1 << 20, 10 << 20, 0x07);
        Entry(1, 11 << 20, 50 << 20, 0x0F);
        Entry(4, 12 << 20, 20 << 20, 0x07);
        var l = DiskStructs.ParseLayout(buf);
        Assert.Equal(3, l.Partitions.Count);
        Assert.Equal(PartitionRole.Extended, PartitionTypes.FromMbr(l.Partitions[1].MbrType));
        Assert.True(l.Partitions[2].IsLogical);
    }

    [Fact]
    public void CreateDiskBuffer()
    {
        var g = Guid.NewGuid();
        var b = DiskStructs.BuildCreateDisk(DiskStyle.Gpt, g, 0);
        Assert.Equal(24, b.Length);
        Assert.Equal(1, BitConverter.ToInt32(b, 0));
        Assert.Equal(g, new Guid(b.AsSpan(4, 16)));
        Assert.Equal(128, BitConverter.ToInt32(b, 20));
        var m = DiskStructs.BuildCreateDisk(DiskStyle.Mbr, Guid.Empty, 0x1234);
        Assert.Equal(0, BitConverter.ToInt32(m, 0));
        Assert.Equal(0x1234u, BitConverter.ToUInt32(m, 4));
    }

    [Fact]
    public void DeviceDescriptorAndExtents()
    {
        var d = new byte[128];
        BitConverter.GetBytes(64).CopyTo(d, 12); // Vendor
        BitConverter.GetBytes(72).CopyTo(d, 16); // Product
        BitConverter.GetBytes(100).CopyTo(d, 24); // Serial
        BitConverter.GetBytes(17).CopyTo(d, 28); // NVMe
        d[10] = 0;
        "NVMe\0"u8.CopyTo(d.AsSpan(64));
        "Samsung SSD 990 \0"u8.CopyTo(d.AsSpan(72));
        "  S6Z1NJ0W  \0"u8.CopyTo(d.AsSpan(100));
        var (v, p, s, bus, rem) = DiskStructs.ParseDeviceDescriptor(d);
        Assert.Equal(("NVMe", "Samsung SSD 990", "S6Z1NJ0W", 17, false), (v, p, s, bus, rem));
        Assert.Equal("NVMe", DiskStructs.BusName(bus));
        Assert.Equal("USB", DiskStructs.BusName(7));

        var e = new byte[8 + 2 * 24];
        BitConverter.GetBytes(2).CopyTo(e, 0);
        BitConverter.GetBytes(3).CopyTo(e, 8);
        BitConverter.GetBytes(1L << 20).CopyTo(e, 16);
        BitConverter.GetBytes(5L << 30).CopyTo(e, 24);
        BitConverter.GetBytes(4).CopyTo(e, 32);
        var x = DiskStructs.ParseDiskExtents(e);
        Assert.Equal(2, x.Count);
        Assert.Equal(new VolumeExtent(3, 1 << 20, 5L << 30), x[0]);
        Assert.Equal(4, x[1].Disk);
    }

    [Fact]
    public void Roles()
    {
        Assert.Equal(PartitionRole.Efi, PartitionTypes.FromGpt(new Guid("c12a7328-f81f-11d2-ba4b-00a0c93ec93b")));
        Assert.Equal(PartitionRole.Msr, PartitionTypes.FromGpt(new Guid("e3c9e316-0b5c-4db8-817d-f92df00215ae")));
        Assert.Equal(PartitionRole.Recovery, PartitionTypes.FromGpt(new Guid("de94bba4-06d1-4d40-a16a-bfd50179d6ac")));
        Assert.Equal(PartitionRole.Basic, PartitionTypes.FromGpt(new Guid("ebd0a0a2-b9e5-4433-87c0-68b6b72699c7")));
        Assert.Equal(PartitionRole.Dynamic, PartitionTypes.FromGpt(PartitionTypes.LdmData));
        Assert.Equal(PartitionRole.StoragePool, PartitionTypes.FromGpt(PartitionTypes.StorageSpaces));
        Assert.Equal(PartitionRole.Recovery, PartitionTypes.FromMbr(0x27));
        Assert.Equal(PartitionRole.Efi, PartitionTypes.FromMbr(0xEF));
        Assert.Equal(PartitionRole.Dynamic, PartitionTypes.FromMbr(0x42));
        Assert.Equal(PartitionRole.Extended, PartitionTypes.FromMbr(0x05));
        Assert.Equal("Efi", PartitionTypes.ToManifestRole(PartitionRole.Efi));
        Assert.Equal("Other", PartitionTypes.ToManifestRole(PartitionRole.Dynamic));
        Assert.Equal(PartitionRole.Recovery, PartitionTypes.FromManifestRole("Recovery"));
        Assert.NotEmpty(PartitionTypes.RoleText(PartitionRole.Efi));
    }

    [Fact]
    public void BrowseOpensTheDriveOfTheChosenPartition()
    {
        // Eingebundene VHDX als Platte 7: C-Kopie bei 101 MiB, D-Kopie bei 60 GiB, EFI ohne Buchstaben
        VolumeInfo Vol(string? letter, long offset) => new()
        {
            GuidPath = $@"\\?\Volume{{{Guid.NewGuid()}}}\", MountPoints = letter != null ? [letter] : [], Extents = [new VolumeExtent(7, offset, 1L << 30)],
        };
        var vols = new[] { Vol(null, 1 << 20), Vol(@"F:\", 101 << 20), Vol(@"G:\", 60L << 30) };
        Assert.Equal(new[] { @"G:\", @"F:\" }, VhdxImaging.OrderRoots(vols, 60L << 30));
        Assert.Equal(new[] { @"F:\", @"G:\" }, VhdxImaging.OrderRoots(vols, 101 << 20));
        // ohne Partition bzw. ohne Treffer: wie gefunden
        Assert.Equal(new[] { @"F:\", @"G:\" }, VhdxImaging.OrderRoots(vols, null));
        Assert.Equal(new[] { @"F:\", @"G:\" }, VhdxImaging.OrderRoots(vols, 5));
    }

    [Fact]
    public void BrowseWaitsOnlyForDataVolumes()
    {
        VolumeInfo Vol(string? letter, long offset) => new()
        {
            FileSystem = "NTFS", MountPoints = letter != null ? [letter] : [], Extents = [new VolumeExtent(7, offset, 1L << 30)],
        };
        var efi = Vol(null, 1 << 20);
        HashSet<long> data = [101 << 20];
        Assert.True(VhdxImaging.VolumesReady([efi, Vol(@"F:", 101 << 20)], data));
        Assert.False(VhdxImaging.VolumesReady([efi, Vol(null, 101 << 20)], data));
        Assert.False(VhdxImaging.VolumesReady([efi, Vol(@"F:", 101 << 20)], null)); // Layout unbekannt: auf alle warten
        Assert.False(VhdxImaging.VolumesReady([], data));
    }

    [Fact]
    public void VhdxTargetChecksFatAndSpace()
    {
        const long GiB = 1L << 30;
        Assert.NotNull(VhdxImaging.TargetRefusal("FAT32", 5 * GiB, 100 * GiB));
        Assert.Null(VhdxImaging.TargetRefusal("FAT32", 3 * GiB, 100 * GiB));
        Assert.Null(VhdxImaging.TargetRefusal("exFAT", 5 * GiB, 100 * GiB));
        Assert.NotNull(VhdxImaging.TargetRefusal("NTFS", 5 * GiB, 4 * GiB));
        Assert.Null(VhdxImaging.TargetRefusal("", 5 * GiB, -1)); // Netzwerk ohne Angaben: nicht vorab ablehnen
        // echter Ordner ohne abschließenden Backslash: der freie Platz wird gelesen (sonst käme bei „zu groß“ null)
        string tmp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        Assert.NotNull(VhdxImaging.TargetProblem(tmp, long.MaxValue));
        Assert.Null(VhdxImaging.TargetProblem(tmp, 0));
    }

    [Fact]
    public void VolumeWithUnknownPlacementStopsDiskLock()
    {
        var known = new VolumeInfo { FileSystem = "NTFS", MountPoints = [@"C:"], Extents = [new VolumeExtent(0, 1 << 20, 1L << 30)] };
        var unformatted = new VolumeInfo();
        var unknown = new VolumeInfo { FileSystem = "NTFS", MountPoints = [@"E:"] };
        var emptyCardReader = new VolumeInfo { MountPoints = [@"F:"] }; // Buchstabe, aber kein Medium und kein Dateisystem
        Assert.Null(VolumeLockSet.UnknownPlacement([known, unformatted, emptyCardReader], _ => true));
        Assert.Same(unknown, VolumeLockSet.UnknownPlacement([known, unknown], _ => true));
        Assert.Null(VolumeLockSet.UnknownPlacement([known, unknown], v => v != unknown)); // z. B. DVD-Laufwerk, laufendes Windows
    }

    [Fact]
    public void RepositoryInMountedVhdxProtectsTheHostDisk()
    {
        const long GiB = 1L << 30;
        var host = new VolumeInfo { GuidPath = @"\\?\Volume{a}\", Extents = { new VolumeExtent(0, 1 << 20, 100 * GiB) } };
        var snap = new DiskCatalogSnapshot
        {
            Disks =
            {
                new DiskInfo { Number = 0, Size = 500 * GiB, Bus = "NVMe" },
                new DiskInfo { Number = 1, Size = 64 * GiB, Bus = "USB" },
                new DiskInfo { Number = 2, Size = 50 * GiB, Bus = "VHD", IsVirtual = true },
                new DiskInfo { Number = 3, Size = 50 * GiB, Bus = "SCSI", Model = "Msft Virtual Disk", IsVirtual = true }, // Hyper-V-Gast
            },
            Volumes = { host },
        };
        var inVhdx = new[] { new VolumeExtent(2, 1 << 20, 40 * GiB) };
        int[] Disks(IEnumerable<VolumeExtent> x) => x.Select(e => e.Disk).Distinct().Order().ToArray();

        // Datei gefunden: virtuelle Platte und das Volume mit der Datei
        var found = DiskCatalog.WithHostDisks(inVhdx, snap, _ => [@"\\?\Volume{a}"]);
        Assert.Equal([0, 2], Disks(found));
        Assert.Contains(host.Extents[0], found);
        // Datei nicht ermittelbar oder Volume unbekannt: alle echten Platten gesperrt
        Assert.Equal([0, 1, 2], Disks(DiskCatalog.WithHostDisks(inVhdx, snap, _ => null)));
        Assert.Equal([0, 1, 2], Disks(DiskCatalog.WithHostDisks(inVhdx, snap, _ => [@"\\?\Volume{x}\"])));
        // Datei auf einer Freigabe: keine lokale Platte betroffen
        Assert.Equal([2], Disks(DiskCatalog.WithHostDisks(inVhdx, snap, _ => [@"\\nas\vhd\"])));
        // Platte im Hyper-V-Gast und echte Platten: unverändert
        Assert.Equal([3], Disks(DiskCatalog.WithHostDisks([new VolumeExtent(3, 0, GiB)], snap, _ => null)));
        Assert.Equal([1], Disks(DiskCatalog.WithHostDisks([new VolumeExtent(1, 0, GiB)], snap, _ => throw new InvalidOperationException())));
    }

    [Fact]
    public void SubstDrivesMapToTheRealPath()
    {
        var dos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["S:"] = @"\??\D:\Daten\Sicherung",
            ["T:"] = @"\??\S:\Unter",          // subst auf ein subst-Laufwerk
            ["R:"] = @"\??\E:\",               // subst auf einen Laufwerksstamm
            ["N:"] = @"\??\UNC\nas\backup",    // subst auf eine Freigabe
            ["D:"] = @"\Device\HarddiskVolume3",
            ["L:"] = @"\??\L:\",               // auf sich selbst: endet nach wenigen Schritten
        };
        string? Q(string n) => dos.TryGetValue(n, out var t) ? t : null;
        Assert.Equal(@"D:\Daten\Sicherung\Gimbo", DiskCatalog.ResolveSubst(@"S:\Gimbo", Q));
        Assert.Equal(@"D:\Daten\Sicherung", DiskCatalog.ResolveSubst(@"S:\", Q));
        Assert.Equal(@"D:\Daten\Sicherung\Unter\x", DiskCatalog.ResolveSubst(@"T:\x", Q));
        Assert.Equal(@"E:\Gimbo", DiskCatalog.ResolveSubst(@"R:\Gimbo", Q));
        Assert.Equal(@"E:\", DiskCatalog.ResolveSubst(@"R:\", Q));
        Assert.Equal(@"\\nas\backup\Gimbo", DiskCatalog.ResolveSubst(@"N:\Gimbo", Q));
        Assert.Equal(@"L:\x", DiskCatalog.ResolveSubst(@"L:\x", Q));
        // echte Laufwerke, unbekannte Laufwerke und andere Pfade bleiben
        Assert.Equal(@"D:\Gimbo", DiskCatalog.ResolveSubst(@"D:\Gimbo", Q));
        Assert.Equal(@"X:\Gimbo", DiskCatalog.ResolveSubst(@"X:\Gimbo", Q));
        Assert.Equal(@"\\nas\x", DiskCatalog.ResolveSubst(@"\\nas\x", Q));
        Assert.Equal(@"\\?\Volume{1}\x", DiskCatalog.ResolveSubst(@"\\?\Volume{1}\x", Q));
    }

    [Fact]
    public void PageFileRootsAndOsText()
    {
        Assert.Equal(new[] { "C:\\", "D:\\" }, DiskCatalog.ParsePageFileRoots([@"\??\C:\pagefile.sys", @"\??\d:\pagefile.sys", @"\??\C:\swapfile.sys", ""]));
        Assert.Equal("Windows 11 Pro 25H2 (26200.1234)", SystemInfo.Describe("Windows 10 Pro", "25H2", "26200", 1234));
        Assert.Equal("Windows 10 Pro 22H2 (19045)", SystemInfo.Describe("Windows 10 Pro", "22H2", "19045", -1));
    }

    [Fact]
    public void BootRepairFindsWindowsThatWasNotRunningDuringTheBackup()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-win-" + Guid.NewGuid().ToString("N"));
        string win = Path.Combine(root, "win"), data = Path.Combine(root, "daten");
        Directory.CreateDirectory(Path.Combine(win, @"Windows\System32"));
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(win, @"Windows\System32\winload.efi"), "");
        try
        {
            var efi = new PartitionImage { Number = 1, Role = "Efi", FileSystem = "FAT32" };
            var d = new PartitionImage { Number = 2, FileSystem = "NTFS" };
            var w = new PartitionImage { Number = 3, FileSystem = "NTFS" };
            string? Mount(PartitionImage p) => p == w ? win : p == d ? data : throw new InvalidOperationException("EFI nicht einhängen");
            Assert.Same(w, BootRepair.FindWindows(new DiskImage { Partitions = [efi, d, w] }, Mount));
            // zweites Windows auf derselben Platte: wird genannt, Daten und EFI nicht
            var w2 = new PartitionImage { Number = 4, FileSystem = "NTFS" };
            Assert.Equal([w2], BootRepair.OtherWindows(new DiskImage { Partitions = [efi, d, w, w2] }, w, p => p == w2 ? win : Mount(p)));
            Assert.Empty(BootRepair.OtherWindows(new DiskImage { Partitions = [efi, d, w] }, w, Mount));
            // reine Datenplatte: nichts einhängen, nichts zu tun
            Assert.Null(BootRepair.FindWindows(new DiskImage { Partitions = [d] }, _ => throw new InvalidOperationException()));
            Assert.Null(BootRepair.FindWindows(new DiskImage { Partitions = [efi, d] }, Mount));
            // gekennzeichnet: ohne Suche
            w.IsWindows = true;
            Assert.Same(w, BootRepair.FindWindows(new DiskImage { Partitions = [efi, d, w] }, _ => throw new InvalidOperationException()));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void BootRepairRunsRestoredBcdbootOnlyInRescue()
    {
        // bcdboot aus dem Abbild liefe im laufenden Windows mit Adminrechten: dort nur das eigene des PCs
        string root = Path.Combine(Path.GetTempPath(), "gimbo-bcd-" + Guid.NewGuid().ToString("N"));
        string own = Path.Combine(root, @"Windows\System32\bcdboot.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.WriteAllText(own, "");
        try
        {
            Assert.DoesNotContain(own, BootRepair.Tools(root, rescue: false));
            Assert.Equal(own, BootRepair.Tools(root, rescue: true).First());
            Assert.Equal(2, BootRepair.Tools(root, rescue: true).Count());
        }
        finally { Directory.Delete(root, true); }
    }
}

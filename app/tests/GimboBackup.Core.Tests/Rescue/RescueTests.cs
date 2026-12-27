using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Tests.Imaging;

namespace GimboBackup.Core.Tests.Rescue;

public class RescueTests
{
    [Fact]
    public void ConfigRoundTrip()
    {
        var c = new RescueConfig
        {
            AppVersion = "1.1.0",
            Created = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Local),
            Language = "en",
            Machine = "PC",
            TimeZone = "W. Europe Standard Time",
            KeyboardLayout = "00000807",
            Stores = { new RescueStoreHint { JobName = "Windows-System", Path = @"E:\Gimbo Backup\Windows-System", VolumeSerial = 0xABCD1234, RelativePath = @"Gimbo Backup\Windows-System" } },
        };
        var back = RescueConfig.FromJson(c.ToJson())!;
        Assert.Equal("en", back.Language);
        Assert.Equal("W. Europe Standard Time", back.TimeZone);
        Assert.Equal("00000807", back.KeyboardLayout);
        Assert.Single(back.Stores);
        Assert.Equal(0xABCD1234u, back.Stores[0].VolumeSerial);
        Assert.Null(RescueConfig.FromJson("kaputt"u8.ToArray()));
    }

    [Fact]
    public void FinderFindsStoresInFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-rescue-" + Guid.NewGuid().ToString("N"));
        try
        {
            string a = Path.Combine(root, "Gimbo Backup", "Windows-System");
            string b = Path.Combine(root, "tief", "Gimbo Backup", "Daten");
            Repository.Create(a).Dispose();
            Repository.Create(b, new RepoCreateOptions { Password = "geheim" }).Dispose();
            Repository.Create(Path.Combine(root, "Users", "x", "Documents", "Gimbo Backup", "Dokumente")).Dispose(); // Tiefe 5
            Directory.CreateDirectory(Path.Combine(root, "Windows", "Gimbo Backup", "x")); // übersprungener Ordner
            var found = StoreFinder.FindIn(root).OrderBy(f => f.Name).ToList();
            Assert.Equal(3, found.Count);
            Assert.Equal("Daten", found[0].Name);
            Assert.True(found[0].Encrypted);
            Assert.Equal("Dokumente", found[1].Name);
            Assert.Equal("Windows-System", found[2].Name);
            Assert.False(found[2].Encrypted);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void FinderShowsMachineOfLatestSnapshot()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-rescue-" + Guid.NewGuid().ToString("N"));
        try
        {
            // zwei PCs, gleichnamige Aufgabe: der zweite bekommt den Ordner „Name (id8)“
            string a = Path.Combine(root, "Gimbo Backup", "Windows-System");
            string b = Path.Combine(root, "Gimbo Backup", "Windows-System (1a2b3c4d)");
            string e = Path.Combine(root, "Gimbo Backup", "Geheim");
            string empty = Path.Combine(root, "Gimbo Backup", "Leer");
            var t = new DateTime(2026, 12, 7, 3, 15, 0, DateTimeKind.Utc);
            using (var r = Repository.Create(a))
            {
                r.WriteManifest(new SnapshotManifest { Id = "20261201-031500-ab12", Created = t.AddDays(-6), JobName = "Windows-System", Machine = "Alt-PC" }, false);
                r.WriteManifest(new SnapshotManifest { Id = "20261207-031500-cd34", Created = t, JobName = "Windows-System", Machine = "Buero-PC", OsVersion = "Windows 11 Pro" }, false);
                // der neueste ist beschädigt: dann zählt der davor
                File.WriteAllText(RepoFormat.SnapshotPath(a, "20261208-031500-ffff"), "{kaputt");
                var list = r.ListSnapshots();
                Assert.Contains(list, s => s.Machine == "Buero-PC");
            }
            using (var r = Repository.Create(b))
                r.WriteManifest(new SnapshotManifest { Id = "20261206-200000-0001", Created = t.AddDays(-1), JobName = "Windows-System", Machine = "Laptop" }, false);
            using (var r = Repository.Create(e, new RepoCreateOptions { Password = "geheim" }))
                r.WriteManifest(new SnapshotManifest { Id = "20261207-031500-0002", Created = t, JobName = "Geheim", Machine = "Verraten-PC" }, false);
            Repository.Create(empty).Dispose();

            var found = StoreFinder.FindIn(root).ToDictionary(f => Path.GetFileName(f.Folder));
            Assert.Equal(4, found.Count);
            Assert.Equal("Buero-PC", found["Windows-System"].Machine);
            Assert.Equal(t, found["Windows-System"].Latest);
            Assert.Equal("Laptop", found["Windows-System (1a2b3c4d)"].Machine);
            Assert.True(found["Geheim"].Encrypted);
            Assert.Null(found["Geheim"].Machine); // verschlüsselt: erst nach dem Kennwort
            Assert.Null(found["Geheim"].Latest);
            Assert.Null(found["Leer"].Machine);
            Assert.Null(found["Leer"].Latest);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void StickVerifyFindsWhereDataDiffers()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-verify-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string a = Path.Combine(dir, "quelle.wim"), b = Path.Combine(dir, "kopie.wim");
            var data = new byte[(11 << 20) + 12345]; // nicht auf Sektoren und Blöcke ausgerichtet, wie ein echtes Abbild
            new Random(7).NextBytes(data);
            File.WriteAllBytes(a, data);
            File.WriteAllBytes(b, data);
            long last = 0;
            var ok = RescueStick.CompareUncached(a, b, (d, t) => last = d, default);
            Assert.True(ok.Ok);
            Assert.Equal(data.Length, last);

            // ein Stick, der einen Bereich nicht gespeichert hat: 2 MB ab 5 MB + 1000 Bytes kommen anders zurück
            var broken = (byte[])data.Clone();
            for (int i = (5 << 20) + 1000; i < (7 << 20) + 1000; i++) broken[i] ^= 0x5A;
            File.WriteAllBytes(b, broken);
            var bad = RescueStick.CompareUncached(a, b, (_, _) => { }, default);
            Assert.False(bad.Ok);
            Assert.Equal(3, bad.BadMegabytes); // MB 5, 6 und 7 sind betroffen
            Assert.Equal((5 << 20) + 1000, bad.FirstBad);
            Assert.Contains("3 MB", RescueStick.BadStickMessage(bad));

            // abgeschnittene Kopie
            File.WriteAllBytes(b, data[..(4 << 20)]);
            Assert.False(RescueStick.CompareUncached(a, b, (_, _) => { }, default).Ok);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ToolTailSkipsProgressLines()
    {
        var r = new ToolResult(5, "Deployment Image Servicing\r\n[=====   40.0%   ]\r\n\r\nError: 5\r\n\r\nAccess is denied.\r\n");
        Assert.False(r.Ok);
        Assert.Equal("Deployment Image Servicing Error: 5 Access is denied.", r.Tail());
    }

    [Fact]
    public void StickRefusesSystemAndFixedDisks()
    {
        long wim = 700L << 20;
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 0, Size = 1L << 40, IsSystem = true, Bus = "NVMe" }, wim));
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 1, Size = 1L << 40, Bus = "SATA" }, wim));
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 2, Size = 512L << 20, Bus = "USB", IsRemovable = true }, wim));
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 3, Size = 16L << 30, Bus = "USB", IsRemovable = true, IsWriteProtected = true }, wim));
        Assert.Null(RescueStick.Refusal(new DiskInfo { Number = 4, Size = 16L << 30, Bus = "USB", IsRemovable = true }, wim));
    }

    [Fact]
    public void StickRefusesLargeUsbDisks()
    {
        long wim = 700L << 20;
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 5, Size = 2L << 40, Bus = "USB" }, wim));
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 6, Size = RescueStick.MaxStickSize, Bus = "USB" }, wim));
        Assert.Null(RescueStick.Refusal(new DiskInfo { Number = 7, Size = 256L << 30, Bus = "USB" }, wim)); // USB-Stick, der sich als feste Platte meldet
    }

    [Fact]
    public void StickCandidatesComeFromDiskCatalog()
    {
        var catalog = new DiskCatalogSnapshot();
        var stickVol = new VolumeInfo { GuidPath = @"\?\Volume{4}\", MountPoints = { @"G:\" }, Label = "USB-STICK", FileSystem = "exFAT" };
        catalog.Disks.Add(new DiskInfo { Number = 0, Size = 1L << 40, Bus = "NVMe", IsSystem = true });
        catalog.Disks.Add(new DiskInfo { Number = 1, Size = 4L << 40, Bus = "USB", Model = "USB-Platte" });
        catalog.Disks.Add(new DiskInfo { Number = 2, Size = 512L << 20, Bus = "USB", IsRemovable = true });
        catalog.Disks.Add(new DiskInfo { Number = 3, Size = 16L << 30, Bus = "USB", IsRemovable = true, IsWriteProtected = true });
        catalog.Disks.Add(new DiskInfo { Number = 4, Size = 64L << 30, Bus = "USB", Model = "SanDisk Ultra", Serial = "0401", Partitions = { new PartitionInfo { Offset = 1 << 20, Volume = stickVol } } });
        catalog.Disks.Add(new DiskInfo { Number = 5, Size = 32L << 30, Bus = "SATA", IsRemovable = true });
        var found = RescueStick.Candidates(catalog);
        Assert.Equal([4, 5], found.Select(d => d.Number));
    }

    [Fact]
    public void StickMustBeTheConfirmedDisk()
    {
        var disk = new DiskInfo { Number = 4, Size = 64L << 30, Bus = "USB", Model = "SanDisk Ultra", Serial = " 0401 ", Style = DiskStyle.Mbr, Signature = 1 };
        var chosen = disk.Identity;
        Assert.True(chosen.Describes(disk));
        // Neu formatiert (andere Signatur, anderer Stil): in der Liste derselbe Stick, vor dem Löschen aber nicht mehr der bestätigte
        var reformatted = new DiskInfo { Number = 4, Size = 64L << 30, Model = "SanDisk Ultra", Serial = "0401", Style = DiskStyle.Gpt, DiskId = Guid.NewGuid() };
        Assert.True(RescueStick.Matches(reformatted, chosen));
        Assert.False(chosen.Describes(reformatted));
        // Gleicher Stick ohne Seriennummer unter derselben Nummer getauscht: nur die Signatur unterscheidet ihn
        var noSerial = new DiskInfo { Number = 4, Size = 64L << 30, Model = "SanDisk Ultra", Style = DiskStyle.Mbr, Signature = 1 };
        Assert.False(noSerial.Identity.Describes(new DiskInfo { Number = 4, Size = 64L << 30, Model = "SanDisk Ultra", Style = DiskStyle.Mbr, Signature = 2 }));
        // Anderer Stick unter derselben Nummer, oder derselbe unter anderer Nummer: nie
        Assert.False(chosen.Describes(new DiskInfo { Number = 4, Size = 64L << 30, Model = "SanDisk Ultra", Serial = "0402" }));
        Assert.False(chosen.Describes(new DiskInfo { Number = 4, Size = 4L << 40, Model = "USB-Platte", Serial = "" }));
        Assert.False(chosen.Describes(new DiskInfo { Number = 5, Size = 64L << 30, Model = "SanDisk Ultra", Serial = "0401" }));
        Assert.False(RescueStick.Matches(new DiskInfo { Number = 4, Size = 64L << 30, Model = "SanDisk Ultra", Serial = "0402" }, chosen));
        Assert.False(RescueStick.Matches(new DiskInfo { Number = 5, Size = 64L << 30, Model = "SanDisk Ultra", Serial = "0401" }, chosen));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(30, true)]
    [InlineData(0, true)] // Menü übersprungen: sonst wäre der Eintrag nie zu sehen
    [InlineData(2, true)]
    [InlineData(RescueBootEntry.MenuSeconds, false)]
    public void BootMenuTimeoutIsSetUnlessAlreadyRight(int? current, bool set) =>
        Assert.Equal(set, RescueBootEntry.ShouldSetMenuTimeout(current));

    [Fact]
    public void FailedBootMenuReadIsNeverTakenAsUnset()
    {
        Assert.Equal(30, RescueBootEntry.MenuTimeout(new ToolResult(0, "Windows Boot Manager\r\ntimeout                 30\r\n")));
        Assert.Null(RescueBootEntry.MenuTimeout(new ToolResult(0, "Windows Boot Manager\r\n")));
        // sonst merkte das Einschalten „unset“, und das Ausschalten löschte später den Wert des Benutzers
        Assert.Throws<IOException>(() => RescueBootEntry.MenuTimeout(new ToolResult(1, "The boot configuration data store could not be opened.")));
    }

    [Fact]
    public void RememberedBootMenuTimeoutOnlyFromAnAdminFolder()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-bootmenu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "bootmenu.txt"), "30");
            // Ordner eines normalen Kontos (wie D:\GimboRescue, von jedem anlegbar): nichts daraus lesen
            var di = new DirectoryInfo(dir);
            var sec = di.GetAccessControl(System.Security.AccessControl.AccessControlSections.Owner);
            sec.SetOwner(System.Security.Principal.WindowsIdentity.GetCurrent().User!);
            di.SetAccessControl(sec);
            Assert.Null(RescueBootEntry.RememberedTimeout(dir));
            Assert.Null(RescueBootEntry.RememberedTimeout(Path.Combine(dir, "fehlt")));

            Assert.Equal(["/timeout", "30"], RescueBootEntry.RestoreArgs("30\r\n")!);
            Assert.Equal(["/deletevalue", "{bootmgr}", "timeout"], RescueBootEntry.RestoreArgs("unset")!);
            Assert.Null(RescueBootEntry.RestoreArgs("1000"));
            Assert.Null(RescueBootEntry.RestoreArgs("-1"));
            Assert.Null(RescueBootEntry.RestoreArgs("99999999999"));
            Assert.Null(RescueBootEntry.RestoreArgs("30 /f"));

            // So legt Gimbo den Ordner an: darin gilt die Datei, auch wenn sie dem Konto gehört (UAC aus, eingebautes Administrator-Konto)
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (!new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)) return; // nur erhöht
            SecureFolder.AdminOnly(dir);
            var menu = new FileInfo(Path.Combine(dir, "bootmenu.txt"));
            File.WriteAllText(menu.FullName, "45");
            var fs = menu.GetAccessControl();
            fs.SetOwner(id.User!);
            menu.SetAccessControl(fs);
            Assert.Equal(["/timeout", "45"], RescueBootEntry.RememberedTimeout(dir)!);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void KeyboardLayoutBecomesWpeutilArgument()
    {
        Assert.Equal("0407:00000407", RescueConfig.KeyboardArgument("00000407"));
        Assert.Equal("0807:00000807", RescueConfig.KeyboardArgument("00000807"));
        Assert.Equal("0407:00010407", RescueConfig.KeyboardArgument("00010407"));
        Assert.Null(RescueConfig.KeyboardArgument(""));
        Assert.Null(RescueConfig.KeyboardArgument(null));
        Assert.Null(RescueConfig.KeyboardArgument("0407"));
        Assert.Null(RescueConfig.KeyboardArgument("0407 & x"));
        Assert.Null(RescueConfig.KeyboardArgument("0000040g"));
        // ältere rescue.json ohne Belegung: nichts ändern
        Assert.Equal("", RescueConfig.FromJson("""{"Format":1,"Language":"de"}"""u8.ToArray())!.KeyboardLayout);
    }

    [Fact]
    public void KeyboardLayoutIsUserDefaultWithSubstitute()
    {
        Assert.Equal("00000407", SystemTools.UserLayout("00000407", null));
        Assert.Equal("00010407", SystemTools.UserLayout("d0010407", "00010407"));
        Assert.Equal("00000807", SystemTools.UserLayout("00000807", "kaputt"));
        Assert.Null(SystemTools.UserLayout(null, null));
        Assert.Null(SystemTools.UserLayout("", "x"));
    }

    [Theory]
    [InlineData(@"E:\Gimbo Backup\Job", @"E:\", @"E:\", @"Gimbo Backup\Job")]
    [InlineData(@"C:\Mounts\USB\Gimbo Backup\Job", @"C:\Mounts\USB\", @"C:\Mounts\USB\", @"Gimbo Backup\Job")]
    [InlineData(@"C:\mounts\usb\Job", @"C:\Mounts\USB\", @"C:\Mounts\USB\", "Job")]
    [InlineData(@"C:\Mounts\USB", @"C:\Mounts\USB\", @"C:\Mounts\USB\", "")]
    [InlineData(@"E:\Job", null, @"E:\", "Job")] // Mount-Punkt unbekannt: der Laufwerksbuchstabe
    [InlineData(@"E:\Job", @"F:\", @"E:\", "Job")]
    public void StoreHintIsRelativeToMountedVolume(string folder, string? mountPoint, string root, string relative) =>
        Assert.Equal((root, relative), StoreFinder.SplitAtVolume(folder, mountPoint));

    [Theory]
    [InlineData(true, "R", "L", "R")] // eingeschaltet: Ort aus ReAgent.xml, nicht die liegengebliebene Kopie in System32
    [InlineData(true, null, "L", "L")]
    [InlineData(false, "R", "L", "L")]
    [InlineData(false, "R", null, "R")]
    [InlineData(true, null, null, null)]
    public void WinReFromReAgentWhenEnabled(bool enabled, string? fromReAgent, string? local, string? expected)
    {
        bool asked = false;
        Assert.Equal(expected, WinRe.Prefer(enabled, () => { asked = true; return fromReAgent; }, local));
        // ausgeschaltet mit Kopie in System32: die Plattenliste wird gar nicht erst gelesen
        Assert.Equal(enabled || local == null, asked);
    }

    [Fact]
    public void ProgressPartsNeverJumpBack()
    {
        var endOfCopy = RescueProgress.Part("copy", 100, 100, 0, 0.75);
        var startOfVerify = RescueProgress.Part("verify", 0, 100, 0.75, 1);
        Assert.Equal(endOfCopy.Fraction, startOfVerify.Fraction, 3);
        Assert.Equal(0.75, endOfCopy.Fraction, 3);
        Assert.Equal(1, RescueProgress.Part("verify", 100, 100, 0.75, 1).Fraction, 3);
        Assert.Equal(0.9, RescueProgress.Part("commit", 1, 1, 0, 0.9).Fraction, 3);
        Assert.Equal(0.2, RescueProgress.Part("prepare", 0, 0, 0.2, 0.5).Fraction, 3); // ohne Gesamtgröße: Anfang des Abschnitts
    }

    [Fact]
    public void SecureFolderAllowsOnlyAdminsAndSystem()
    {
        var admins = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
        var users = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
        var sec = SecureFolder.Build();
        Assert.True(sec.AreAccessRulesProtected);
        Assert.Equal(2, sec.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Count);
        Assert.False(SecureFolder.IsAdminOnly(sec)); // ohne Besitzer Administratoren noch nicht
        sec.SetOwner(admins);
        Assert.True(SecureFolder.IsAdminOnly(sec));
        sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(users, System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
        Assert.False(SecureFolder.IsAdminOnly(sec));
    }

    [Fact]
    public void RescueLogIsCopiedToFirstWritableFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-rescue-log-" + Guid.NewGuid().ToString("N"));
        try
        {
            string temp = Path.Combine(root, "temp"), store = Path.Combine(root, "store");
            Directory.CreateDirectory(temp);
            Directory.CreateDirectory(store);
            string log = Path.Combine(temp, "gimbo-rettung-1.log");
            // Das Protokoll ist beim Kopieren noch offen (wie in der Rettung)
            using (var w = new StreamWriter(log, append: true) { AutoFlush = true })
            {
                w.WriteLine("Zeile 1");
                string? saved = RescueLogFile.CopyTo(log, [null, Path.Combine(root, "fehlt"), store]);
                Assert.Equal(Path.Combine(store, "gimbo-rettung-1.log"), saved);
            }
            Assert.Contains("Zeile 1", File.ReadAllText(Path.Combine(store, "gimbo-rettung-1.log")));
            Assert.Null(RescueLogFile.CopyTo(log, [Path.Combine(root, "fehlt")]));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void BootHostPrefersWindowsVolumeAndSkipsUsb()
    {
        var catalog = new DiskCatalogSnapshot();
        var win = new VolumeInfo { GuidPath = @"\?\Volume{1}\", MountPoints = { @"C:\" }, FileSystem = "NTFS", Size = 500L << 30, Free = 50L << 30, IsWindows = true, Extents = { new(90, 1 << 20, 400L << 30) } };
        var data = new VolumeInfo { GuidPath = @"\?\Volume{2}\", MountPoints = { @"D:\" }, FileSystem = "NTFS", Size = 1L << 40, Free = 800L << 30, Extents = { new(91, 1 << 20, 900L << 30) } };
        var usb = new VolumeInfo { GuidPath = @"\?\Volume{3}\", MountPoints = { @"E:\" }, FileSystem = "NTFS", Size = 1L << 40, Free = 900L << 30, Extents = { new(92, 1 << 20, 900L << 30) } };
        catalog.Volumes.AddRange([win, data, usb]);
        catalog.Disks.Add(new DiskInfo { Number = 90, Bus = "NVMe", Partitions = { new PartitionInfo { Offset = 1 << 20, Length = 400L << 30, Volume = win } } });
        catalog.Disks.Add(new DiskInfo { Number = 91, Bus = "SATA", Partitions = { new PartitionInfo { Offset = 1 << 20, Length = 900L << 30, Volume = data } } });
        catalog.Disks.Add(new DiskInfo { Number = 92, Bus = "USB", Partitions = { new PartitionInfo { Offset = 1 << 20, Length = 900L << 30, Volume = usb } } });

        Assert.Same(win, RescueBootEntry.ChooseHost(catalog, 1L << 30, out _));
        win.Free = 100L << 20; // C: voll: auf D: ausweichen, nie auf die USB-Platte
        Assert.Same(data, RescueBootEntry.ChooseHost(catalog, 1L << 30, out _));
        data.Free = 100L << 20;
        Assert.Null(RescueBootEntry.ChooseHost(catalog, 1L << 30, out string why));
        Assert.NotEmpty(why);
        // Systemplatte einer VM („Msft Virtual Disk“) ist eine normale Platte, eine eingebundene VHD nicht
        win.Free = 50L << 30;
        catalog.Disks[0].Bus = "SAS";
        catalog.Disks[0].IsVirtual = true;
        Assert.Same(win, RescueBootEntry.ChooseHost(catalog, 1L << 30, out _));
        catalog.Disks[0].Bus = "VHD";
        Assert.Null(RescueBootEntry.ChooseHost(catalog, 1L << 30, out _));
    }

    [Fact]
    public void LeftoverFoldersSpareAnotherWindows()
    {
        using var tmp = new TempDir();
        string Root(string name, bool folder, bool windows)
        {
            string r = Path.Combine(tmp.Path, name) + "\\";
            Directory.CreateDirectory(r);
            if (folder) Directory.CreateDirectory(Path.Combine(r, RescueNames.BootFolder));
            if (windows)
            {
                Directory.CreateDirectory(Path.Combine(r, @"Windows\System32\config"));
                File.WriteAllText(Path.Combine(r, @"Windows\System32\config\SYSTEM"), "");
            }
            return r;
        }
        string own = Root("c", true, true), other = Root("d", true, true), data = Root("e", true, false), empty = Root("f", false, false);
        Assert.Equal([Path.Combine(own, RescueNames.BootFolder), Path.Combine(data, RescueNames.BootFolder)],
            RescueBootEntry.LeftoverFolders([own, other, data, empty], own.ToUpperInvariant()));
    }

    [Fact]
    public void StickTakesTheBootManagerThisWindowsStartedFrom()
    {
        VolumeInfo Efi(bool boot) => new() { GuidPath = @"\\?\Volume{" + Guid.NewGuid() + @"}\", FileSystem = "FAT32", IsBoot = boot };
        DiskInfo Disk(int n, bool system, params VolumeInfo[] vols)
        {
            var d = new DiskInfo { Number = n, IsSystem = system };
            foreach (var v in vols) d.Partitions.Add(new PartitionInfo { Role = PartitionRole.Efi, Volume = v });
            return d;
        }
        var used = Efi(true);
        var old = Efi(false);
        var foreign = Efi(false);
        var catalog = new DiskCatalogSnapshot { Disks = [Disk(0, false, used), Disk(1, true, old), Disk(2, false, foreign)] };
        Assert.Equal([used, old], RescueStick.EfiVolumes(catalog));
    }
}

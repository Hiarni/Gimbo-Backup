using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Rescue;

namespace GimboBackup.Core.Tests.Rescue;

public class RescueSafetyTests
{
    private static DiskInfo UsbDisk(int number, long size, params VolumeInfo[] volumes)
    {
        var d = new DiskInfo { Number = number, Size = size, Bus = "USB", Model = "USB " + number, Serial = number.ToString() };
        long offset = 1 << 20;
        foreach (var v in volumes) d.Partitions.Add(new PartitionInfo { Offset = offset += 1L << 30, Volume = v });
        return d;
    }

    [Fact]
    public void StickLimitIsDecimal()
    {
        long wim = 700L << 20;
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 1, Size = 320_000_000_000L, Bus = "USB" }, wim)); // kleinste USB-Platte
        Assert.Null(RescueStick.Refusal(new DiskInfo { Number = 2, Size = 256_000_000_000L, Bus = "USB" }, wim)); // 256-GB-Stick
    }

    [Fact]
    public void UnsupportedDiskIsNeverAStick()
    {
        // dynamische Platte oder Pool-Mitglied im USB-Gehäuse: Volumes darauf sieht die Prüfung auf Sicherungen nicht
        var dynamic = new DiskInfo { Number = 1, Size = 250L << 30, Bus = "USB", Unsupported = "Dynamischer Datenträger: wird nicht unterstützt" };
        Assert.Equal(dynamic.Unsupported, RescueStick.Refusal(dynamic, 700L << 20));
    }

    [Fact]
    public void OfflineDiskIsNeverAStick()
    {
        // offline geschalteter Klon eines Sicherungssticks: keine Volumes, die Prüfung auf Sicherungen sähe nichts
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 1, Size = 250L << 30, Bus = "USB", IsOffline = true }, 700L << 20));
    }

    [Fact]
    public void BootDiskIsNeverAStick()
    {
        // EFI-Partition des laufenden Windows auf einem USB-Datenträger
        Assert.NotNull(RescueStick.Refusal(new DiskInfo { Number = 1, Size = 64L << 30, Bus = "USB", HasBootPartition = true }, 700L << 20));
    }

    [Fact]
    public void StickScriptNeverCleans()
    {
        // geleert wird vorher über das geprüfte Handle; diskpart wählt nur nach Nummer
        string s = RescueStick.StickScript(3, 64L << 30, 'R');
        Assert.DoesNotContain("clean", s, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("convert", s, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("rescan\r\nselect disk 3\r\ncreate partition primary size=32000", s); // rescan: diskpart vergisst die alten Partitionen
        Assert.Contains("assign letter=R", s);
    }

    [Fact]
    public void DiskWithJobTargetIsNeverAStick()
    {
        var vol = new VolumeInfo { GuidPath = @"\\?\Volume{aaaa}\", MountPoints = { @"E:\" }, Label = "Sicherung", FileSystem = "NTFS" };
        var disk = UsbDisk(3, 250_000_000_000L, vol);
        // Kennung mit oder ohne abschließenden Backslash, Groß-/Kleinschreibung egal
        Assert.NotNull(RescueStick.BackupRefusal(disk, [@"\\?\VOLUME{AAAA}"], _ => false));
        Assert.NotNull(RescueStick.BackupRefusal(disk, [@"\\?\Volume{aaaa}\"], _ => false));
        Assert.Null(RescueStick.BackupRefusal(disk, [@"\\?\Volume{bbbb}\"], _ => false));
        // Gimbo läuft von diesem Stick
        Assert.NotNull(RescueStick.BackupRefusal(disk, [], _ => false, (_, _) => false, [@"\\?\Volume{aaaa}\"]));
        Assert.Null(RescueStick.BackupRefusal(disk, [], _ => false, (_, _) => false, [@"\\?\Volume{bbbb}\"]));
    }

    [Fact]
    public void DiskWithStoreIsNeverAStick()
    {
        var plain = new VolumeInfo { GuidPath = @"\\?\Volume{1111}\", MountPoints = { @"F:\" }, FileSystem = "exFAT" };
        var backups = new VolumeInfo { GuidPath = @"\\?\Volume{2222}\", MountPoints = { @"G:\" }, FileSystem = "NTFS" };
        var unformatted = new VolumeInfo { GuidPath = @"\\?\Volume{3333}\" };
        var checkedRoots = new List<string>();
        bool HasStore(string root)
        {
            checkedRoots.Add(root);
            return root == backups.GuidPath;
        }
        string? why = RescueStick.BackupRefusal(UsbDisk(4, 64L << 30, plain, unformatted, backups), [], HasStore, (_, _) => false);
        Assert.NotNull(why);
        Assert.Contains("G:", why);
        Assert.DoesNotContain(unformatted.GuidPath, checkedRoots); // ohne Dateisystem nichts zu durchsuchen
        Assert.Null(RescueStick.BackupRefusal(UsbDisk(5, 64L << 30, plain), [], HasStore, (_, _) => false));
    }

    [Fact]
    public void PartitionsWindowsCannotReadAreNamedBeforeErasing()
    {
        var plain = new VolumeInfo { GuidPath = @"\\?\Volume{1111}\", MountPoints = { @"F:\" }, FileSystem = "exFAT" };
        var linux = new VolumeInfo { GuidPath = @"\\?\Volume{3333}\" };
        var disk = UsbDisk(4, 64L << 30, plain, linux);
        Assert.Single(RescueStick.UnreadableParts(disk));
        Assert.Empty(RescueStick.UnreadableParts(UsbDisk(5, 64L << 30, plain)));
        disk.Partitions[1].Role = PartitionRole.Msr; // hat nie ein Dateisystem
        Assert.Empty(RescueStick.UnreadableParts(disk));
    }

    [Fact]
    public void BitLockerIsRecognisedOnNtfsAndOnFatSticks()
    {
        byte[] guid = [0x3B, 0xD6, 0x67, 0x49, 0x29, 0x2E, 0xD8, 0x4A, 0x83, 0x99, 0xF6, 0xA3, 0x39, 0xE3, 0xD0, 0x01];
        byte[] Sector(string oem, int guidAt = -1)
        {
            var s = new byte[512];
            System.Text.Encoding.ASCII.GetBytes(oem).CopyTo(s, 3);
            if (guidAt >= 0) guid.CopyTo(s, guidAt);
            return s;
        }
        Assert.True(RescueBootEntry.IsBitLockerBootSector(Sector("-FVE-FS-")));
        Assert.True(RescueBootEntry.IsBitLockerBootSector(Sector("MSWIN4.1", 160)));
        Assert.True(RescueBootEntry.IsBitLockerBootSector(Sector("MSWIN4.1", 424)));
        Assert.False(RescueBootEntry.IsBitLockerBootSector(Sector("MSWIN4.1")));
        Assert.False(RescueBootEntry.IsBitLockerBootSector(Sector("NTFS    ")));
        Assert.False(RescueBootEntry.IsBitLockerBootSector(Sector("EXFAT   ", 100)));
        Assert.False(RescueBootEntry.IsBitLockerBootSector([]));
    }

    [Fact]
    public void LockedBitLockerStickIsNeverErased()
    {
        // gesperrtes BitLocker To Go: kein lesbares Dateisystem, nicht durchsuchbar, darum nie „leer“
        var plain = new VolumeInfo { GuidPath = @"\\?\Volume{7777}\", MountPoints = { @"J:\" }, FileSystem = "FAT32" };
        var locked = new VolumeInfo { GuidPath = @"\\?\Volume{8888}\", MountPoints = { @"K:\" } };
        var disk = UsbDisk(8, 16L << 30, plain, locked);
        long lockedOffset = disk.Partitions[1].Offset;
        var asked = new List<(int Disk, long Offset)>();
        bool IsBitLocker(int d, long offset)
        {
            asked.Add((d, offset));
            return d == 8 && offset == lockedOffset;
        }
        string? why = RescueStick.BackupRefusal(disk, [], _ => false, IsBitLocker);
        Assert.NotNull(why);
        Assert.Contains("K:", why);
        Assert.Contains("BitLocker", why);
        Assert.DoesNotContain((8, disk.Partitions[0].Offset), asked); // lesbare Volumes werden durchsucht, nicht am Startsektor geprüft

        // auch eine Partition ohne eingebundenes Volume
        var bare = UsbDisk(9, 16L << 30, plain);
        bare.Partitions.Add(new PartitionInfo { Number = 2, Offset = 5L << 30, Role = PartitionRole.Basic });
        Assert.NotNull(RescueStick.BackupRefusal(bare, [], _ => false, (d, o) => d == 9 && o == 5L << 30));

        // unformatiert ohne BitLocker bleibt ein freier Stick
        Assert.Null(RescueStick.BackupRefusal(disk, [], _ => false, (_, _) => false));
        var catalog = new DiskCatalogSnapshot();
        catalog.Disks.Add(disk);
        Assert.Empty(RescueStick.Candidates(catalog, [], out var refused, _ => false, IsBitLocker));
        Assert.Equal(8, Assert.Single(refused).Disk.Number);
    }

    [Fact]
    public void RefusedDisksAreListedWithReason()
    {
        var catalog = new DiskCatalogSnapshot();
        var stick = new VolumeInfo { GuidPath = @"\\?\Volume{5555}\", MountPoints = { @"H:\" }, FileSystem = "FAT32" };
        var target = new VolumeInfo { GuidPath = @"\\?\Volume{6666}\", MountPoints = { @"I:\" }, FileSystem = "NTFS" };
        catalog.Disks.Add(UsbDisk(6, 32L << 30, stick));
        catalog.Disks.Add(UsbDisk(7, 250_000_000_000L, target));
        var ok = RescueStick.Candidates(catalog, [target.GuidPath], out var refused, _ => false);
        Assert.Equal([6], ok.Select(d => d.Number));
        Assert.Equal(7, Assert.Single(refused).Disk.Number);
        Assert.Contains("I:", refused[0].Reason);
    }

    [Fact]
    public void HasStoreFindsStoresDeeperThanTheSearch()
    {
        // die Suche der Rettung hört nach 6 Ebenen auf, der Schutz vor dem Löschen des Sticks nicht
        string root = Path.Combine(Path.GetTempPath(), "gimbo-hasstore-" + Guid.NewGuid().ToString("N"));
        try
        {
            Repository.Create(Path.Combine(root, "a", "b", "c", "d", "e", "f", "g", "Repo")).Dispose();
            Assert.Empty(StoreFinder.FindIn(root));
            Assert.True(StoreFinder.HasStore(root));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void HasStoreFindsStoresUpToTheSearchDepth()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-hasstore-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Fotos", "2024"));
            Assert.False(StoreFinder.HasStore(root));
            Repository.Create(Path.Combine(root, "Ziel", "Gimbo Backup", "Windows-System")).Dispose();
            Assert.True(StoreFinder.HasStore(root));
            Assert.False(StoreFinder.HasStore(Path.Combine(root, "fehlt")));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Theory]
    [InlineData(@"Spiegel\.gimbo-versionen", null)]
    [InlineData(@"Alte Fassungen", ".gimbo-versionen.txt")]
    public void HasStoreFindsVersionFoldersOfAFolderMirror(string folder, string? marker)
    {
        // Spiegel ohne Aufgabe (Windows neu installiert): nur der Versionsordner verrät ihn; die Speichersuche der Rettung meldet ihn nicht
        string root = Path.Combine(Path.GetTempPath(), "gimbo-hs-" + Guid.NewGuid().ToString("N"));
        try
        {
            string dir = Path.Combine(root, folder);
            Directory.CreateDirectory(dir);
            if (marker != null) File.WriteAllText(Path.Combine(dir, marker), "x");
            Assert.True(StoreFinder.HasStore(root));
            Assert.Empty(StoreFinder.FindIn(root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void HasStoreAlsoLooksIntoFoldersTheSearchSkips()
    {
        // „E:\Sicherung\Windows\Gimbo Backup\…“: die schnelle Suche lässt „Windows“ aus, der Löschschutz nicht
        string root = Path.Combine(Path.GetTempPath(), "gimbo-hasstore-" + Guid.NewGuid().ToString("N"));
        try
        {
            Repository.Create(Path.Combine(root, "Sicherung", "Windows", "Gimbo Backup", "System")).Dispose();
            Assert.True(StoreFinder.HasStore(root));
            Assert.Empty(StoreFinder.FindIn(root)); // die normale Suche bleibt bei ihren Ausnahmen
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void StickLetterAvoidsUsedAndNetworkLetters()
    {
        static uint Mask(params char[] letters) => letters.Aggregate(0u, (m, c) => m | (1u << (c - 'A')));
        Assert.Equal("K:", RescueStick.ChooseLetter(Mask('C', 'D'), []));
        Assert.Equal("L:", RescueStick.ChooseLetter(Mask('C', 'K'), []));
        Assert.Equal("M:", RescueStick.ChooseLetter(Mask('C', 'K'), ['l'])); // gespeichertes Netzlaufwerk der normalen Sitzung
        // K bis W belegt: dann ab J abwärts, X bis Z zuletzt
        uint middle = Mask([.. Enumerable.Range('C', 'W' - 'C' + 1).Select(i => (char)i)]);
        Assert.Equal("X:", RescueStick.ChooseLetter(middle, []));
        Assert.Equal("J:", RescueStick.ChooseLetter(Mask([.. Enumerable.Range('K', 'W' - 'K' + 1).Select(i => (char)i)]), []));
        Assert.Null(RescueStick.ChooseLetter(Mask([.. Enumerable.Range('C', 24).Select(i => (char)i)]), []));
        Assert.Null(RescueStick.ChooseLetter(0, [.. Enumerable.Range('D', 23).Select(i => (char)i)])); // nie A bis C
    }

    [Fact]
    public void RescueIsRefusedOnArm64()
    {
        Assert.NotNull(RescuePlatform.Refusal(Architecture.Arm64));
        Assert.Null(RescuePlatform.Refusal(Architecture.X64));
        if (RuntimeInformation.OSArchitecture == Architecture.X64) Assert.Null(RescuePlatform.Unsupported());
    }

    [Fact]
    public void SecureFolderSecuresEveryFolderBelowTheBase()
    {
        string pd = @"C:\ProgramData";
        Assert.Equal([@"C:\ProgramData\GimboBackup", @"C:\ProgramData\GimboBackup\Rettung"], SecureFolder.Chain(pd, @"C:\ProgramData\GimboBackup\Rettung"));
        Assert.Equal([@"c:\programdata\GimboBackup"], SecureFolder.Chain(pd + "\\", @"c:\programdata\GimboBackup\"));
        Assert.Equal([@"C:\GimboRescue"], SecureFolder.Chain(pd, @"C:\GimboRescue")); // außerhalb: nur der Ordner selbst
        Assert.Equal([@"C:\ProgramDataX\A"], SecureFolder.Chain(pd, @"C:\ProgramDataX\A"));
    }

    [Fact]
    public void OnlyOwnersANormalAccountCannotSetAreTrusted()
    {
        var me = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
        Assert.True(SecureFolder.IsTrustedOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), me));
        Assert.True(SecureFolder.IsTrustedOwner(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), me));
        Assert.True(SecureFolder.IsTrustedOwner(new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"), me)); // TrustedInstaller
        Assert.True(SecureFolder.IsTrustedOwner(me, me)); // nur in einem schon abgesicherten Ordner übergeben
        Assert.False(SecureFolder.IsTrustedOwner(me, null)); // sonst kann es ein nicht erhöhter Prozess angelegt haben
        Assert.False(SecureFolder.IsTrustedOwner(new SecurityIdentifier("S-1-5-21-1-2-3-1002"), me));
        Assert.False(SecureFolder.IsTrustedOwner(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), me));
        Assert.False(SecureFolder.IsTrustedOwner(null, me));
    }

    [Fact]
    public void OwnFilesOnlyStayInAFolderThatWasAlreadySecured()
    {
        using var id = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)) return; // Besitzer und Rechte setzen geht nur erhöht
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-own-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "jobs.json");
        try
        {
            // vorab von einem nicht erhöhten Prozess angelegt: Ordner und Datei gehören dem Konto, Rechte aus Temp geerbt
            var d = Directory.CreateDirectory(dir);
            var ds = d.GetAccessControl();
            ds.SetOwner(id.User!);
            d.SetAccessControl(ds);
            File.WriteAllText(file, "[]");
            var fs = new FileInfo(file).GetAccessControl();
            fs.SetOwner(id.User!);
            new FileInfo(file).SetAccessControl(fs);

            SecureFolder.AdminOnly(dir);
            Assert.False(File.Exists(file));
            Assert.True(SecureFolder.IsAdminOnly(new DirectoryInfo(dir).GetAccessControl()));

            // im abgesicherten Ordner hat sie nur dieses erhöhte Programm schreiben können: bleibt
            File.WriteAllText(file, "[]");
            fs = new FileInfo(file).GetAccessControl();
            fs.SetOwner(id.User!);
            new FileInfo(file).SetAccessControl(fs);
            SecureFolder.AdminOnly(dir);
            Assert.True(File.Exists(file));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
            DeleteMovedAside(dir);
        }
    }

    [Fact]
    public void ForeignSubfolderIsMovedOutInsteadOfDeleted()
    {
        using var id = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)) return; // Besitzer setzen geht nur erhöht
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-sub-" + Guid.NewGuid().ToString("N"));
        string sub = Path.Combine(dir, "Temp");
        try
        {
            // Ordner von Gimbo (Besitzer Administratoren), darin vorab ein Ordner des Kontos: innen könnte es jederzeit eine Verknüpfung einbauen
            var d = Directory.CreateDirectory(dir);
            var ds = d.GetAccessControl();
            ds.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            d.SetAccessControl(ds);
            var sd = Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, "x.txt"), "x");
            var ss = sd.GetAccessControl();
            ss.SetOwner(id.User!);
            sd.SetAccessControl(ss);

            SecureFolder.AdminOnly(dir);
            Assert.False(Directory.Exists(sub));
            var moved = Directory.GetDirectories(Path.GetTempPath(), ".Temp.fremd-*").Where(m => File.Exists(Path.Combine(m, "x.txt"))).ToList();
            Assert.NotEmpty(moved);
            foreach (var m in moved) try { Directory.Delete(m, true); } catch { }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void TreeThatOthersCanChangeIsNotDeleted()
    {
        // Ein Konto ohne Adminrechte könnte darin mitten im Löschen einen Unterordner gegen eine Verknüpfung tauschen
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-open-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "a", "b"));
            File.WriteAllText(Path.Combine(dir, "a", "0.txt"), "x");
            var top = new DirectoryInfo(dir);
            var sec = top.GetAccessControl();
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            top.SetAccessControl(sec);

            RescueImageBuilder.TryDeleteDir(dir);
            Assert.True(File.Exists(Path.Combine(dir, "a", "0.txt")));
            Assert.True(Directory.Exists(Path.Combine(dir, "a", "b")));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void DeleteMovedAside(string dir)
    {
        foreach (var m in Directory.GetDirectories(Path.GetDirectoryName(dir)!, "." + Path.GetFileName(dir) + ".fremd-*"))
            try { Directory.Delete(m, true); } catch { }
    }

    [Fact]
    public void OwnedByAdminsOnlyForAdministratorsOrSystem()
    {
        // Befehle vor/nach einer Aufgabe laufen nur, wenn der Datenordner so einen Besitzer hat (erhöht angelegt: Administratoren)
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-owner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var owner = new DirectoryInfo(dir).GetAccessControl(System.Security.AccessControl.AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
            bool expected = owner == new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) || owner == new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            Assert.Equal(expected, SecureFolder.OwnedByAdmins(dir));
            Assert.False(SecureFolder.OwnedByAdmins(Path.Combine(dir, "fehlt.json")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ExeForTaskSchedulerOnlyWhereUsersCannotChangeIt()
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var auth = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        var sec = SecureFolder.Build();
        sec.SetOwner(admins);
        sec.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        Assert.False(SecureFolder.Writable(sec, SecureFolder.Change));
        // wie C:\: Ordner anlegen dürfen alle, Ändern gilt nur darunter (InheritOnly)
        sec.AddAccessRule(new FileSystemAccessRule(auth, FileSystemRights.AppendData, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(auth, FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
        Assert.False(SecureFolder.Writable(sec, SecureFolder.Rename));
        Assert.True(SecureFolder.Writable(sec, SecureFolder.Change));
        // „Ändern“ für alle direkt auf C:\ erlaubt nur das Löschen der Wurzel selbst – das geht nicht, „Programme“ bleibt sicher
        var root = SecureFolder.Build();
        root.SetOwner(admins);
        root.AddAccessRule(new FileSystemAccessRule(auth, FileSystemRights.Modify, AccessControlType.Allow));
        Assert.False(SecureFolder.Writable(root, SecureFolder.RootRename));
        Assert.True(SecureFolder.Writable(root, SecureFolder.Rename));
        root.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Allow));
        Assert.True(SecureFolder.Writable(root, SecureFolder.RootRename));
        sec.SetOwner(new SecurityIdentifier("S-1-5-21-1-2-3-1002")); // Besitzer darf Rechte ändern
        Assert.True(SecureFolder.Writable(sec, SecureFolder.Rename));

        // echte Orte: Windows selbst ja, eine Datei unter Temp (im Benutzerprofil) nein
        Assert.False(SecureFolder.UserWritable(Path.Combine(Environment.SystemDirectory, "cmd.exe")));
        string tmp = Path.GetTempFileName();
        // ohne geteiltes Token (eingebautes Administrator-Konto, UAC aus) kann auch dort nur dieses Konto erhöht schreiben
        try { Assert.Equal(SecureFolder.UnsplitAdmin() == null, SecureFolder.UserWritable(tmp)); }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void OwnAccountIsTrustedOnlyWithoutSplitToken()
    {
        // als eingebautes Administrator-Konto oder ohne UAC installiert: Programmordner gehört dem Konto, das Konto hat Vollzugriff
        var me = new SecurityIdentifier("S-1-5-21-1-2-3-500");
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var sec = SecureFolder.Build();
        sec.SetOwner(me);
        sec.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        Assert.True(SecureFolder.Writable(sec, SecureFolder.Change)); // mit geteiltem Token könnte ein nicht erhöhter Prozess des Kontos schreiben
        Assert.False(SecureFolder.Writable(sec, SecureFolder.Change, me));
        Assert.True(SecureFolder.Writable(sec, SecureFolder.Change, new SecurityIdentifier("S-1-5-21-1-2-3-1001"))); // anderes Konto bleibt fremd
        // ein anderes Konto mit Schreibrecht bleibt ein Grund, auch wenn der Besitzer vertraut ist
        sec.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, AccessControlType.Allow));
        Assert.True(SecureFolder.Writable(sec, SecureFolder.Change, me));
        // ein normales Konto bekommt nie ein ungeteiltes erhöhtes Token: ist es eines, gehört es zum laufenden Prozess
        using var id = WindowsIdentity.GetCurrent();
        if (SecureFolder.UnsplitAdmin() is { } self) Assert.Equal(id.User, self);
    }

    [Fact]
    public void LinksAreRefusedAndOnlyTheLinkIsDeleted()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-link-" + Guid.NewGuid().ToString("N"));
        string target = Path.Combine(root, "ziel"), link = Path.Combine(root, "Rettung");
        try
        {
            Directory.CreateDirectory(target);
            string file = Path.Combine(target, "wichtig.txt");
            File.WriteAllText(file, "bleibt");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            if (!MakeJunction(link, target)) return; // ohne mklink (sehr ungewöhnlich) nicht prüfbar

            // Rechte setzen würde dem Ziel folgen: ablehnen, bevor irgendetwas geändert wird
            Assert.Throws<IOException>(() => SecureFolder.AdminOnly(link));
            Assert.Throws<IOException>(() => SecureFolder.AdminOnlyBelow(root, Path.Combine(link, "unter")));
            Assert.Throws<IOException>(() => SecureFolder.AdminWriteUserRead(link));

            // Löschen entfernt nur die Verknüpfung; im Ziel bleibt alles, auch der Schreibschutz
            RescueImageBuilder.TryDeleteDir(link);
            Assert.False(Directory.Exists(link));
            Assert.True(File.Exists(file));
            Assert.True(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));
        }
        finally
        {
            try { File.SetAttributes(Path.Combine(target, "wichtig.txt"), FileAttributes.Normal); } catch { }
            try { Directory.Delete(root, true); } catch { }
        }
    }

    internal static bool MakeJunction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.WaitForExit(10000);
        return p.ExitCode == 0 && Directory.Exists(link);
    }

    [Fact]
    public void BootEntryHostIsReadFromBcdOutput()
    {
        string output = "Windows Boot Loader\r\n-------------------\r\nidentifier              " + RescueNames.BootEntryId + "\r\n"
                        + @"device                  ramdisk=[d:]\GimboRescue\boot.wim," + RescueNames.RamdiskOptionsId + "\r\n";
        Assert.Equal("D:", RescueBootEntry.HostLetter(output));
        Assert.Null(RescueBootEntry.HostLetter("identifier " + RescueNames.BootEntryId));
    }

    [Fact]
    public void BootEntryWarnsWhenItsDriveGotBitLocker()
    {
        var catalog = new DiskCatalogSnapshot();
        var c = new VolumeInfo { GuidPath = @"\\?\Volume{c}\", MountPoints = { @"C:\" }, FileSystem = "NTFS", Extents = { new(0, 1 << 20, 100L << 30) } };
        catalog.Volumes.Add(c);
        catalog.Disks.Add(new DiskInfo { Number = 0, Bus = "NVMe", Partitions = { new PartitionInfo { Offset = 1 << 20, Length = 100L << 30, Volume = c } } });
        Assert.NotNull(RescueBootEntry.HostWarning(catalog, "C:", (disk, offset) => disk == 0 && offset == 1 << 20));
        Assert.Null(RescueBootEntry.HostWarning(catalog, "C:", (_, _) => false));
        Assert.Null(RescueBootEntry.HostWarning(catalog, null, (_, _) => true));
        Assert.Null(RescueBootEntry.HostWarning(catalog, "Q:", (_, _) => true)); // Laufwerk nicht da: nichts behaupten
    }

    [Fact]
    public void UnreadableFolderCountsAsPossibleStore()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-unlesbar-" + Guid.NewGuid().ToString("N"));
        string locked = Path.Combine(root, "Fremd");
        Directory.CreateDirectory(Path.Combine(locked, "innen"));
        var dir = new DirectoryInfo(locked);
        var acl = dir.GetAccessControl();
        var everyone = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null);
        var deny = new System.Security.AccessControl.FileSystemAccessRule(everyone, System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
        acl.AddAccessRule(deny);
        dir.SetAccessControl(acl);
        try
        {
            Assert.True(StoreFinder.HasStore(root, out string? unreadable));
            Assert.Equal(locked, unreadable);
        }
        finally
        {
            acl.RemoveAccessRule(deny);
            dir.SetAccessControl(acl);
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FolderWithReadErrorCountsAsPossibleStore()
    {
        // beschädigter Ordner (Fehler 1392): darunter kann ein Speicher liegen, er darf nie als „kein Speicher“ gelten
        string root = Path.Combine(Path.GetTempPath(), "gimbo-lesefehler-" + Guid.NewGuid().ToString("N"));
        string broken = Path.Combine(root, "Sicherung");
        Directory.CreateDirectory(broken);
        var old = StoreFinder.ListDirs;
        StoreFinder.ListDirs = d => d == broken ? throw new IOException("Die Datei oder das Verzeichnis ist beschädigt und nicht lesbar.") : old(d);
        try
        {
            Assert.True(StoreFinder.HasStore(root, out string? unreadable));
            Assert.Equal(broken, unreadable);
        }
        finally
        {
            StoreFinder.ListDirs = old;
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SubfolderWithUnreadableAttributesCountsAsPossibleStore()
    {
        // der Verzeichniseintrag selbst ist beschädigt: schon das Lesen seiner Attribute scheitert
        string root = Path.Combine(Path.GetTempPath(), "gimbo-lesefehler-" + Guid.NewGuid().ToString("N"));
        string broken = Path.Combine(root, "Sicherung");
        Directory.CreateDirectory(broken);
        var old = StoreFinder.Attributes;
        StoreFinder.Attributes = d => d == broken ? throw new IOException("Die Datei oder das Verzeichnis ist beschädigt und nicht lesbar.") : old(d);
        try
        {
            Assert.True(StoreFinder.HasStore(root, out string? unreadable));
            Assert.Equal(broken, unreadable);
        }
        finally
        {
            StoreFinder.Attributes = old;
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CancelledSearchNeverSaysNoStore()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => StoreFinder.HasStore(Path.GetTempPath(), cts.Token));
    }
}

using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Rescue;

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
            Stores = { new RescueStoreHint { JobName = "Windows-System", Path = @"E:\Gimbo Backup\Windows-System", VolumeSerial = 0xABCD1234, RelativePath = @"Gimbo Backup\Windows-System", Encrypted = true } },
        };
        var back = RescueConfig.FromJson(c.ToJson())!;
        Assert.Equal("en", back.Language);
        Assert.Equal("W. Europe Standard Time", back.TimeZone);
        Assert.Single(back.Stores);
        Assert.Equal(0xABCD1234u, back.Stores[0].VolumeSerial);
        Assert.True(back.Stores[0].Encrypted);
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
            Directory.CreateDirectory(Path.Combine(root, "Windows", "Gimbo Backup", "x")); // übersprungener Ordner
            var found = StoreFinder.FindIn(root).OrderBy(f => f.Name).ToList();
            Assert.Equal(2, found.Count);
            Assert.Equal("Daten", found[0].Name);
            Assert.True(found[0].Encrypted);
            Assert.Equal("Windows-System", found[1].Name);
            Assert.False(found[1].Encrypted);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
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
    }
}

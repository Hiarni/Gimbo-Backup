using System.IO.Compression;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Settings;

namespace GimboBackup.Core.Tests.Jobs;

/// <summary>Einstellungen und Aufgaben in eine ZIP-Datei sichern und beim nächsten Start wieder einspielen.</summary>
public class ConfigBackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gimbo-config-tests-" + Guid.NewGuid().ToString("N")[..10]);

    public ConfigBackupTests()
    {
        Directory.CreateDirectory(_dir);
        AppSettings.OverridePath = Path.Combine(_dir, "settings.json");
        JobStore.OverridePath = Path.Combine(_dir, "jobs.json");
    }

    public void Dispose()
    {
        AppSettings.OverridePath = null;
        JobStore.OverridePath = null;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void ExportThenApplyRestoresBothFilesAndKeepsOldAsBak()
    {
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A"}]""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        ConfigBackup.Export(zip);

        File.WriteAllText(AppSettings.OverridePath!, """{"Language":2}""");
        File.WriteAllText(JobStore.FilePath, "[]");
        File.Copy(zip, ConfigBackup.PendingPath);

        Assert.True(ConfigBackup.ApplyPending());
        Assert.Equal("""{"Language":1}""", File.ReadAllText(AppSettings.OverridePath!));
        Assert.Equal("""[{"Name":"A"}]""", File.ReadAllText(JobStore.FilePath));
        Assert.Equal("[]", File.ReadAllText(JobStore.FilePath + ".bak"));
        Assert.False(File.Exists(ConfigBackup.PendingPath));
        Assert.Null(ConfigBackup.ApplyPending());
    }

    [Fact]
    public void ForeignOrBrokenZipIsRejectedAndChangesNothing()
    {
        string zip = Path.Combine(_dir, "fremd.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("jobs.json").Open()))
            w.Write("{kaputt");
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Read(zip));

        File.WriteAllText(JobStore.FilePath, "[]");
        File.Copy(zip, ConfigBackup.PendingPath);
        Assert.False(ConfigBackup.ApplyPending());
        Assert.Equal("[]", File.ReadAllText(JobStore.FilePath));
        Assert.False(File.Exists(ConfigBackup.PendingPath));

        File.WriteAllText(zip, "keine zip");
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Read(zip));

        // gültiges JSON, aber keine Aufgabenliste bzw. keine Einstellungen
        foreach (var (entry, text) in new[] { ("jobs.json", "[1,2]"), ("jobs.json", "null"), ("settings.json", "[]"), ("settings.json", "null") })
        {
            File.Delete(zip);
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry(entry).Open()))
                w.Write(text);
            Assert.Throws<InvalidDataException>(() => ConfigBackup.Read(zip));
        }
    }

    [Fact]
    public void DuplicateOrEmptyJobIdsGetNewOnesOnLoad()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(JobStore.FilePath, $$$"""[{"Id":"{{{id}}}","Name":"A"},{"Id":"{{{id}}}","Name":"B"},{"Id":"{{{Guid.Empty}}}","Name":"C"},{"Name":"D"}]""");
        var jobs = JobStore.Load();
        Assert.Equal(id, jobs[0].Id);
        Assert.Equal(4, jobs.Select(j => j.Id).Where(g => g != Guid.Empty).Distinct().Count());
        // die neuen Kennungen sind gespeichert: der nächste Start findet dieselben (sonst je Lauf ein neuer Speicherordner)
        Assert.Equal(jobs.Select(j => j.Id), JobStore.Load().Select(j => j.Id));
    }

    [Fact]
    public void RepairedDriveRootIsSavedOnLoad()
    {
        File.WriteAllText(JobStore.FilePath, """[{"Kind":"Image","Image":{"Target":"E:"}}]""");
        JobStore.Load();
        Assert.Contains("\"E:\\\\\"", File.ReadAllText(JobStore.FilePath));
    }

    [Fact]
    public void DriveRootsSavedWithoutBackslashAreRepaired()
    {
        var j = new BackupJob { Image = { Target = "E:" } };
        j.Sync.Pairs = [new FolderPair { Source = "D:", Target = @"F:\Backup" }, new FolderPair { Source = @"\\nas\x", Target = "g:" }];
        JobStore.Normalize(j);
        Assert.Equal(@"E:\", j.Image.Target);
        Assert.Equal([@"D:\", @"F:\Backup", @"\\nas\x", @"g:\"], j.Sync.Pairs.SelectMany(p => new[] { p.Source, p.Target }));
    }
}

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
        Assert.Equal("A", Assert.Single(JobStore.Load()).Name);
        Assert.Equal("[]", File.ReadAllText(JobStore.FilePath + ".bak"));
        Assert.False(File.Exists(ConfigBackup.PendingPath));
        Assert.Null(ConfigBackup.ApplyPending());
    }

    [Fact]
    public void ExportLeavesOutSavedPasswordsAndImportListsCommands()
    {
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A","BeforeCommand":"net stop x","Image":{"Encrypt":true,"ProtectedPassword":"geheim"}},{"Name":"B","AfterCommand":"c:\\t\\b.cmd"}]""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        ConfigBackup.Export(zip);
        var found = ConfigBackup.Read(zip);
        Assert.DoesNotContain("geheim", found["jobs.json"]);
        Assert.Contains("geheim", File.ReadAllText(JobStore.FilePath)); // nur die Kopie in der ZIP ohne Kennwort
        var cmds = ConfigBackup.Commands(found);
        Assert.Equal(2, cmds.Count);
        Assert.Contains("net stop x", cmds[0]);
        Assert.Contains(@"c:\t\b.cmd", cmds[1]);
        Assert.Empty(ConfigBackup.Commands(new() { ["settings.json"] = "{}" }));
    }

    [Fact]
    public void FailedSecondReplacePutsFirstFileBack()
    {
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A"}]""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        ConfigBackup.Export(zip);
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":2}""");
        File.WriteAllText(JobStore.FilePath, "[]");
        File.Copy(zip, ConfigBackup.PendingPath);

        // die Aufgaben sind gesperrt: Einstellungen werden zuerst ersetzt, müssen danach aber wieder die alten sein
        using (new FileStream(JobStore.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(ConfigBackup.ApplyPending());
        Assert.Equal("""{"Language":2}""", File.ReadAllText(AppSettings.OverridePath!));
        Assert.Equal("[]", File.ReadAllText(JobStore.FilePath));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.False(File.Exists(ConfigBackup.PendingPath));
    }

    [Fact]
    public void MigrationKeepsCommandsOnlyWhenTrusted()
    {
        string old = Path.Combine(_dir, "alt", "jobs.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        const string text = """[{"Name":"A","BeforeCommand":"evil.exe","AfterCommand":"x"},{"Name":"B"}]""";
        File.WriteAllText(old, text);
        File.WriteAllText(old + ".bak", text);

        Assert.True(JobStore.Migrate(old, keepCommands: false));
        Assert.All(JobStore.Load(), j => Assert.Equal("", j.BeforeCommand + j.AfterCommand));
        Assert.Equal(["A", "B"], JobStore.Load().Select(j => j.Name));
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(old + ".bak"));

        // nur einmal: eine vorhandene Liste wird nie überschrieben
        File.WriteAllText(old, text);
        Assert.False(JobStore.Migrate(old, keepCommands: true));
        Assert.Equal("", JobStore.Load()[0].BeforeCommand);

        File.Delete(JobStore.FilePath);
        Assert.False(JobStore.Migrate(old, keepCommands: true));
        Assert.Equal("evil.exe", JobStore.Load()[0].BeforeCommand);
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

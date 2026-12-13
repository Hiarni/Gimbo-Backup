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
    }
}

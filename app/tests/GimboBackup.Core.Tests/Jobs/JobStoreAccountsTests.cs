using GimboBackup.Core.Jobs;
using GimboBackup.Core.Tests.Imaging;

namespace GimboBackup.Core.Tests.Jobs;

public class JobStoreAccountsTests
{
    [Fact]
    public void OtherAccountsAreReadAndADamagedListIsReported()
    {
        using var tmp = new TempDir();
        string own = Path.Combine(tmp.Path, "S-1-5-21-1-1-1-1001"), other = Path.Combine(tmp.Path, "S-1-5-21-1-1-1-1002");
        Directory.CreateDirectory(own);
        Directory.CreateDirectory(other);
        Directory.CreateDirectory(Path.Combine(tmp.Path, "work"));
        File.WriteAllText(Path.Combine(own, "jobs.json"), JobStore.Serialize([new BackupJob { Name = "Eigen" }]));
        File.WriteAllText(Path.Combine(other, "jobs.json"), JobStore.Serialize(
            [new BackupJob { Name = "Fremd", Sync = { Pairs = [new FolderPair { Source = @"C:\Daten", Target = @"E:\Spiegel" }] } }]));

        string? unreadable = null;
        var jobs = JobStore.LoadOtherAccounts(tmp.Path, own + "\\", ref unreadable);
        Assert.Null(unreadable);
        Assert.Equal("Fremd", Assert.Single(jobs).Name);
        Assert.Equal(@"E:\Spiegel", jobs[0].Sync.Pairs[0].Target);

        File.WriteAllText(Path.Combine(other, "jobs.json"), "{kaputt");
        JobStore.LoadOtherAccounts(tmp.Path, own, ref unreadable);
        // nicht als leer werten, und die Datei nennen: sonst weiß niemand, was den Rettungsstick sperrt
        Assert.Equal(Path.Combine(other, "jobs.json"), unreadable);
    }
}

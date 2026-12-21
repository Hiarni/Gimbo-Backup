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

        bool damaged = false;
        var jobs = JobStore.LoadOtherAccounts(tmp.Path, own + "\\", ref damaged);
        Assert.False(damaged);
        Assert.Equal("Fremd", Assert.Single(jobs).Name);
        Assert.Equal(@"E:\Spiegel", jobs[0].Sync.Pairs[0].Target);

        File.WriteAllText(Path.Combine(other, "jobs.json"), "{kaputt");
        JobStore.LoadOtherAccounts(tmp.Path, own, ref damaged);
        Assert.True(damaged, "eine unlesbare Liste eines anderen Kontos darf nicht als leer gelten");
    }
}

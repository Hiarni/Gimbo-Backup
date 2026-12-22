using GimboBackup.Core.Disks;
using GimboBackup.Core.Sync;
using Xunit;

namespace GimboBackup.Core.Tests.Sync;

public class RotationalTests
{
    [Fact]
    public void RotationalDiskGetsFewerCopyThreads()
    {
        Assert.Equal(2, SyncExecutor.AutoThreads(@"C:\a", @"E:\b", p => p.StartsWith("E:", StringComparison.Ordinal)));
        Assert.True(SyncExecutor.AutoThreads(@"C:\a", @"D:\b", _ => false) > 2);
    }

    [Fact]
    public void RotationalDetectionAnswersForLocalAndNetworkPaths()
    {
        Assert.False(DiskCatalog.IsRotational(@"\\nas-gibt-es-nicht\freigabe"));
        // lokal hängt die Antwort von der Platte ab; es darf nur nicht werfen
        _ = DiskCatalog.IsRotational(Path.GetTempPath());
    }
}

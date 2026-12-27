using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

public class OwnWriteCheckTests : SyncTestBase
{
    [Fact]
    public void DeletedCopyCounts_OwnDeletionAndGrowingFileDoNot()
    {
        Write(Src, @"a\gleich.txt", "x", T0);
        Write(Dst, @"a\gleich.txt", "x", T0);
        Write(Src, "geloescht.txt", "x", T0);
        Write(Src, "waechst.log", "eins, zwei", T0);
        Write(Dst, "waechst.log", "eins", T0);
        Directory.CreateDirectory(P(Src, "ordner"));
        (string, string)[] pairs = [(Src + @"\", Dst)];
        Assert.False(OwnWriteCheck.MissingOnOneSide([P(Dst, @"a\gleich.txt"), P(Dst, "a"), P(Dst, "waechst.log"), Dst, P(Src, "beidseitig weg.txt"), @"Q:\fremd.txt"], pairs));
        foreach (var rel in new[] { "geloescht.txt", "ordner" })
        {
            Assert.True(OwnWriteCheck.MissingOnOneSide([P(Dst, rel)], pairs), rel);
            Assert.True(OwnWriteCheck.MissingOnOneSide([P(Src, rel)], pairs), rel);
        }
    }
}

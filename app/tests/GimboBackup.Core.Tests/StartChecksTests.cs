using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class StartChecksTests
{
    [Theory]
    // eigene jobs.json kaputt, nichts übernommen: muss gemeldet werden
    [InlineData(true, null, null, true)]
    // genau diese Liste schon als „nicht übernommen“ gemeldet
    [InlineData(true, "alt.json", "alt.json", false)]
    [InlineData(true, "alt.json", "andere.json", true)]
    [InlineData(true, "alt.json", null, true)]
    [InlineData(false, null, null, false)]
    public void WarnTasksUnreadable(bool damaged, string? failed, string? notTakenOver, bool warn) =>
        Assert.Equal(warn, StartChecks.WarnTasksUnreadable(damaged, failed, notTakenOver));

    [Fact]
    public void LegacyStarted_NotWrittenIntoAFolderOthersCanChange()
    {
        // ein Temp-Ordner gehört dem Konto (bzw. erbt dessen Vollzugriff): dort darf das erhöhte Gimbo nichts anlegen
        var dir = Path.Combine(Path.GetTempPath(), "gimbo-legacy-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(StartChecks.WriteLegacyStarted(dir, "restart-ok.txt", 42));
            Assert.False(File.Exists(Path.Combine(dir, "restart-ok.txt")));
            Assert.False(StartChecks.WriteLegacyStarted(Path.Combine(dir, "fehlt"), "restart-ok.txt", 42));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

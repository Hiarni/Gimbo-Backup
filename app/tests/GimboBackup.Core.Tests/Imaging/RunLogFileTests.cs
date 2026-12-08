using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Imaging;

/// <summary>Protokolldatei eines Laufs (auch Wiederherstellen): was nach einem harten Ende schon in der Datei steht.</summary>
public class RunLogFileTests
{
    private static string Read(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var r = new StreamReader(fs);
        return r.ReadToEnd();
    }

    [Fact]
    public void WarningsAndErrorsAreWrittenAtOnceTogetherWithEarlierInfoLines()
    {
        using var dir = new TempDir();
        string path = dir.File(@"logs\lauf.log");
        using var log = new RunLogFile(path, "Kopf", TimeSpan.FromHours(1));
        log.Info("Partitionstabelle geschrieben");
        Assert.DoesNotContain("Partitionstabelle", Read(path)); // Info allein wartet auf das Sammeln
        log.Warn("Startreparatur fehlgeschlagen");
        string text = Read(path);
        Assert.Contains("Kopf", text);
        Assert.Contains("Partitionstabelle geschrieben", text);
        Assert.Contains("! Startreparatur fehlgeschlagen", text);
        log.Error("Lesefehler");
        Assert.Contains("X Lesefehler", Read(path));
        Assert.Equal(1, log.Warnings);
        Assert.Equal(1, log.Errors);
    }

    [Fact]
    public void InfoLinesReachTheFileWithinTheInterval()
    {
        using var dir = new TempDir();
        string path = dir.File("lauf.log");
        using var log = new RunLogFile(path, "Kopf", TimeSpan.FromMilliseconds(50));
        log.Info("Block 1 von 3");
        // ohne weitere Zeile und ohne Dispose: der Takt schreibt sie
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!Read(path).Contains("Block 1 von 3") && DateTime.UtcNow < until) Thread.Sleep(20);
        Assert.Contains("Block 1 von 3", Read(path));
    }
}

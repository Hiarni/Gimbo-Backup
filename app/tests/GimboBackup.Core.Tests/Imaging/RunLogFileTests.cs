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

/// <summary>Verlauf (höchstens 2000 Läufe) und das Kürzen der Protokolldateien. Statische Pfade: alles in einer Klasse, nacheinander.</summary>
public sealed class RunHistoryTests : IDisposable
{
    private readonly TempDir _dir = new();

    public RunHistoryTests()
    {
        RunHistory.OverridePath = _dir.File("history.json");
        RunLogFile.FolderOverride = _dir.File("logs");
    }

    public void Dispose()
    {
        RunHistory.OverridePath = null;
        RunHistory.KeepDays = null;
        RunLogFile.FolderOverride = null;
        _dir.Dispose();
    }

    private static RunRecord Run(string name, DateTime start, string trigger = "schedule") => new() { JobName = name, Start = start, Trigger = trigger };

    /// <summary>Verlaufsdatei direkt schreiben (2000 einzelne Add wären langsam), neueste zuerst.</summary>
    private void Seed(IEnumerable<RunRecord> runs) =>
        File.WriteAllText(RunHistory.OverridePath!, System.Text.Json.JsonSerializer.Serialize(runs.Select(r => new { r.JobName, r.Start, r.Trigger })));

    [Fact]
    public void FullHistoryDropsOldestRealtimeRunsFirst()
    {
        var now = DateTime.Now;
        // 2000 Läufe, darunter 3 Echtzeit-Läufe mitten drin; der älteste ist eine Abbild-Sicherung
        Seed(Enumerable.Range(0, 2000).Select(i => Run(i == 1999 ? "Abbild" : "L" + i, now.AddMinutes(-i - 1), i is 500 or 900 or 1500 ? "realtime" : "schedule")));
        RunHistory.Add(Run("neu", now));
        var runs = RunHistory.Load();
        Assert.Equal(2000, runs.Count);
        Assert.Equal("neu", runs[0].JobName);
        Assert.Equal("Abbild", runs[^1].JobName);
        Assert.DoesNotContain(runs, r => r.JobName == "L1500");
        Assert.Equal(2, runs.Count(r => r.Trigger == "realtime"));

        // ohne Echtzeit-Läufe fällt der älteste heraus
        Seed(Enumerable.Range(0, 2000).Select(i => Run("L" + i, now.AddMinutes(-i - 1))));
        RunHistory.Add(Run("neu", now));
        runs = RunHistory.Load();
        Assert.Equal(2000, runs.Count);
        Assert.Equal("neu", runs[0].JobName);
        Assert.Equal("L1998", runs[^1].JobName);
    }

    [Fact]
    public void ExpiredRunsArePrunedAndDamagedFileIsKept()
    {
        RunHistory.KeepDays = () => 30;
        Seed([Run("jung", DateTime.Now.AddDays(-10)), Run("alt", DateTime.Now.AddDays(-40))]);
        RunHistory.Add(Run("neu", DateTime.Now));
        Assert.Equal(["neu", "jung"], RunHistory.Load().Select(r => r.JobName));
        Assert.Equal(1, RunHistory.Prune(5));
        Assert.Equal(["neu"], RunHistory.Load().Select(r => r.JobName));

        // unlesbar (auch die Sicherung): beiseitelegen statt still überschreiben
        File.WriteAllText(RunHistory.OverridePath!, "\0\0\0");
        File.WriteAllText(RunHistory.OverridePath + ".bak", "kaputt");
        RunHistory.Add(Run("danach", DateTime.Now));
        Assert.Equal(["danach"], RunHistory.Load().Select(r => r.JobName));
        Assert.Contains(Directory.GetFiles(_dir.Path), f => System.IO.Path.GetFileName(f).StartsWith("history.json.defekt-", StringComparison.Ordinal));
    }

    [Fact]
    public void EvictedRunsTakeTheirLogFilesAlong()
    {
        var now = DateTime.Now;
        string Log(string folder, string name)
        {
            string f = _dir.File(folder + @"\" + name + ".log");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "x");
            return f;
        }
        // Junction im Protokollordner auf einen fremden Ordner: dahinter wird nie gelöscht
        string foreign = _dir.File("fremd");
        Directory.CreateDirectory(foreign);
        string foreignLog = System.IO.Path.Combine(foreign, "e1999.log");
        File.WriteAllText(foreignLog, "x");
        bool junction = Rescue.RescueSafetyTests.MakeJunction(_dir.File(@"logs\umgelenkt"), foreign);

        // 2000 Echtzeit-Läufe mit Protokoll, die ältesten zuerst verdrängt; einer nennt eine Datei außerhalb des Protokollordners
        string outside = _dir.File("wichtig.log");
        File.WriteAllText(outside, "x");
        var logs = Enumerable.Range(0, 2000).Select(i => i switch
        {
            1999 when junction => _dir.File(@"logs\umgelenkt\e1999.log"),
            1998 => outside,
            _ => Log(@"logs\echtzeit", "e" + i),
        }).ToList();
        File.WriteAllText(RunHistory.OverridePath!, System.Text.Json.JsonSerializer.Serialize(
            Enumerable.Range(0, 2000).Select(i => new { JobName = "E" + i, Start = now.AddMinutes(-i - 1), Trigger = "realtime", LogFile = logs[i] })));

        for (int n = 0; n < 3; n++) RunHistory.Add(Run("neu" + n, now));
        Assert.Equal(2000, RunHistory.Load().Count);
        Assert.False(File.Exists(logs[1997])); // verdrängt: Protokoll weg
        Assert.True(File.Exists(outside)); // nicht im Protokollordner: bleibt
        Assert.True(File.Exists(foreignLog)); // hinter einer Verknüpfung: bleibt
        Assert.All(logs.Take(1997), f => Assert.True(File.Exists(f))); // noch im Verlauf: bleiben
    }

    [Fact]
    public void LogFilesArePrunedByAgeOnly()
    {
        string Log(string name, int daysOld)
        {
            string f = _dir.File(@"logs\abcd1234\" + name + ".log");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "x");
            File.SetLastWriteTime(f, DateTime.Now.AddDays(-daysOld));
            return f;
        }
        string old = Log("alt", 100), mid = Log("mittel", 10), young = Log("jung", 1);
        RunLogFile.Prune(30);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(mid));

        // unbegrenzt: alles bleibt, auch was älter als der älteste Lauf im Verlauf ist (z. B. Wiederherstellungen)
        RunLogFile.Prune(0);
        Assert.True(File.Exists(mid));
        Seed([Run("a", DateTime.Now.AddDays(-2)), Run("b", DateTime.Now.AddDays(-5))]);
        RunLogFile.Prune(0);
        Assert.True(File.Exists(mid));
        Assert.True(File.Exists(young));
    }
}

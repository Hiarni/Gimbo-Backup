using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests;

public class SpeedStatsTests
{
    private const long MB = 1 << 20;

    private readonly SpeedStats _s = new();

    private void At(double seconds, long done, long items = 0, string phase = RunPhase.Copy, bool paused = false, long total = 100_000 * MB) =>
        _s.Sample(TimeSpan.FromSeconds(seconds), new RunProgress(phase, done, total, items), paused);

    [Fact]
    public void AverageAndPeak()
    {
        At(0, 0);
        Assert.False(_s.HasData);
        At(1, 100 * MB, 10);
        At(2, 1100 * MB, 20);
        At(4, 1200 * MB, 20);
        Assert.True(_s.HasData);
        Assert.Equal(300.0 * MB, _s.Average, 1.0);
        Assert.Equal(1000.0 * MB, _s.Peak, 1.0);
        Assert.Equal(5.0, _s.ItemsPerSecond, 0.01);
        Assert.Equal([100.0 * MB, 1000.0 * MB, 50.0 * MB], _s.History);
    }

    [Fact]
    public void ASilentRunShowsAsStandstillNotAsTheLastSpeed()
    {
        At(0, 0);
        At(1, 500 * MB);
        for (int i = 2; i <= 5; i++) At(i, 500 * MB);
        Assert.Equal(0, _s.Current);
        Assert.Equal(100.0 * MB, _s.Average, 1.0);
        Assert.Equal(500.0 * MB, _s.Peak, 1.0);
    }

    [Fact]
    public void PausesDoNotCount()
    {
        At(0, 0);
        At(1, 100 * MB);
        for (int i = 2; i <= 60; i++) At(i, 100 * MB, paused: true);
        At(61, 200 * MB);
        Assert.Equal(100.0 * MB, _s.Average, 1.0);
        Assert.Equal(2, _s.History.Count);
    }

    [Fact]
    public void TheNextPairStartsAtZeroWithoutANegativeSpeed()
    {
        At(0, 0);
        At(1, 100 * MB, 50);
        At(2, 0, 9000, RunPhase.Scan, total: 0);
        At(30, 0, 0);
        At(31, 100 * MB, 5);
        Assert.Equal(100.0 * MB, _s.Average, 1.0);
        Assert.All(_s.History, v => Assert.True(v >= 0));
        Assert.True(_s.ItemsPerSecond >= 0);
    }

    [Fact]
    public void VerifyingAfterTheBackupStartsAnew()
    {
        At(0, 0, phase: RunPhase.Backup);
        At(1, 100 * MB, phase: RunPhase.Backup);
        At(2, 0, phase: RunPhase.Verify);
        Assert.False(_s.HasData);
        At(3, 900 * MB, phase: RunPhase.Verify);
        Assert.Equal(900.0 * MB, _s.Average, 1.0);
    }

    [Fact]
    public void HistoryKeepsTheLastMinuteAndSteadyIsItsMean()
    {
        long done = 0;
        At(0, 0);
        for (int i = 1; i <= 100; i++) At(i, done += (i <= 40 ? 900 : i % 2 == 0 ? 100 : 300) * MB);
        Assert.Equal(SpeedStats.HistoryLength, _s.History.Count);
        Assert.Equal(200.0 * MB, _s.Steady, 1.0);
        Assert.Equal(900.0 * MB, _s.Peak, 1.0);
    }
}

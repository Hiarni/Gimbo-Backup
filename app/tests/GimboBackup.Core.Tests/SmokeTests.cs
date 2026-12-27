using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests;

public class SmokeTests
{
    [Theory]
    [InlineData("15", 15)]
    [InlineData(" 7 ", 7)]
    [InlineData("-1", -1)]
    [InlineData("1.5", null)]
    [InlineData("1,5", null)]
    [InlineData("1.000", null)]
    [InlineData("", null)]
    [InlineData("99999999999", null)]
    public void NumberFieldsTakeOnlyDigits(string text, int? want) => Assert.Equal(want, Util.Fmt.TryWhole(text, out int n) ? n : null);

    [Fact]
    public void CommandLineRoundTripsToRunningInstance()
    {
        var cmd = Util.CommandLine.Parse(["--run", "A", "B", "--trigger", "schedule"]);
        Assert.Null(cmd.Error);
        Assert.Equal(["--run", "A", "B", "--trigger", "schedule"], Util.CommandLine.ForwardArgs(cmd));
        var back = Util.CommandLine.Parse(Util.CommandLine.ForwardArgs(cmd));
        Assert.Equal(Util.CliAction.Run, back.Action);
        Assert.Equal(["A", "B"], back.Jobs);
        Assert.Equal("schedule", back.Trigger);
        // „--exit“ ist kein Aufgabenname
        var bad = Util.CommandLine.Parse(["--run", "--exit"]);
        Assert.Equal(Util.CliAction.Help, bad.Action);
        Assert.NotNull(bad.Error);
    }
    [Fact]
    public void ChunkIdRoundTrip()
    {
        var id = new ChunkId(0x0123456789abcdef, 0xfedcba9876543210);
        Assert.Equal(id, ChunkId.Parse(id.ToString()));
        Span<byte> b = stackalloc byte[16];
        id.Write(b);
        Assert.Equal(id, ChunkId.Read(b));
    }

    [Fact]
    public async Task PauseGateBlocksUntilResume()
    {
        var g = new PauseGate();
        await g.WaitAsync();
        g.Pause();
        var t = g.WaitAsync().AsTask();
        await Task.Delay(50);
        Assert.False(t.IsCompleted);
        g.Resume();
        await t.WaitAsync(TimeSpan.FromSeconds(2));
    }
}

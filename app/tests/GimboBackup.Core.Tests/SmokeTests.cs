using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests;

public class SmokeTests
{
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

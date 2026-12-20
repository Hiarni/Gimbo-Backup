using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

public class VolumeFlusherTests
{
    [Fact]
    public void EveryCaller_ReturnsOnlyAfterAFlushThatStartedAfterItsWrite_AndCallsAreBundled()
    {
        long writes = 0, durable = 0;
        int flushes = 0;
        using var f = new VolumeFlusher(() =>
        {
            long snap = Interlocked.Read(ref writes); // was bis jetzt geschrieben ist, landet mit diesem Leeren auf der Platte
            Interlocked.Increment(ref flushes);
            Thread.Sleep(5);
            long cur;
            while ((cur = Interlocked.Read(ref durable)) < snap && Interlocked.CompareExchange(ref durable, snap, cur) != cur) { }
            return true;
        });
        // eigene Threads statt des Pools: im vollen Testlauf ist der Pool ausgelastet und liefe kaum gleichzeitig
        const int threads = 16, each = 25, n = threads * each;
        int bad = 0;
        var all = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
        {
            for (int k = 0; k < each; k++)
            {
                long mine = Interlocked.Increment(ref writes);
                if (f.Flush(0) != 0 || Interlocked.Read(ref durable) < mine) Interlocked.Increment(ref bad);
            }
        })).ToList();
        all.ForEach(t => t.Start());
        all.ForEach(t => t.Join());
        Assert.Equal(0, bad); // keiner kam zurück, bevor seine Daten geleert waren
        Assert.True(flushes < n / 2, $"nicht gebündelt: {flushes} Leerungen für {n} Dateien");
    }

    [Fact]
    public void VolumeFlushFails_FallsBackToTheFileItself_AndStopsTryingTheVolume()
    {
        int calls = 0;
        using var f = new VolumeFlusher(() => { Interlocked.Increment(ref calls); return false; });
        string path = Path.Combine(Path.GetTempPath(), $"gimbo-flush-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                fs.Write([1, 2, 3]);
                fs.Flush(false);
                nint h = fs.SafeFileHandle.DangerousGetHandle();
                Assert.Equal(0, f.Flush(h));
                Assert.Equal(0, f.Flush(h));
                Assert.Equal(6 /* ERROR_INVALID_HANDLE */, f.Flush(0)); // ein echter Fehler der Datei kommt durch
            }
            Assert.Equal(1, calls);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

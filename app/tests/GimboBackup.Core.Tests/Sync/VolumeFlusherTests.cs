using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

public class VolumeFlusherTests
{
    [Fact]
    public void LocalLinkToAShare_IsNotFlushedAsTheLocalDrive()
    {
        // mit Adminrechten öffnete TryOpen sonst C:, und auf der Freigabe würde keine Datei mehr geleert
        string root = Path.Combine(Path.GetTempPath(), "gimbo-share-" + Guid.NewGuid().ToString("N"));
        string link = Path.Combine(root, "NAS"), share = @"\\localhost\" + Path.GetTempPath()[0] + "$" + Path.GetTempPath()[2..];
        Directory.CreateDirectory(root);
        try
        {
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /D \"{link}\" \"{share}\"")
                   { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
                p.WaitForExit();
            if (!Directory.Exists(link)) return; // ohne Recht auf symbolische Links oder ohne Freigabe nicht prüfbar
            Assert.True(SyncPaths.IsNetwork(SyncPaths.FinalPath(link)!));
            using var f = VolumeFlusher.TryOpen(link);
            Assert.Null(f);
        }
        finally
        {
            try { Directory.Delete(link); } catch { }
            try { Directory.Delete(root, true); } catch { }
        }
    }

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
        }, slowLimit: TimeSpan.FromMinutes(1)); // im vollen Testlauf darf ein Leeren auch einmal länger dauern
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
    public async Task SlowVolumeFlush_IsNotAwaited_AndAfterThreeSlowOnesOnlyFilesAreFlushed()
    {
        int calls = 0;
        using var gate = new SemaphoreSlim(0);
        using var f = new VolumeFlusher(() => { Interlocked.Increment(ref calls); gate.Wait(TimeSpan.FromSeconds(10)); return true; },
            slowLimit: TimeSpan.FromMilliseconds(50));
        string path = Path.Combine(Path.GetTempPath(), $"gimbo-flush-{Guid.NewGuid():N}.tmp");
        try
        {
            using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite);
            fs.Write([1, 2, 3]);
            nint h = fs.SafeFileHandle.DangerousGetHandle();
            // eine Kopie stößt das Leeren an, das hängt; eine zweite wartet nicht darauf, sondern leert ihre Datei selbst
            var first = Task.Run(() => f.Flush(h));
            Until(() => Volatile.Read(ref calls) == 1);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(0, f.Flush(h));
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"auf das langsame Leeren gewartet: {sw.Elapsed}");
            Assert.Equal(0, await first);
            gate.Release();
            Until(() => Volatile.Read(ref f.VolumeFlushes) == 1);

            // drei langsame Leerungen: danach nur noch je Datei
            for (int i = 2; i <= 3; i++)
            {
                int n = i;
                var t = Task.Run(() => f.Flush(h));
                Until(() => Volatile.Read(ref calls) == n);
                Thread.Sleep(80);
                gate.Release();
                Assert.Equal(0, await t);
                Until(() => Volatile.Read(ref f.VolumeFlushes) == n);
            }
            Assert.Equal(0, f.Flush(h));
            Assert.Equal(3, Volatile.Read(ref calls));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void Until(Func<bool> done)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), "Zeitüberschreitung");
            Thread.Sleep(1);
        }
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

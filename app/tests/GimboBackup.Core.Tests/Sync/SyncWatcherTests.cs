using System.Collections.Concurrent;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;
using Xunit.Abstractions;

namespace GimboBackup.Core.Tests.Sync;

public class SyncWatcherTests : SyncTestBase
{
    [Fact]
    public async Task ReportsChangesAfterQuietPeriod()
    {
        var batches = new ConcurrentQueue<SyncWatchBatch>();
        var got = new SemaphoreSlim(0);
        using var w = new SyncWatcher([Src], TimeSpan.FromMilliseconds(1500), b => // Ruhezeit großzügig: auf ausgelasteten Bau-Rechnern liegen sonst mehr als 300 ms zwischen den Änderungen
        {
            batches.Enqueue(b);
            got.Release();
            return Task.CompletedTask;
        });
        w.Start();
        Assert.True(w.IsWatching);
        Write(Src, "a.txt", "1");
        await Task.Delay(100);
        Write(Src, "b.txt", "2");
        Write(Src, ".x.txt" + SyncPaths.TempSuffix, "eigene Zwischendatei"); // wird ignoriert
        Assert.True(await got.WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.Delay(1000);
        var all = batches.SelectMany(b => b.Paths).ToList();
        Assert.Contains(all, p => p.EndsWith("a.txt"));
        Assert.Contains(all, p => p.EndsWith("b.txt"));
        Assert.DoesNotContain(all, p => p.EndsWith(SyncPaths.TempSuffix));
        Assert.Single(batches); // beide Änderungen in einem Lauf (Ruhezeit)
    }

    [Fact]
    public async Task RootRemovedAndBack_RequestsFullSync()
    {
        string root = P(Base, "usb");
        Directory.CreateDirectory(root);
        var full = new SemaphoreSlim(0);
        using var w = new SyncWatcher([root], TimeSpan.FromMilliseconds(100), b =>
        {
            if (b.FullRescan) full.Release();
            return Task.CompletedTask;
        }, Log, retryInterval: TimeSpan.FromMilliseconds(200));
        w.Start();
        Directory.Delete(root, true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (w.IsWatching && sw.ElapsedMilliseconds < 5000) await Task.Delay(50);
        Assert.False(w.IsWatching);
        // der Wegfall selbst darf schon einen vollständigen Abgleich auslösen – erst danach zählen
        await Task.Delay(400);
        while (full.Wait(0)) { }
        Directory.CreateDirectory(root);
        Assert.True(await full.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(w.IsWatching);
    }

    [Fact]
    public async Task EngineWatcher_DrivesRealTimeMirror()
    {
        var job = Job(SyncMode.Mirror);
        job.Schedule.Kind = TriggerKind.RealTime;
        job.Schedule.RealTimeDelaySeconds = 1;
        var engine = Engine();
        var done = new SemaphoreSlim(0);
        using var w = engine.CreateWatcher(job, async _ =>
        {
            await engine.RunAsync(job, null, new SyncRunOptions { Log = Log });
            done.Release();
        }, Log);
        w.Start();
        Write(Src, "live.txt", "sofort");
        Assert.True(await done.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("sofort", Read(Dst, "live.txt"));
    }

    [Fact]
    public async Task OwnWritesAndCustomVersionFolder_DoNotTrigger()
    {
        string vroot = P(Src, "Versionen");
        Directory.CreateDirectory(vroot);
        var batches = new ConcurrentQueue<SyncWatchBatch>();
        var got = new SemaphoreSlim(0);
        using var w = new SyncWatcher([Src], TimeSpan.FromMilliseconds(200), b =>
        {
            batches.Enqueue(b);
            got.Release();
            return Task.CompletedTask;
        }, ignoredFolders: [vroot]);
        w.Start();
        w.NoteOwnWrite(P(Src, "eigen.txt"));
        Write(Src, "eigen.txt", "vom Abgleich");
        Write(vroot, "a 2025-01-01 120000.txt", "Version");
        Assert.False(await got.WaitAsync(TimeSpan.FromMilliseconds(1000)));
        Write(Src, "benutzer.txt", "x");
        Assert.True(await got.WaitAsync(TimeSpan.FromSeconds(5)));
        var all = batches.SelectMany(b => b.Paths).ToList();
        Assert.Contains(all, p => p.EndsWith("benutzer.txt"));
        Assert.DoesNotContain(all, p => p.EndsWith("eigen.txt") || p.Contains("Versionen"));
    }

    [Fact]
    public async Task EngineWatcher_TwoWay_OwnCopiesDoNotRetrigger()
    {
        var job = Job(SyncMode.TwoWay);
        job.Schedule.Kind = TriggerKind.RealTime;
        job.Schedule.RealTimeDelaySeconds = 1;
        var engine = Engine();
        int runs = 0;
        var done = new SemaphoreSlim(0);
        SyncWatcher? w = null;
        w = engine.CreateWatcher(job, async _ =>
        {
            await engine.RunAsync(job, null, new SyncRunOptions { Log = Log, OwnWrite = w!.NoteOwnWrite });
            Interlocked.Increment(ref runs);
            done.Release();
        }, Log);
        using (w)
        {
            w.Start();
            Write(Src, "live.txt", "sofort");
            Assert.True(await done.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("sofort", Read(Dst, "live.txt"));
            await Task.Delay(2500);
            Assert.Equal(1, Volatile.Read(ref runs)); // die eigene Kopie rechts löst keinen zweiten Lauf aus
        }
    }
}

[Collection("SyncPerformance")]
public class SyncPerformanceTests(ITestOutputHelper output) : SyncTestBase
{
    [Fact]
    public async Task ManySmallAndSomeLargeFiles()
    {
        const int small = 20_000;
        const int large = 3;
        const int largeSize = 64 * 1024 * 1024;
        var prep = System.Diagnostics.Stopwatch.StartNew();
        var buf = new byte[4096];
        new Random(1).NextBytes(buf);
        Parallel.For(0, small, i =>
        {
            string dir = Path.Combine(Src, $"d{i / 500:000}");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, $"datei-{i:00000}.dat");
            File.WriteAllBytes(f, buf.AsSpan(0, 512 + i % 3584).ToArray());
        });
        for (int i = 0; i < large; i++) WriteBytes(Src, $"gross\\film{i}.bin", largeSize, i);
        output.WriteLine($"Vorbereitung: {prep.Elapsed.TotalSeconds:0.0} s");

        long smallBytes = Enumerable.Range(0, small).Sum(i => 512L + i % 3584);
        long totalBytes = smallBytes + (long)large * largeSize;
        var job = Job(SyncMode.Mirror);
        var engine = Engine();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plan = await engine.PlanAsync(job, Log);
        var scanPlan = sw.Elapsed;
        var r = await engine.RunAsync(job, plan, new SyncRunOptions { Log = Log });
        var total = sw.Elapsed;
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(small + large, r.Copied);
        Assert.Equal(totalBytes, r.BytesCopied);
        double copySec = (total - scanPlan).TotalSeconds;
        output.WriteLine($"Erster Lauf: Scan+Plan {scanPlan.TotalMilliseconds:0} ms, Kopieren {copySec:0.00} s, " +
                         $"{totalBytes / 1048576.0 / copySec:0} MB/s, {small / copySec:0} Dateien/s (gesamt {total.TotalSeconds:0.0} s)");

        sw.Restart();
        var plan2 = await engine.PlanAsync(job, Log);
        var t2 = sw.Elapsed;
        Assert.Equal(0, plan2.Totals.ActionCount);
        output.WriteLine($"Zweiter Lauf (keine Änderung): Scan+Vergleich {t2.TotalMilliseconds:0} ms für {plan2.Pairs[0].Source.FileCount + plan2.Pairs[0].Target.FileCount} Dateien");

        long before = GC.GetTotalMemory(true);
        var tree = SyncScanner.Scan(Src, SyncFilter.Create(null));
        long after = GC.GetTotalMemory(true);
        output.WriteLine($"Speicher Scan-Baum: {(after - before) / (double)tree.Count:0} Bytes je Eintrag ({tree.Count} Einträge)");
        GC.KeepAlive(tree);

        // Auf geteilten Bau-Rechnern (GitHub, oft zwei Bauten zugleich) großzügiger; lokal streng
        // jede Kopie wird vor dem Umbenennen auf die Platte geschrieben (Stromausfall): kleine Dateien brauchen etwa doppelt so lange
        double limit = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? 120 : 60;
        Assert.True(total.TotalSeconds < limit, $"zu langsam: {total.TotalSeconds:0.0} s (Grenze {limit} s)");
    }
}

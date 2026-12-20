using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;
using Xunit.Abstractions;

namespace GimboBackup.Core.Tests.Sync;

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
        using (var vf = VolumeFlusher.TryOpen(Dst)) output.WriteLine(vf != null ? "Auf die Platte: gebündelt je Laufwerk" : "Auf die Platte: je Datei (ohne Adminrechte)");
        double limit = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? 300 : 60;
        Assert.True(total.TotalSeconds < limit, $"zu langsam: {total.TotalSeconds:0.0} s (Grenze {limit} s)");
    }
}

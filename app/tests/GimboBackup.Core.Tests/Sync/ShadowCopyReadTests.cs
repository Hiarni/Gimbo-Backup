using GimboBackup.Core.Disks.Vss;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests.Sync;

/// <summary>Echte Schattenkopien laufen allein: sie frieren kurz das ganze Laufwerk ein.</summary>
[CollectionDefinition("Schattenkopie", DisableParallelization = true)]
public sealed class ShadowCopyCollection;

/// <summary>Lesen aus einer echten Schattenkopie mit der Ortsprüfung am Griff (nur erhöht, wie auf GitHub; sonst übersprungen).</summary>
[Collection("Schattenkopie")]
public class ShadowCopyReadTests : SyncTestBase
{
    private string WorkDir
    {
        get
        {
            string d = P(Base, "work");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    [Fact(Timeout = 300_000)]
    public async Task RealShadowCopy_IsAcceptedByThePathCheck_CopyCompareAndPermissionsWork()
    {
        if (!Environment.IsPrivilegedProcess) return; // Schattenkopien gehen nur erhöht
        Write(Src, "postfach.pst", "vor der Schattenkopie");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        using var set = await ShadowCopySet.CreateAsync([Path.GetPathRoot(Path.GetFullPath(Src))!], WorkDir, Log, cts.Token);
        // wie der Abgleich: wirklicher Ort der Quelle, auf die Kopie abgebildet
        string at = SyncPaths.Long(SyncPaths.FinalPath(P(Src, "postfach.pst"))!);
        string mapped = SyncPaths.Long(set.MapPath(SyncPaths.Plain(at)));
        Assert.StartsWith(@"\\?\GLOBALROOT\Device\", mapped, StringComparison.OrdinalIgnoreCase);
        Write(Src, "postfach.pst", "danach geändert"); // gelesen wird also wirklich aus der Kopie

        // (a) wie ContentComparer.Open
        using (var h = File.OpenHandle(mapped, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.True(RedirectionGuard.IsAt(h, mapped),
                $"erwartet {mapped}, DOS-Form {RedirectionGuard.FinalPath(h) ?? "null"}, NT-Form {RedirectionGuard.FinalPath(h, 2) ?? "null"}");
            using var fs = new FileStream(h, FileAccess.Read);
            Assert.Equal("vor der Schattenkopie", new StreamReader(fs, System.Text.Encoding.UTF8).ReadToEnd());
        }

        // (b) wie SyncExecutor.Transfer: Kopie mit Prüfung am Griff, Vergleich und Rechte mit demselben erwarteten Ort
        Assert.True(SyncNative.TryStat(mapped, out var sd, out _));
        string tmp = SyncPaths.Long(P(Dst, "kopie.pst"));
        var ctx = new FileCopier.Context { Ct = cts.Token, SourceAt = mapped };
        Assert.Equal(0, FileCopier.Copy(mapped, tmp, sd.Size, ctx));
        Assert.False(ctx.Redirected);
        Assert.Equal("vor der Schattenkopie", Read(Dst, "kopie.pst"));
        Assert.True(ContentComparer.SameContent(mapped, tmp, cts.Token, atA: mapped));
        Assert.Equal(0, FileCopier.CopyPermissions(mapped, tmp, mapped));
    }

    [Fact(Timeout = 300_000)]
    public async Task LockedSource_IsReadFromRealShadowCopy()
    {
        if (!Environment.IsPrivilegedProcess) return;
        Write(Src, "outlook.pst", "postfach");
        Write(Src, "frei.txt", "frei");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        using var provider = new RealSnapshots(WorkDir);
        var job = Job(SyncMode.Mirror, s => { s.UseShadowCopy = true; s.VerifyCopies = true; s.CopyPermissions = true; });
        SyncResult r;
        using (new FileStream(P(Src, "outlook.pst"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = await RunAsync(job, Engine(snapshots: provider), ct: cts.Token);
        Assert.True(r.Outcome == RunOutcome.Success, string.Join(Environment.NewLine, Log.Lines.Select(l => l.Text)));
        Assert.Equal("postfach", Read(Dst, "outlook.pst"));
        Assert.Equal("frei", Read(Dst, "frei.txt"));
        Assert.Equal(1, provider.Mapped);
    }

    /// <summary>Wie VssSnapshots der App, mit eigenem Arbeitsordner; Dispose löscht die Kopie auch, wenn der Lauf scheitert.</summary>
    private sealed class RealSnapshots(string workDir) : ISourceSnapshotProvider, IDisposable
    {
        private ShadowCopySet? _set;

        public int Mapped { get; private set; }

        public ISourceSnapshot? CreateSnapshot(string root, IRunLog? log, CancellationToken ct)
        {
            _set = ShadowCopySet.CreateAsync([Path.GetPathRoot(root)!], workDir, log, ct).GetAwaiter().GetResult();
            return new Snap(this, _set);
        }

        public void Dispose() => _set?.Dispose();

        private sealed class Snap(RealSnapshots owner, ShadowCopySet set) : ISourceSnapshot
        {
            public string? Map(string originalFullPath)
            {
                string m = set.MapPath(originalFullPath);
                if (m != originalFullPath) owner.Mapped++;
                return m;
            }

            public void Dispose() => set.Dispose();
        }
    }
}

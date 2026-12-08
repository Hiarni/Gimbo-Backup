using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

/// <summary>Journal für den Bericht: was neu, ersetzt, verschoben und gelöscht wurde; Ausnahmen statt Fehler.</summary>
public class SyncJournalTests : SyncTestBase
{
    private async Task<(SyncResult Result, RunJournal Journal)> RunWithJournalAsync(BackupJob job, ProblemKinds ignored = ProblemKinds.None, IProgress<RunProgress>? progress = null)
    {
        var journal = new RunJournal();
        var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler(), MachineName = "PC1", IgnoredProblems = ignored });
        var r = await engine.RunAsync(job, null, new SyncRunOptions { Log = Log, ConfirmedDeletions = true, Journal = journal, Progress = progress }, CancellationToken.None);
        return (r, journal);
    }

    [Fact]
    public async Task Mirror_RecordsNewReplacedDeleted_WithWhereTheOldVersionWent()
    {
        Write(Src, "neu.txt", "N");
        Write(Src, "sub\\b.txt", "B neu", T0.AddHours(2));
        Write(Dst, "sub\\b.txt", "B alt");
        Write(Dst, "weg.txt", "weg");

        var (r, j) = await RunWithJournalAsync(Job(SyncMode.Mirror));

        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Single(j.Pairs);
        Assert.Equal(Src, j.Pairs[0].Left);
        Assert.Equal(1, j.Count(JournalKind.Copied));
        Assert.Equal(1, j.Count(JournalKind.Updated));
        Assert.Equal(1, j.Count(JournalKind.Deleted));
        Assert.Equal(new FileInfo(P(Src, "neu.txt")).Length, j.Bytes(JournalKind.Copied));

        var upd = j.Entries.Single(e => e.Kind == JournalKind.Updated);
        Assert.Equal("sub\\b.txt", upd.Path);
        Assert.Equal(OldVersion.Versions, upd.Old);
        Assert.NotNull(upd.Other); // wo die alte Fassung jetzt liegt
        Assert.True(File.Exists(upd.Other));
        Assert.Equal("B alt", File.ReadAllText(upd.Other!));

        var del = j.Entries.Single(e => e.Kind == JournalKind.Deleted);
        Assert.Equal("weg.txt", del.Path);
        Assert.Equal(OldVersion.Versions, del.Old);
        Assert.True(j.HasChanges);
    }

    [Fact]
    public async Task Mirror_PermanentDeletion_IsRecordedAsPermanent()
    {
        Write(Src, "a.txt", "A");
        Write(Dst, "a.txt", "A");
        Write(Dst, "weg.txt", "weg");
        var (_, j) = await RunWithJournalAsync(Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.Permanent));
        var del = j.Entries.Single(e => e.Kind == JournalKind.Deleted);
        Assert.Equal(OldVersion.Permanent, del.Old);
    }

    [Fact]
    public async Task MovedFolder_IsRecordedFromTo()
    {
        WriteBytes(Src, "Urlaub 2024\\a.jpg", 50_000, 1);
        WriteBytes(Dst, "Urlaub\\a.jpg", 50_000, 1);
        var (r, j) = await RunWithJournalAsync(Job(SyncMode.Mirror));
        Assert.Equal(1, r.Moved);
        var mv = j.Entries.Single(e => e.Kind == JournalKind.Moved);
        Assert.Equal("Urlaub 2024\\a.jpg", mv.Path);
        Assert.Equal("Urlaub\\a.jpg", mv.Other);
        Assert.Equal(0, j.Count(JournalKind.Copied));
    }

    [Fact]
    public async Task NothingToDo_HasNoChanges()
    {
        Write(Src, "a.txt", "A");
        Write(Dst, "a.txt", "A");
        var (_, j) = await RunWithJournalAsync(Job(SyncMode.Mirror));
        Assert.False(j.HasChanges);
        Assert.Empty(j.Entries);
    }

    [Fact]
    public async Task Progress_ReportsTallyPerKind()
    {
        for (int i = 0; i < 5; i++) Write(Src, $"f{i}.txt", "x" + i);
        Write(Dst, "alt.txt", "alt");
        var seen = new List<RunProgress>();
        var progress = new SyncProgress(p => { lock (seen) seen.Add(p); });

        await RunWithJournalAsync(Job(SyncMode.Mirror), progress: progress);

        List<RunProgress> list;
        lock (seen) list = seen.ToList();
        // gleich zu Beginn ist bekannt, wie viel von welcher Art ansteht (kleine Läufe melden sonst gedrosselt)
        var first = list.First(p => p.Tally != null).Tally!;
        Assert.Equal(5, first.CopyTotal);
        Assert.Equal(1, first.DeleteTotal);
        Assert.Equal(0, first.Done);
        var last = list.Last().Tally!;
        Assert.Equal(first.Total, last.Done);
    }

    [Fact]
    public async Task FileInUse_IsError_UnlessIgnored()
    {
        Write(Src, "ok.txt", "ok");
        Write(Src, "offen.pst", "gesperrt");
        using (new FileStream(P(Src, "offen.pst"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var (r1, j1) = await RunWithJournalAsync(Job(SyncMode.Mirror));
            Assert.NotEqual(RunOutcome.Success, r1.Outcome);
            Assert.Equal(1, r1.Failed);
            Assert.Equal(1, j1.Count(JournalKind.Failed));
            Assert.Equal(0, j1.Count(JournalKind.Excepted));

            ForceDelete(Dst);
            Directory.CreateDirectory(Dst);
            ForceDelete(StateDir);

            var (r2, j2) = await RunWithJournalAsync(Job(SyncMode.Mirror), ProblemKinds.InUse);
            Assert.Equal(RunOutcome.Success, r2.Outcome);
            Assert.Equal(0, r2.Failed);
            Assert.Equal(1, r2.Ignored);
            Assert.Equal(0, j2.Count(JournalKind.Failed));
            var exc = j2.Entries.Single(e => e.Kind == JournalKind.Excepted);
            Assert.Equal("offen.pst", exc.Path);
            Assert.True(Exists(Dst, "ok.txt"));
        }
    }

    [Fact]
    public async Task IgnoringOtherKinds_DoesNotHideFileInUse()
    {
        Write(Src, "offen.pst", "gesperrt");
        using var lockIt = new FileStream(P(Src, "offen.pst"), FileMode.Open, FileAccess.Read, FileShare.None);
        var (r, _) = await RunWithJournalAsync(Job(SyncMode.Mirror), ProblemKinds.AccessDenied | ProblemKinds.ShadowCopy);
        Assert.Equal(1, r.Failed);
        Assert.Equal(0, r.Ignored);
    }

    [Fact]
    public async Task AppExecutionAliases_AreSkippedNotFailed()
    {
        // Windows legt unter AppData\Local\Microsoft\WindowsApps App-Verknüpfungen an (python.exe, winget.exe …), die sich nicht lesen lassen
        string apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
        if (!Directory.Exists(apps) || !Directory.EnumerateFiles(apps, "*.exe").Any()) return;
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs[0].Source = apps;
        var (r, j) = await RunWithJournalAsync(job);
        Assert.Equal(0, r.Failed);
        Assert.Equal(0, j.Count(JournalKind.Failed));
        Assert.Empty(Directory.EnumerateFiles(Dst, "*.exe"));
    }

    /// <summary>Fortschritt ohne SynchronizationContext (sofort, im Thread des Laufs).</summary>
    private sealed class SyncProgress(Action<RunProgress> report) : IProgress<RunProgress>
    {
        public void Report(RunProgress value) => report(value);
    }
}

using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Tests.Repo;

public class RetentionTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    private static SnapshotInfo Snap(DateTime utc, bool pinned = false, string? id = null) =>
        new(id ?? utc.ToString("yyyyMMdd-HHmmss") + "-0000", utc, "Job", 100, 10, pinned, null);

    private static List<SnapshotInfo> Daily(DateTime firstUtc, int days, int hour = 12) =>
        Enumerable.Range(0, days).Select(i => Snap(firstUtc.Date.AddDays(i).AddHours(hour))).ToList();

    private static string[] Kept(RetentionPlan plan) => plan.Keep.Select(s => s.Created.ToString("yyyy-MM-dd HH:mm")).Order().ToArray();

    private static RetentionPolicy P(int last = 0, int daily = 0, int weekly = 0, int monthly = 0, int yearly = 0) =>
        new() { KeepLast = last, KeepDaily = daily, KeepWeekly = weekly, KeepMonthly = monthly, KeepYearly = yearly };

    [Fact]
    public void KeepLastKeepsNewest()
    {
        var snaps = Enumerable.Range(0, 10).Select(i => Snap(Now.AddHours(-i))).ToList();
        var plan = Retention.Select(snaps, P(last: 3), Now);
        Assert.Equal(["2026-12-14 10:00", "2026-12-14 11:00", "2026-12-14 12:00"], Kept(plan));
        Assert.Equal(7, plan.Remove.Count());
        Assert.Contains(Retention.ReasonNewest, plan.Items[0].Reasons);
    }

    [Fact]
    public void DailyKeepsNewestPerDay()
    {
        var snaps = new List<SnapshotInfo>();
        for (int d = 0; d < 5; d++)
        {
            snaps.Add(Snap(new DateTime(2026, 12, 8 + d, 8, 0, 0, DateTimeKind.Utc)));
            snaps.Add(Snap(new DateTime(2026, 12, 8 + d, 20, 0, 0, DateTimeKind.Utc)));
        }
        var plan = Retention.Select(snaps, P(daily: 3), Now);
        Assert.Equal(["2026-12-10 20:00", "2026-12-11 20:00", "2026-12-12 20:00"], Kept(plan));
    }

    [Fact]
    public void WeeklyUsesIsoWeeks()
    {
        // Mo 23.11. bis So 13.12.2026 = ISO-Wochen 48, 49, 50
        var snaps = Daily(new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc), 21);
        var plan = Retention.Select(snaps, P(weekly: 2), Now);
        Assert.Equal(["2026-12-06 12:00", "2026-12-13 12:00"], Kept(plan));
    }

    [Fact]
    public void MonthlyAndYearly()
    {
        var snaps = new List<SnapshotInfo>();
        foreach (int m in new[] { 9, 10, 11, 12 })
        {
            snaps.Add(Snap(new DateTime(2026, m, 15, 3, 0, 0, DateTimeKind.Utc)));
            snaps.Add(Snap(new DateTime(2026, m, 28, 3, 0, 0, DateTimeKind.Utc)));
        }
        Assert.Equal(["2026-11-28 03:00", "2026-12-28 03:00"], Kept(Retention.Select(snaps, P(monthly: 2), new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc))));

        var years = new[] { 2023, 2024, 2025, 2026 }.SelectMany(y => new[]
        {
            Snap(new DateTime(y, 3, 1, 0, 0, 0, DateTimeKind.Utc)), Snap(new DateTime(y, 9, 1, 0, 0, 0, DateTimeKind.Utc)),
        }).ToList();
        Assert.Equal(["2025-09-01 00:00", "2026-09-01 00:00"], Kept(Retention.Select(years, P(yearly: 2), Now)));
    }

    [Fact]
    public void CombinedLikeRestic()
    {
        // täglich 14.11. bis 13.12.2026, 12:00 UTC
        var snaps = Daily(new DateTime(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc), 30);
        var plan = Retention.Select(snaps, P(last: 2, daily: 3, weekly: 3, monthly: 2), Now);
        Assert.Equal(
            ["2026-11-29 12:00", "2026-11-30 12:00", "2026-12-06 12:00", "2026-12-11 12:00", "2026-12-12 12:00", "2026-12-13 12:00"],
            Kept(plan));
        var newest = plan.Items[0];
        Assert.Equal([Retention.ReasonNewest, Retention.ReasonLast, Retention.ReasonDaily, Retention.ReasonWeekly, Retention.ReasonMonthly], newest.Reasons);
    }

    [Fact]
    public void PinnedAlwaysKept()
    {
        var snaps = Daily(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 10);
        snaps[2] = snaps[2] with { Pinned = true };
        var plan = Retention.Select(snaps, P(last: 1), Now);
        Assert.Equal(["2026-12-03 12:00", "2026-12-10 12:00"], Kept(plan));
        Assert.Contains(Retention.ReasonPinned, plan.Items.Single(i => i.Snapshot.Pinned).Reasons);
    }

    [Fact]
    public void KeepAllAndEmpty()
    {
        var snaps = Daily(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 5);
        Assert.Equal(5, Retention.Select(snaps, P(), Now).Keep.Count());
        Assert.Empty(Retention.Select([], P(last: 1), Now).Items);
    }

    [Fact]
    public void FutureSnapshotsAreKeptWithoutTakingSlots()
    {
        var snaps = Daily(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 5);
        snaps.Add(Snap(Now.AddDays(30)));
        var plan = Retention.Select(snaps, P(last: 1), Now);
        Assert.Equal(["2026-12-05 12:00", "2027-01-13 12:00"], Kept(plan));
        Assert.Contains(plan.Items, i => i.Reasons.Contains(Retention.ReasonFuture));
        Assert.Contains(Retention.ReasonNewest, plan.Items.Single(i => i.Snapshot.Created.Day == 5).Reasons);
    }

    [Fact]
    public void TimeZoneIsExplicitNotMachineDependent()
    {
        // 23:30 UTC und 00:30 UTC am Folgetag: in UTC zwei Tage, in UTC+2 derselbe Tag
        var a = Snap(new DateTime(2026, 12, 9, 23, 30, 0, DateTimeKind.Utc), id: "20261209-233000-000a");
        var b = Snap(new DateTime(2026, 12, 10, 0, 30, 0, DateTimeKind.Utc), id: "20261210-003000-000b");
        var c = Snap(new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc), id: "20261208-120000-000c");
        var snaps = new List<SnapshotInfo> { a, b, c };
        var plus2 = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");
        static string[] Ids(RetentionPlan p) => p.Keep.Select(s => s.Id).Order().ToArray();

        Assert.Equal([a.Id, b.Id], Ids(Retention.Select(snaps, P(daily: 2), Now, TimeZoneInfo.Utc)));
        Assert.Equal([c.Id, b.Id], Ids(Retention.Select(snaps, P(daily: 2), Now, plus2)));
        Assert.Equal([a.Id, b.Id], Ids(Retention.Select(snaps, P(daily: 2), Now)));

        // Zeitangaben als lokale Zeit oder ohne Art (gilt als UTC) ergeben dasselbe
        var asLocal = snaps.Select(s => s with { Created = s.Created.ToLocalTime() }).ToList();
        var unspecified = snaps.Select(s => s with { Created = DateTime.SpecifyKind(s.Created, DateTimeKind.Unspecified) }).ToList();
        Assert.Equal([c.Id, b.Id], Ids(Retention.Select(asLocal, P(daily: 2), Now, plus2)));
        Assert.Equal([c.Id, b.Id], Ids(Retention.Select(unspecified, P(daily: 2), Now, plus2)));
    }

    [Fact]
    public void EqualTimesAreOrderedById()
    {
        var t = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var snaps = new List<SnapshotInfo> { Snap(t, id: "20261210-120000-0001"), Snap(t, id: "20261210-120000-0002") };
        var plan = Retention.Select(snaps, P(last: 1), Now);
        Assert.Equal("20261210-120000-0002", plan.Keep.Single().Id);
    }
    [Fact]
    public async Task ApplyRetentionDeletesOnlyUnkeptAndRespectsPins()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var ids = new List<string>();
        for (int i = 0; i < 5; i++)
            ids.Add(await Kit.BackupAsync(repo, Kit.MixedBlocks(3, i), created: new DateTime(2026, 12, 1 + i, 12, 0, 0, DateTimeKind.Utc)));
        repo.SetPinned(ids[0], true);

        var dry = await repo.ApplyRetentionAsync(P(last: 2), dryRun: true, zone: TimeZoneInfo.Utc);
        Assert.Equal(2, dry.Plan.Remove.Count());
        Assert.Empty(dry.Deleted);
        Assert.Equal(5, repo.ListSnapshots().Count);

        var res = await repo.ApplyRetentionAsync(P(last: 2), zone: TimeZoneInfo.Utc);
        Assert.Equal(new[] { ids[1], ids[2] }, res.Deleted.Order());
        Assert.Equal(new[] { ids[0], ids[3], ids[4] }, repo.ListSnapshots().Select(s => s.Id));

        var pr = await repo.PruneAsync();
        Assert.True(pr.ChunksRemoved > 0);
        foreach (var (id, i) in new[] { (ids[0], 0), (ids[3], 3), (ids[4], 4) })
            await Kit.AssertRestoresAsync(repo, id, Kit.MixedBlocks(3, i));
    }

    [Fact]
    public async Task RetentionNeverRemovesSnapshotsOfAnotherPc()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var mine = new List<string>();
        var other = new List<string>();
        var day0 = DateTime.UtcNow.Date.AddDays(-10); // der andere PC sichert noch (Stände jünger als 90 Tage)
        for (int i = 0; i < 3; i++)
        {
            mine.Add(await Kit.BackupAsync(repo, Kit.MixedBlocks(2, i), created: day0.AddDays(i).AddHours(10)));
            other.Add(await Kit.BackupAsync(repo, Kit.MixedBlocks(2, 10 + i), created: day0.AddDays(i).AddHours(12), machine: "ANDERER-PC"));
        }
        // ein Stand je Tag: gemischt behielte jeder Tag nur den späteren (den des anderen PCs)
        var res = await repo.ApplyRetentionAsync(P(daily: 1), zone: TimeZoneInfo.Utc);
        Assert.Equal(new[] { mine[0], mine[1] }, res.Deleted.Order());
        Assert.Equal(other.Append(mine[2]).Order(), repo.ListSnapshots().Select(s => s.Id).Order());
    }

    [Fact]
    public async Task RetentionThinsSnapshotsOfAbandonedPcName()
    {
        // nach Neuinstallation/Umbenennen sichert der alte PC-Name nie mehr: seine Stände werden für sich ausgedünnt
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var day0 = DateTime.UtcNow.Date;
        var old = new List<string>();
        for (int i = 0; i < 3; i++)
            old.Add(await Kit.BackupAsync(repo, Kit.MixedBlocks(2, 10 + i), created: day0.AddDays(-200 + i), machine: "ALTER-PC"));
        var mine = await Kit.BackupAsync(repo, Kit.MixedBlocks(2, 1), created: day0.AddDays(-1));
        var res = await repo.ApplyRetentionAsync(P(last: 2), zone: TimeZoneInfo.Utc);
        Assert.Equal(new[] { old[0] }, res.Deleted);
        Assert.Equal(new[] { old[1], old[2], mine }.Order(), repo.ListSnapshots().Select(s => s.Id).Order());
    }

    [Fact]
    public async Task RetentionKeepsSnapshotsOfRarelyBackingUpPc()
    {
        // ein zweiter PC sichert selten (letzter Stand über 90 Tage alt), war aber gleichzeitig mit diesem PC aktiv: nie ausdünnen
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var day0 = DateTime.UtcNow.Date;
        var mine = new List<string>();
        foreach (int d in new[] { -150, -60, -2, -1 })
            mine.Add(await Kit.BackupAsync(repo, Kit.MixedBlocks(2, 150 + d), created: day0.AddDays(d).AddHours(10)));
        var other = new List<string>();
        foreach (int d in new[] { -120, -100, -91 })
            other.Add(await Kit.BackupAsync(repo, Kit.MixedBlocks(2, 300 + d), created: day0.AddDays(d).AddHours(12), machine: "LAPTOP"));
        var res = await repo.ApplyRetentionAsync(P(last: 1), zone: TimeZoneInfo.Utc);
        Assert.Equal(mine.Take(3).Order(), res.Deleted.Order());
        Assert.Equal(other.Append(mine[3]).Order(), repo.ListSnapshots().Select(s => s.Id).Order());
    }
}

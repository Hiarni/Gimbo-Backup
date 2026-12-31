using System.Text.RegularExpressions;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Repo;

public class SafetyTests
{
    private static List<byte[]> Distinct(int count, int seed, int size = 20_000) =>
        Enumerable.Range(0, count).Select(i => Kit.RandomBytes(size, seed * 1000 + i)).ToList();

    /// <summary>Fortschritt ohne Umweg über einen Synchronisationskontext (läuft im Thread des Aufrufers).</summary>
    private sealed class SyncProgress(Action<RunProgress> action) : IProgress<RunProgress>
    {
        public void Report(RunProgress value) => action(value);
    }

    private static HashSet<string> Names(IEnumerable<string> files) => files.Select(f => Path.GetFileName(f)!).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string UnfinishedDir(string folder) => Path.Combine(folder, "unfinished");

    [Fact]
    public async Task DamagedChunkIdInManifestOnlyHidesThatSnapshot()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var oldBlocks = Distinct(6, 1);
        var newBlocks = Distinct(6, 2);
        var a = await Kit.BackupAsync(repo, oldBlocks, created: DateTime.UtcNow.AddDays(-2));
        var b = await Kit.BackupAsync(repo, newBlocks);

        // ein Hex-Zeichen einer Block-Id im Stand a verfälschen (Bitfehler)
        string path = Path.Combine(tmp.Path, "snapshots", a + ".json");
        string json = File.ReadAllText(path);
        var match = Regex.Match(json, "\"Id\":\\s*\"([0-9a-f]{32})\"");
        Assert.True(match.Success);
        int at = match.Groups[1].Index + 7;
        json = json[..at] + "g" + json[(at + 1)..];
        File.WriteAllText(path, json);

        using var fresh = Kit.Open(tmp.Path);
        var list = fresh.ListSnapshots();
        Assert.Equal([b], list.Select(s => s.Id));
        Assert.Equal([a], fresh.DamagedSnapshots);
        Assert.Throws<RepoCorruptException>(() => fresh.LoadSnapshot(a));
        await Kit.AssertRestoresAsync(fresh, b, newBlocks);

        var v = await fresh.VerifyAsync();
        Assert.Contains(a, v.AffectedSnapshots);
        Assert.DoesNotContain(b, v.AffectedSnapshots);

        var keepOne = new RetentionPolicy { KeepLast = 1, KeepDaily = 0, KeepWeekly = 0, KeepMonthly = 0, KeepYearly = 0 };
        var ret = await fresh.ApplyRetentionAsync(keepOne);
        Assert.Empty(ret.Deleted);
        Assert.True(File.Exists(path), "beschädigter Stand wird nie automatisch gelöscht");

        // Aufräumen bricht sauber ab (keine FormatException), ohne etwas zu löschen
        int packs = Kit.PackFiles(tmp.Path).Length;
        var ex = await Assert.ThrowsAsync<RepoException>(() => fresh.PruneAsync());
        Assert.Contains(a, ex.Message);
        Assert.Equal(packs, Kit.PackFiles(tmp.Path).Length);
    }

    [Fact]
    public async Task UnreadableUnfinishedMarkerKeepsThePacksOfTheAbortedRun()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        await Kit.BackupAsync(repo, Distinct(4, 7));
        using (var w = repo.BeginWrite())
        {
            foreach (var x in Distinct(6, 8, size: 70_000)) await w.PutAsync(x);
            w.Abort();
        }
        string marker = Assert.Single(Directory.GetFiles(UnfinishedDir(tmp.Path), "*.run"));
        var before = Names(Kit.PackFiles(tmp.Path));
        using (new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var pr = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
            Assert.Equal(0, pr.PacksDeleted);
        }
        Assert.Equal(before, Names(Kit.PackFiles(tmp.Path)));
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public async Task PacksOfAbortedRunSurvivePruneUntilNextSuccessfulBackup()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var first = await Kit.BackupAsync(repo, Distinct(4, 7));
        var blocks = Distinct(10, 8, size: 70_000); // jeder Block füllt ein Pack

        // Lauf scheitert: Abort schreibt den Index für die fertigen Packs
        using (var w = repo.BeginWrite())
        {
            foreach (var x in blocks) await w.PutAsync(x);
            w.Abort();
        }
        Assert.Single(Directory.GetFiles(UnfinishedDir(tmp.Path), "*.run"));
        var packsAfterAbort = Names(Kit.PackFiles(tmp.Path));

        // gleich danach aufgeräumt (wie nach einem gescheiterten Lauf): die Packs bleiben für den nächsten Versuch
        var pr = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.True(pr.PacksKeptForRetry >= blocks.Count, "behalten: " + pr.PacksKeptForRetry);
        Assert.Equal(0, pr.PacksDeleted);
        Assert.Equal(packsAfterAbort, Names(Kit.PackFiles(tmp.Path)));

        // zweiter Versuch entdoppelt gegen das schon Geschriebene und gelingt
        string id;
        using (var w = repo.BeginWrite())
        {
            var refs = new List<BlockRef>();
            for (int i = 0; i < blocks.Count; i++)
            {
                var r = await w.PutAsync(blocks[i]);
                refs.Add(new BlockRef(i, r.Id, r.Length));
            }
            Assert.Equal(blocks.Count, w.DedupChunks);
            var list = await w.PutBlockListAsync(refs);
            id = w.Commit(Kit.Manifest(list, blocks.Count, blocks.Sum(b => (long)b.Length)));
        }
        Assert.Empty(Directory.GetFiles(UnfinishedDir(tmp.Path), "*.run"));
        var after = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.Equal(0, after.PacksKeptForRetry);
        await Kit.AssertRestoresAsync(repo, id, blocks);
        await Kit.AssertRestoresAsync(repo, first, Distinct(4, 7));
        Assert.True((await repo.VerifyAsync(VerifyLevel.Full)).Ok);
    }

    [Fact]
    public async Task SuccessfulRunKeepsTheUnfinishedMarkerOfAnotherPc()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        await Kit.BackupAsync(repo, Distinct(2, 11));
        var dir = Directory.CreateDirectory(UnfinishedDir(tmp.Path)).FullName;
        string foreign = Path.Combine(dir, "ANDERER-PC~" + new string('a', 32) + ".run");
        File.WriteAllText(foreign, "pack\n");
        await Kit.BackupAsync(repo, Distinct(2, 12));
        Assert.True(File.Exists(foreign), "der andere PC soll seinen abgebrochenen Lauf noch fortsetzen können");
    }

    [Fact]
    public async Task PacksOfAbortedRunExpireAndCrashedRunIsProtectedToo()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        repo.IndexEveryPacks = 1;
        await Kit.BackupAsync(repo, Distinct(4, 9));
        int packsBefore = Kit.PackFiles(tmp.Path).Length;

        // Absturz mitten im Lauf: die schon indizierten Packs sind gemerkt
        var w = repo.BeginWrite();
        foreach (var x in Distinct(6, 10, size: 70_000)) await w.PutAsync(x);
        w.SimulateCrash();
        Assert.NotEmpty(Directory.GetFiles(UnfinishedDir(tmp.Path), "*.run"));
        using (var again = Kit.Open(tmp.Path))
        {
            var pr = await again.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.FromHours(1) });
            Assert.True(pr.PacksKeptForRetry > 0);
            Assert.Equal(0, pr.PacksDeleted);

            // nach Ablauf der Frist gibt das Aufräumen den Platz frei und entfernt die Merkdatei
            var expired = await again.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, KeepUnfinishedFor = TimeSpan.Zero });
            Assert.True(expired.PacksDeleted + expired.OrphanPacksDeleted > 0);
            Assert.Equal(packsBefore, Kit.PackFiles(tmp.Path).Length);
            Assert.Empty(Directory.GetFiles(UnfinishedDir(tmp.Path), "*.run"));
        }
    }

    private static List<(ChunkId Id, ChunkLocation Loc)> EntriesOf(Repository repo, string pack)
    {
        var list = new List<(ChunkId, ChunkLocation)>();
        repo.Index.ForEach((id, loc, canonical) =>
        {
            if (canonical && repo.Index.GetPack(loc.Pack).Name == pack) list.Add((id, loc));
        });
        list.Sort((x, y) => x.Item2.Offset.CompareTo(y.Item2.Offset));
        return list;
    }

    private static string BiggestPack(Repository repo) =>
        repo.Index.GetPacks().OrderByDescending(p => EntriesOf(repo, p.Name).Count).First().Name;

    [Fact]
    public async Task RebuildNeverTakesDamagedEntryBackFromOldIndex()
    {
        using var tmp = new TempDir();
        var blocks = Distinct(30, 11);
        string pack, id;
        long total;
        ChunkId damaged;
        using (var repo = Kit.Create(tmp.Path, packSize: 256 * 1024))
        {
            id = await Kit.BackupAsync(repo, blocks, parallel: 1);
            Assert.True((await repo.VerifyAsync(VerifyLevel.Full)).Ok); // verified.json kennt nun alle Packs
            total = repo.Index.UniqueCount;
            pack = BiggestPack(repo);
            var entries = EntriesOf(repo, pack);
            (damaged, var loc) = entries[2];
            // Nutzdaten des Eintrags verfälschen (Kopf bleibt gültig); die alte Indexdatei bleibt lesbar
            string path = RepoFormat.PackPath(tmp.Path, pack);
            var bytes = File.ReadAllBytes(path);
            bytes[loc.Offset + RepoFormat.EntryHeaderSize + 100] ^= 0x5A;
            File.WriteAllBytes(path, bytes);
        }
        Assert.Contains(pack, File.ReadAllText(Path.Combine(tmp.Path, "verified.json")));

        using var again = Kit.Open(tmp.Path);
        var res = await again.RebuildIndexAsync();
        Assert.Equal(total - 1, res.ChunksIndexed);
        Assert.False(again.Index.Contains(damaged), "beschädigter Eintrag darf nicht aus dem alten Index zurückkommen");
        Assert.DoesNotContain(pack, File.ReadAllText(Path.Combine(tmp.Path, "verified.json")));

        // neue Sicherung speichert den Block neu, statt gegen den beschädigten zu entdoppeln
        var second = await Kit.BackupAsync(again, blocks, parallel: 1);
        await Kit.AssertRestoresAsync(again, second, blocks);
        var v = await again.VerifyAsync(VerifyLevel.Full, onlySnapshotId: second);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebuildWithDamagedPackHeaderTakesOnlyVerifiedEntriesFromOldIndex(bool encrypted)
    {
        using var tmp = new TempDir();
        string? pw = encrypted ? Kit.Password : null;
        var blocks = Distinct(30, 12);
        string pack;
        long total;
        ChunkId damaged;
        using (var repo = Kit.Create(tmp.Path, pw, packSize: 256 * 1024))
        {
            await Kit.BackupAsync(repo, blocks, parallel: 1);
            total = repo.Index.UniqueCount;
            pack = BiggestPack(repo);
            (damaged, var loc) = EntriesOf(repo, pack)[3];
            string path = RepoFormat.PackPath(tmp.Path, pack);
            var bytes = File.ReadAllBytes(path);
            bytes[0] ^= 0xFF; // Pack-Kopf unlesbar
            bytes[loc.Offset + RepoFormat.EntryHeaderSize + 50] ^= 0x5A; // und ein Eintrag beschädigt
            File.WriteAllBytes(path, bytes);
        }
        using var again = Kit.Open(tmp.Path, pw);
        var res = await again.RebuildIndexAsync();
        // alle anderen Einträge kommen geprüft aus dem alten Index, der beschädigte nicht
        Assert.Equal(total - 1, res.ChunksIndexed);
        Assert.False(again.Index.Contains(damaged));
        Assert.Contains(again.Index.GetPacks(), p => p.Name == pack);
    }

    [Fact]
    public async Task DamagedIndexAndDamagedPackEntryDoNotBlockPruneForever()
    {
        using var tmp = new TempDir();
        string old, id;
        using (var repo = Kit.Create(tmp.Path, packSize: 64 * 1024))
        {
            old = await Kit.BackupAsync(repo, Distinct(10, 30));
            var before = Names(Kit.PackFiles(tmp.Path)).ToHashSet();
            id = await Kit.BackupAsync(repo, Distinct(10, 31));
            await repo.DeleteSnapshotsAsync([old]);
            // ein noch gebrauchter Eintrag ist beschädigt
            var pack = repo.Index.GetPacks().First(p => !before.Any(n => n!.Contains(p.Name))).Name;
            string path = RepoFormat.PackPath(tmp.Path, pack);
            var bytes = File.ReadAllBytes(path);
            bytes[EntriesOf(repo, pack)[0].Loc.Offset + RepoFormat.EntryHeaderSize + 20] ^= 0x5A;
            File.WriteAllBytes(path, bytes);
        }
        var idx = Kit.IndexFiles(tmp.Path)[0];
        var index = File.ReadAllBytes(idx);
        index[index.Length / 2] ^= 0xFF;
        File.WriteAllBytes(idx, index);

        using var again = Kit.Open(tmp.Path);
        var pr = await again.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.NotNull(pr.IndexRebuild);
        Assert.True(pr.PacksDeleted > 0, "der gelöschte Stand gibt Platz frei");
        Assert.False(File.Exists(idx), "alles gelesen: die unlesbare Indexdatei wird nicht mehr gebraucht");
        Assert.Empty(again.IndexProblems);
        // und danach wieder ganz normal, ohne erneuten Neuaufbau
        Assert.Null((await again.PruneAsync(new PruneOptions { RebuildDamagedIndex = true })).IndexRebuild);
    }

    [Fact]
    public async Task CancelledIndexRebuildIsNotCountedAsTried()
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(25, 13);
        var oldBlocks = Kit.MixedBlocks(25, 14);
        string id, old;
        using (var repo = Kit.Create(tmp.Path, packSize: 64 * 1024))
        {
            old = await Kit.BackupAsync(repo, oldBlocks);
            id = await Kit.BackupAsync(repo, blocks);
            await repo.DeleteSnapshotsAsync([old]);
        }
        void DamageIndex()
        {
            var idx = Kit.IndexFiles(tmp.Path);
            var bytes = File.ReadAllBytes(idx[0]);
            bytes[bytes.Length / 2] ^= 0xFF;
            File.WriteAllBytes(idx[0], bytes);
        }
        DamageIndex();
        foreach (var f in Kit.PackFiles(tmp.Path)) Kit.Age(f, TimeSpan.FromDays(1));

        using var repo2 = Kit.Open(tmp.Path);
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p.Current is "Index neu aufbauen" or "Rebuilding index") cts.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repo2.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true }, progress, cts.Token));
        Assert.Null(repo2.LastAutoRebuild);
        var pr = await repo2.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.NotNull(pr.IndexRebuild);
    }

    [Fact]
    public async Task PruneRebuildsDamagedIndexWhenAllowedAndNotTooOften()
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(25, 13);
        var oldBlocks = Kit.MixedBlocks(25, 14);
        string id, old;
        using (var repo = Kit.Create(tmp.Path, packSize: 64 * 1024))
        {
            old = await Kit.BackupAsync(repo, oldBlocks);
            id = await Kit.BackupAsync(repo, blocks);
            await repo.DeleteSnapshotsAsync([old]);
        }
        void DamageIndex()
        {
            var idx = Kit.IndexFiles(tmp.Path);
            var bytes = File.ReadAllBytes(idx[0]);
            bytes[bytes.Length / 2] ^= 0xFF;
            File.WriteAllBytes(idx[0], bytes);
        }
        DamageIndex();
        foreach (var f in Kit.PackFiles(tmp.Path)) Kit.Age(f, TimeSpan.FromDays(1));

        using var repo2 = Kit.Open(tmp.Path);
        // ohne Erlaubnis: nichts löschen, und keine Aufforderung zu einer Aktion, die es nicht gibt
        var ex = await Assert.ThrowsAsync<RepoIndexDamagedException>(() => repo2.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero }));
        Assert.DoesNotContain("Bitte zuerst", ex.Message);
        Assert.DoesNotContain("Please rebuild", ex.Message);

        var pr = await repo2.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.NotNull(pr.IndexRebuild);
        Assert.True(pr.PacksDeleted + pr.PacksRepacked > 0, "nach dem Neuaufbau wird aufgeräumt");
        Assert.Empty(repo2.IndexProblems);
        Assert.NotNull(repo2.LastAutoRebuild);
        await Kit.AssertRestoresAsync(repo2, id, blocks);
        Assert.True((await repo2.VerifyAsync(VerifyLevel.Full)).Ok);

        // gleich wieder beschädigt: nicht erneut die ganze Sicherung lesen, sondern klar melden
        DamageIndex();
        var again = await Assert.ThrowsAsync<RepoIndexDamagedException>(() =>
            repo2.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true }));
        Assert.NotEmpty(again.Message);
        await Kit.AssertRestoresAsync(repo2, id, blocks);
    }

    [Fact]
    public async Task PruneRebuildsWhenIndexFileIsMissing()
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(20, 15);
        string id;
        using (var repo = Kit.Create(tmp.Path, packSize: 64 * 1024))
            id = await Kit.BackupAsync(repo, blocks);
        foreach (var f in Kit.IndexFiles(tmp.Path)) File.Delete(f);
        int packs = Kit.PackFiles(tmp.Path).Length;

        using var repo2 = Kit.Open(tmp.Path);
        await Assert.ThrowsAsync<RepoIndexDamagedException>(() => repo2.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero }));
        Assert.Equal(packs, Kit.PackFiles(tmp.Path).Length);
        var pr = await repo2.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.NotNull(pr.IndexRebuild);
        Assert.Equal(packs, Kit.PackFiles(tmp.Path).Length);
        await Kit.AssertRestoresAsync(repo2, id, blocks);
    }

    [Theory]
    [InlineData("Leere Packs löschen", "Deleting empty packs")]
    [InlineData("Reste entfernen", "Removing leftovers")]
    public async Task PruneStopsWhenLockIsLost(string de, string en)
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var a = await Kit.BackupAsync(repo, Distinct(10, 16));
        var bBlocks = Distinct(10, 17);
        var b = await Kit.BackupAsync(repo, bBlocks);
        await repo.DeleteSnapshotsAsync([a]);
        var packs = Names(Kit.PackFiles(tmp.Path));
        var indexFiles = Names(Kit.IndexFiles(tmp.Path));

        var progress = new SyncProgress(p =>
        {
            if (p.Current == de || p.Current == en) repo.MaintenanceLock?.SimulateLoss();
        });
        await Assert.ThrowsAnyAsync<RepoException>(() => repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero }, progress));
        Assert.Equal(packs, Names(Kit.PackFiles(tmp.Path)));
        Assert.Equal(indexFiles, Names(Kit.IndexFiles(tmp.Path)));
        await Kit.AssertRestoresAsync(repo, b, bBlocks);
    }

    [Fact]
    public async Task RebuildStopsWhenLockIsLost()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var blocks = Distinct(10, 18);
        var id = await Kit.BackupAsync(repo, blocks);
        var indexFiles = Names(Kit.IndexFiles(tmp.Path));
        var progress = new SyncProgress(_ => repo.MaintenanceLock?.SimulateLoss());
        await Assert.ThrowsAnyAsync<RepoException>(() => repo.RebuildIndexAsync(progress));
        Assert.Equal(indexFiles, Names(Kit.IndexFiles(tmp.Path)));
        await Kit.AssertRestoresAsync(repo, id, blocks);
    }

    [Fact]
    public async Task ConcurrentCreateLeavesExactlyOneConfiguration()
    {
        for (int round = 0; round < 5; round++)
        {
            using var tmp = new TempDir();
            string folder = tmp.Sub("speicher");
            const int n = 6;
            using var barrier = new Barrier(n);
            var tasks = Enumerable.Range(0, n).Select(i => Task.Run(() =>
            {
                barrier.SignalAndWait();
                try
                {
                    return Kit.Create(folder);
                }
                catch (RepoException)
                {
                    return null;
                }
            })).ToArray();
            var created = (await Task.WhenAll(tasks)).Where(r => r != null).ToList();
            Assert.Single(created);
            using var winner = created[0]!;
            var blocks = Distinct(4, 19);
            var id = await Kit.BackupAsync(winner, blocks);
            // Seed und Id des Gewinners gelten (sonst wären seine Daten unlesbar)
            using var opened = Kit.Open(folder);
            Assert.Equal(winner.RepoId, opened.RepoId);
            await Kit.AssertRestoresAsync(opened, id, blocks);
        }
    }

    [Fact]
    public async Task PostponedPruneIsRememberedUntilDone()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var a = await Kit.BackupAsync(repo, Distinct(10, 20));
        var b = await Kit.BackupAsync(repo, Distinct(10, 21));
        await repo.DeleteSnapshotsAsync([a]);
        Assert.False(repo.PrunePending);
        using (var other = Kit.Open(tmp.Path))
        using (other.OpenReader())
        {
            var pr = await repo.PruneAsync();
            Assert.True(pr.SkippedForReaders);
            Assert.True(repo.PrunePending);
        }
        using (var later = Kit.Open(tmp.Path))
            Assert.True(later.PrunePending, "auch ein anderer Vorgang sieht, dass aufzuräumen ist");
        var done = await repo.PruneAsync();
        Assert.False(done.SkippedForReaders);
        Assert.True(done.PacksDeleted > 0);
        Assert.False(repo.PrunePending);
        await Kit.AssertRestoresAsync(repo, b, Distinct(10, 21));
    }

    [Fact]
    public async Task ReaderStartingDuringPruneKeepsPacks()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var oldBlocks = Distinct(10, 22);
        var a = await Kit.BackupAsync(repo, oldBlocks);
        await Kit.BackupAsync(repo, Distinct(10, 23));
        using var other = Kit.Open(tmp.Path);
        var manifestA = other.LoadSnapshot(a); // vorher geladen (ältere Version ohne Lesemarke vor dem Laden)
        await repo.DeleteSnapshotsAsync([a]);
        var packs = Names(Kit.PackFiles(tmp.Path));
        var indexFiles = Names(Kit.IndexFiles(tmp.Path));

        ChunkReader? reader = null;
        var progress = new SyncProgress(p =>
        {
            // der Leser beginnt erst nach der ersten Prüfung, direkt vor dem Löschen
            if (p.Current is "Leere Packs löschen" or "Deleting empty packs") reader ??= other.OpenReader();
        });
        var pr = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero }, progress);
        Assert.NotNull(reader);
        Assert.True(pr.SkippedForReaders);
        Assert.Equal(0, pr.PacksDeleted + pr.PacksRepacked);
        Assert.Equal(packs, Names(Kit.PackFiles(tmp.Path)));
        Assert.Equal(indexFiles, Names(Kit.IndexFiles(tmp.Path)));
        Assert.True(repo.PrunePending);

        var blocks = await reader!.ReadBlockListAsync(manifestA.Disks[0].Partitions[0].BlockList);
        foreach (var bl in blocks)
        {
            var buf = new byte[bl.Length];
            await reader.ReadAsync(new ChunkRef(bl.Id, bl.Length), buf);
            Assert.True(oldBlocks[(int)bl.Index].AsSpan().SequenceEqual(buf));
        }
        reader.Dispose();
    }

    [Fact]
    public async Task VerifyRetriesOnceWhenConcurrentPruneRewroteIndex()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 128 * 1024);
        var shared = Enumerable.Range(0, 4).Select(i => Kit.RandomBytes(10_000, i)).ToList();
        var big = shared.Concat(Enumerable.Range(0, 40).Select(i => Kit.RandomBytes(10_000, 100 + i))).ToList();
        var a = await Kit.BackupAsync(repo, big.OrderBy(x => x[0]).ToList(), parallel: 1);
        var b = await Kit.BackupAsync(repo, shared);
        await repo.DeleteSnapshotsAsync([a]);
        // Lesemarken nicht möglich (z. B. ältere Version auf einem anderen PC räumt auf): Aufräumen läuft mitten in die Prüfung
        File.WriteAllText(Path.Combine(tmp.Path, "locks"), "kein Ordner");

        using var other = Kit.Open(tmp.Path);
        PruneResult? pr = null;
        var progress = new SyncProgress(p =>
        {
            if (pr == null && p.Phase == RunPhase.Verify) pr = other.PruneAsync().GetAwaiter().GetResult();
        });
        var v = await repo.VerifyAsync(VerifyLevel.Full, progress);
        Assert.NotNull(pr);
        Assert.True(pr!.PacksRepacked + pr.PacksDeleted > 0, "das Aufräumen hat Packs verändert");
        Assert.True(v.Ok, string.Join("\n", v.Problems));
        await Kit.AssertRestoresAsync(repo, b, shared);
    }

    [Fact]
    public async Task AllParallelReadersFollowARepackedPack()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 128 * 1024);
        var shared = Enumerable.Range(0, 4).Select(i => Kit.RandomBytes(10_000, i)).ToList();
        var big = shared.Concat(Enumerable.Range(0, 40).Select(i => Kit.RandomBytes(10_000, 100 + i))).ToList();
        var a = await Kit.BackupAsync(repo, big, parallel: 1);
        await Kit.BackupAsync(repo, shared);
        await repo.DeleteSnapshotsAsync([a]);
        // Lesemarke nicht möglich (Zugang nur zum Lesen): der andere PC packt um, während dieser liest
        File.WriteAllText(Path.Combine(tmp.Path, "locks"), "kein Ordner");
        using var reading = Kit.Open(tmp.Path);
        using var reader = reading.OpenReader();
        var ids = shared.Select(b => new ChunkRef(reading.Codec.Hash(b), b.Length)).ToList();
        Assert.True(reading.Index.TryGet(ids[0].Id, out _)); // alter Index ist geladen
        using (var other = Kit.Open(tmp.Path))
        {
            var pr = await other.PruneAsync();
            Assert.True(pr.PacksRepacked + pr.PacksDeleted > 0);
        }
        using var start = new Barrier(16);
        var reads = Enumerable.Range(0, 16).Select(i => Task.Factory.StartNew(() =>
        {
            var dest = new byte[10_000];
            start.SignalAndWait();
            reader.ReadAsync(ids[i % 4], dest).AsTask().GetAwaiter().GetResult();
            Assert.Equal(shared[i % 4], dest);
        }, TaskCreationOptions.LongRunning)).ToArray();
        await Task.WhenAll(reads);
    }

    [Fact]
    public void CancelAfterTheSnapshotCountsAsBackedUp()
    {
        Assert.True((RunResult.Cancelled() with { SnapshotId = "20261231-200000" }).BackedUp);
        Assert.False(RunResult.Cancelled().BackedUp);
        Assert.False((RunResult.Failed("x") with { SnapshotId = "20261231-200000" }).BackedUp);
        Assert.True(new RunResult(RunOutcome.Warning, "").BackedUp);
    }

    [Fact]
    public async Task RestoreReadsBlockWrongOnlyOnceAgain()
    {
        // wackelige NAS-Verbindung beim Wiederherstellen: ein Block kommt einmal falsch, beim zweiten (ungepufferten) Lesen richtig
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(10, 63);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(a[2]), out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        long at = loc.Offset + RepoFormat.EntryHeaderSize + 50;
        void Flip()
        {
            // nur dieses Byte, an Ort und Stelle: parallel gelesene andere Blöcke desselben Packs sehen nie eine gekürzte Datei
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            fs.Position = at;
            int x = fs.ReadByte();
            fs.Position = at;
            fs.WriteByte((byte)(x ^ 0x5A));
            fs.Flush(true);
        }
        int rereads = 0;
        repo.BeforeReread = () => { if (Interlocked.Increment(ref rereads) == 1) Flip(); };
        Flip();
        await Kit.AssertRestoresAsync(repo, idA, a);
        Assert.True(rereads >= 1);
    }

    [Fact]
    public async Task EntryHeaderReadWrongOnlyOnceStaysInIndex()
    {
        // wackelige Verbindung beim Neuaufbau: der Eintragskopf kommt einmal falsch, beim zweiten Lesen richtig
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(10, 62);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        var id = repo.Codec.Hash(a[3]);
        Assert.True(repo.Index.TryGet(id, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var good = File.ReadAllBytes(path);
        var bad = (byte[])good.Clone();
        bad[loc.Offset + 4] ^= 0x5A;
        int rereads = 0;
        repo.BeforeReread = () => { rereads++; File.WriteAllBytes(path, good); };
        File.WriteAllBytes(path, bad);
        var rb = await repo.RebuildIndexAsync();
        Assert.True(rb.Complete);
        Assert.True(repo.Index.Contains(id));
        Assert.Equal(1, rereads);
        await Kit.AssertRestoresAsync(repo, idA, a);
    }

    [Fact]
    public async Task VerifyReportsPackThatCannotBeOpenedAndGoesOn()
    {
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(40, 66);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        await Kit.BackupAsync(repo, a, parallel: 1);
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(a[2]), out var loc));
        string name = repo.Index.GetPack(loc.Pack).Name;
        using (new FileStream(RepoFormat.PackPath(tmp.Path, name), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var v = await repo.VerifyAsync(VerifyLevel.Full);
            Assert.NotEmpty(v.Problems);
            Assert.All(v.Problems.Where(p => p.Pack != null), p => Assert.Equal(name, p.Pack));
            Assert.Contains(v.Problems, p => p.Pack == name);
            // gesperrt ist kein nachgewiesener Schaden: der Index bleibt vollständig
            Assert.Empty(v.Corrupt);
        }
        var again = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.True(again.Ok, string.Join("\n", again.Problems));
    }

    [Fact]
    public async Task VerifyDoesNotReportMissingPacksWhenTheTargetIsGone()
    {
        // NAS fällt mitten in der Prüfung weg: abbrechen, nicht jedes heile Pack als fehlend melden
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(6, 71);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        await Kit.BackupAsync(repo, blocks, parallel: 1);
        var files = Directory.GetFiles(Path.Combine(tmp.Path, RepoFormat.PacksDir), "*", SearchOption.AllDirectories)
            .Concat(new[] { RepoFormat.ConfigFile, RepoFormat.ConfigBackupFile }.Select(f => Path.Combine(tmp.Path, f)).Where(File.Exists)).ToList();
        bool away = false;
        repo.BeforePackCheck = () =>
        {
            foreach (var f in files) File.Move(f, f + ".weg");
            away = true;
        };
        var ex = await Assert.ThrowsAnyAsync<IOException>(() => repo.VerifyAsync(VerifyLevel.Quick));
        Assert.True(away, ex.Message);
        repo.BeforePackCheck = null;
        foreach (var f in files) File.Move(f + ".weg", f);
        Assert.True((await repo.VerifyAsync(VerifyLevel.Full)).Ok);
    }

    [Fact]
    public async Task ReadErrorIsReportedEvenIfTheFileIsGoneAfterwards()
    {
        // Platte beim Lesen abgezogen: gemeldet wird der Lesefehler, nicht „Pack fehlt“
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(4, 68);
        using var repo = Kit.Create(tmp.Path, packSize: 1024 * 1024);
        await Kit.BackupAsync(repo, a, parallel: 1);
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(a[2]), out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var block = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        using var reader = repo.OpenReader();
        repo.BeforeReread = () => { block.Dispose(); File.Delete(path); };
        var ex = await Assert.ThrowsAsync<RepoCorruptException>(async () => await reader.ReadAsync(new ChunkRef(repo.Codec.Hash(a[2]), a[2].Length), new byte[a[2].Length]));
        Assert.Matches("Lesefehler|Read error", ex.Message);
    }

    [Fact]
    public async Task ReadErrorOnlyOnceDoesNotStopTheRestore()
    {
        // kurzer Aussetzer: das erste Lesen scheitert ganz, beim zweiten ist die Datei wieder da
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(10, 67);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(a[2]), out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var block = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        int rereads = 0;
        // mehrere Leser scheitern zugleich: jeder wartet, bis die Datei wirklich zu ist
        repo.BeforeReread = () => { Interlocked.Increment(ref rereads); lock (block) block.Dispose(); };
        try
        {
            await Kit.AssertRestoresAsync(repo, idA, a);
        }
        finally
        {
            block.Dispose();
        }
        Assert.True(rereads >= 1);
    }

    [Fact]
    public async Task BlockListPartReadWrongOnlyOnceIsNoDamage()
    {
        // wackelige Verbindung beim Prüfen: ein Teil der Blockliste kommt einmal falsch, beim zweiten Lesen richtig
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(10, 64);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        var listId = repo.LoadSnapshot(idA).Disks[0].Partitions[0].BlockList[0].Id;
        Assert.True(repo.Index.TryGet(listId, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var good = File.ReadAllBytes(path);
        var bad = (byte[])good.Clone();
        bad[loc.Offset + RepoFormat.EntryHeaderSize + 20] ^= 0x5A;
        int rereads = 0;
        repo.BeforeReread = () => { if (rereads++ == 0) File.WriteAllBytes(path, good); };
        File.WriteAllBytes(path, bad);
        var v = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
        Assert.True(rereads >= 1);
        await Kit.AssertRestoresAsync(repo, idA, a);
    }

    [Fact]
    public async Task RebuildKeepsOldIndexEntryReadWrongOnlyOnce()
    {
        // Packkopf dauerhaft kaputt: die Einträge kommen aus dem alten Index; einer davon kommt einmal falsch, beim zweiten Lesen richtig
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(10, 65);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        await Kit.BackupAsync(repo, a, parallel: 1);
        var id = repo.Codec.Hash(a[2]);
        Assert.True(repo.Index.TryGet(id, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var good = File.ReadAllBytes(path);
        good[0] ^= 0xFF;
        var bad = (byte[])good.Clone();
        bad[loc.Offset + RepoFormat.EntryHeaderSize + 30] ^= 0x5A;
        int rereads = 0;
        repo.BeforeReread = () => { if (rereads++ == 0) File.WriteAllBytes(path, good); };
        File.WriteAllBytes(path, bad);
        var rb = await repo.RebuildIndexAsync();
        Assert.True(repo.Index.Contains(id), string.Join("\n", rb.Problems));
        Assert.DoesNotContain(rb.Problems, p => p.Contains("nicht übernommen") || p.Contains("not taken over"));
    }

    [Fact]
    public async Task BlockReadWrongOnlyOnceStaysInIndexAndPack()
    {
        // wackelige USB-Verbindung: der erste Lesevorgang liefert falsche Bytes, der zweite die richtigen
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(10, 61);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        var id = repo.Codec.Hash(a[0]);
        Assert.True(repo.Index.TryGet(id, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var good = File.ReadAllBytes(path);
        var bad = (byte[])good.Clone();
        bad[loc.Offset + RepoFormat.EntryHeaderSize + 100] ^= 0x5A;
        int rereads = 0;
        repo.BeforeReread = () => { rereads++; File.WriteAllBytes(path, good); };

        File.WriteAllBytes(path, bad);
        var v = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
        Assert.True(repo.Index.Contains(id));

        // Neuaufbau des Index beim Aufräumen: der Eintrag bleibt, das Pack auch
        File.WriteAllBytes(path, bad);
        var rb = await repo.RebuildIndexAsync();
        Assert.True(rb.Complete);
        Assert.True(repo.Index.Contains(id));
        await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.True(File.Exists(path));
        Assert.Equal(2, rereads);
        await Kit.AssertRestoresAsync(repo, idA, a);
    }

    [Fact]
    public async Task ManifestOfNewerFormatAbortsPruneAndIsNeverDeleted()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, Kit.MixedBlocks(10, 71), parallel: 1, created: DateTime.UtcNow.AddDays(-30));
        var idB = await Kit.BackupAsync(repo, Kit.MixedBlocks(10, 72), parallel: 1);
        var m = repo.LoadSnapshot(idA);
        m.Format = SnapshotManifest.FormatWithSkippedFolders + 1;
        File.WriteAllBytes(RepoFormat.SnapshotPath(tmp.Path, idA), repo.SerializeManifest(m));
        await repo.DeleteSnapshotsAsync([idB]);
        int packs = Kit.PackFiles(tmp.Path).Length;

        await Assert.ThrowsAsync<RepoException>(() => repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero }));
        var keepOne = new RetentionPolicy { KeepLast = 1, KeepDaily = 0, KeepWeekly = 0, KeepMonthly = 0, KeepYearly = 0 };
        Assert.Empty((await repo.ApplyRetentionAsync(keepOne)).Deleted);
        Assert.Equal(packs, Kit.PackFiles(tmp.Path).Length);
        Assert.True(File.Exists(RepoFormat.SnapshotPath(tmp.Path, idA)));
    }
}

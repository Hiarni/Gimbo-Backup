using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Tests.Repo;

public class PruneTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task RandomSnapshotsSurvivePruneRounds(int seed, bool encrypted)
    {
        using var tmp = new TempDir();
        string? pw = encrypted ? Kit.Password : null;
        var rnd = new Random(seed);
        // gemeinsamer Vorrat: Stände teilen sich Blöcke wie echte Platten-Abbilder
        var pool = Enumerable.Range(0, 120).Select(i => (i % 4) switch
        {
            0 => Kit.RandomBytes(8000 + i * 37, seed * 10_000 + i),
            1 => Kit.TextBytes(12_000, seed * 10_000 + i),
            2 => new byte[4096],
            _ => Kit.RandomBytes(300 + i, seed * 10_000 + i),
        }).ToArray();
        var expected = new Dictionary<string, List<byte[]>>();

        using var repo = Kit.Create(tmp.Path, pw, packSize: 64 * 1024);
        for (int round = 0; round < 6; round++)
        {
            for (int k = 0; k < 3; k++)
            {
                int n = rnd.Next(5, 40);
                var blocks = Enumerable.Range(0, n).Select(_ => pool[rnd.Next(pool.Length)]).ToList();
                if (rnd.Next(3) == 0) blocks.Add(Kit.RandomBytes(5000, rnd.Next())); // einmalig
                expected[await Kit.BackupAsync(repo, blocks, parallel: 3)] = blocks;
            }
            var victims = expected.Keys.Where(_ => rnd.Next(3) == 0).ToList();
            if (victims.Count == expected.Count) victims.RemoveAt(0);
            await repo.DeleteSnapshotsAsync(victims);
            foreach (var v in victims) expected.Remove(v);

            var res = await repo.PruneAsync(new PruneOptions { RepackBelow = rnd.Next(2) == 0 ? 0.5 : 0.9, OrphanMinAge = TimeSpan.Zero });
            Assert.Empty(res.Problems);

            // jeder verbleibende Stand vollständig lesbar – auch nach frischem Öffnen
            foreach (var (id, blocks) in expected) await Kit.AssertRestoresAsync(repo, id, blocks);
            using (var fresh = Kit.Open(tmp.Path, pw))
            {
                var v = await fresh.VerifyAsync(VerifyLevel.Full);
                Assert.True(v.Ok, string.Join("\n", v.Problems));
                Assert.Equal(expected.Count, v.SnapshotsChecked);
            }
        }

        // alles bis auf einen Stand weg: höchstens noch so viel wie dessen eigene Daten
        long before = repo.GetStats().StoredBytes;
        var last = expected.Keys.Max()!;
        await repo.DeleteSnapshotsAsync(expected.Keys.Where(k => k != last).ToList());
        await repo.PruneAsync(new PruneOptions { RepackBelow = 0.99, OrphanMinAge = TimeSpan.Zero });
        long after = repo.GetStats().StoredBytes;
        Assert.True(after <= before, "Platz gewachsen");
        long own = expected[last].Distinct(new BytesComparer()).Sum(b => (long)b.Length + 64) + 64 * 1024;
        Assert.True(after <= own, $"nach Aufräumen {after} > eigene Daten {own}");
        await Kit.AssertRestoresAsync(repo, last, expected[last]);

        // ohne Stände: nichts bleibt
        await repo.DeleteSnapshotsAsync([last]);
        var r = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.Equal(0, repo.GetStats().PackCount);
        Assert.Empty(Kit.PackFiles(tmp.Path));
        Assert.True(r.PacksDeleted > 0);
    }

    private sealed class BytesComparer : IEqualityComparer<byte[]>
    {
        public bool Equals(byte[]? x, byte[]? y) => x.AsSpan().SequenceEqual(y);

        public int GetHashCode(byte[] obj) => obj.Length;
    }

    [Fact]
    public async Task PruneDeletesOnlyOwnTempFiles()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        await Kit.BackupAsync(repo, Kit.MixedBlocks(2, 1));
        string own = Durable.TempPath(Path.Combine(tmp.Path, "config.json"));
        string foreign = Path.Combine(tmp.Path, "foo.tmp");
        File.WriteAllText(own, "x");
        File.WriteAllText(foreign, "x");
        var res = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.Equal(1, res.TempFilesDeleted);
        Assert.False(File.Exists(own));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public async Task RepackWrittenWrongKeepsOldPacks()
    {
        // das Ziel schreibt beim Umpacken ein Byte falsch: die alten Packs (einzige gute Kopie) bleiben, der Index zeigt weiter auf sie
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 128 * 1024);
        var shared = Enumerable.Range(0, 4).Select(i => Kit.RandomBytes(10_000, i)).ToList();
        var big = shared.Concat(Enumerable.Range(0, 40).Select(i => Kit.RandomBytes(10_000, 100 + i))).ToList();
        var a = await Kit.BackupAsync(repo, big.OrderBy(x => x[0]).ToList(), parallel: 1);
        var b = await Kit.BackupAsync(repo, shared);
        await repo.DeleteSnapshotsAsync([a]);
        int corrupted = 0;
        repo.BeforeReadBack = path =>
        {
            if (corrupted++ > 0) return;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
            fs.Position = RepoFormat.PackHeaderSize + RepoFormat.EntryHeaderSize + 10;
            int x = fs.ReadByte();
            fs.Position--;
            fs.WriteByte((byte)(x ^ 0x5A));
        };
        var res = await repo.PruneAsync();
        Assert.True(corrupted > 0, "es wurde umgepackt");
        Assert.Equal(0, res.PacksRepacked);
        Assert.Contains(res.Problems, p => p.Contains("umgepackte Packs bleiben") || p.Contains("repacked packs left"));
        await Kit.AssertRestoresAsync(repo, b, shared);
        using var fresh = Kit.Open(tmp.Path);
        var v = await fresh.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostReplyAfterIndexRenameLeavesNoIndexWithoutPacks(bool indexStays)
    {
        // NAS: die neue Indexdatei steht schon, die Antwort ging verloren; die umgepackten Packs dürfen nicht ohne sie verschwinden
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 128 * 1024);
        var shared = Enumerable.Range(0, 4).Select(i => Kit.RandomBytes(10_000, i)).ToList();
        var big = shared.Concat(Enumerable.Range(0, 40).Select(i => Kit.RandomBytes(10_000, 100 + i))).ToList();
        var a = await Kit.BackupAsync(repo, big.OrderBy(x => x[0]).ToList(), parallel: 1);
        var b = await Kit.BackupAsync(repo, shared);
        await repo.DeleteSnapshotsAsync([a]);
        bool repacked = false;
        repo.BeforeReadBack = _ => repacked = true;
        FileStream? hold = null;
        bool failed = false;
        repo.AfterIndexWritten = path =>
        {
            if (!repacked || failed) return;
            failed = true;
            // zweiter Fall: die Datei lässt sich auch nicht mehr zurücknehmen
            if (indexStays) hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            throw new IOException("Der angegebene Netzwerkname ist nicht mehr verfügbar.");
        };
        await Assert.ThrowsAsync<IOException>(() => repo.PruneAsync());
        hold?.Dispose();
        Assert.True(failed);
        using var fresh = Kit.Open(tmp.Path);
        Assert.All(fresh.Index.GetPacks(), p => Assert.True(File.Exists(RepoFormat.PackPath(tmp.Path, p.Name)), p.Name));
        await Kit.AssertRestoresAsync(fresh, b, shared);
        var v = await fresh.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
    }

    [Fact]
    public async Task RepackOnNearlyFullTargetGoesOnInPortions()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 128 * 1024);
        var shared = Enumerable.Range(0, 4).Select(i => Kit.RandomBytes(10_000, i)).ToList();
        var big = Enumerable.Range(0, 40).Select(i => Kit.RandomBytes(10_000, 100 + i)).ToList();
        // in jedem der vier Packs genau ein lebender Block
        foreach (var (at, i) in new[] { (5, 0), (18, 1), (31, 2), (42, 3) }) big.Insert(at, shared[i]);
        var a = await Kit.BackupAsync(repo, big, parallel: 1);
        var b = await Kit.BackupAsync(repo, shared);
        await repo.DeleteSnapshotsAsync([a]);

        // gar kein Platz: nichts verändern, aber sagen
        repo.FreeSpaceForTests = () => 0;
        var none = await repo.PruneAsync();
        Assert.Equal(0, none.PacksRepacked);
        Assert.Contains(none.Problems, p => p.Contains("Zu wenig Platz") || p.Contains("Not enough space"));
        Assert.Equal(4, none.PacksWithoutSpace);
        Assert.True(repo.PrunePending, "der nächste Lauf holt es nach, auch wenn kein Stand wegfällt");
        await Kit.AssertRestoresAsync(repo, b, shared);

        // immer nur Platz für einen Block, und das zuerst gewählte Pack ist beschädigt: die anderen drei kommen trotzdem dran
        repo.FreeSpaceForTests = () => repo.RepackReserve() + 15_000;
        string? damaged = null;
        var progress = new Imaging.SyncProgress(p =>
        {
            if (damaged != null || p.Current is not { } c || !(c.StartsWith("Umpacken ") || c.StartsWith("Repacking "))) return;
            damaged = c[(c.IndexOf(' ') + 1)..];
            string path = RepoFormat.PackPath(tmp.Path, damaged);
            var bytes = File.ReadAllBytes(path);
            for (int i = RepoFormat.PackHeaderSize + RepoFormat.EntryHeaderSize; i < bytes.Length; i += 1000) bytes[i] ^= 0x5A;
            File.WriteAllBytes(path, bytes);
        });
        var part = await repo.PruneAsync(progress: progress);
        Assert.NotNull(damaged);
        Assert.Equal(3, part.PacksRepacked);
        Assert.Equal(0, part.PacksWithoutSpace);
        Assert.True(part.BytesFreed > 100_000, "frei: " + part.BytesFreed);
        Assert.False(repo.PrunePending);
        using var fresh = Kit.Open(tmp.Path);
        Assert.All(fresh.Index.GetPacks(), p => Assert.True(File.Exists(RepoFormat.PackPath(tmp.Path, p.Name)), p.Name));
        // beschädigt ist nur das eine Pack, alles Umgepackte ist heil
        var v = await fresh.VerifyAsync(VerifyLevel.Full);
        Assert.NotEmpty(v.Corrupt);
        Assert.All(v.Corrupt, c => Assert.Equal(damaged, c.Pack));
    }

    [Fact]
    public async Task RepackMovesLiveChunksAndDeletesOldPacks()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 128 * 1024);
        var shared = Enumerable.Range(0, 4).Select(i => Kit.RandomBytes(10_000, i)).ToList();
        var big = shared.Concat(Enumerable.Range(0, 40).Select(i => Kit.RandomBytes(10_000, 100 + i))).ToList();
        // gemischt anordnen, damit jedes Pack wenige lebende Blöcke behält
        var a = await Kit.BackupAsync(repo, big.OrderBy(x => x[0]).ToList(), parallel: 1);
        var b = await Kit.BackupAsync(repo, shared);
        var packsBefore = Kit.PackFiles(tmp.Path).Select(Path.GetFileName).ToHashSet();

        await repo.DeleteSnapshotsAsync([a]);
        var dry = await repo.PruneAsync(new PruneOptions { DryRun = true });
        Assert.True(dry.DryRun && dry.BytesFreed > 0);
        Assert.Equal(packsBefore, Kit.PackFiles(tmp.Path).Select(Path.GetFileName).ToHashSet());

        var res = await repo.PruneAsync();
        Assert.True(res.PacksRepacked + res.PacksDeleted > 0);
        Assert.True(res.BytesFreed > 300_000, "frei: " + res.BytesFreed);
        await Kit.AssertRestoresAsync(repo, b, shared);

        // Index zeigt nur noch auf vorhandene Packs, keine Doppel
        using var fresh = Kit.Open(tmp.Path);
        foreach (var p in fresh.Index.GetPacks())
            Assert.True(File.Exists(RepoFormat.PackPath(tmp.Path, p.Name)));
        Assert.Equal(fresh.Index.Count, fresh.Index.UniqueCount);
        var v = await fresh.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
    }

    [Fact]
    public async Task PruneNeverDeletesWhenIndexIsDamagedAndRebuildFixes()
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(25, 5);
        string id;
        using (var repo = Kit.Create(tmp.Path, packSize: 64 * 1024))
            id = await Kit.BackupAsync(repo, blocks);

        // eine Indexdatei beschädigen
        var idx = Kit.IndexFiles(tmp.Path);
        Assert.NotEmpty(idx);
        var bytes = File.ReadAllBytes(idx[0]);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(idx[0], bytes);
        foreach (var f in Kit.PackFiles(tmp.Path)) Kit.Age(f, TimeSpan.FromDays(1));
        var packCount = Kit.PackFiles(tmp.Path).Length;

        using (var repo = Kit.Open(tmp.Path))
        {
            Assert.NotEmpty(repo.IndexProblems);
            var ex = await Assert.ThrowsAsync<RepoIndexDamagedException>(() => repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero }));
            Assert.Contains("Index", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(packCount, Kit.PackFiles(tmp.Path).Length);
            var v = await repo.VerifyAsync();
            Assert.False(v.Ok);

            var rebuilt = await repo.RebuildIndexAsync();
            Assert.Empty(rebuilt.Problems);
            Assert.Equal(packCount, rebuilt.PacksIndexed);
            Assert.Empty(repo.IndexProblems);
            await Kit.AssertRestoresAsync(repo, id, blocks);
            Assert.True((await repo.VerifyAsync(VerifyLevel.Full)).Ok);
            await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
            await Kit.AssertRestoresAsync(repo, id, blocks);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebuildIndexAfterAllIndexFilesLostAndTruncatedPack(bool encrypted)
    {
        using var tmp = new TempDir();
        string? pw = encrypted ? Kit.Password : null;
        var blocks = Kit.MixedBlocks(30, 9);
        string id;
        using (var repo = Kit.Create(tmp.Path, pw, packSize: 64 * 1024))
        {
            id = await Kit.BackupAsync(repo, blocks);
            // Absturz-Pack mit abgerissenem Ende dazu
            var w = repo.BeginWrite();
            foreach (var b in Kit.MixedBlocks(10, 10)) await w.PutAsync(b);
            w.SimulateCrash();
        }
        foreach (var f in Kit.IndexFiles(tmp.Path)) File.Delete(f);
        var torn = Kit.PackFiles(tmp.Path).OrderByDescending(File.GetLastWriteTimeUtc).First();
        using (var fs = new FileStream(torn, FileMode.Open)) fs.SetLength(Math.Max(40, fs.Length - 777));

        using var again = Kit.Open(tmp.Path, pw);
        using (var reader = again.OpenReader())
            await Assert.ThrowsAsync<RepoCorruptException>(async () =>
                await reader.ReadBlockListAsync(again.LoadSnapshot(id).Disks[0].Partitions[0].BlockList));

        var res = await again.RebuildIndexAsync();
        Assert.True(res.ChunksIndexed > 20);
        await Kit.AssertRestoresAsync(again, id, blocks);
        var v = await again.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
    }

    [Fact]
    public async Task ConsolidatesManySmallIndexFiles()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        repo.IndexEveryPacks = 1;
        repo.ConsolidateIndexAbove = 1;
        var ids = new List<string>();
        for (int i = 0; i < 4; i++) ids.Add(await Kit.BackupAsync(repo, Kit.MixedBlocks(12, 20 + i)));
        Assert.True(Kit.IndexFiles(tmp.Path).Length > 4);
        await repo.DeleteSnapshotsAsync([ids[0]]);
        var res = await repo.PruneAsync(new PruneOptions { RepackBelow = 0 });
        Assert.True(res.IndexFilesWritten >= 1);
        Assert.Single(Kit.IndexFiles(tmp.Path));
        for (int i = 1; i < 4; i++) await Kit.AssertRestoresAsync(repo, ids[i], Kit.MixedBlocks(12, 20 + i));
    }

    [Fact]
    public async Task FailedOrCancelledPruneIsPendingUntilOneSucceeds()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        await Kit.BackupAsync(repo, Kit.MixedBlocks(10, 1));
        await repo.PruneAsync();
        Assert.False(repo.PrunePending);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repo.PruneAsync(ct: cts.Token));
        Assert.True(repo.PrunePending);
        await repo.PruneAsync();
        Assert.False(repo.PrunePending);

        string snaps = Path.Combine(tmp.Path, "snapshots");
        Directory.Move(snaps, snaps + "-weg");
        await Assert.ThrowsAnyAsync<IOException>(() => repo.PruneAsync());
        Directory.Move(snaps + "-weg", snaps);
        Assert.True(repo.PrunePending);
        await repo.PruneAsync();
        Assert.False(repo.PrunePending);
        await repo.PruneAsync(new PruneOptions { DryRun = true });
        Assert.False(repo.PrunePending);
    }

    [Fact]
    public void RebuildStampFromTheFutureCountsAsUnknown()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        string file = Path.Combine(tmp.Path, RepoFormat.RebuildStateFile);
        File.WriteAllText(file, DateTime.UtcNow.AddYears(1).ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(Core.Util.Fmt.InFuture(repo.LastAutoRebuild!.Value)); // Uhr stand vor: gilt als „lange her“, sonst ein Jahr lang kein Neuaufbau
        File.WriteAllText(file, DateTime.UtcNow.AddHours(-1).ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(Core.Util.Fmt.InFuture(repo.LastAutoRebuild!.Value));
    }

    [Fact]
    public async Task PruneAbortsWhenSnapshotsFolderIsUnreachable()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        await Kit.BackupAsync(repo, Kit.MixedBlocks(10, 1));
        foreach (var f in Kit.PackFiles(tmp.Path)) Kit.Age(f, TimeSpan.FromDays(1));
        var packs = Kit.PackFiles(tmp.Path).Length;
        var indexFiles = Kit.IndexFiles(tmp.Path).Length;

        // Ordner kurz weg (Netz, Rechte): nie „keine Stände“, also nie alles löschen
        Directory.Move(Path.Combine(tmp.Path, "snapshots"), Path.Combine(tmp.Path, "snapshots-weg"));
        await Assert.ThrowsAnyAsync<IOException>(() => repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true }));
        await Assert.ThrowsAnyAsync<IOException>(() => repo.VerifyAsync(VerifyLevel.Full));
        Assert.Equal(packs, Kit.PackFiles(tmp.Path).Length);
        Assert.Equal(indexFiles, Kit.IndexFiles(tmp.Path).Length);
    }

    [Fact]
    public async Task PruneReportsBlockRemovedByVerifyAsLostAndStillFreesSpace_EveryTime()
    {
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(20, 31);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        var idB = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 32), parallel: 1);
        var idC = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 33), parallel: 1);
        await repo.DeleteSnapshotsAsync([idB]);

        // ein Block von A ist wirklich verloren: Nutzdaten verfälscht, die Prüfung nimmt ihn aus dem Index
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(a[0]), out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var bytes = File.ReadAllBytes(path);
        bytes[loc.Offset + RepoFormat.EntryHeaderSize + 100] ^= 0x5A;
        File.WriteAllBytes(path, bytes);
        Assert.False((await repo.VerifyAsync(VerifyLevel.Full)).Ok);
        Assert.False(repo.Index.Contains(repo.Codec.Hash(a[0])));

        // der Block kommt nie wieder: erst ein vollständiger Neuaufbau beweist das, danach meldet jedes Aufräumen ihn und gibt trotzdem Platz frei
        var res = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.True(res.IndexRebuild is { Complete: true });
        Assert.NotEmpty(res.Problems);
        Assert.True(res.PacksDeleted > 0, "Packs des gelöschten Stands B werden trotzdem frei");
        await repo.DeleteSnapshotsAsync([idC]);
        res = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.Null(res.IndexRebuild);
        Assert.NotEmpty(res.Problems);
        Assert.True(res.PacksDeleted > 0, "Packs des gelöschten Stands C werden trotzdem frei");

        // A bleibt bis auf den verlorenen Block lesbar
        var v = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.Equal(new[] { idA }, v.AffectedSnapshots);
        using var reader = repo.OpenReader();
        var buf = new byte[a[1].Length];
        await reader.ReadAsync(new ChunkRef(repo.Codec.Hash(a[1]), a[1].Length), buf);
        Assert.Equal(a[1], buf);
    }

    [Fact]
    public async Task PruneAbortsWhenPartOfBlockListIsLost()
    {
        using var tmp = new TempDir();
        var a = Kit.MixedBlocks(20, 41);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        var idB = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 42), parallel: 1);
        await repo.DeleteSnapshotsAsync([idB]);

        // Blockliste von A verfälscht: die Prüfung nimmt sie aus dem Index, damit ist unbekannt, welche Blöcke A braucht
        var part = repo.LoadSnapshot(idA).Disks[0].Partitions[0].BlockList[0];
        Assert.True(repo.Index.TryGet(part.Id, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var bytes = File.ReadAllBytes(path);
        bytes[loc.Offset + RepoFormat.EntryHeaderSize + 10] ^= 0x5A;
        File.WriteAllBytes(path, bytes);
        Assert.False((await repo.VerifyAsync(VerifyLevel.Full)).Ok);
        Assert.False(repo.Index.Contains(part.Id));

        // nie „verloren, trotzdem weiter“: sonst löschte das Aufräumen den ganzen Inhalt von A
        await Assert.ThrowsAsync<RepoIndexDamagedException>(() => repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true }));
        await Assert.ThrowsAsync<RepoIndexDamagedException>(() => repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true }));
        foreach (var b in a)
        {
            Assert.True(repo.Index.TryGet(repo.Codec.Hash(b), out var l));
            Assert.True(File.Exists(RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(l.Pack).Name)));
        }
    }

    [Fact]
    public async Task DamagedPackStartDoesNotBlockThePruneForever()
    {
        using var tmp = new TempDir();
        var a = Enumerable.Range(0, 6).Select(i => Kit.RandomBytes(64 * 1024, 90 + i)).ToList();
        using var repo = Kit.Create(tmp.Path, packSize: 256 * 1024);
        var idA = await Kit.BackupAsync(repo, a, parallel: 1);
        var idB = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 43), parallel: 1);

        // erster Sektor eines Packs kaputt: Kopf und erster Block
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(a[0]), out var loc));
        Assert.Equal((uint)RepoFormat.PackHeaderSize, loc.Offset);
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var bytes = File.ReadAllBytes(path);
        for (int i = 0; i < 512; i++) bytes[i] ^= 0x5A;
        File.WriteAllBytes(path, bytes);
        Assert.False((await repo.VerifyAsync(VerifyLevel.Full)).Ok);

        await repo.DeleteSnapshotsAsync([idB]);
        var res = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.Contains(res.Problems, p => p.Contains("verloren") || p.Contains("lost"));
        foreach (var b in a.Skip(1)) Assert.True(repo.Index.Contains(repo.Codec.Hash(b)));
        // beim nächsten Mal ohne erneuten Neuaufbau
        res = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.Null(res.IndexRebuild);
        Assert.Contains(repo.ListSnapshots(), s => s.Id == idA);
    }

    [Fact]
    public async Task DuplicateSurvivesWhenTheMainPackFileIsMissing()
    {
        using var tmp = new TempDir();
        var blocks = Enumerable.Range(0, 3).Select(i => Kit.RandomBytes(64 * 1024, 70 + i)).ToList();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var id = await Kit.BackupAsync(repo, blocks, parallel: 1);

        // Packs der Datenblöcke als Doppel kopieren (eigene Indexdatei, sortiert hinter die alte: das Original bleibt maßgeblich)
        var dataPacks = blocks.Select(b => repo.Index.TryGet(repo.Codec.Hash(b), out var l) ? repo.Index.GetPack(l.Pack).Name : "").Distinct().ToList();
        var listPack = repo.Index.TryGet(repo.LoadSnapshot(id).Disks[0].Partitions[0].BlockList[0].Id, out var ll) ? repo.Index.GetPack(ll.Pack).Name : "";
        Assert.DoesNotContain(listPack, dataPacks);
        var copies = new List<IndexPack>();
        foreach (var f in Kit.IndexFiles(tmp.Path))
            foreach (var p in IndexFile.Parse(File.ReadAllBytes(f), repo.Keys).Where(p => dataPacks.Contains(p.Name)))
            {
                // anderes erstes Zeichen: mit festem „ee“ träfe die Kopie bei jedem 256. Pack das Original selbst
                var copy = p with { Name = (p.Name[0] == 'e' ? "dd" : "ee") + p.Name[2..] };
                Directory.CreateDirectory(Path.GetDirectoryName(RepoFormat.PackPath(tmp.Path, copy.Name))!);
                File.Copy(RepoFormat.PackPath(tmp.Path, p.Name), RepoFormat.PackPath(tmp.Path, copy.Name));
                copies.Add(copy);
            }
        File.WriteAllBytes(RepoFormat.IndexPath(tmp.Path, new string('f', 32)), IndexFile.Build(copies, repo.Keys));
        // Originale weg (Virenscanner): das Aufräumen darf die Doppel nicht als tot löschen
        foreach (var n in dataPacks) File.Delete(RepoFormat.PackPath(tmp.Path, n));

        await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        foreach (var c in copies) Assert.True(File.Exists(RepoFormat.PackPath(tmp.Path, c.Name)), c.Name);
        await Kit.AssertRestoresAsync(repo, id, blocks);
        using var fresh = Kit.Open(tmp.Path);
        await Kit.AssertRestoresAsync(fresh, id, blocks);
    }

    [Fact]
    public async Task PackRejectedByTheRebuildSurvivesTheSamePrune()
    {
        using var tmp = new TempDir();
        var blocks = Enumerable.Range(0, 3).Select(i => Kit.RandomBytes(64 * 1024, 80 + i)).ToList();
        string bad, id;
        using (var repo = Kit.Create(tmp.Path, packSize: 64 * 1024))
        {
            id = await Kit.BackupAsync(repo, blocks, parallel: 1);
            // ein Pack mit nur einem Datenblock, dessen Inhalt falsch ist: der Neuaufbau verwirft es ganz
            Assert.True(repo.Index.TryGet(repo.Codec.Hash(blocks[1]), out var l));
            bad = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(l.Pack).Name);
            var bytes = File.ReadAllBytes(bad);
            bytes[l.Offset + RepoFormat.EntryHeaderSize + 100] ^= 0x5A;
            File.WriteAllBytes(bad, bytes);
        }
        foreach (var f in Kit.IndexFiles(tmp.Path)) File.Delete(f);

        using var again = Kit.Open(tmp.Path);
        var res = await again.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero, RebuildDamagedIndex = true });
        Assert.NotNull(res.IndexRebuild);
        Assert.Equal(0, res.OrphanPacksDeleted);
        Assert.True(File.Exists(bad));

        // Nächster Lauf ohne Neuaufbau: der Block gilt als verloren, das verworfene Pack könnte ihn enthalten → bleibt
        res = await again.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.Null(res.IndexRebuild);
        Assert.Equal(0, res.OrphanPacksDeleted);
        Assert.True(File.Exists(bad));

        // ein mehr als einen Tag jüngeres Pack ohne Index hat der Neuaufbau nie gesehen → darf weg; eines im Spielraum (NAS-Uhr vor, Sommerzeit auf FAT32) könnte das verworfene sein → bleibt
        var now = DateTime.UtcNow;
        File.WriteAllText(Path.Combine(tmp.Path, RepoFormat.RebuildStateFile), now.AddDays(-2).ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        File.SetLastWriteTimeUtc(bad, now.AddDays(-3));
        string name = Path.GetFileNameWithoutExtension(bad);
        string Copy(string first, DateTime time)
        {
            string p = RepoFormat.PackPath(tmp.Path, first + name[1..]);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.Copy(bad, p);
            File.SetLastWriteTimeUtc(p, time);
            return p;
        }
        string near = Copy(name[0] == 'd' ? "e" : "d", now.AddDays(-1.5)), late = Copy(name[0] == 'f' ? "e" : "f", now.AddDays(-0.5));
        res = await again.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.Equal(1, res.OrphanPacksDeleted);
        Assert.False(File.Exists(late));
        Assert.True(File.Exists(near));
        Assert.True(File.Exists(bad));

        // Wird der Block nicht mehr gebraucht, gilt er nicht mehr als verloren, und das Pack darf weg
        await again.DeleteSnapshotsAsync([id]);
        res = await again.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.Equal(2, res.OrphanPacksDeleted);
        Assert.False(File.Exists(bad) || File.Exists(near));
    }
}

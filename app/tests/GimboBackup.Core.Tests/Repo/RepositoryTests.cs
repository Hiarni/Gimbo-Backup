using System.Text;
using System.Text.Json;
using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Tests.Repo;

public class RepositoryTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public async Task RoundTripMixedData(int compression, bool encrypted)
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(40, seed: 7);
        blocks.Add([]);
        blocks.Add([42]);
        blocks.Add(Kit.RandomBytes(1 << 20, 99));
        using var repo = Kit.Create(tmp.Path, encrypted ? Kit.Password : null, compression: compression);
        var id = await Kit.BackupAsync(repo, blocks);
        await Kit.AssertRestoresAsync(repo, id, blocks);

        // auch nach erneutem Öffnen (Index von der Platte)
        using var again = Kit.Open(tmp.Path, encrypted ? Kit.Password : null);
        await Kit.AssertRestoresAsync(again, id, blocks);
        var m = again.LoadSnapshot(id);
        Assert.Equal("Test", m.JobName);
        Assert.Equal(blocks.Sum(b => (long)b.Length), m.TotalBytes);
        Assert.True(m.NewBytes > 0 && m.StoredBytes > 0);
        Assert.Equal(id, m.Id);
        Assert.Matches("^[0-9]{8}-[0-9]{6}-[0-9a-f]{4}$", id);
    }

    [Fact]
    public async Task CompressionHelpsTextAndRawForRandom()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        using (var w = repo.BeginWrite())
        {
            await w.PutAsync(Kit.TextBytes(1 << 20, 1));
            Assert.True(w.StoredBytes < (1 << 20) / 4, "Text sollte stark schrumpfen: " + w.StoredBytes);
            long before = w.StoredBytes;
            await w.PutAsync(Kit.RandomBytes(1 << 20, 2));
            long rnd = w.StoredBytes - before;
            Assert.Equal((1 << 20) + 32, rnd); // roh + Eintragskopf
            w.Abort();
        }
    }

    [Fact]
    public async Task DeduplicatesAcrossSnapshots()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var blocks = Kit.MixedBlocks(30, seed: 3);
        var a = await Kit.BackupAsync(repo, blocks);
        long storedAfterFirst = repo.GetStats().StoredBytes;

        var b = await Kit.BackupAsync(repo, blocks);
        var mb = repo.LoadSnapshot(b);
        Assert.Equal(0, mb.NewBytes);
        Assert.Equal(0, mb.StoredBytes);
        Assert.Equal(storedAfterFirst, repo.GetStats().StoredBytes);

        // ein geänderter Block: nur er (und die Blockliste) neu
        var changed = blocks.ToList();
        changed[5] = Kit.RandomBytes(changed[5].Length, 12345);
        var c = await Kit.BackupAsync(repo, changed);
        var mc = repo.LoadSnapshot(c);
        Assert.True(mc.NewBytes >= changed[5].Length && mc.NewBytes < changed[5].Length + 4096, "NewBytes " + mc.NewBytes);

        await Kit.AssertRestoresAsync(repo, a, blocks);
        await Kit.AssertRestoresAsync(repo, c, changed);
        var stats = repo.GetStats();
        Assert.Equal(3, stats.SnapshotCount);
        Assert.True(stats.DedupFactor > 2.5, "Faktor " + stats.DedupFactor);
    }

    [Fact]
    public async Task ConcurrentEqualPutsAreStoredOnce()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var distinct = Enumerable.Range(0, 20).Select(i => Kit.RandomBytes(100_000, i)).ToArray();
        using var w = repo.BeginWrite();
        var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 16).Select(t => Task.Run(async () =>
        {
            start.Wait();
            for (int k = 0; k < 200; k++)
            {
                var data = distinct[(k * 7 + t) % distinct.Length];
                var r = await w.PutAsync(data);
                Assert.Equal(data.Length, r.Length);
            }
        })).ToArray();
        start.Set();
        await Task.WhenAll(tasks);

        Assert.Equal(20, w.NewChunks);
        Assert.Equal(16 * 200 - 20, w.DedupChunks);
        Assert.Equal(20L * 100_000, w.NewBytes);
        w.Commit(new SnapshotManifest());

        // jeder Block genau einmal in den Packs
        using var again = Kit.Open(tmp.Path);
        Assert.Equal(20, again.Index.UniqueCount);
        Assert.Equal(20, again.Index.Count);
    }

    [Fact]
    public async Task ZeroBlocksAreStoredOnce()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 1 << 20);
        var blocks = Enumerable.Range(0, 200).Select(_ => new byte[1 << 20]).ToList();
        var id = await Kit.BackupAsync(repo, blocks);
        var m = repo.LoadSnapshot(id);
        Assert.True(m.StoredBytes < 64 * 1024, "Null-Blöcke belegen " + m.StoredBytes);
        await Kit.AssertRestoresAsync(repo, id, blocks);
    }

    [Fact]
    public async Task EncryptionPasswordsAndNoPlaintextOnDisk()
    {
        using var tmp = new TempDir();
        var secret = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("STRENG-GEHEIM-0123456789 ", 4000)));
        string id;
        using (var repo = Kit.Create(tmp.Path, Kit.Password))
        {
            Assert.True(repo.Encrypted);
            id = await Kit.BackupAsync(repo, [secret, Kit.RandomBytes(5000, 1)], job: "Vertraulich-Auftrag");
        }

        Assert.Throws<WrongPasswordException>(() => Repository.Open(tmp.Path, "falsch"));
        Assert.Throws<WrongPasswordException>(() => Repository.Open(tmp.Path, null));
        using (var ok = Kit.Open(tmp.Path, Kit.Password))
            await Kit.AssertRestoresAsync(ok, id, [secret, Kit.RandomBytes(5000, 1)]);

        // nirgends Klartext: weder Daten noch Auftragsname noch Inhaltsschlüssel
        var needle = Encoding.ASCII.GetBytes("STRENG-GEHEIM");
        var jobNeedle = Encoding.UTF8.GetBytes("Vertraulich");
        foreach (var f in Directory.GetFiles(tmp.Path, "*", SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(f);
            Assert.True(bytes.AsSpan().IndexOf(needle) < 0, "Klartext in " + f);
            Assert.True(bytes.AsSpan().IndexOf(jobNeedle) < 0, "Auftragsname in " + f);
        }
    }

    [Fact]
    public async Task ChangePasswordKeepsData()
    {
        using var tmp = new TempDir();
        string id;
        var blocks = Kit.MixedBlocks(5, 1);
        using (var repo = Kit.Create(tmp.Path, "alt"))
        {
            id = await Kit.BackupAsync(repo, blocks);
            repo.ChangePassword("neu", iterations: 1000);
        }
        Assert.Throws<WrongPasswordException>(() => Repository.Open(tmp.Path, "alt"));
        using var again = Kit.Open(tmp.Path, "neu");
        await Kit.AssertRestoresAsync(again, id, blocks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FlippedByteInPackIsDetected(bool encrypted)
    {
        using var tmp = new TempDir();
        var blocks = new List<byte[]> { Kit.RandomBytes(50_000, 1), Kit.TextBytes(50_000, 2), Kit.RandomBytes(50_000, 3) };
        using var repo = Kit.Create(tmp.Path, encrypted ? Kit.Password : null, packSize: 1 << 20);
        var id = await Kit.BackupAsync(repo, blocks, parallel: 1);
        var other = await Kit.BackupAsync(repo, [Kit.RandomBytes(10_000, 77)]);

        // ein Byte mitten in den Nutzdaten des zweiten Blocks kippen
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(blocks[1]), out var loc));
        string pack = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        using (var fs = new FileStream(pack, FileMode.Open, FileAccess.ReadWrite))
        {
            long pos = loc.Offset + 32 + loc.StoredLength / 2;
            fs.Position = pos;
            int b = fs.ReadByte();
            fs.Position = pos;
            fs.WriteByte((byte)(b ^ 0x10));
        }

        using var reader = repo.OpenReader();
        var ex = await Assert.ThrowsAsync<RepoCorruptException>(async () =>
            await reader.ReadAsync(new ChunkRef(repo.Codec.Hash(blocks[1]), blocks[1].Length), new byte[blocks[1].Length]));
        Assert.Contains("Pack " + repo.Index.GetPack(loc.Pack).Name, ex.Message);
        Assert.Contains("@" + loc.Offset, ex.Message);

        // andere Blöcke weiter lesbar
        var ok = new byte[blocks[0].Length];
        await reader.ReadAsync(new ChunkRef(repo.Codec.Hash(blocks[0]), blocks[0].Length), ok);
        Assert.Equal(blocks[0], ok);

        var quick = await repo.VerifyAsync(VerifyLevel.Quick);
        Assert.True(quick.Ok);
        var full = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.False(full.Ok);
        Assert.Equal(new[] { id }, full.AffectedSnapshots);
        Assert.DoesNotContain(other, full.AffectedSnapshots);
    }

    [Fact]
    public async Task VerifyFindsMissingPackAndOnlyNewSkipsVerified()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var a = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 1));
        var full = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.True(full.Ok, string.Join("\n", full.Problems));
        Assert.True(full.ChunksChecked > 10);
        Assert.NotNull(repo.LastFullVerify);

        var b = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 2));
        var onlyNew = await repo.VerifyAsync(VerifyLevel.Full, onlyNewSinceLastFullVerify: true);
        Assert.True(onlyNew.Ok);
        Assert.True(onlyNew.ChunksSkipped > 0);
        Assert.True(onlyNew.ChunksChecked > 0);

        var single = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: b);
        Assert.True(single.Ok);
        Assert.Equal(1, single.SnapshotsChecked);

        // ein Pack von Stand b verschwindet
        var bm = repo.LoadSnapshot(b);
        using var reader = repo.OpenReader();
        var blocks = await reader.ReadBlockListAsync(bm.Disks[0].Partitions[0].BlockList);
        var aBlocks = new HashSet<ChunkId>((await reader.ReadBlockListAsync(repo.LoadSnapshot(a).Disks[0].Partitions[0].BlockList)).Select(x => x.Id));
        var onlyB = blocks.First(x => !aBlocks.Contains(x.Id));
        Assert.True(repo.Index.TryGet(onlyB.Id, out var loc));
        File.Delete(RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name));
        var quick = await repo.VerifyAsync(VerifyLevel.Quick);
        Assert.False(quick.Ok);
        Assert.Contains(b, quick.AffectedSnapshots);
    }

    [Fact]
    public async Task CrashLeavesExistingSnapshotsIntactAndPruneRemovesLeftovers()
    {
        using var tmp = new TempDir();
        var first = Kit.MixedBlocks(20, 1);
        string id;
        using (var repo = Kit.Create(tmp.Path, packSize: 64 * 1024))
        {
            id = await Kit.BackupAsync(repo, first);
            int packsBefore = Kit.PackFiles(tmp.Path).Length;

            // zweite Sicherung „stürzt ab“: einige Packs fertig, eines halb, kein Index, kein Stand
            var w = repo.BeginWrite();
            foreach (var b in Kit.MixedBlocks(30, 2)) await w.PutAsync(b);
            w.SimulateCrash();
            Assert.True(Kit.PackFiles(tmp.Path).Length > packsBefore);
        }

        // halbe Snapshot-Datei (Temp vom Absturz) und abgerissene Indexdatei-Temp
        var manifestTmp = Path.Combine(tmp.Path, "snapshots", "20991231-235959-abcd.json.1234abcd.tmp");
        File.WriteAllText(manifestTmp, "{ \"Format\": 1, \"Id\": \"2099");

        using (var repo = Kit.Open(tmp.Path))
        {
            Assert.Single(repo.ListSnapshots());
            Assert.Empty(repo.DamagedSnapshots);
            await Kit.AssertRestoresAsync(repo, id, first);

            // zu jung: bleibt
            var r1 = await repo.PruneAsync();
            Assert.Equal(0, r1.OrphanPacksDeleted);

            foreach (var f in Kit.PackFiles(tmp.Path)) Kit.Age(f, TimeSpan.FromHours(2));
            Kit.Age(manifestTmp, TimeSpan.FromHours(2));
            var r2 = await repo.PruneAsync();
            Assert.True(r2.OrphanPacksDeleted > 0);
            Assert.Equal(1, r2.TempFilesDeleted);
            Assert.False(File.Exists(manifestTmp));
            await Kit.AssertRestoresAsync(repo, id, first);
            var v = await repo.VerifyAsync(VerifyLevel.Full);
            Assert.True(v.Ok, string.Join("\n", v.Problems));
        }

        // neuer Lauf nach dem Absturz geht normal
        using (var repo = Kit.Open(tmp.Path))
        {
            var again = Kit.MixedBlocks(30, 2);
            var id2 = await Kit.BackupAsync(repo, again);
            await Kit.AssertRestoresAsync(repo, id2, again);
        }
    }

    [Fact]
    public async Task AbortedRunIndexesFinishedPacksForDedup()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var blocks = Kit.MixedBlocks(30, 4);
        using (var w = repo.BeginWrite())
        {
            foreach (var b in blocks) await w.PutAsync(b);
            // Dispose ohne Commit = Abbruch
        }
        Assert.Empty(repo.ListSnapshots());
        using var w2 = repo.BeginWrite();
        foreach (var b in blocks) await w2.PutAsync(b);
        Assert.True(w2.DedupChunks > 10, "Entdoppelt nach Abbruch: " + w2.DedupChunks);
        w2.Abort();
    }

    [Fact]
    public async Task DamagedSnapshotFileIsReportedAndBlocksPrune()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var blocks = Kit.MixedBlocks(5, 1);
        var id = await Kit.BackupAsync(repo, blocks);
        var bad = Path.Combine(tmp.Path, "snapshots", "20200101-000000-0bad.json");
        File.WriteAllText(bad, "{ \"Format\": 1, \"Id\": \"20200101-000000-0bad\", \"Disks\": [ {");

        var list = repo.ListSnapshots();
        Assert.Single(list);
        Assert.Equal(new[] { "20200101-000000-0bad" }, repo.DamagedSnapshots);
        await Assert.ThrowsAsync<RepoException>(() => repo.PruneAsync());
        var v = await repo.VerifyAsync();
        Assert.Contains("20200101-000000-0bad", v.AffectedSnapshots);

        Assert.Equal(1, await repo.DeleteSnapshotsAsync(["20200101-000000-0bad"]));
        await repo.PruneAsync();
        await Kit.AssertRestoresAsync(repo, id, blocks);
    }

    [Fact]
    public async Task PinAndNotePersistAndValidateIds()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var id = await Kit.BackupAsync(repo, Kit.MixedBlocks(3, 1));
        repo.SetPinned(id, true);
        repo.SetNote(id, "  vor dem Grafiktreiber-Update ");
        var info = repo.ListSnapshots().Single();
        Assert.True(info.Pinned);
        Assert.Equal("vor dem Grafiktreiber-Update", info.Note);
        repo.SetNote(id, " ");
        Assert.Null(repo.ListSnapshots().Single().Note);
        Assert.Throws<ArgumentException>(() => repo.SetPinned(@"..\gimbo-repo", true));
        Assert.Throws<RepoException>(() => repo.SetPinned("20200101-000000-abcd", true));
    }

    [Fact]
    public async Task LockingTwoWritersForeignAndStaleLocks()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var id = await Kit.BackupAsync(repo, Kit.MixedBlocks(3, 1));

        using (var w = repo.BeginWrite())
        {
            Assert.Throws<RepoLockedException>(() => repo.BeginWrite());
            using var other = Kit.Open(tmp.Path);
            Assert.Throws<RepoLockedException>(() => other.BeginWrite());
            await Assert.ThrowsAsync<RepoLockedException>(() => other.PruneAsync());
            // Lesen geht weiter, Anheften auch (dieser Prozess hält die Sperre, Sicherung legt nur Neues an)
            await Kit.AssertRestoresAsync(other, id, Kit.MixedBlocks(3, 1));
            other.SetPinned(id, true);
            w.Abort();
        }
        Assert.False(File.Exists(Path.Combine(tmp.Path, "lock")));

        // Sperre eines anderen Rechners (z. B. nach Stromausfall liegen geblieben)
        string lockPath = Path.Combine(tmp.Path, "lock");
        WriteLock(lockPath, "ANDERER-PC", 4242);
        var ex = Assert.Throws<RepoLockedException>(() => repo.BeginWrite());
        Assert.Contains("ANDERER-PC", ex.Message);
        Assert.Contains(tmp.Path, ex.Message); // sagt, in welchem Ordner die Sperrdatei zu löschen ist
        using (var w = repo.BeginWrite(takeOverForeignLock: true)) w.Abort();
        Assert.False(File.Exists(lockPath));

        // veraltete Sperre dieses Rechners: Prozess läuft nicht mehr → wird übernommen
        WriteLock(lockPath, Environment.MachineName, FindUnusedPid());
        using (var w = repo.BeginWrite()) w.Abort();

        // leere Sperrdatei (Absturz beim Anlegen) → übernommen
        File.WriteAllBytes(lockPath, []);
        using (var w = repo.BeginWrite()) w.Abort();
    }

    private static void WriteLock(string path, string machine, int pid)
    {
        var info = new RepoLockInfo { Machine = machine, ProcessId = pid, ProcessStart = DateTime.UtcNow.AddHours(-3), Purpose = "Sicherung", Created = DateTime.UtcNow.AddHours(-3) };
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(info, GimboJson.Default.RepoLockInfo));
    }

    private static int FindUnusedPid()
    {
        for (int pid = 0x7FFF0; ; pid += 4)
        {
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById(pid);
            }
            catch (ArgumentException)
            {
                return pid;
            }
        }
    }

    [Fact]
    public async Task CommitValidatesReferences()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        using var w = repo.BeginWrite();
        var r = await w.PutAsync(Kit.RandomBytes(1000, 1));
        await Assert.ThrowsAsync<ArgumentException>(async () => await w.PutBlockListAsync([new BlockRef(5, r.Id, r.Length), new BlockRef(5, r.Id, r.Length)]));
        await Assert.ThrowsAsync<RepoException>(async () => await w.PutBlockListAsync([new BlockRef(0, new ChunkId(1, 2), 10)]));
        var m = Kit.Manifest([new ChunkRef(new ChunkId(3, 4), 99)], 1, 99);
        Assert.Throws<RepoException>(() => w.Commit(m));
        var good = await w.PutBlockListAsync([new BlockRef(0, r.Id, r.Length)]);
        var id = w.Commit(Kit.Manifest(good, 1, 1000));
        Assert.Throws<InvalidOperationException>(() => w.Commit(Kit.Manifest(good, 1, 1000)));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await w.PutAsync(new byte[10]));
        Assert.Single(repo.ListSnapshots());
        Assert.Equal(id, repo.ListSnapshots()[0].Id);
    }

    [Fact]
    public void OpenCreateErrors()
    {
        using var tmp = new TempDir();
        Assert.False(Repository.Exists(tmp.Path));
        Assert.Throws<RepoException>(() => Repository.Open(tmp.Path, null));
        Kit.Create(tmp.Path).Dispose();
        Assert.True(Repository.Exists(tmp.Path));
        Assert.Throws<RepoException>(() => Kit.Create(tmp.Path));

        // Hauptdatei kaputt: Kopie springt ein
        File.WriteAllText(Path.Combine(tmp.Path, "gimbo-repo.json"), "{ kaputt");
        Kit.Open(tmp.Path).Dispose();
        File.WriteAllText(Path.Combine(tmp.Path, "gimbo-repo.json.bak"), "");
        Assert.Throws<RepoCorruptException>(() => Repository.Open(tmp.Path, null));
    }

    [Fact]
    public async Task ManifestJsonRoundTripsAllFields()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var id = await Kit.BackupAsync(repo, Kit.MixedBlocks(2, 1));
        var m = repo.LoadSnapshot(id);
        m.Meta["Quelle"] = "VSS";
        var json = JsonSerializer.Serialize(m, GimboJson.Default.SnapshotManifest);
        var back = JsonSerializer.Deserialize(json, GimboJson.Default.SnapshotManifest)!;
        Assert.Equal(json, JsonSerializer.Serialize(back, GimboJson.Default.SnapshotManifest));
        Assert.Equal(m.Disks[0].Partitions[0].BlockList, back.Disks[0].Partitions[0].BlockList);
        Assert.Equal(DateTimeKind.Utc, back.Created.Kind);
    }

    [Fact]
    public async Task ReaderRecoversAfterRepackInOtherInstance()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var keep = Kit.MixedBlocks(6, 1, size: 20_000);
        var a = await Kit.BackupAsync(repo, keep.Concat(Kit.MixedBlocks(30, 2, size: 20_000)).ToList(), parallel: 1);
        var b = await Kit.BackupAsync(repo, keep);
        // Leser ohne Lesemarke (z. B. schreibgeschütztes Ziel); mit Marke wartete das Aufräumen, siehe RobustnessTests
        using var reader = new ChunkReader(repo);
        _ = repo.Index; // geladen, bevor ein anderer Vorgang umpackt

        using (var other = Kit.Open(tmp.Path))
        {
            await other.DeleteSnapshotsAsync([a]);
            var r = await other.PruneAsync(new PruneOptions { RepackBelow = 0.99 });
            Assert.True(r.PacksDeleted + r.PacksRepacked > 0);
        }
        // alter Index zeigt auf gelöschte Packs: der Leser lädt neu und findet die Blöcke
        await Kit.AssertRestoresAsync(repo, b, keep);
    }

    [Fact]
    public async Task FullVerifyForgetsCorruptBlockSoNextBackupStoresItAgain()
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(20, 41);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var first = await Kit.BackupAsync(repo, blocks, parallel: 1);
        var id0 = repo.Codec.Hash(blocks[0]);
        Assert.True(repo.Index.TryGet(id0, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var bytes = File.ReadAllBytes(path);
        bytes[loc.Offset + RepoFormat.EntryHeaderSize + 100] ^= 0x5A;
        File.WriteAllBytes(path, bytes);

        Assert.False((await repo.VerifyAsync(VerifyLevel.Full)).Ok);
        Assert.False(repo.Index.Contains(id0), "beschädigter Block muss aus dem Index, sonst wird dagegen entdoppelt");

        var second = await Kit.BackupAsync(repo, blocks, parallel: 1);
        await Kit.AssertRestoresAsync(repo, second, blocks);
        var v = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: second);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
        // gleicher Inhalt, gleicher Schlüssel: auch der alte Stand ist wieder ganz
        await Kit.AssertRestoresAsync(repo, first, blocks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrTruncatedPackIsForgottenSoNextBackupStoresItAgain(bool truncate)
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(20, 43);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var first = await Kit.BackupAsync(repo, blocks, parallel: 1);
        Assert.True(repo.Index.GetPacks().Count > 1, "der Test braucht mehrere Packs");
        var id0 = repo.Codec.Hash(blocks[0]);
        Assert.True(repo.Index.TryGet(id0, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        if (truncate)
            using (var f = new FileStream(path, FileMode.Open)) f.SetLength(loc.Offset);
        else File.Delete(path);

        Assert.False((await repo.VerifyAsync(VerifyLevel.Quick)).Ok);
        Assert.False(repo.Index.Contains(id0), "fehlender Block muss aus dem Index, sonst wird dagegen entdoppelt");

        var second = await Kit.BackupAsync(repo, blocks, parallel: 1);
        await Kit.AssertRestoresAsync(repo, second, blocks);
        var v = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: second);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
    }

    [Fact]
    public async Task TruncatedPackForgetsBlocksOfDeletedSnapshotsToo()
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(20, 47);
        var kept = blocks.Take(10).ToList();
        using var repo = Kit.Create(tmp.Path);
        var old = await Kit.BackupAsync(repo, blocks, parallel: 1);
        await Kit.BackupAsync(repo, kept, parallel: 1);
        await repo.DeleteSnapshotsAsync([old]);
        // hinter den noch benötigten Blöcken abschneiden: dort liegen nur Blöcke des gelöschten Stands
        var keptIds = kept.Select(b => repo.Codec.Hash(b)).ToHashSet();
        Assert.True(repo.Index.TryGet(keptIds.First(), out var first));
        long end = keptIds.Select(id => { repo.Index.TryGet(id, out var l); return l; }).Where(l => l.Pack == first.Pack).Max(l => l.EntryEnd);
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(first.Pack).Name);
        var dead = blocks.Select(b => repo.Codec.Hash(b)).First(id => repo.Index.TryGet(id, out var l) && l.Pack == first.Pack && l.Offset >= end);
        using (var f = new FileStream(path, FileMode.Open)) f.SetLength(end);

        Assert.False((await repo.VerifyAsync(VerifyLevel.Quick)).Ok);
        Assert.False(repo.Index.Contains(dead), "Block hinter dem Ende muss aus dem Index, sonst entdoppelt die nächste Sicherung dagegen");
        var again = await Kit.BackupAsync(repo, blocks, parallel: 1);
        await Kit.AssertRestoresAsync(repo, again, blocks);
    }

    [Fact]
    public async Task TheOnlyPackMissingIsForgottenToo()
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(5, 46);
        using var repo = Kit.Create(tmp.Path);
        await Kit.BackupAsync(repo, blocks, parallel: 1);
        Assert.Single(repo.Index.GetPacks());
        var id0 = repo.Codec.Hash(blocks[0]);
        Assert.True(repo.Index.TryGet(id0, out var loc));
        File.Delete(RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name));

        Assert.False((await repo.VerifyAsync(VerifyLevel.Quick)).Ok);
        Assert.False(repo.Index.Contains(id0));
        var second = await Kit.BackupAsync(repo, blocks, parallel: 1);
        await Kit.AssertRestoresAsync(repo, second, blocks);
    }

    [Fact]
    public async Task AffectedSnapshotsReadEachSharedBlockListPartOnlyOnce()
    {
        using var tmp = new TempDir();
        var keep = Kit.MixedBlocks(10, 44);
        var other = Kit.MixedBlocks(10, 45);
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        for (int i = 0; i < 5; i++) await Kit.BackupAsync(repo, keep, parallel: 1); // fünf Stände, ein gemeinsamer Teil
        await Kit.BackupAsync(repo, other, parallel: 1);
        var keepIds = keep.Select(b => repo.Codec.Hash(b)).ToHashSet();
        var victim = other.Select(b => repo.Codec.Hash(b)).First(id => !keepIds.Contains(id));
        Assert.True(repo.Index.TryGet(victim, out var loc));
        string path = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        var bytes = File.ReadAllBytes(path);
        bytes[loc.Offset + RepoFormat.EntryHeaderSize + 10] ^= 0x5A;
        File.WriteAllBytes(path, bytes);

        long before = repo.BlockListPartsRead;
        var v = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.False(v.Ok);
        Assert.Single(v.AffectedSnapshots);
        // zwei verschiedene Teile: je einmal im ersten Durchgang und einmal bei der Suche nach betroffenen Ständen
        Assert.Equal(4, repo.BlockListPartsRead - before);
    }

    [Fact]
    public async Task VerifyNewBlocksRemembersVerifiedPacksBetweenBackups()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var a = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 51));
        var v1 = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: a, onlyNewSinceLastFullVerify: true);
        Assert.True(v1.Ok, string.Join("\n", v1.Problems));
        Assert.Equal(0, v1.ChunksSkipped);
        Assert.Null(repo.LastFullVerify); // nur ein Stand geprüft: keine vollständige Prüfung

        var b = await Kit.BackupAsync(repo, Kit.MixedBlocks(20, 51).Concat(Kit.MixedBlocks(5, 52)).ToList());
        var v2 = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: b, onlyNewSinceLastFullVerify: true);
        Assert.True(v2.Ok, string.Join("\n", v2.Problems));
        Assert.True(v2.ChunksSkipped > 0, "Packs aus der ersten Prüfung werden übersprungen");
        Assert.True(v2.ChunksChecked < v1.ChunksChecked);
        Assert.Null(repo.LastFullVerify);
    }
}

using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Tests.Repo;

public class RobustnessTests
{
    private static List<byte[]> Distinct(int count, int seed, int size = 20_000) =>
        Enumerable.Range(0, count).Select(i => Kit.RandomBytes(size, seed * 1000 + i)).ToList();

    private static string ReadersDir(string folder) => Path.Combine(folder, "locks", "readers");

    [Fact]
    public async Task OpenReaderInOtherInstanceHoldsBackRetentionAndPrune()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var oldBlocks = Distinct(12, 1);
        var newBlocks = Distinct(12, 2);
        var a = await Kit.BackupAsync(repo, oldBlocks, created: DateTime.UtcNow.AddDays(-3));
        var b = await Kit.BackupAsync(repo, newBlocks);

        // verwaistes Pack (Absturz) und Temp-Datei: die Temp-Datei darf trotz Leser weg, das Pack erst ohne Leser
        var w = repo.BeginWrite();
        foreach (var x in Distinct(6, 3)) await w.PutAsync(x);
        w.SimulateCrash();
        foreach (var f in Kit.PackFiles(tmp.Path)) Kit.Age(f, TimeSpan.FromHours(2));
        var temp = Path.Combine(tmp.Path, "index", "x.idx.1234abcd.tmp");
        File.WriteAllText(temp, "halb");
        Kit.Age(temp, TimeSpan.FromHours(2));

        using (var other = Kit.Open(tmp.Path))
        using (var reader = other.OpenReader())
        {
            Assert.Single(Directory.GetFiles(ReadersDir(tmp.Path)));

            var keepOne = new RetentionPolicy { KeepLast = 1, KeepDaily = 0, KeepWeekly = 0, KeepMonthly = 0, KeepYearly = 0 };
            var ret = await repo.ApplyRetentionAsync(keepOne);
            Assert.True(ret.SkippedForReaders);
            Assert.Empty(ret.Deleted);
            Assert.Equal(2, repo.ListSnapshots().Count);

            // ausdrücklich gelöscht: Prune lässt die Packs trotzdem stehen, solange gelesen wird
            var manifestA = other.LoadSnapshot(a);
            await repo.DeleteSnapshotsAsync([a]);
            var packsBefore = Kit.PackFiles(tmp.Path).Length;
            var pr = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.FromMinutes(30) });
            Assert.True(pr.SkippedForReaders);
            Assert.NotEmpty(pr.Problems);
            Assert.Equal(0, pr.PacksDeleted + pr.PacksRepacked);
            Assert.Equal(0, pr.OrphanPacksDeleted); // ein Leser mit älterem Index könnte aus ihnen lesen
            Assert.Equal(1, pr.TempFilesDeleted);
            Assert.Equal(packsBefore, Kit.PackFiles(tmp.Path).Length);

            // der Leser liest den gelöschten Stand weiter vollständig
            var blocks = await reader.ReadBlockListAsync(manifestA.Disks[0].Partitions[0].BlockList);
            Assert.Equal(oldBlocks.Count, blocks.Count);
            foreach (var bl in blocks)
            {
                var buf = new byte[bl.Length];
                await reader.ReadAsync(new ChunkRef(bl.Id, bl.Length), buf);
                Assert.True(oldBlocks[(int)bl.Index].AsSpan().SequenceEqual(buf));
            }
        }

        // Leser fertig: jetzt wird aufgeräumt
        Assert.Empty(Directory.GetFiles(ReadersDir(tmp.Path)));
        var after = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.FromMinutes(30) });
        Assert.False(after.SkippedForReaders);
        Assert.True(after.OrphanPacksDeleted > 0);
        Assert.True(after.PacksDeleted > 0);
        await Kit.AssertRestoresAsync(repo, b, newBlocks);
    }

    [Fact]
    public async Task StaleReaderMarkerFromCrashIsIgnoredAndRemoved()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var a = await Kit.BackupAsync(repo, Distinct(8, 1));
        var b = await Kit.BackupAsync(repo, Distinct(8, 2));
        Directory.CreateDirectory(ReadersDir(tmp.Path));
        string stale = Path.Combine(ReadersDir(tmp.Path), "0123456789abcdef0123456789abcdef.reader");
        File.WriteAllText(stale, "{}"); // liegen geblieben (Stromausfall): niemand hält sie offen

        await repo.DeleteSnapshotsAsync([a]);
        var pr = await repo.PruneAsync();
        Assert.False(pr.SkippedForReaders);
        Assert.True(pr.PacksDeleted > 0);
        Assert.False(File.Exists(stale));
        await Kit.AssertRestoresAsync(repo, b, Distinct(8, 2));
    }

    [Fact]
    public void UndeletableReaderMarkerCountsAsLiveUntilVeryOld()
    {
        // Marke eines anderen PCs auf dem NAS: Löschen scheitert mit „Zugriff verweigert“ (hier über Schreibschutz nachgestellt)
        using var tmp = new TempDir();
        Directory.CreateDirectory(ReadersDir(tmp.Path));
        string marker = Path.Combine(ReadersDir(tmp.Path), "0123456789abcdef0123456789abcdef.reader");
        File.WriteAllText(marker, "{}");
        File.SetAttributes(marker, FileAttributes.ReadOnly);
        try
        {
            Assert.Equal(1, ReaderMarker.CountLive(tmp.Path));
            File.SetAttributes(marker, FileAttributes.Normal);
            File.SetLastWriteTimeUtc(marker, DateTime.UtcNow - ReaderMarker.DeniedMaxAge - TimeSpan.FromHours(1));
            File.SetAttributes(marker, FileAttributes.ReadOnly);
            Assert.Equal(0, ReaderMarker.CountLive(tmp.Path));
            Assert.True(File.Exists(marker));
        }
        finally
        {
            File.SetAttributes(marker, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task UnreadableIndexFolderIsAnErrorNotAnEmptyIndex()
    {
        // ein Netzfehler beim Auflisten darf nicht „kein Index“ heißen: sonst baute das Aufräumen alles neu auf und eine Sicherung legte alles noch einmal ab
        using var tmp = new TempDir();
        using (var repo = Kit.Create(tmp.Path))
            await Kit.BackupAsync(repo, Kit.MixedBlocks(5, 61));
        string index = Path.Combine(tmp.Path, RepoFormat.IndexDir), aside = index + "-weg";
        Directory.Move(index, aside);
        File.WriteAllText(index, "kein Ordner"); // Auflisten scheitert, ohne dass der Ordner fehlt
        try
        {
            using var repo = Kit.Open(tmp.Path);
            Assert.ThrowsAny<IOException>(() => repo.ListIndexFiles());
        }
        catch (IOException) { } // oder schon das Öffnen scheitert: beides besser als ein leerer Index
        finally
        {
            File.Delete(index);
            Directory.Move(aside, index);
        }
    }

    [Fact]
    public async Task VanishedStoreIsAnErrorNotAnEmptyIndex()
    {
        // abgezogenes Laufwerk: das Auflisten meldet „nicht gefunden“, das darf kein leerer Index werden
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        await Kit.BackupAsync(repo, Kit.MixedBlocks(5, 62));
        string index = Path.Combine(tmp.Path, RepoFormat.IndexDir), aside = tmp.Path + "-weg";
        Directory.CreateDirectory(aside);
        Directory.Move(index, Path.Combine(aside, "index"));
        foreach (var f in Directory.GetFiles(tmp.Path, RepoFormat.ConfigFile + "*")) File.Move(f, Path.Combine(aside, Path.GetFileName(f)));
        try
        {
            Assert.ThrowsAny<IOException>(() => repo.ListIndexFiles());
        }
        finally
        {
            foreach (var f in Directory.GetFiles(aside)) File.Move(f, Path.Combine(tmp.Path, Path.GetFileName(f)));
            Directory.Move(Path.Combine(aside, "index"), index);
            Directory.Delete(aside);
        }
    }

    [Fact]
    public void UnreachableStoreCountsAsSomeoneReading()
    {
        // Directory.Exists sagt bei jedem Fehler „nein“: ein getrenntes Laufwerk hieße sonst „niemand liest“
        using var tmp = new TempDir();
        Assert.Equal(1, ReaderMarker.CountLive(Path.Combine(tmp.Path, "getrennt")));
        Assert.Equal(0, ReaderMarker.CountLive(tmp.Path)); // Speicher da, nur noch nie gelesen
    }

    [Fact]
    public async Task PackMissingForAMomentIsFoundAgainBySameReader()
    {
        // ein kurzer Aussetzer darf nicht bis zum Schließen als „Pack fehlt“ gelten (Rettungsumgebung hält den Leser offen)
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(5, 63);
        using var repo = Kit.Create(tmp.Path);
        await Kit.BackupAsync(repo, blocks);
        var id = repo.Codec.Hash(blocks[0]);
        Assert.True(repo.Index.TryGet(id, out var loc));
        string pack = RepoFormat.PackPath(tmp.Path, repo.Index.GetPack(loc.Pack).Name);
        using var reader = repo.OpenReader();
        File.Move(pack, pack + ".weg");
        Assert.False(reader.Has(id));
        File.Move(pack + ".weg", pack);
        Assert.True(reader.Has(id));
    }

    [Fact]
    public void UnlistableReadersFolderCountsAsSomeoneReading()
    {
        // Netzwerkfehler oder fehlende Rechte beim Auflisten: sonst räumte das Aufräumen Packs weg, die ein anderer PC gerade liest
        using var tmp = new TempDir();
        var dir = Directory.CreateDirectory(ReadersDir(tmp.Path));
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        var deny = new System.Security.AccessControl.FileSystemAccessRule(id.User!, System.Security.AccessControl.FileSystemRights.ListDirectory,
                                                                          System.Security.AccessControl.AccessControlType.Deny);
        var sec = dir.GetAccessControl();
        sec.AddAccessRule(deny);
        dir.SetAccessControl(sec);
        try
        {
            Assert.Equal(1, ReaderMarker.CountLive(tmp.Path));
        }
        finally
        {
            sec = dir.GetAccessControl();
            sec.RemoveAccessRule(deny);
            dir.SetAccessControl(sec);
        }
    }

    /// <summary>Lage aller Einträge eines Packs (Offset aufsteigend) laut Index.</summary>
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebuildSkipsDamagedHeaderAndFindsFollowingEntries(bool encrypted)
    {
        using var tmp = new TempDir();
        string? pw = encrypted ? Kit.Password : null;
        var blocks = Distinct(30, 4);
        string pack;
        long total;
        ChunkId damaged;
        using (var repo = Kit.Create(tmp.Path, pw, packSize: 256 * 1024))
        {
            await Kit.BackupAsync(repo, blocks, parallel: 1);
            total = repo.Index.UniqueCount;
            pack = BiggestPack(repo);
            var entries = EntriesOf(repo, pack);
            Assert.True(entries.Count >= 5);
            (damaged, var loc) = entries[2];
            // Eintragskopf mitten im Pack zerstören
            string path = RepoFormat.PackPath(tmp.Path, pack);
            var bytes = File.ReadAllBytes(path);
            bytes[loc.Offset + 22] ^= 0x5A;
            File.WriteAllBytes(path, bytes);
        }
        foreach (var f in Kit.IndexFiles(tmp.Path)) File.Delete(f);

        using var again = Kit.Open(tmp.Path, pw);
        var res = await again.RebuildIndexAsync();
        Assert.NotEmpty(res.Problems);
        // nur der eine Eintrag fehlt, alles dahinter im selben Pack ist wieder da
        Assert.Equal(total - 1, res.ChunksIndexed);
        Assert.False(again.Index.Contains(damaged));
    }

    [Fact]
    public async Task LostReplyAfterManifestRenameDoesNotWriteTheSnapshotTwice()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        bool failed = false;
        repo.AfterManifestWritten = _ =>
        {
            if (failed) return;
            failed = true;
            throw new IOException("Der angegebene Netzwerkname ist nicht mehr verfügbar.");
        };
        string id = await Kit.BackupAsync(repo, Distinct(3, 8));
        Assert.True(failed);
        Assert.Equal([id], repo.ListSnapshots().Select(s => s.Id));
    }

    [Fact]
    public async Task IndexFileUnreadableAtLoadIsReadAgainLater()
    {
        // Rettung hält Speicher und Leser die ganze Sitzung offen: ein Aussetzer beim Laden darf nicht bis zum Schluss „Blöcke fehlen“ heißen
        using var tmp = new TempDir();
        var blocks = Distinct(5, 7);
        using (var w = Kit.Create(tmp.Path)) await Kit.BackupAsync(w, blocks);
        string idxFile = Kit.IndexFiles(tmp.Path)[0];
        using var repo = Kit.Open(tmp.Path);
        repo.IndexRetryAfter = TimeSpan.FromSeconds(1);
        var id = repo.Codec.Hash(blocks[0]);
        using (new FileStream(idxFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.NotEmpty(repo.IndexProblems);
        using var reader = repo.OpenReader();
        Assert.False(reader.Has(id)); // gleich danach noch nicht neu geladen
        await Task.Delay(TimeSpan.FromSeconds(1.2));
        Assert.True(reader.Has(id));
        Assert.Empty(repo.IndexProblems);
    }

    [Fact]
    public async Task VerifyRunsOnceWhenAnIndexFileStaysUnreadable()
    {
        // eine Indexdatei ist dauerhaft kaputt: die volle Prüfung meldet das, liest aber nicht alles ein zweites Mal
        using var tmp = new TempDir();
        using (var w = Kit.Create(tmp.Path))
        {
            await Kit.BackupAsync(w, Distinct(6, 21));
            await Kit.BackupAsync(w, Distinct(6, 22));
        }
        var files = Kit.IndexFiles(tmp.Path);
        Assert.True(files.Length >= 2);
        File.WriteAllBytes(files[^1], new byte[300]);
        long Reads(TimeSpan retry)
        {
            using var repo = Kit.Open(tmp.Path);
            repo.IndexRetryAfter = retry;
            Assert.NotEmpty(repo.IndexProblems);
            long before = repo.BlockListPartsRead;
            var v = repo.VerifyAsync(VerifyLevel.Full).GetAwaiter().GetResult();
            Assert.False(v.Ok);
            return repo.BlockListPartsRead - before;
        }
        Assert.Equal(Reads(TimeSpan.FromHours(1)), Reads(TimeSpan.Zero));
    }

    [Fact]
    public async Task RebuildKeepsOldEntriesWhenPackSizeCannotBeRead()
    {
        // Aussetzer beim Neuaufbau: weder Größe noch Inhalt eines Packs lesbar, der alte Index beschreibt es aber
        using var tmp = new TempDir();
        var blocks = Distinct(40, 6);
        string id, pack;
        long total;
        using (var repo = Kit.Create(tmp.Path, packSize: 4L << 20))
        {
            id = await Kit.BackupAsync(repo, blocks, parallel: 1);
            total = repo.Index.UniqueCount;
            pack = BiggestPack(repo);
        }
        string packPath = RepoFormat.PackPath(tmp.Path, pack);
        using (new FileStream(packPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            using var repo = Kit.Open(tmp.Path);
            repo.PackLength = p => p.Equals(packPath, StringComparison.OrdinalIgnoreCase) ? 0 : new FileInfo(p).Length;
            var res = await repo.RebuildIndexAsync();
            Assert.Equal(total, res.ChunksIndexed);
        }
        using (var repo = Kit.Open(tmp.Path)) await Kit.AssertRestoresAsync(repo, id, blocks);
    }

    [Fact]
    public async Task RebuildKeepsEntriesWhenPackIsPartlyUnreadable()
    {
        using var tmp = new TempDir();
        var blocks = Distinct(150, 5);
        string id, pack;
        long total;
        uint lockAt;
        using (var repo = Kit.Create(tmp.Path, packSize: 4L << 20))
        {
            repo.WriteBufferSize = 1 << 20;
            id = await Kit.BackupAsync(repo, blocks, parallel: 1);
            total = repo.Index.UniqueCount;
            pack = BiggestPack(repo);
            var entries = EntriesOf(repo, pack);
            Assert.True(entries[^1].Loc.Offset > 2 << 20, "Pack groß genug für den Test");
            lockAt = entries[^1].Loc.Offset;
        }
        string packPath = RepoFormat.PackPath(tmp.Path, pack);
        // eine kaputte (unlesbare) alte Indexdatei dazu
        string brokenIdx = Path.Combine(tmp.Path, "index", "fedcba9876543210fedcba9876543210.idx");
        var copy = File.ReadAllBytes(Kit.IndexFiles(tmp.Path)[0]);
        copy[copy.Length / 2] ^= 0xFF;
        File.WriteAllBytes(brokenIdx, copy);

        // Ende des Packs unlesbar (Lesefehler beim Scannen), alte Indexdatei vorhanden
        using (var holder = new FileStream(packPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            holder.Lock(lockAt, 64);
            using var repo = Kit.Open(tmp.Path);
            var res = await repo.RebuildIndexAsync();
            // was der Scan nicht lesen konnte, kommt aus dem alten Index: nichts geht verloren
            Assert.Equal(total, res.ChunksIndexed);
            Assert.Contains(res.Problems, p => p.Contains("fedcba9876543210fedcba9876543210"));
            Assert.True(File.Exists(brokenIdx), "unlesbare alte Indexdatei bleibt, solange ein Pack nicht ganz lesbar war");
            holder.Unlock(lockAt, 64);
        }
        using (var repo = Kit.Open(tmp.Path))
        {
            await Kit.AssertRestoresAsync(repo, id, blocks);
            // nun ohne alte Indexdateien und wieder mit Lesefehler: was vor der Stelle steht, bleibt erhalten
            foreach (var f in Kit.IndexFiles(tmp.Path)) File.Delete(f);
            using var holder = new FileStream(packPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            holder.Lock(lockAt, 64);
            var res = await repo.RebuildIndexAsync();
            Assert.Contains(repo.Index.GetPacks(), p => p.Name == pack);
            Assert.True(EntriesOf(repo, pack).Count > 40, "Einträge vor dem Lesefehler bleiben");
            holder.Unlock(lockAt, 64);
        }
    }

    [Fact]
    public async Task LostLockAbortsCommitAndIndexWrites()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        repo.IndexEveryPacks = 1000;
        var w = repo.BeginWrite();
        var refs = new List<BlockRef>();
        var blocks = Distinct(10, 6);
        for (int i = 0; i < blocks.Count; i++)
        {
            var r = await w.PutAsync(blocks[i]);
            refs.Add(new BlockRef(i, r.Id, r.Length));
        }
        var list = await w.PutBlockListAsync(refs);
        int indexFiles = Kit.IndexFiles(tmp.Path).Length;

        w.SimulateLockLoss();
        // ein anderer Vorgang übernimmt die (verschwundene) Sperre
        using (var other = Kit.Open(tmp.Path))
        using (var ow = other.BeginWrite())
        {
            Assert.ThrowsAny<RepoException>(() => w.Commit(Kit.Manifest(list, blocks.Count, blocks.Sum(b => (long)b.Length))));
            Assert.Equal(indexFiles, Kit.IndexFiles(tmp.Path).Length);
            Assert.Empty(Directory.GetFiles(Path.Combine(tmp.Path, "snapshots"), "*.json"));
            w.Abort();
            Assert.Equal(indexFiles, Kit.IndexFiles(tmp.Path).Length);
            Assert.True(File.Exists(Path.Combine(tmp.Path, "lock")), "die Sperre des anderen bleibt");
            ow.Abort();
        }
    }

    [Fact]
    public async Task AbortWithoutIndexFileDoesNotLeaveChunksForDedup()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        repo.IndexEveryPacks = 1000;
        var first = await Kit.BackupAsync(repo, Distinct(4, 7));
        var blocks = Distinct(12, 8, size: 70_000); // jeder Block füllt ein Pack

        string indexDir = Path.Combine(tmp.Path, "index");
        string moved = Path.Combine(tmp.Path, "index-weg");
        using (var w = repo.BeginWrite())
        {
            foreach (var b in blocks) await w.PutAsync(b);
            // Indexdatei beim Abbrechen nicht schreibbar (z. B. Ziel voll)
            Directory.Move(indexDir, moved);
            File.WriteAllText(indexDir, "kein Ordner");
            w.Abort();
        }
        File.Delete(indexDir);
        Directory.Move(moved, indexDir);

        // neuer Lauf darf nicht gegen die Packs ohne Index entdoppeln
        string id;
        using (var w = repo.BeginWrite())
        {
            var refs = new List<BlockRef>();
            for (int i = 0; i < blocks.Count; i++)
            {
                var r = await w.PutAsync(blocks[i]);
                refs.Add(new BlockRef(i, r.Id, r.Length));
            }
            Assert.Equal(0, w.DedupChunks);
            var list = await w.PutBlockListAsync(refs);
            id = w.Commit(Kit.Manifest(list, blocks.Count, blocks.Sum(b => (long)b.Length)));
        }
        using var fresh = Kit.Open(tmp.Path);
        var v = await fresh.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
        await Kit.AssertRestoresAsync(fresh, id, blocks);
        await Kit.AssertRestoresAsync(fresh, first, Distinct(4, 7));
    }

    [Theory]
    [InlineData("gimbo-repo.json")]
    [InlineData("gimbo-repo.json.bak")]
    public async Task FailedPasswordChangeKeepsOnlyOldPassword(string readOnlyFile)
    {
        using var tmp = new TempDir();
        var blocks = Kit.MixedBlocks(3, 1);
        string id;
        string path = Path.Combine(tmp.Path, readOnlyFile);
        using (var repo = Kit.Create(tmp.Path, "alt"))
        {
            id = await Kit.BackupAsync(repo, blocks);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                Assert.ThrowsAny<IOException>(() => repo.ChangePassword("neu", iterations: 1000));
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }
        Assert.Throws<WrongPasswordException>(() => Repository.Open(tmp.Path, "neu"));
        using var again = Kit.Open(tmp.Path, "alt");
        await Kit.AssertRestoresAsync(again, id, blocks);
    }
}

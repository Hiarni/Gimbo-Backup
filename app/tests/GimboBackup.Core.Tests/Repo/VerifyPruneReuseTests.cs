using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Tests.Repo;

/// <summary>„Nur Neues prüfen“ merkt sich nur ganz gelesene Packs; Prüfen und Aufräumen lesen gleiche Teile von Blocklisten nur einmal.</summary>
public class VerifyPruneReuseTests
{
    private static List<byte[]> Distinct(int count, int seed, int size = 20_000) =>
        Enumerable.Range(0, count).Select(i => Kit.RandomBytes(size, seed * 1000 + i)).ToList();

    /// <summary>Abgebrochener Lauf: Blöcke fertiger Packs stehen im Index, ohne dass ein Stand sie braucht; liefert die Blöcke des ersten solchen Packs.</summary>
    private static async Task<List<byte[]>> AbortedRunAsync(Repository repo, IReadOnlyList<byte[]> blocks)
    {
        using (var w = repo.BeginWrite())
        {
            foreach (var x in blocks) await w.PutAsync(x);
            w.Abort();
        }
        Assert.True(repo.Index.TryGet(repo.Codec.Hash(blocks[0]), out var first));
        var inPack = blocks.Where(b => repo.Index.TryGet(repo.Codec.Hash(b), out var l) && l.Pack == first.Pack).ToList();
        Assert.True(inPack.Count >= 6, "Blöcke im Pack: " + inPack.Count);
        return inPack;
    }

    private static void FlipByte(string folder, Repository repo, ChunkId id)
    {
        Assert.True(repo.Index.TryGet(id, out var loc));
        string pack = RepoFormat.PackPath(folder, repo.Index.GetPack(loc.Pack).Name);
        using var fs = new FileStream(pack, FileMode.Open, FileAccess.ReadWrite);
        long pos = loc.Offset + RepoFormat.EntryHeaderSize + loc.StoredLength / 2;
        fs.Position = pos;
        int b = fs.ReadByte();
        fs.Position = pos;
        fs.WriteByte((byte)(b ^ 0x10));
    }

    [Fact]
    public async Task OnlyNewVerifyFindsDamageInPartOfPackTheSnapshotDoesNotUse()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 256 * 1024);
        var pack = await AbortedRunAsync(repo, Distinct(30, 31));

        // zweiter Lauf braucht nur die erste Hälfte (entdoppelt gegen das Pack des abgebrochenen Laufs)
        var first = pack.Take(pack.Count / 2).ToList();
        var second = pack.Skip(pack.Count / 2).ToList();
        var s2 = await Kit.BackupAsync(repo, first);
        var damaged = repo.Codec.Hash(second[1]);
        FlipByte(tmp.Path, repo, damaged);

        // die Prüfung nur des neuen Stands liest das ganze Pack: der Schaden fällt auf, betrifft den Stand aber nicht
        var v2 = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s2, onlyNewSinceLastFullVerify: true);
        Assert.False(v2.Ok);
        Assert.Contains(v2.Problems, p => p.Chunk == damaged);
        Assert.Empty(v2.AffectedSnapshots);
        await Kit.AssertRestoresAsync(repo, s2, first);

        // dritter Lauf braucht die zweite Hälfte: der beschädigte Block wird neu gespeichert statt entdoppelt
        var s3 = await Kit.BackupAsync(repo, second);
        var v3 = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s3, onlyNewSinceLastFullVerify: true);
        Assert.True(v3.Ok, string.Join("\n", v3.Problems));
        await Kit.AssertRestoresAsync(repo, s3, second);
        await Kit.AssertRestoresAsync(repo, s2, first);
    }

    [Fact]
    public async Task OnlyNewVerifyHealsDamagedBlockListOfOldPack()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path);
        var blocks = Distinct(20, 41);
        var a = await Kit.BackupAsync(repo, blocks);
        Assert.True((await repo.VerifyAsync(VerifyLevel.Full)).Ok); // Pack gilt als geprüft
        var part = repo.LoadSnapshot(a).Disks[0].Partitions[0].BlockList[0];
        FlipByte(tmp.Path, repo, part.Id);

        // gleicher Inhalt: der neue Stand verweist auf dieselbe, inzwischen beschädigte Liste
        var b = await Kit.BackupAsync(repo, blocks);
        var v = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: b, onlyNewSinceLastFullVerify: true);
        Assert.False(v.Ok);
        Assert.False(repo.Index.Contains(part.Id), "sonst entdoppelt jede weitere Sicherung gegen die kaputte Liste");
        var c = await Kit.BackupAsync(repo, blocks);
        foreach (var id in new[] { a, b, c }) await Kit.AssertRestoresAsync(repo, id, blocks);
        Assert.True((await repo.VerifyAsync(VerifyLevel.Full)).Ok);
    }

    [Fact]
    public async Task OnlyNewVerifyRemembersPackOnlyAfterReadingAllOfIt()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 256 * 1024);
        var pack = await AbortedRunAsync(repo, Distinct(30, 32));
        var first = pack.Take(pack.Count / 2).ToList();
        var second = pack.Skip(pack.Count / 2).ToList();

        var s2 = await Kit.BackupAsync(repo, first);
        var v2 = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s2, onlyNewSinceLastFullVerify: true);
        Assert.True(v2.Ok, string.Join("\n", v2.Problems));
        Assert.True(v2.ChunksChecked > pack.Count, "auch die nicht gebrauchten Einträge gelesen: " + v2.ChunksChecked);

        // danach gilt das Pack als geprüft: der nächste Stand liest nur noch seine eigene Blockliste
        var s3 = await Kit.BackupAsync(repo, second);
        var v3 = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s3, onlyNewSinceLastFullVerify: true);
        Assert.True(v3.Ok, string.Join("\n", v3.Problems));
        Assert.True(v3.ChunksSkipped >= second.Count, "übersprungen: " + v3.ChunksSkipped);
        Assert.True(v3.ChunksChecked <= 2, "gelesen: " + v3.ChunksChecked);
    }

    [Fact]
    public async Task VerifyOfOneSnapshotIgnoresDamageItDoesNotUse_AndDoesNotRememberThePack()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 256 * 1024);
        var pack = await AbortedRunAsync(repo, Distinct(30, 33));
        var first = pack.Take(pack.Count / 2).ToList();
        var second = pack.Skip(pack.Count / 2).ToList();
        var s2 = await Kit.BackupAsync(repo, first);
        FlipByte(tmp.Path, repo, repo.Codec.Hash(second[1]));

        // Prüfen eines einzelnen Stands (Seite „Wiederherstellen“): ein Schaden, den er nicht braucht, lässt sie nicht scheitern
        var v = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s2);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
        Assert.True(v.ChunksChecked <= first.Count + 2, "nur die eigenen Blöcke gelesen: " + v.ChunksChecked);

        // das Pack gilt danach nicht als geprüft: „nur Neues“ liest es ganz und findet den Schaden
        var n = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s2, onlyNewSinceLastFullVerify: true);
        Assert.False(n.Ok);
    }

    [Fact]
    public async Task VerifyOfOneSnapshotKeepsPacksVerifiedBefore()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 256 * 1024);
        var pack = await AbortedRunAsync(repo, Distinct(30, 34));
        var s2 = await Kit.BackupAsync(repo, pack.Take(pack.Count / 2).ToList());
        Assert.True((await repo.VerifyAsync(VerifyLevel.Full)).Ok);

        // Prüfen nur dieses Stands liest das Pack nicht ganz, vergisst aber nicht, dass es schon ganz geprüft ist
        Assert.True((await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s2)).Ok);
        var n = await repo.VerifyAsync(VerifyLevel.Full, onlySnapshotId: s2, onlyNewSinceLastFullVerify: true);
        Assert.True(n.Ok, string.Join("\n", n.Problems));
        Assert.True(n.ChunksChecked <= 2, "gelesen: " + n.ChunksChecked);
    }

    /// <summary>Stand mit <paramref name="count"/> Blöcken, die reihum auf die gegebenen Inhalte zeigen (große Blockliste).</summary>
    private static async Task<string> BackupRepeatedAsync(Repository repo, IReadOnlyList<byte[]> distinct, int count, Func<int, int> pick)
    {
        using var w = repo.BeginWrite();
        var stored = new List<ChunkRef>();
        foreach (var d in distinct) stored.Add(await w.PutAsync(d));
        var refs = new List<BlockRef>(count);
        long total = 0;
        for (int i = 0; i < count; i++)
        {
            var r = stored[pick(i)];
            refs.Add(new BlockRef(i, r.Id, r.Length));
            total += r.Length;
        }
        var list = await w.PutBlockListAsync(refs);
        return w.Commit(Kit.Manifest(list, count, total));
    }

    private static async Task AssertBlocksAsync(Repository repo, string id, int count, IReadOnlyList<byte[]> contents)
    {
        var byId = contents.ToDictionary(c => repo.Codec.Hash(c));
        using var reader = repo.OpenReader();
        var blocks = await reader.ReadBlockListAsync(repo.LoadSnapshot(id).Disks[0].Partitions[0].BlockList);
        Assert.Equal(count, blocks.Count);
        foreach (var bid in blocks.Select(b => b.Id).Distinct())
        {
            Assert.True(byId.TryGetValue(bid, out var expected), "unbekannter Block in " + id);
            var buf = new byte[expected!.Length];
            await reader.ReadAsync(new ChunkRef(bid, expected.Length), buf);
            Assert.Equal(expected, buf);
        }
    }

    [Fact]
    public async Task PruneAndVerifyReadSharedBlockListPartsOnce()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 1 << 20);
        const int count = 120_000; // gut zwei Teile Blockliste zu je 1 MiB
        var old = Distinct(8, 40, size: 10_000);
        var keep = Distinct(8, 41, size: 10_000);
        var extra = Distinct(1, 42, size: 10_000);
        var withExtra = keep.Concat(extra).ToList();

        var sOld = await Kit.BackupAsync(repo, old);
        var s1 = await BackupRepeatedAsync(repo, keep, count, i => i % keep.Count);
        // wie s1, nur der letzte Block anders: alle Teile bis auf den letzten gleich
        var s2 = await BackupRepeatedAsync(repo, withExtra, count, i => i == count - 1 ? keep.Count : i % keep.Count);
        var s3 = await BackupRepeatedAsync(repo, keep, count, i => i % keep.Count);

        var lists = new[] { s1, s2, s3 }.Select(s => repo.LoadSnapshot(s).Disks[0].Partitions[0].BlockList).ToList();
        Assert.True(lists[0].Count >= 2, "Blockliste in mehreren Teilen: " + lists[0].Count);
        Assert.Equal(lists[0].Select(r => r.Id), lists[2].Select(r => r.Id));
        int distinctParts = lists.SelectMany(l => l.Select(r => r.Id)).Distinct().Count();
        Assert.True(distinctParts < lists.Sum(l => l.Count));

        await repo.DeleteSnapshotsAsync([sOld]);
        long before = repo.BlockListPartsRead;
        var res = await repo.PruneAsync(new PruneOptions { OrphanMinAge = TimeSpan.Zero });
        Assert.Equal(distinctParts, repo.BlockListPartsRead - before);
        Assert.True(res.PacksDeleted + res.PacksRepacked > 0);
        Assert.True(res.ChunksRemoved >= old.Count, "entfernt: " + res.ChunksRemoved);

        // Benötigtes ist alles noch da, Unbenötigtes weg
        foreach (var x in old) Assert.False(repo.Index.Contains(repo.Codec.Hash(x)));
        foreach (var x in withExtra) Assert.True(repo.Index.Contains(repo.Codec.Hash(x)));
        foreach (var l in lists)
            foreach (var r in l) Assert.True(repo.Index.Contains(r.Id));

        before = repo.BlockListPartsRead;
        var v = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.True(v.Ok, string.Join("\n", v.Problems));
        Assert.Equal(distinctParts, repo.BlockListPartsRead - before);

        await AssertBlocksAsync(repo, s1, count, keep);
        await AssertBlocksAsync(repo, s2, count, withExtra);
        await AssertBlocksAsync(repo, s3, count, keep);
    }

    [Fact]
    public async Task VerifyStillMarksEverySnapshotThatSharesADamagedBlockList()
    {
        using var tmp = new TempDir();
        using var repo = Kit.Create(tmp.Path, packSize: 64 * 1024);
        var blocks = Distinct(6, 43);
        var a = await Kit.BackupAsync(repo, blocks);
        var b = await Kit.BackupAsync(repo, blocks);
        var c = await Kit.BackupAsync(repo, Distinct(3, 44));
        Assert.Equal(repo.LoadSnapshot(a).Disks[0].Partitions[0].BlockList.Select(r => r.Id),
            repo.LoadSnapshot(b).Disks[0].Partitions[0].BlockList.Select(r => r.Id));

        // ein Block, den beide Stände über dieselbe Blockliste brauchen, ist beschädigt
        FlipByte(tmp.Path, repo, repo.Codec.Hash(blocks[2]));
        var v = await repo.VerifyAsync(VerifyLevel.Full);
        Assert.False(v.Ok);
        Assert.Contains(a, v.AffectedSnapshots);
        Assert.Contains(b, v.AffectedSnapshots);
        Assert.DoesNotContain(c, v.AffectedSnapshots);

        // danach fehlt er im Index: schon beim Nachsehen der Verweise fällt er auf, der zweite Stand liest die Liste nicht neu
        Assert.False(repo.Index.Contains(repo.Codec.Hash(blocks[2])));
        var q = await repo.VerifyAsync(VerifyLevel.Quick);
        Assert.False(q.Ok);
        Assert.Contains(a, q.AffectedSnapshots);
        Assert.Contains(b, q.AffectedSnapshots);
        Assert.DoesNotContain(c, q.AffectedSnapshots);
    }
}

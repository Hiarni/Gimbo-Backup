using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

public class SyncTwoWayTests : SyncTestBase
{
    private BackupJob TwoWay(ConflictPolicy policy = ConflictPolicy.KeepBoth) => Job(SyncMode.TwoWay, s => s.Conflicts = policy);

    [Fact]
    public async Task FirstRun_MergesWithoutDeleting()
    {
        Write(Src, "links.txt", "L");
        Write(Dst, "rechts.txt", "R");
        Write(Src, "gleich.txt", "G");
        Write(Dst, "gleich.txt", "G");
        var job = TwoWay();
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(["gleich.txt", "links.txt", "rechts.txt"], Files(Src));
        Assert.Equal(["gleich.txt", "links.txt", "rechts.txt"], Files(Dst));
        Assert.True(File.Exists(SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0])));
        Assert.Equal(RunOutcome.Skipped, (await RunAsync(job)).Outcome);
    }

    [Theory]
    [InlineData(ConflictPolicy.KeepBoth)]
    [InlineData(ConflictPolicy.RightWins)]
    public async Task SourceGrowingWhileItsCopyStarts_IsNoConflictNextTime(ConflictPolicy policy)
    {
        // Protokolldatei: wächst zwischen dem Messen und dem Öffnen der Kopie, danach auch weiter
        Write(Src, "dienst.log", new string('a', 1000));
        long start = new FileInfo(P(Src, "dienst.log")).Length;
        var job = TwoWay(policy);
        bool grown = false;
        await Engine().RunAsync(job, null, new SyncRunOptions
        {
            OwnWrite = p =>
            {
                if (grown || !p.EndsWith("dienst.log", StringComparison.OrdinalIgnoreCase)) return;
                grown = true;
                File.AppendAllText(P(Src, "dienst.log"), new string('b', 10));
            },
        });
        Assert.True(grown);
        Assert.Equal(start + 10, new FileInfo(P(Dst, "dienst.log")).Length);
        File.AppendAllText(P(Src, "dienst.log"), new string('c', 10));
        await RunAsync(job);
        Assert.Equal(["dienst.log"], Files(Src));
        Assert.Equal(["dienst.log"], Files(Dst));
        Assert.Equal(start + 20, new FileInfo(P(Src, "dienst.log")).Length);
        Assert.Equal(start + 20, new FileInfo(P(Dst, "dienst.log")).Length);
    }

    [Fact]
    public async Task RemovingAPair_LaterPairKeepsItsOwnState()
    {
        // Paar 0 Docs, Paar 1 Fotos; links in Fotos gelöscht, dann Docs entfernt: Fotos (jetzt Paar 0) darf die Datei nicht zurückholen
        string docsL = P(Base, "docs-l"), docsR = P(Base, "docs-r"), fotoL = P(Base, "foto-l"), fotoR = P(Base, "foto-r");
        Write(docsL, "d.txt", "d");
        Write(fotoL, "a.jpg", "a");
        Write(fotoL, "b.jpg", "b");
        Directory.CreateDirectory(docsR);
        Directory.CreateDirectory(fotoR);
        var job = TwoWay();
        job.Sync.Pairs.Clear();
        job.Sync.Pairs.Add(new FolderPair { Source = docsL, Target = docsR });
        job.Sync.Pairs.Add(new FolderPair { Source = fotoL, Target = fotoR });
        await RunAsync(job);
        Assert.True(Exists(fotoR, "a.jpg"));
        File.Delete(P(fotoL, "a.jpg"));
        job.Sync.Pairs.RemoveAt(0);
        await RunAsync(job);
        Assert.False(Exists(fotoL, "a.jpg"));
        Assert.False(Exists(fotoR, "a.jpg"));
    }

    [Fact]
    public async Task StateUnderOldPairNumber_IsTakenOverOnce()
    {
        Write(Src, "a.txt", "a");
        Write(Src, "b.txt", "b");
        var job = TwoWay();
        await RunAsync(job);
        string now = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]), old = SyncState.LegacyPathFor(StateDir, job.Id, 0);
        File.Move(now, old);
        File.Delete(now + ".bak");
        File.Delete(P(Src, "a.txt"));
        await RunAsync(job);
        Assert.False(Exists(Dst, "a.txt"));
        Assert.True(File.Exists(now));
        Assert.False(File.Exists(old));
    }

    [Fact]
    public async Task RemovingAPairBeforeTakeover_LaterPairFindsItsOldNumberedState()
    {
        // noch nach Nummern benannt (vor dem ersten Lauf nach dem Update), dann Paar 0 entfernt: Paar 1 rückt auf 0
        string docsL = P(Base, "docs-l"), docsR = P(Base, "docs-r"), fotoL = P(Base, "foto-l"), fotoR = P(Base, "foto-r");
        Write(docsL, "d.txt", "d");
        Write(fotoL, "a.jpg", "a");
        Write(fotoL, "b.jpg", "b");
        Directory.CreateDirectory(docsR);
        Directory.CreateDirectory(fotoR);
        var job = TwoWay();
        job.Sync.Pairs.Clear();
        job.Sync.Pairs.Add(new FolderPair { Source = docsL, Target = docsR });
        job.Sync.Pairs.Add(new FolderPair { Source = fotoL, Target = fotoR });
        await RunAsync(job);
        for (int i = 0; i < 2; i++)
        {
            string now = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[i]);
            File.Move(now, SyncState.LegacyPathFor(StateDir, job.Id, i));
            File.Delete(now + ".bak");
        }
        File.Delete(P(fotoL, "a.jpg"));
        job.Sync.Pairs.RemoveAt(0);
        SyncState.DeleteOrphans(StateDir, job);
        // der Stand des entfernten Paars ist weg, sonst löschte er nach späterem Zurückstellen Neues
        Assert.False(File.Exists(SyncState.LegacyPathFor(StateDir, job.Id, 0)));
        Assert.True(File.Exists(SyncState.LegacyPathFor(StateDir, job.Id, 1)));
        await RunAsync(job);
        Assert.False(Exists(fotoL, "a.jpg"));
        Assert.False(Exists(fotoR, "a.jpg"));
        Assert.False(File.Exists(SyncState.LegacyPathFor(StateDir, job.Id, 1)));
    }

    [Fact]
    public async Task OutdatedNumberedStateOfTheSameFolders_IsNeverUsed()
    {
        // zwei Nummern-Dateien zu denselben Ordnern (Paar rückte einmal auf): nur die neuere zählt, danach sind beide weg
        Write(Src, "a.txt", "a");
        Write(Src, "b.txt", "b");
        var job = TwoWay();
        await RunAsync(job);
        string now = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]);
        string stale = SyncState.LegacyPathFor(StateDir, job.Id, 0), newer = SyncState.LegacyPathFor(StateDir, job.Id, 1);
        File.Copy(now, stale);
        File.Delete(P(Src, "a.txt"));
        // der alte Stand bleibt neben dem Stand unter neuem Namen nicht liegen
        SyncState.DeleteOrphans(StateDir, job);
        Assert.False(File.Exists(stale));
        File.Copy(now, stale);
        await RunAsync(job);
        Assert.False(File.Exists(stale));
        // Lage nach dem Update: alter Rest und aktueller Stand, beide nach Nummern; a.txt kam unverändert zurück
        await RunAsync(job);
        File.Move(now, newer);
        var old = SyncState.Read(newer);
        new SyncState(BothFiles(), old.LeftKey, old.RightKey, old.SavedUtc.AddDays(-90)).Save(stale);
        foreach (var bak in Directory.GetFiles(StateDir, "*.bak")) File.Delete(bak);
        Write(Src, "a.txt", "a");
        await RunAsync(job);
        Assert.True(Exists(Src, "a.txt"));
        Assert.True(Exists(Dst, "a.txt"));
        Assert.False(File.Exists(stale));
        Assert.False(File.Exists(newer));

        ScanTree BothFiles()
        {
            var info = new FileInfo(P(Dst, "b.txt"));
            var tree = new ScanTree("") { Items = new ScanEntry[3], ItemCount = 3, FileCount = 2 };
            tree.Items[0] = new ScanEntry { Name = "", Flags = ScanFlags.Directory, Parent = -1, ChildStart = 1, ChildCount = 2 };
            int i = 1;
            foreach (var n in new[] { "a.txt", "b.txt" })
                tree.Items[i++] = new ScanEntry { Name = n, Size = 1, WriteTicks = info.LastWriteTimeUtc.Ticks, CreateTicks = info.LastWriteTimeUtc.Ticks, Parent = 0 };
            return tree;
        }
    }

    [Fact]
    public async Task DamagedNumberedState_StopsNeitherTheRunNorTheCleanUp()
    {
        // Kopf heil, gepackter Inhalt kaputt
        Write(Src, "a.txt", "a");
        var job = TwoWay();
        await RunAsync(job);
        string now = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]), old = SyncState.LegacyPathFor(StateDir, job.Id, 3);
        var data = File.ReadAllBytes(now);
        for (int i = 8; i < data.Length; i++) data[i] = 0xFF;
        File.WriteAllBytes(old, data);
        SyncState.DeleteOrphans(StateDir, job);
        // auch ein so beschädigter eigener Stand: nur vereinigen
        File.WriteAllBytes(now, data);
        Write(Src, "b.txt", "b");
        Assert.Equal(RunOutcome.Success, (await RunAsync(job)).Outcome);
        Assert.True(Exists(Dst, "b.txt"));
    }

    [Fact]
    public void StateFileName_IgnoresSpellingOfTheFolders()
    {
        var id = Guid.NewGuid();
        var a = new FolderPair { Source = @"C:\Daten", Target = @"E:\Kopie", TargetVolumeId = @"\\?\Volume{1}\" };
        var b = new FolderPair { Source = @"c:\daten\", Target = @"E:\KOPIE\", TargetVolumeId = @"\\?\Volume{1}" };
        Assert.Equal(SyncState.PathFor(StateDir, id, a), SyncState.PathFor(StateDir, id, b));
        Assert.NotEqual(SyncState.PathFor(StateDir, id, a), SyncState.PathFor(StateDir, id, new FolderPair { Source = @"C:\Daten2", Target = @"E:\Kopie" }));
    }

    [Fact]
    public async Task DeleteOrphans_KeepsOnlyStatesOfCurrentPairs()
    {
        Write(Src, "a.txt", "a");
        var job = TwoWay();
        await RunAsync(job);
        string mine = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]);
        string gone = SyncState.PathFor(StateDir, job.Id, new FolderPair { Source = P(Base, "weg"), Target = P(Base, "weg2") });
        File.WriteAllText(gone, "x");
        File.WriteAllText(gone + ".bak", "x");
        SyncState.DeleteOrphans(StateDir, job);
        Assert.True(File.Exists(mine));
        Assert.False(File.Exists(gone));
        Assert.False(File.Exists(gone + ".bak"));
        job.Sync.Mode = SyncMode.Mirror;
        SyncState.DeleteOrphans(StateDir, job);
        Assert.False(File.Exists(mine));
    }

    [Fact]
    public async Task ChangesAndDeletionsOnBothSides()
    {
        Write(Src, "a.txt", "a");
        Write(Src, "b.txt", "b");
        Write(Src, "c.txt", "c");
        Write(Src, "d.txt", "d");
        Write(Src, "ordner\\x.txt", "x");
        var job = TwoWay();
        await RunAsync(job);
        Assert.Equal(5, Files(Dst).Count);

        Write(Src, "a.txt", "a links geändert", T0.AddHours(1));       // links geändert
        Write(Dst, "b.txt", "b rechts geändert", T0.AddHours(1));      // rechts geändert
        File.Delete(P(Src, "c.txt"));                                  // links gelöscht
        File.Delete(P(Dst, "d.txt"));                                  // rechts gelöscht
        Directory.Delete(P(Dst, "ordner"), true);                      // Ordner rechts gelöscht
        Write(Dst, "neu-rechts\\n.txt", "n");

        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("a links geändert", Read(Dst, "a.txt"));
        Assert.Equal("b rechts geändert", Read(Src, "b.txt"));
        Assert.False(Exists(Dst, "c.txt"));
        Assert.False(Exists(Src, "d.txt"));
        Assert.False(DirExists(Src, "ordner"));
        Assert.Equal("n", Read(Src, "neu-rechts\\n.txt"));
        Assert.Equal(Files(Src), Files(Dst));
        // Gelöschtes liegt auf der jeweiligen Seite in den Versionen
        Assert.Contains(VersionFiles(Dst), v => v.StartsWith("c "));
        Assert.Contains(VersionFiles(Src), v => v.StartsWith("d "));
        Assert.Contains(VersionFiles(Src), v => v.StartsWith("ordner\\x "));

        Assert.Equal(RunOutcome.Skipped, (await RunAsync(job)).Outcome);
    }

    [Fact]
    public async Task Conflict_KeepBoth()
    {
        Write(Src, "bericht.docx", "basis");
        var job = TwoWay(ConflictPolicy.KeepBoth);
        await RunAsync(job);
        Write(Src, "bericht.docx", "links", T0.AddHours(1));
        Write(Dst, "bericht.docx", "rechts!", T0.AddHours(2));
        var r = await RunAsync(job);
        Assert.Equal(1, r.Conflicts);
        var files = Files(Src);
        Assert.Equal(2, files.Count);
        Assert.Equal(files, Files(Dst));
        string conflict = files.Single(f => f != "bericht.docx");
        Assert.Contains("PC1", conflict);
        Assert.EndsWith(".docx", conflict);
        Assert.Equal("links", Read(Src, "bericht.docx"));
        Assert.Equal("links", Read(Dst, "bericht.docx"));
        Assert.Equal("rechts!", Read(Src, conflict));
        Assert.Equal("rechts!", Read(Dst, conflict));
        Assert.Equal(RunOutcome.Skipped, (await RunAsync(job)).Outcome);
    }

    [Fact]
    public async Task Conflict_KeepBoth_LongName()
    {
        string name = new string('n', 226) + ".txt";
        var job = TwoWay();
        Write(Src, name, "alt");
        await RunAsync(job, confirm: true);
        Write(Src, name, "links", T0.AddHours(3));
        Write(Dst, name, "rechts!", T0.AddHours(5));
        var r = await RunAsync(job, confirm: true);
        Assert.Equal((1, 0), (r.Conflicts, r.Failed));
        Assert.Equal(2, Files(Src).Count);
        Assert.Equal(Files(Src), Files(Dst));
        Assert.All(Files(Src), f => Assert.EndsWith(".txt", f));
    }

    [Fact]
    public async Task Conflict_KeepBoth_FailedCopy_LosesNeitherVersion()
    {
        // gleiche Größe und Zeit, anderer Inhalt: laut Stand auf keiner Seite geändert
        Write(Src, "a.txt", "basis");
        var job = Job(SyncMode.TwoWay, s => (s.Conflicts, s.Compare, s.Deletion) = (ConflictPolicy.KeepBoth, CompareMethod.Content, DeletionHandling.Permanent));
        await RunAsync(job);
        Write(Src, "a.txt", "links");
        Write(Dst, "a.txt", "recht");
        var plan = await Engine().PlanAsync(job, Log);
        using (new FileStream(P(Src, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r = await Engine().RunAsync(job, plan, new SyncRunOptions { Log = Log });
            Assert.True(r.ErrorCount > 0);
        }
        Assert.Equal("recht", Read(Dst, "a.txt")); // noch an ihrem Platz
        await RunAsync(job);
        var files = Files(Src);
        Assert.Equal(files, Files(Dst));
        Assert.Equal("links", Read(Src, "a.txt"));
        Assert.Equal("links", Read(Dst, "a.txt"));
        Assert.Equal("recht", Read(Src, files.Single(f => f != "a.txt")));
    }

    [Fact]
    public async Task Conflict_KeepBoth_DeletedConflictFileStaysDeleted()
    {
        Write(Src, "o\\a.txt", "basis");
        var job = TwoWay(ConflictPolicy.KeepBoth);
        await RunAsync(job);
        Write(Src, "o\\a.txt", "links", T0.AddHours(1));
        Write(Dst, "o\\a.txt", "rechts!", T0.AddHours(2));
        await RunAsync(job);
        string conflict = Files(Src).Single(f => f != "o\\a.txt");
        File.Delete(P(Src, conflict));
        await RunAsync(job);
        Assert.Equal(["o\\a.txt"], Files(Src));
        Assert.Equal(["o\\a.txt"], Files(Dst));
    }

    [Theory]
    [InlineData(ConflictPolicy.NewerWins, "rechts neuer")]
    [InlineData(ConflictPolicy.LeftWins, "links")]
    [InlineData(ConflictPolicy.RightWins, "rechts neuer")]
    public async Task Conflict_Policies(ConflictPolicy policy, string expected)
    {
        Write(Src, "x.txt", "basis");
        var job = TwoWay(policy);
        await RunAsync(job);
        Write(Src, "x.txt", "links", T0.AddHours(1));
        Write(Dst, "x.txt", "rechts neuer", T0.AddHours(3));
        var r = await RunAsync(job);
        Assert.Equal(1, r.Conflicts);
        Assert.Equal(expected, Read(Src, "x.txt"));
        Assert.Equal(expected, Read(Dst, "x.txt"));
        Assert.Single(Files(Src));
        // die unterlegene Fassung liegt in den Versionen
        var loserSide = expected == "links" ? Dst : Src;
        Assert.Single(VersionFiles(loserSide));
    }

    [Fact]
    public async Task FirstRun_FixedWinner_NewerKept_OlderInVersions()
    {
        // ohne Stand und mit „links gewinnt“ + endgültigem Löschen: die neuere rechte Fassung darf nicht verloren gehen
        Write(Src, "x.txt", "links alt", T0);
        Write(Dst, "x.txt", "rechts neuer", T0.AddHours(3));
        var job = Job(SyncMode.TwoWay, s => { s.Conflicts = ConflictPolicy.LeftWins; s.Deletion = DeletionHandling.Permanent; });
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("rechts neuer", Read(Src, "x.txt"));
        Assert.Equal("rechts neuer", Read(Dst, "x.txt"));
        Assert.Single(VersionFiles(Src), v => v.StartsWith("x "));
        Assert.Equal(RunOutcome.Skipped, (await RunAsync(job)).Outcome);
    }

    [Fact]
    public async Task DifferentButUnchangedSinceLastRun_NoConflictLoop()
    {
        Write(Src, "x.txt", "basis");
        var job = TwoWay();
        await RunAsync(job);
        // Stand von Hand so, als wären beide Seiten beim letzten Lauf mit diesen (verschiedenen) Zeiten abgeglichen worden
        File.SetLastWriteTimeUtc(P(Dst, "x.txt"), T0.AddMinutes(5));
        var plan = await Engine().PlanAsync(job, Log);
        Assert.Single(plan.Pairs[0].Actions); // ohne passenden Stand: rechts gilt als geändert
        var st = SyncState.Load(SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]), plan.Pairs[0].LeftKey, plan.Pairs[0].RightKey, null, out _)!;
        st.Tree.Items[st.Tree.Find("x.txt")].CreateTicks = T0.AddMinutes(5).Ticks;
        st.Save(SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]));
        var again = await Engine().PlanAsync(job, Log);
        Assert.Equal(0, again.Pairs[0].Totals.Conflicts);
        Assert.Empty(again.Pairs[0].Actions);
    }

    [Fact]
    public async Task DeletedOnOneSide_ModifiedOnOther_ModificationWins()
    {
        Write(Src, "x.txt", "basis");
        var job = TwoWay();
        await RunAsync(job);
        File.Delete(P(Src, "x.txt"));
        Write(Dst, "x.txt", "geändert", T0.AddHours(1));
        await RunAsync(job);
        Assert.Equal("geändert", Read(Src, "x.txt"));
        Assert.Equal("geändert", Read(Dst, "x.txt"));
    }

    [Fact]
    public async Task MoveOnOneSide_IsMovedOnOther()
    {
        WriteBytes(Src, "alt\\film.mkv", 100_000, 7);
        var job = TwoWay();
        await RunAsync(job);
        Directory.Move(P(Dst, "alt"), P(Dst, "neu"));
        var r = await RunAsync(job);
        Assert.Equal(1, r.Moved);
        Assert.Equal(0, r.BytesCopied);
        Assert.Equal(["neu\\film.mkv"], Files(Src));
        Assert.Equal(["neu\\film.mkv"], Files(Dst));
    }

    [Fact]
    public async Task CaseRename_IsTakenOverFromTheRenamingSide()
    {
        Write(Src, "Foto.JPG", "x");
        var job = TwoWay();
        await RunAsync(job);
        File.Move(P(Dst, "Foto.JPG"), P(Dst, "foto.jpg"));
        var r = await RunAsync(job);
        Assert.Equal(1, r.Renamed);
        Assert.Equal("foto.jpg", Path.GetFileName(Directory.GetFiles(Src).Single()));
    }

    [Fact]
    public async Task CaseDiffersFromTheStart_IsNeverRenamedLater()
    {
        // niemand hat umbenannt: die Seiten schreiben den Namen nur von Anfang an verschieden
        Write(Src, "Foto.JPG", "x");
        Write(Dst, "foto.jpg", "x");
        var job = TwoWay();
        await RunAsync(job);
        var r = await RunAsync(job);
        Assert.Equal(0, r.Renamed);
        Assert.Equal("Foto.JPG", Path.GetFileName(Directory.GetFiles(Src).Single()));
        Assert.Equal("foto.jpg", Path.GetFileName(Directory.GetFiles(Dst).Single()));
    }

    [Fact]
    public async Task FailedCaseRename_UserRenameIsKept()
    {
        Write(Src, "Foto.JPG", "x");
        var job = TwoWay();
        await RunAsync(job);
        File.Move(P(Dst, "Foto.JPG"), P(Dst, "foto.jpg"));
        // links ist die Datei offen: Angleichen scheitert
        using (new FileStream(P(Src, "Foto.JPG"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = await RunAsync(job);
            Assert.Equal(1, r.Failed);
        }
        // nächster Lauf: die Umbenennung des Benutzers wird übernommen, nicht rückgängig gemacht
        var r2 = await RunAsync(job);
        Assert.Equal(1, r2.Renamed);
        Assert.Equal("foto.jpg", Path.GetFileName(Directory.GetFiles(Src).Single()));
        Assert.Equal("foto.jpg", Path.GetFileName(Directory.GetFiles(Dst).Single()));
    }

    [Fact]
    public async Task StateWithBrokenLengthPrefix_IsTreatedAsDamaged()
    {
        Write(Src, "a.txt", "a");
        var job = TwoWay();
        await RunAsync(job);
        File.Delete(P(Src, "a.txt"));
        string state = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]);
        using (var fs = new FileStream(state, FileMode.Create))
        {
            using (var w = new BinaryWriter(fs, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x53534247u); // Kennung
                w.Write(1);           // Fassung
            }
            using var z = new System.IO.Compression.BrotliStream(fs, System.IO.Compression.CompressionLevel.Fastest);
            z.Write([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]); // Längenpräfix ohne Ende
        }
        File.Delete(state + ".bak");
        Assert.Null(SyncState.Load(state, "x", "y", Log, out bool damaged));
        Assert.True(damaged);
        var r = await RunAsync(job);
        Assert.NotEqual(RunOutcome.Failed, r.Outcome);
        Assert.True(Exists(Src, "a.txt")); // nur vereinigt: zurückkopiert statt rechts gelöscht
    }

    [Fact]
    public async Task FailedActions_AreRetriedNextRun_StateKeepsOld()
    {
        Write(Src, "a.txt", "a");
        Write(Src, "b.txt", "b");
        var job = TwoWay();
        await RunAsync(job);
        Write(Src, "a.txt", "a2", T0.AddHours(1));
        File.Delete(P(Src, "b.txt"));
        // rechts sind beide Dateien gesperrt: Ersetzen und Löschen scheitern
        using (new FileStream(P(Dst, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(P(Dst, "b.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = await RunAsync(job);
            Assert.Equal(RunOutcome.Warning, r.Outcome);
            Assert.Equal(2, r.Failed);
        }
        // nächster Lauf: dieselben Änderungen werden erneut erkannt und jetzt übernommen
        var r2 = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r2.Outcome);
        Assert.Equal("a2", Read(Dst, "a.txt"));
        Assert.False(Exists(Dst, "b.txt"));
    }

    [Fact]
    public async Task StateOfOtherFolders_IsIgnored_NothingDeleted()
    {
        Write(Src, "a.txt", "a");
        var job = TwoWay();
        await RunAsync(job);
        // Paar zeigt jetzt auf andere Ordner: alter Stand darf nicht zu Löschungen führen
        string src2 = P(Base, "anders-links"), dst2 = P(Base, "anders-rechts");
        Write(src2, "x.txt", "x");
        Write(dst2, "a.txt", "a");
        job.Sync!.Pairs[0].Source = src2;
        job.Sync.Pairs[0].Target = dst2;
        var r = await RunAsync(job);
        Assert.Equal(0, r.Deleted);
        Assert.True(Exists(dst2, "a.txt"));
        Assert.True(Exists(dst2, "x.txt"));
        Assert.True(Exists(src2, "a.txt"));
    }

    [Fact]
    public async Task DamagedState_MergesOnly()
    {
        Write(Src, "a.txt", "a");
        var job = TwoWay();
        await RunAsync(job);
        File.Delete(P(Src, "a.txt"));
        string state = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]);
        File.WriteAllBytes(state, [1, 2, 3, 4, 5, 6, 7, 8, 9]);
        File.Delete(state + ".bak");
        var r = await RunAsync(job);
        Assert.Equal(0, r.Deleted);
        Assert.True(Exists(Src, "a.txt")); // zurückkopiert statt rechts gelöscht
        Assert.Contains(Log.Lines, l => l.Level == LogLevel.Warning);
    }

    [Fact]
    public void FatStickInAnotherTimeZone_NothingLooksChanged()
    {
        // in UTC+1 abgeglichen, jetzt UTC-5: Windows liest dieselben Zeiten auf FAT32 6 Stunden später
        static ScanTree Side(string root, double shift, double edit = 0) =>
            ScanTree.FromEntries(root, [ScanItem.File("a.txt", 5, T0.AddHours(shift)), ScanItem.File("b.txt", 7, T0.AddHours(shift + edit))]);
        SyncState State(TimeSpan? offset)
        {
            var tree = Side("", 0);
            for (int i = 1; i < tree.Count; i++) tree.Items[i].CreateTicks = tree.Items[i].WriteTicks;
            var st = new SyncState(tree, "L", "R", DateTime.UtcNow) { Offset = offset };
            string path = P(StateDir, "fat.state");
            st.Save(path);
            return SyncState.Load(path, "L", "R", Log, out _)!;
        }
        List<SyncActionInfo> Plan(SyncState st, double edit)
        {
            var right = Side("E:", 6);
            right.LocalTimes = right.TimesFollowZone = true;
            st.FollowZone(false, true, TimeSpan.FromHours(-5));
            return SyncPlanner.Plan(Side("C:", 0, edit), right, Job(SyncMode.TwoWay).Sync!, new SyncPlanInput { State = st }).Describe().ToList();
        }
        Assert.Empty(Plan(State(TimeSpan.FromHours(1)), 0));
        var one = Assert.Single(Plan(State(TimeSpan.FromHours(1)), 3)); // links bearbeitet
        Assert.Equal(SyncActionKind.Update, one.Kind);
        Assert.Equal(SyncDirection.LeftToRight, one.Direction);
        Assert.Equal(TimeSpan.FromHours(1), State(TimeSpan.FromHours(1)).Offset);
    }

    [Fact]
    public void ForcedLetterCaseOnTheTarget_DoesNotRenameTheSourceBack()
    {
        StateRecord[] Records(bool unconfirmed) =>
        [
            new() { Parent = -1, Name = "", IsDirectory = true, Action = -1, NameAction = -1, NewExists = true, OldExists = true, OldIsDirectory = true },
            new() { Parent = 0, Name = "Bericht.docx", OldName = "bericht.docx", Action = -1, NameAction = 0, NameUnconfirmed = unconfirmed,
                    NewExists = true, NewSize = 5, NewLeft = T0.Ticks, NewRight = T0.Ticks },
        ];
        // links umbenannt, das NAS behielt seine Schreibweise
        var left = ScanTree.FromEntries("C:", [ScanItem.File("Bericht.docx", 5, T0)]);
        var right = ScanTree.FromEntries("D:", [ScanItem.File("bericht.docx", 5, T0)]);
        List<SyncActionInfo> Plan(bool unconfirmed) => SyncPlanner.Plan(left, right, Job(SyncMode.TwoWay).Sync!,
            new SyncPlanInput { State = SyncState.Build(Records(unconfirmed), _ => true, "L", "R") }).Describe().ToList();
        Assert.Empty(Plan(true));
        Assert.Single(Plan(false)); // Gegenprobe: bestätigt heißt rechts umbenannt
    }

    [Fact]
    public void StateRoundTrip()
    {
        var tree = ScanTree.FromEntries("", [ScanItem.File("a\\b.txt", 5, T0), ScanItem.File("c.txt", 7, T0.AddDays(1)), ScanItem.Dir("leer")]);
        var st = new SyncState(tree, "LINKS", "RECHTS", DateTime.UtcNow);
        string path = P(StateDir, "x.state");
        st.Save(path);
        st.Save(path); // zweites Speichern legt .bak an
        Assert.True(File.Exists(path + ".bak"));
        var back = SyncState.Load(path, "links", "rechts", Log, out bool damaged);
        Assert.False(damaged);
        Assert.NotNull(back);
        Assert.Equal(2, back!.FileCount);
        Assert.Equal(5, back.Tree[back.Tree.Find("a\\b.txt")].Size);
        Assert.Null(SyncState.Load(path, "andere", "rechts", Log, out _));
        File.WriteAllText(path, "kaputt");
        Assert.Null(SyncState.Load(path, "LINKS", "RECHTS", Log, out damaged)); // .bak ist einen Lauf älter: nie verwenden
        Assert.True(damaged);
    }

    [Fact]
    public async Task DamagedState_WithValidBak_DeletesNothing()
    {
        // gelöschte Datei zurückgeholt, dann ist der Stand kaputt: die ältere .bak kennt die Datei noch und hielte sie für „rechts gelöscht“
        Write(Src, "a.txt", "a");
        var job = TwoWay();
        await RunAsync(job);
        string state = SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0]);
        File.Copy(state, state + ".bak", true);
        File.Delete(P(Dst, "a.txt"));
        File.WriteAllBytes(state, [1, 2, 3, 4, 5, 6, 7, 8, 9]);
        var plan = await Engine().PlanAsync(job, Log);
        Assert.DoesNotContain(plan.Pairs[0].Describe(), a => a.Kind == SyncActionKind.Delete);
        await Engine().RunAsync(job, plan, new SyncRunOptions { Log = Log });
        Assert.True(Exists(Src, "a.txt"));
        Assert.True(Exists(Dst, "a.txt"));
    }

    [Fact]
    public async Task TargetUnreachableAtDelete_IsSkipped_DeletionFollowsLater()
    {
        Write(Src, "sub\\a.txt", "a");
        Write(Src, "bleibt.txt", "b");
        var job = TwoWay();
        await RunAsync(job);
        File.Delete(P(Src, "sub\\a.txt"));
        var engine = Engine();
        var plan = await engine.PlanAsync(job, Log);
        // nach dem Vergleich nicht mehr abfragbar (wie ein getrenntes NAS: Fehler, aber nicht „nicht gefunden“)
        var file = new FileInfo(P(Dst, "sub\\a.txt"));
        var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            System.Security.AccessControl.FileSystemRights.ReadAttributes, System.Security.AccessControl.AccessControlType.Deny);
        var acl = file.GetAccessControl();
        acl.AddAccessRule(rule);
        file.SetAccessControl(acl);
        try
        {
            using (AccessDenier.Deny(P(Dst, "sub")))
            {
                Assert.False(File.Exists(file.FullName)); // Abfrage scheitert wirklich
                var r = await engine.RunAsync(job, plan, new SyncRunOptions { Log = Log });
                Assert.Equal(0, r.Deleted);
                Assert.Equal(1, r.Skipped);
            }
        }
        finally
        {
            acl = file.GetAccessControl();
            acl.RemoveAccessRule(rule);
            file.SetAccessControl(acl);
        }
        // wieder erreichbar: der Stand kennt die Datei noch, die Löschung folgt (statt sie zurückzukopieren)
        await RunAsync(job);
        Assert.False(Exists(Src, "sub\\a.txt"));
        Assert.False(Exists(Dst, "sub\\a.txt"));
    }

    [Fact]
    public async Task UnreadableFolderOnOneSide_StateKept_NothingDeleted()
    {
        Write(Src, "geheim\\a.txt", "a");
        Write(Src, "offen.txt", "o");
        var job = TwoWay();
        await RunAsync(job);
        using (AccessDenier.Deny(P(Dst, "geheim")))
        {
            File.Delete(P(Src, "offen.txt"));
            var r = await RunAsync(job);
            Assert.Equal(RunOutcome.Warning, r.Outcome);
            Assert.True(Exists(Src, "geheim\\a.txt"));
        }
        Assert.True(Exists(Dst, "geheim\\a.txt"));
        Assert.False(Exists(Dst, "offen.txt"));
        // wieder lesbar: Stand für „geheim“ ist erhalten, nichts wird doppelt oder gelöscht
        var r2 = await RunAsync(job);
        Assert.Equal(RunOutcome.Skipped, r2.Outcome);
    }

    [Fact]
    public async Task DifferentStoresAtSamePath_NotMerged()
    {
        // links und rechts je ein anderer Gimbo-Speicher: weder Blöcke hinüber noch gimbo-repo.json ersetzt, auch im Folgelauf
        Write(Src, "gimbo-repo.json", RepoJson(StoreA), T0.AddHours(1));
        Write(Src, "packs\\00\\a.pack", "a");
        Write(Dst, "gimbo-repo.json", RepoJson(StoreB));
        Write(Dst, "packs\\00\\b.pack", "b");
        var job = TwoWay(ConflictPolicy.NewerWins);
        for (int run = 0; run < 2; run++)
        {
            Assert.NotEqual(RunOutcome.Failed, (await RunAsync(job)).Outcome);
            Assert.Equal(["gimbo-repo.json", "packs\\00\\a.pack"], Files(Src));
            Assert.Equal(["gimbo-repo.json", "packs\\00\\b.pack"], Files(Dst));
            Assert.Equal(RepoJson(StoreA), Read(Src, "gimbo-repo.json"));
            Assert.Equal(RepoJson(StoreB), Read(Dst, "gimbo-repo.json"));
        }
    }
}

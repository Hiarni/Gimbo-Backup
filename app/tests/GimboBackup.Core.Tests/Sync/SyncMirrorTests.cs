using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

public class SyncMirrorTests : SyncTestBase
{
    [Fact]
    public void FileCopier_SetsCreationTimeDuringCopy_KeepsWriteTimeAndAttributes()
    {
        Write(Src, "a.txt", "inhalt");
        File.SetCreationTimeUtc(P(Src, "a.txt"), T0.AddDays(-7));
        File.SetAttributes(P(Src, "a.txt"), FileAttributes.Hidden | FileAttributes.ReadOnly);
        Directory.CreateDirectory(Dst);
        var ctx = new FileCopier.Context { CreateTicks = T0.AddDays(-7).Ticks };
        Assert.Equal(0, FileCopier.Copy(SyncPaths.Long(P(Src, "a.txt")), SyncPaths.Long(P(Dst, "a.txt")), 6, ctx));
        Assert.True(ctx.CreationSet); // schneller Weg über das Ziel-Handle hat gegriffen
        Assert.Equal(T0.AddDays(-7), File.GetCreationTimeUtc(P(Dst, "a.txt")));
        Assert.Equal(T0, MTime(Dst, "a.txt"));
        Assert.Equal(FileAttributes.Hidden | FileAttributes.ReadOnly, File.GetAttributes(P(Dst, "a.txt")) & (FileAttributes.Hidden | FileAttributes.ReadOnly));
        File.SetAttributes(P(Src, "a.txt"), FileAttributes.Normal);
        File.SetAttributes(P(Dst, "a.txt"), FileAttributes.Normal);
    }

    [Fact]
    public void HResults_AreMappedToWin32Codes()
    {
        // CopyFile2 liefert HRESULTs; „Platte voll“ und „gesperrt“ müssen als Win32-Code erkannt werden
        Assert.Equal(SyncNative.ERROR_DISK_FULL, SyncNative.Win32FromHResult(unchecked((int)0x80070070)));
        Assert.Equal(SyncNative.ERROR_SHARING_VIOLATION, SyncNative.Win32FromHResult(unchecked((int)0x80070020)));
        Assert.Equal(unchecked((int)0x80004005), SyncNative.Win32FromHResult(unchecked((int)0x80004005)));
    }

    [Fact]
    public async Task Mirror_CopiesUpdatesDeletes_WithVersions()
    {
        Write(Src, "a.txt", "A");
        Write(Src, "sub\\b.txt", "B neu", T0.AddHours(2));
        Write(Src, "sub\\tief\\c.txt", "C");
        Directory.CreateDirectory(P(Src, "leer\\auch-leer"));
        File.SetCreationTimeUtc(P(Src, "a.txt"), T0.AddDays(-3));
        Write(Dst, "sub\\b.txt", "B alt");
        Write(Dst, "weg.txt", "weg");
        Write(Dst, "altordner\\x.txt", "x");

        var job = Job(SyncMode.Mirror);
        var r = await RunAsync(job);

        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(["a.txt", "sub\\b.txt", "sub\\tief\\c.txt"], Files(Dst));
        Assert.Equal("B neu", Read(Dst, "sub\\b.txt"));
        Assert.Equal(T0, MTime(Dst, "a.txt"));
        Assert.Equal(T0.AddHours(2), MTime(Dst, "sub\\b.txt"));
        Assert.Equal(T0.AddDays(-3), File.GetCreationTimeUtc(P(Dst, "a.txt")));
        Assert.True(DirExists(Dst, "leer\\auch-leer"));
        Assert.False(DirExists(Dst, "altordner"));
        Assert.Equal(2, r.Copied);
        Assert.Equal(1, r.Updated);
        Assert.Equal(2, r.Deleted);

        // Versionsordner: versteckt, alte Fassung von b.txt und gelöschte Dateien mit Zeitstempel
        var vroot = P(Dst, SyncPaths.VersionFolderName);
        Assert.True((File.GetAttributes(vroot) & FileAttributes.Hidden) != 0);
        var versions = VersionFiles(Dst);
        Assert.Equal(3, versions.Count);
        Assert.Contains(versions, v => v.StartsWith("sub\\b ") && v.EndsWith(".txt"));
        Assert.Contains(versions, v => v.StartsWith("altordner\\x "));
        var bVersion = versions.Single(v => v.StartsWith("sub\\b "));
        Assert.Equal("B alt", File.ReadAllText(Path.Combine(vroot, bVersion)));
        Assert.True(SyncVersions.TryParse(Path.GetFileName(bVersion), out string orig, out _, out _));
        Assert.Equal("b.txt", orig);

        // zweiter Lauf: nichts zu tun
        var r2 = await RunAsync(job);
        Assert.Equal(RunOutcome.Skipped, r2.Outcome);
        Assert.Equal(0, r2.Copied + r2.Updated + r2.Deleted);
    }

    [Fact]
    public async Task Update_CopiesNewer_NeverDeletes_KeepsNewerTarget()
    {
        Write(Src, "neu.txt", "neu");
        Write(Src, "geändert.txt", "quelle neuer", T0.AddHours(5));
        Write(Src, "ziel-neuer.txt", "quelle alt", T0);
        Write(Dst, "geändert.txt", "ziel alt", T0);
        Write(Dst, "ziel-neuer.txt", "ziel neu!", T0.AddDays(1));
        Write(Dst, "nur-im-ziel.txt", "bleibt");

        var r = await RunAsync(Job(SyncMode.Update));

        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("neu", Read(Dst, "neu.txt"));
        Assert.Equal("quelle neuer", Read(Dst, "geändert.txt"));
        Assert.Equal("ziel neu!", Read(Dst, "ziel-neuer.txt"));
        Assert.Equal("bleibt", Read(Dst, "nur-im-ziel.txt"));
        Assert.Equal(0, r.Deleted);
    }

    [Fact]
    public async Task TimeTolerance_2s_HourOnlyOnFat()
    {
        Write(Src, "fat.txt", "gleich", T0.AddSeconds(2));
        Write(Dst, "fat.txt", "gleich", T0);
        Write(Src, "dst.txt", "gleich", T0.AddHours(1));
        Write(Dst, "dst.txt", "gleich", T0);
        Write(Src, "anders.txt", "gleich", T0.AddSeconds(5));
        Write(Dst, "anders.txt", "gleich", T0);
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(2, r.Updated); // NTFS: genau 1 h ist eine echte Änderung (nur FAT/exFAT verschiebt bei Zeitumstellung)
        Assert.Equal(T0, MTime(Dst, "fat.txt"));
        Assert.Equal(T0.AddHours(1), MTime(Dst, "dst.txt"));
        Assert.Equal(T0.AddSeconds(5), MTime(Dst, "anders.txt"));
    }

    [Fact]
    public async Task CaseRename_IsApplied()
    {
        Write(Src, "foto.jpg", "bild");
        Write(Src, "bilder\\x.txt", "x");
        Write(Dst, "Foto.JPG", "bild");
        Write(Dst, "Bilder\\x.txt", "x");
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(2, r.Renamed);
        var names = Directory.GetFileSystemEntries(Dst).Select(Path.GetFileName).ToList();
        Assert.Contains("foto.jpg", names);
        Assert.Contains("bilder", names);
        Assert.Equal(0, r.Copied + r.Deleted);
    }

    [Fact]
    public async Task CaseRenameAndChangedContent_KeepsNewName()
    {
        Write(Src, "Bericht.TXT", "neue Fassung", T0.AddHours(1));
        Write(Dst, "bericht.txt", "alt");
        foreach (var deletion in new[] { DeletionHandling.Versioning, DeletionHandling.Permanent })
        {
            var r = await RunAsync(Job(SyncMode.Mirror, s => s.Deletion = deletion));
            Assert.Equal(RunOutcome.Success, r.Outcome);
            var names = Directory.GetFiles(Dst).Select(Path.GetFileName).ToList();
            Assert.Equal(["Bericht.TXT"], names);
            Assert.Equal("neue Fassung", Read(Dst, "Bericht.TXT"));
            // zweiter Durchgang: wieder alter Name und alter Inhalt
            File.Move(P(Dst, "Bericht.TXT"), P(Dst, "bericht.txt"));
            Write(Dst, "bericht.txt", "alt");
        }
    }

    [Fact]
    public async Task FoldersEndingInDotOrSpace_AreCreated()
    {
        Write(Src, "ordner.\\a.txt", "a");
        Directory.CreateDirectory(SyncPaths.Long(P(Src, "leer ")));
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("a", Read(Dst, "ordner.\\a.txt"));
        Assert.True(DirExists(Dst, "leer "));
        Assert.False(DirExists(Dst, "ordner"));
        Assert.False(DirExists(Dst, "leer"));
        Assert.Equal(RunOutcome.Skipped, (await RunAsync(Job(SyncMode.Mirror))).Outcome);
    }

    [Fact]
    public async Task FolderReplacesFile_WithLookalikeInside_Converges()
    {
        // „daten“ war eine Datei, jetzt ein Ordner mit einer gleich großen, gleich alten Datei gleichen Namens darin
        Write(Dst, "daten", "1234567890");
        Write(Src, "daten\\daten", "1234567890");
        var c = File.GetCreationTimeUtc(P(Dst, "daten"));
        File.SetCreationTimeUtc(P(Src, "daten\\daten"), c);
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("1234567890", Read(Dst, "daten\\daten"));
        Assert.Equal(RunOutcome.Skipped, (await RunAsync(Job(SyncMode.Mirror))).Outcome);
    }

    [Fact]
    public async Task MoveDetection_RenamedFolderIsMovedNotCopied()
    {
        WriteBytes(Src, "Urlaub 2024\\a.jpg", 50_000, 1);
        WriteBytes(Src, "Urlaub 2024\\b.jpg", 60_000, 2);
        WriteBytes(Dst, "Urlaub\\a.jpg", 50_000, 1);
        WriteBytes(Dst, "Urlaub\\b.jpg", 60_000, 2);
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(2, r.Moved);
        Assert.Equal(0, r.Copied);
        Assert.Equal(0, r.BytesCopied);
        Assert.Equal(["Urlaub 2024\\a.jpg", "Urlaub 2024\\b.jpg"], Files(Dst));
        Assert.False(DirExists(Dst, "Urlaub"));
        Assert.Empty(VersionFiles(Dst)); // verschoben, nicht gelöscht
    }

    [Fact]
    public async Task ContentCompare_FindsSameSizeSameTimeDifference()
    {
        Write(Src, "a.txt", "AAAA");
        Write(Dst, "a.txt", "BBBB");
        var r1 = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Skipped, r1.Outcome); // Zeit und Größe gleich
        var r2 = await RunAsync(Job(SyncMode.Mirror, s => s.Compare = CompareMethod.Content));
        Assert.Equal(1, r2.Updated);
        Assert.Equal("AAAA", Read(Dst, "a.txt"));
    }

    [Fact]
    public async Task Filters_ExcludedIsNeitherCopiedNorDeleted()
    {
        Write(Src, "doc.txt", "d");
        Write(Src, "x.log", "log");
        Write(Src, "Cache\\c.bin", "c");
        Write(Src, "Thumbs.db", "junk");
        Write(Dst, "ziel.log", "bleibt");
        Write(Dst, "Cache\\alt.bin", "bleibt");
        Write(Dst, "ordner\\ausgeschlossen.log", "bleibt");
        Write(Dst, "ordner\\weg.txt", "weg");
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.Filter.Exclude.AddRange(["*.log", "Cache\\"])));
        Assert.Equal(["Cache\\alt.bin", "doc.txt", "ordner\\ausgeschlossen.log", "ziel.log"], Files(Dst));
        Assert.Equal(1, r.KeptDirs); // „ordner“ bleibt wegen der ausgeschlossenen Datei
        Assert.Equal(RunOutcome.Success, r.Outcome);
    }

    [Fact]
    public async Task Filters_IncludeOnly()
    {
        Write(Src, "a\\bild.jpg", "j");
        Write(Src, "a\\text.txt", "t");
        Write(Src, "Dokumente\\x.txt", "x");
        await RunAsync(Job(SyncMode.Mirror, s => s.Filter.Include.AddRange(["*.jpg", "Dokumente\\"])));
        Assert.Equal(["a\\bild.jpg", "Dokumente\\x.txt"], Files(Dst));
    }

    [Fact]
    public async Task HiddenAndSystemFilters()
    {
        Write(Src, "sichtbar.txt", "s");
        Write(Src, "versteckt.txt", "v");
        File.SetAttributes(P(Src, "versteckt.txt"), FileAttributes.Hidden);
        Write(Src, "geheim\\x.txt", "x");
        File.SetAttributes(P(Src, "geheim"), FileAttributes.Directory | FileAttributes.Hidden);
        Write(Dst, "geheim\\bleibt.txt", "b");
        await RunAsync(Job(SyncMode.Mirror, s => s.Filter.SkipHidden = true));
        Assert.Equal(["geheim\\bleibt.txt", "sichtbar.txt"], Files(Dst));

        // ohne Filter: Attribut „versteckt“ wird mitkopiert
        await RunAsync(Job(SyncMode.Mirror));
        Assert.True((File.GetAttributes(P(Dst, "versteckt.txt")) & FileAttributes.Hidden) != 0);
    }

    [Fact]
    public async Task ReadOnlyTargets_AreReplacedAndDeleted()
    {
        Write(Src, "ro.txt", "neu", T0.AddHours(3));
        Write(Dst, "ro.txt", "alt");
        File.SetAttributes(P(Dst, "ro.txt"), FileAttributes.ReadOnly);
        Write(Dst, "ro-weg.txt", "weg");
        File.SetAttributes(P(Dst, "ro-weg.txt"), FileAttributes.ReadOnly);
        Write(Src, "quelle-ro.txt", "q");
        File.SetAttributes(P(Src, "quelle-ro.txt"), FileAttributes.ReadOnly);

        foreach (var handling in new[] { DeletionHandling.Versioning, DeletionHandling.Permanent })
        {
            var r = await RunAsync(Job(SyncMode.Mirror, s => s.Deletion = handling));
            Assert.Equal(RunOutcome.Success, r.Outcome);
            Assert.Equal("neu", Read(Dst, "ro.txt"));
            Assert.False(Exists(Dst, "ro-weg.txt"));
            Assert.True((File.GetAttributes(P(Dst, "quelle-ro.txt")) & FileAttributes.ReadOnly) != 0);
            // für den zweiten Durchgang wieder herstellen
            File.SetAttributes(P(Dst, "ro.txt"), FileAttributes.Normal);
            Write(Dst, "ro.txt", "alt");
            File.SetAttributes(P(Dst, "ro.txt"), FileAttributes.ReadOnly);
            Write(Dst, "ro-weg.txt", "weg");
            File.SetAttributes(P(Dst, "ro-weg.txt"), FileAttributes.ReadOnly);
        }
    }

    [Fact]
    public async Task UnicodeNames()
    {
        string[] names = ["Ärger über Öl.txt", "日本語のファイル.txt", "emoji 😀.txt", "Ελληνικά\\Αρχείο.txt", "ﬁ ligature.txt", "trailing.dots..txt"];
        foreach (var n in names) Write(Src, n, n);
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        foreach (var n in names) Assert.Equal(n, Read(Dst, n));
        Assert.Equal(RunOutcome.Skipped, (await RunAsync(Job(SyncMode.Mirror))).Outcome);
    }

    [Fact]
    public async Task LongPaths()
    {
        string deep = string.Join("\\", Enumerable.Range(0, 12).Select(i => $"ordner-mit-langem-namen-{i:00}"));
        string rel = deep + "\\datei-am-ende-eines-sehr-langen-pfades.txt";
        Assert.True(P(Src, rel).Length > 300);
        Write(Src, rel, "tief");
        Write(Dst, deep + "\\alt.txt", "alt");
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("tief", Read(Dst, rel));
        Assert.False(Exists(Dst, deep + "\\alt.txt"));
        Assert.Contains(VersionFiles(Dst), v => v.Contains("alt "));
    }

    [Fact]
    public async Task EmptyFolders_CreatedAndRemoved()
    {
        Directory.CreateDirectory(P(Src, "a\\b\\c"));
        Directory.CreateDirectory(P(Dst, "x\\y"));
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.True(DirExists(Dst, "a\\b\\c"));
        Assert.False(DirExists(Dst, "x"));
        Assert.Equal(3, r.DirsCreated);
        Assert.Equal(2, r.DirsDeleted);
    }

    [Fact]
    public async Task TargetFolderIsCreated_WhenMissing()
    {
        Write(Src, "a.txt", "a");
        ForceDelete(Dst);
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs[0].Target = P(Dst, "tief\\drin");
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("a", Read(P(Dst, "tief\\drin"), "a.txt"));
    }

    [Fact]
    public async Task StaleTempFiles_AreRemoved_OwnTempNeverSynced()
    {
        Write(Src, "a.txt", "a");
        Write(Dst, ".a.txt" + SyncPaths.TempSuffix, "halb");
        File.SetCreationTimeUtc(P(Dst, ".a.txt" + SyncPaths.TempSuffix), T0);
        Write(Src, ".frisch.txt" + SyncPaths.TempSuffix, "läuft noch");
        File.SetCreationTimeUtc(P(Src, ".frisch.txt" + SyncPaths.TempSuffix), DateTime.UtcNow);
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(["a.txt"], Files(Dst));
    }

    [Fact]
    public async Task RecycleBin_UsesRecycler_AndFallsBackToVersions()
    {
        Write(Src, "a.txt", "neu", T0.AddHours(1));
        Write(Dst, "a.txt", "alt");
        Write(Dst, "weg.txt", "weg");
        var bin = P(Base, "papierkorb");
        var rec = new FakeRecycler(bin);
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.RecycleBin), Engine(rec));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(2, rec.Recycled.Count); // gelöschte und überschriebene Fassung
        Assert.Equal(2, Directory.GetFiles(bin).Length);
        Assert.Empty(VersionFiles(Dst));

        // kein Papierkorb (Netzwerk/USB): Versionsordner
        Write(Src, "a.txt", "neuer", T0.AddHours(2));
        Write(Dst, "weg2.txt", "weg");
        var r2 = await RunAsync(Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.RecycleBin), Engine(new FakeRecycler(bin, canRecycle: false)));
        Assert.Equal(RunOutcome.Success, r2.Outcome);
        Assert.Equal(2, VersionFiles(Dst).Count);
        Assert.Contains(Log.Lines, l => l.Text.Contains(SyncPaths.VersionFolderName));
    }

    [Fact]
    public async Task VerifyAndPermissions()
    {
        Write(Src, "a.txt", "inhalt");
        var r = await RunAsync(Job(SyncMode.Mirror, s => { s.VerifyCopies = true; s.CopyPermissions = true; }));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("inhalt", Read(Dst, "a.txt"));
    }

    [Fact]
    public async Task Junction_IsNotFollowed()
    {
        Write(Base, "anderswo\\geheim.txt", "nicht kopieren");
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{P(Src, "verknüpft")}\" \"{P(Base, "anderswo")}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using (var proc = System.Diagnostics.Process.Start(psi)!)
        {
            proc.WaitForExit(10000);
            Assert.Equal(0, proc.ExitCode);
        }
        Write(Src, "normal.txt", "n");
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(["normal.txt"], Files(Dst));
        Assert.Contains(Log.Lines, l => l.Text.Contains("verknüpft"));
        Directory.Delete(P(Src, "verknüpft")); // Junction entfernen, nicht den Inhalt
        Assert.True(Exists(Base, "anderswo\\geheim.txt"));
        Assert.Equal(RunOutcome.Success, r.Outcome);
    }

    [Fact]
    public async Task NestedTargetInsideSource_IsExcluded()
    {
        Write(Src, "a.txt", "a");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs[0].Target = P(Src, "Backup");
        var r1 = await RunAsync(job);
        var r2 = await RunAsync(job);
        Assert.Equal(["a.txt"], Files(P(Src, "Backup")));
        Assert.Equal(RunOutcome.Success, r1.Outcome);
        Assert.Equal(RunOutcome.Skipped, r2.Outcome);
    }

    [Fact]
    public async Task SameFolder_IsRejected()
    {
        Write(Src, "a.txt", "a");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs[0].Target = Src + "\\";
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Failed, r.Outcome);
        Assert.True(Exists(Src, "a.txt"));
    }

    [Fact]
    public async Task SameFolderViaJunctionOrSubst_IsStillRejected()
    {
        // lokal entscheidet der echte Pfad, nicht die Ordnerkennung (die bei geklonten Platten gleich ist): Aliase müssen trotzdem auffallen
        Write(Src, "a.txt", "a");
        string link = P(Base, "alias");
        if (Tests.Rescue.RescueSafetyTests.MakeJunction(link, Src))
        {
            var job = Job(SyncMode.Mirror);
            job.Sync!.Pairs[0].Target = link;
            Assert.Equal(RunOutcome.Failed, (await RunAsync(job)).Outcome);
            Directory.Delete(link);
        }
        if (Subst(Src) is { } drive)
        {
            try
            {
                var job = Job(SyncMode.Mirror);
                job.Sync!.Pairs[0].Target = drive;
                Assert.Equal(RunOutcome.Failed, (await RunAsync(job)).Outcome);
            }
            finally
            {
                SubstExe($"{drive[..2]} /D");
            }
        }
        Assert.True(Exists(Src, "a.txt"));
    }

    [Fact]
    public async Task MultiplePairs_AndPreviewPlanIsExecuted()
    {
        Write(Src, "a.txt", "a");
        string src2 = P(Base, "quelle2"), dst2 = P(Base, "ziel2");
        Write(src2, "b.txt", "b");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = src2, Target = dst2 });
        var engine = Engine();
        var plan = await engine.PlanAsync(job, Log);
        Assert.Equal(2, plan.Pairs.Count);
        Assert.Equal(2, plan.Totals.Copies);
        Assert.False(plan.HasError);
        var r = await engine.RunAsync(job, plan, new SyncRunOptions { Log = Log });
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("a", Read(Dst, "a.txt"));
        Assert.Equal("b", Read(dst2, "b.txt"));
    }

    [Fact]
    public async Task OverlappingPairs_AreRejected_NothingDeleted()
    {
        Write(Src, "a.txt", "a");
        string fotos = P(Base, "fotos"), docs2 = P(Base, "docs2");
        Write(fotos, "bild.jpg", "b");
        Write(docs2, "c.txt", "c");
        var job = Job(SyncMode.Mirror);
        // Ziel eines anderen Paars im Ziel: Spiegeln von Paar 1 löschte es sonst bei jedem Lauf
        job.Sync!.Pairs.Add(new FolderPair { Source = fotos, Target = P(Dst, "Fotos") });
        await RunAsync(job);
        var plan = await Engine().PlanAsync(job, Log);
        Assert.True(plan.Pairs[0].InvalidPair);
        Assert.False(plan.Pairs[1].HasError);
        Assert.True(Exists(Dst, "Fotos\\bild.jpg"));
        Assert.Empty(VersionFiles(Dst));

        // Quelle eines anderen Paars im Ziel: erlaubt (wird nur gelesen), deren Originale dürfen nie gelöscht werden
        job.Sync.Pairs[1] = new FolderPair { Source = P(Dst, "Original"), Target = P(Base, "ziel3") };
        Write(Dst, "Original\\o.txt", "o");
        Assert.False((await Engine().PlanAsync(job, Log)).HasError);
        await RunAsync(job);
        Assert.True(Exists(Dst, "Original\\o.txt"));
        Assert.True(Exists(P(Base, "ziel3"), "o.txt"));

        // derselbe Zielordner
        job.Sync.Pairs[1] = new FolderPair { Source = docs2, Target = Dst + "\\" };
        plan = await Engine().PlanAsync(job, Log);
        Assert.True(plan.Pairs[0].InvalidPair);
        Assert.True(plan.Pairs[1].InvalidPair);
    }

    [Fact]
    public async Task VersionFolderNamedLikeSourceFolder_IsRejected()
    {
        // sonst landete die Quelle im Versionsordner (und würde dort aufgeräumt) oder fehlte still im Abgleich
        Write(Src, "Archiv\\a.txt", "a");
        var plan = await Engine().PlanAsync(Job(SyncMode.Mirror, s => s.VersionFolder = "Archiv"), Log);
        Assert.True(plan.Pairs[0].InvalidPair);
        Assert.False(Exists(Dst, "Archiv\\a.txt"));
    }

    [Fact]
    public async Task ChainedMirror_SourceWithDefaultVersionFolder_IsValid()
    {
        // Quelle ist das Ziel eines anderen Abgleichs und hat dessen „.gimbo-versionen“: nie ablehnen, nur auslassen
        Write(Src, "a.txt", "a");
        Write(Src, ".gimbo-versionen\\x.txt", "x");
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.True(Exists(Dst, "a.txt"));
        Assert.False(Exists(Dst, ".gimbo-versionen\\x.txt"));
    }

    [Fact]
    public async Task ChainedMirror_NestedSourceInTarget_IsValid_AndSurvives()
    {
        // Paar 2 liest einen Unterordner im Ziel von Paar 1: mit Gegenstück in der Quelle verwaltet Paar 1 ihn (Kette), ohne liegen dort Originale, die Spiegeln nie löschen darf
        Write(Src, "Fotos\\neu.jpg", "n");
        Directory.CreateDirectory(P(Dst, "Fotos"));
        Write(Dst, "Original\\o.txt", "o");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        job.Sync.Pairs.Add(new FolderPair { Source = P(Dst, "Original"), Target = P(Base, "nas-original") });
        var plan = await Engine().PlanAsync(job, Log);
        Assert.False(plan.HasError);
        var r = await Engine().RunAsync(job, plan, new SyncRunOptions { Log = Log });
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(["Fotos\\neu.jpg", "Original\\o.txt"], Files(Dst));
        Assert.True(Exists(P(Base, "nas-original"), "o.txt"));
        // Paar 2 sieht im selben Lauf, was Paar 1 eben nach Dst\Fotos kopiert hat
        Assert.True(Exists(P(Base, "nas-fotos"), "neu.jpg"));
    }

    [Fact]
    public async Task ChainedMirror_TargetInsideLaterSource_SeenInSameRun()
    {
        // Gegenrichtung: Paar 1 schreibt in einen Unterordner der Quelle von Paar 2 (Sammelsicherung)
        Write(Base, "docs\\a.txt", "a");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Insert(0, new FolderPair { Source = P(Base, "docs"), Target = P(Src, "Dok") });
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.True(Exists(Dst, "Dok\\a.txt"));
    }

    [Fact]
    public async Task ChainedMirror_OwnVersionFolderName_NextPairStaysValid()
    {
        // Kette mit eigenem Versionsordnernamen: der Versionsordner von Paar 1 liegt in der Quelle von Paar 2 und heißt wie dessen eigener
        var job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.VersionFolder = "_Versionen"; });
        job.Sync!.Pairs.Add(new FolderPair { Source = Dst, Target = P(Base, "nas") });
        Write(Src, "a.txt", "1");
        Assert.Equal(RunOutcome.Success, (await RunAsync(job)).Outcome);
        Write(Src, "a.txt", "22");
        await RunAsync(job);
        Assert.True(Directory.Exists(P(Dst, "_Versionen")));
        var plan = await Engine().PlanAsync(job, Log);
        Assert.False(plan.Pairs[1].HasError, plan.Pairs[1].Error);
        // die alten Fassungen von Paar 1 gehören nicht aufs NAS
        Assert.DoesNotContain(plan.Pairs[1].Describe(), a => a.Path.StartsWith("_Versionen", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("22", File.ReadAllText(P(Base, "nas\\a.txt")));
    }

    [Fact]
    public async Task ChainedMirror_OwnVersionFolderName_DeeperInNextSource_LeftOut()
    {
        // Paar 2 spiegelt eine Ebene über dem Ziel von Paar 1: dessen Versionsordner liegt tiefer in der Quelle von Paar 2
        var job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.VersionFolder = "_Alt"; s.Pairs[0].Target = P(Dst, "Daten"); });
        job.Sync!.Pairs.Add(new FolderPair { Source = Dst, Target = P(Base, "nas") });
        Write(Src, "a.txt", "1");
        await RunAsync(job);
        File.SetLastWriteTimeUtc(P(Src, "a.txt"), DateTime.UtcNow.AddMinutes(1));
        Write(Src, "a.txt", "22");
        await RunAsync(job);
        Assert.True(Directory.Exists(P(Dst, "Daten\\_Alt")));
        var plan = await Engine().PlanAsync(job, Log);
        Assert.False(plan.Pairs[1].HasError, plan.Pairs[1].Error);
        Assert.DoesNotContain(plan.Pairs[1].Describe(), a => a.Path.Contains("_Alt", StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(P(Base, "nas\\Daten\\_Alt")));
        Assert.Equal("22", File.ReadAllText(P(Base, "nas\\Daten\\a.txt")));
    }

    [Fact]
    public async Task ChainedMirror_ReverseOrder_SourceCreatedByLaterPair_EndsSuccessful()
    {
        // Paar 2 legt die Quelle von Paar 1 erst an: Paar 1 läuft danach noch einmal, der Lauf meldet keinen Fehler „Quelle fehlt“
        Write(Base, "nas-fotos\\f.jpg", "f");
        var job = Job(SyncMode.Mirror, s => s.Pairs[0].Source = P(Base, "fotos"));
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Base, "nas-fotos"), Target = P(Base, "fotos") });
        var r = await RunAsync(job);
        Assert.True(Exists(Dst, "f.jpg"));
        Assert.Equal(RunOutcome.Success, r.Outcome);
    }

    [Fact]
    public async Task ChainedMirror_LaterPairWritesIntoEarlierSource_SeenInSameRun()
    {
        // umgekehrte Reihenfolge: Paar 2 holt Fotos in die Quelle von Paar 1; Paar 1 läuft danach noch einmal
        Write(Base, "nas-fotos\\f.jpg", "f");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Base, "nas-fotos"), Target = P(Src, "Fotos") });
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.True(Exists(Dst, "Fotos\\f.jpg"));
    }

    [Fact]
    public async Task ChainedMirror_FirstRun_SourceCreatedByEarlierPair()
    {
        // erster Lauf: den Ordner, den Paar 2 liest, legt erst Paar 1 an
        Write(Src, "Fotos\\neu.jpg", "n");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.True(Exists(P(Base, "nas-fotos"), "neu.jpg"));
    }

    [Fact]
    public async Task ChainedMirror_NewUnrelatedSourceFolder_DeletesOnlyAfterConfirmation()
    {
        // neuer, fremder Ordner „Fotos“ in der Quelle: ab da verwaltet Paar 1 den Ordner im Ziel mit und würde dort Originale löschen
        Directory.CreateDirectory(P(Src, "Fotos"));
        Write(Dst, "Fotos\\original.jpg", "o");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        var plan = await Engine().PlanAsync(job, Log);
        Assert.Contains("Fotos", plan.Pairs[0].ChainBrake);
        Assert.True(plan.NeedsConfirmation);
        Assert.Contains(Log.Lines, l => l.Level == LogLevel.Info && l.Text.Contains("Fotos") && l.Text.Contains(Util.L.T("mitverwaltet", "managed by this pair")));

        await Engine().RunAsync(job, plan, new SyncRunOptions { Log = Log });
        Assert.True(Exists(Dst, "Fotos\\original.jpg"));

        await RunAsync(job, confirm: true);
        Assert.False(Exists(Dst, "Fotos\\original.jpg"));
    }

    [Fact]
    public async Task ChainedMirror_SingleDeletionInManagedSubfolder_RunsWithoutConfirmation()
    {
        // normale Kette: ein Foto in der Quelle gelöscht, das Ziel folgt ohne Rückfrage (1 von 4 liegt unter der Grenze)
        foreach (var n in new[] { "1", "2", "3", "4" }) Write(Src, $"Fotos\\{n}.jpg", n);
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        Directory.CreateDirectory(P(Dst, "Fotos"));
        Assert.Equal(RunOutcome.Success, (await RunAsync(job)).Outcome);
        File.Delete(P(Src, "Fotos\\1.jpg"));
        var plan = await Engine().PlanAsync(job, Log);
        Assert.Null(plan.Pairs[0].ChainBrake);
        Assert.False(plan.NeedsConfirmation);
        await Engine().RunAsync(job, plan, new SyncRunOptions { Log = Log });
        Assert.Equal(["Fotos\\2.jpg", "Fotos\\3.jpg", "Fotos\\4.jpg"], Files(Dst));
    }

    [Fact]
    public async Task ChainedMirror_RenameInsideManagedSubfolder_NoBrake()
    {
        // Fotos\2024 → Fotos\2024 Urlaub: alles bleibt unter „Fotos“, es geht nichts weg
        for (int n = 1; n <= 3; n++) WriteBytes(Src, $"Fotos\\2024\\{n}.jpg", 1000 * n, n);
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        Directory.CreateDirectory(P(Dst, "Fotos"));
        Assert.Equal(RunOutcome.Success, (await RunAsync(job)).Outcome);
        Directory.Move(P(Src, "Fotos\\2024"), P(Src, "Fotos\\2024 Urlaub"));
        var plan = await Engine().PlanAsync(job, Log);
        Assert.Contains(plan.Pairs[0].Describe(), a => a.Kind == SyncActionKind.Move);
        Assert.Null(plan.Pairs[0].ChainBrake);
        Assert.False(plan.NeedsConfirmation);
    }

    [Fact]
    public async Task ChainedMirror_FewDeletionsButNotAll_NoBrake()
    {
        // 2 von 3 liegen über der Grenze, aber unter der Mindestzahl der normalen Bremse
        foreach (var n in new[] { "1", "2", "3" }) Write(Src, $"Fotos\\{n}.jpg", n);
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        Directory.CreateDirectory(P(Dst, "Fotos"));
        Assert.Equal(RunOutcome.Success, (await RunAsync(job)).Outcome);
        File.Delete(P(Src, "Fotos\\1.jpg"));
        File.Delete(P(Src, "Fotos\\2.jpg"));
        var plan = await Engine().PlanAsync(job, Log);
        Assert.Null(plan.Pairs[0].ChainBrake);
    }

    [Fact]
    public async Task ConfirmText_ListsEveryReason()
    {
        // „Ja“ gibt den ganzen Plan frei: die Rückfrage muss die leere Quelle eines Paars und die Ketten-Bremse eines anderen nennen
        Write(Src, "a.txt", "a");
        Directory.CreateDirectory(P(Src, "Fotos"));
        Write(Dst, "a.txt", "a");
        Write(Dst, "Fotos\\original.jpg", "o");
        string empty = P(Base, "leer"), full = P(Base, "voll");
        Directory.CreateDirectory(empty);
        Write(full, "x.txt", "x");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        job.Sync.Pairs.Add(new FolderPair { Source = empty, Target = full });
        var plan = await Engine().PlanAsync(job, Log);
        Assert.NotNull(plan.Pairs[0].ChainBrake);
        Assert.True(plan.Pairs[2].SuspiciousEmptySource);
        string text = plan.ConfirmText(50);
        Assert.Contains(empty, text);
        Assert.Contains(plan.Pairs[0].ChainBrake!, text);
    }

    [Fact]
    public async Task PairWithError_DoesNotBlockTheQuestionForTheOthers()
    {
        // Paar 1: Quelle fehlt (USB nicht angesteckt); Paar 2 braucht eine Bestätigung und muss sie bekommen können
        string empty = P(Base, "leer"), full = P(Base, "voll");
        Directory.CreateDirectory(empty);
        Write(full, "x.txt", "x");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs[0].Source = P(Base, "fehlt");
        job.Sync.Pairs.Add(new FolderPair { Source = empty, Target = full });
        var engine = Engine();
        var plan = await engine.PlanAsync(job, Log);
        Assert.True(plan.HasError);
        Assert.True(plan.NeedsConfirmation);
        Assert.Contains(empty, plan.ConfirmText(50));
        await engine.RunAsync(job, plan, new SyncRunOptions { Log = Log, ConfirmedDeletions = true });
        Assert.False(Exists(full, "x.txt"));
    }

    [Fact]
    public async Task Versions_LongName_IsShortenedTo255()
    {
        string name = new string('x', 246) + ".txt";
        Write(Src, "a.txt", "a");
        Write(Dst, name, "lang");
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.False(Exists(Dst, name));
        var v = Assert.Single(VersionFiles(Dst));
        Assert.True(v.Length <= 255);
        Assert.EndsWith(".txt", v);
    }

    [Fact]
    public async Task Versions_OnOtherVolume_FileInUse_StaysAndIsNotReportedDeleted()
    {
        // MoveFileEx kopiert über Laufwerksgrenzen und meldet Erfolg, auch wenn sich das Original (laufendes Programm) nicht löschen lässt
        string? other = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => d.RootDirectory.FullName).FirstOrDefault(d => !d.Equals(Path.GetPathRoot(Base), StringComparison.OrdinalIgnoreCase));
        if (other == null) return; // nur ein Laufwerk: nicht prüfbar
        string vdir = Path.Combine(other, "gimbo-sync-tests-" + Guid.NewGuid().ToString("N")[..10]);
        try { Directory.CreateDirectory(vdir); } catch { return; }
        var running = new List<System.Diagnostics.Process>();
        try
        {
            string ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
            Write(Src, "b.exe", "neu", T0.AddHours(1));
            File.Copy(ping, P(Dst, "b.exe"));
            File.Copy(ping, P(Dst, "weg.exe"));
            foreach (var exe in new[] { "b.exe", "weg.exe" })
                running.Add(System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(P(Dst, exe), "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!);
            var job = Job(SyncMode.Mirror, s => s.VersionFolder = vdir);
            List<string> Versions() => Directory.EnumerateFiles(vdir, "*", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f) != SyncVersions.MarkerName).ToList();
            var r = await RunAsync(job);
            Assert.Equal(0, r.Deleted);
            Assert.Equal(0, r.Updated);
            Assert.True(Exists(Dst, "weg.exe"));
            Assert.NotEqual("neu", Read(Dst, "b.exe"));
            Assert.Empty(Versions());

            foreach (var p in running) { p.Kill(); p.WaitForExit(); }
            var r2 = await RunAsync(job);
            Assert.Equal(1, r2.Deleted);
            Assert.Equal("neu", Read(Dst, "b.exe"));
            Assert.Equal(2, Versions().Count);
        }
        finally
        {
            foreach (var p in running) { try { p.Kill(); p.WaitForExit(); } catch { } p.Dispose(); }
            ForceDelete(vdir);
        }
    }

    [Fact]
    public async Task ChainedMirror_SubfolderWithoutCounterpart_IsReportedAsExcluded()
    {
        // Gegenstück in der Quelle gelöscht: der Ordner im Ziel bleibt stehen, das Protokoll sagt warum
        Write(Src, "a.txt", "a");
        Write(Dst, "Fotos\\original.jpg", "o");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Dst, "Fotos"), Target = P(Base, "nas-fotos") });
        var plan = await Engine().PlanAsync(job, Log);
        Assert.False(plan.NeedsConfirmation);
        Assert.Contains(Log.Lines, l => l.Level == LogLevel.Info && l.Text.Contains("Fotos") && l.Text.Contains(Util.L.T("ausgenommen", "excluded")));
        Assert.DoesNotContain(plan.Pairs[0].Describe(), a => a.Path.StartsWith("Fotos", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Scan_LargeFileHeldOpen_ReportsCurrentSize()
    {
        WriteBytes(Src, "outlook.pst", 16 * 1024 * 1024, 1);
        using var fs = new FileStream(P(Src, "outlook.pst"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        fs.Seek(0, SeekOrigin.End);
        fs.Write(new byte[1024 * 1024]);
        fs.Flush();
        // Ordnereintrag kann noch die alte Größe zeigen, solange die Datei offen ist
        var tree = SyncScanner.Scan(Src, SyncFilter.Create(null), new ScanOptions { RefreshLargeFiles = true });
        Assert.Equal(17L * 1024 * 1024, tree[tree.Find("outlook.pst")].Size);
    }

    [Fact]
    public async Task ChangedSincePlan_IsSkippedNotOverwritten()
    {
        Write(Src, "a.txt", "quelle", T0.AddHours(1));
        Write(Dst, "a.txt", "ziel");
        Write(Dst, "weg.txt", "weg");
        var engine = Engine();
        var job = Job(SyncMode.Mirror);
        var plan = await engine.PlanAsync(job, Log);
        // zwischen Vorschau und Ausführung ändert jemand das Ziel
        Write(Dst, "a.txt", "ganz neu im ziel", T0.AddDays(2));
        Write(Dst, "weg.txt", "doch wichtig", T0.AddDays(2));
        var r = await engine.RunAsync(job, plan, new SyncRunOptions { Log = Log });
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.Equal(2, r.Skipped);
        Assert.Equal("ganz neu im ziel", Read(Dst, "a.txt"));
        Assert.Equal("doch wichtig", Read(Dst, "weg.txt"));
    }

    [Fact]
    public async Task Mirror_NeverDeletesGimboStoreInTarget()
    {
        // Spiegeln nach E:\ mit dem Abbild-Speicher eines anderen PCs: er bleibt; der eigene liegt auch in der Quelle und wird normal gespiegelt
        Write(Src, "a.txt", "A");
        Write(Src, "Gimbo Backup\\eigen\\gimbo-repo.json", RepoJson(StoreA, 1), T0.AddHours(1));
        Write(Src, "Gimbo Backup\\PC-B\\notiz.txt", "notiz");
        Write(Dst, "Gimbo Backup\\PC-B\\gimbo-repo.json", "{}");
        Write(Dst, "Gimbo Backup\\PC-B\\packs\\00\\x.pack", "pack");
        Write(Dst, "Gimbo Backup\\eigen\\gimbo-repo.json", RepoJson(StoreA));
        Write(Dst, "Gimbo Backup\\eigen\\alt.pack", "alt");
        Write(Dst, "weg.txt", "weg");
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.MaxDeletePercent = 0));
        Assert.NotEqual(RunOutcome.Failed, r.Outcome);
        Assert.Equal(["a.txt", "Gimbo Backup\\eigen\\gimbo-repo.json", "Gimbo Backup\\PC-B\\gimbo-repo.json", "Gimbo Backup\\PC-B\\notiz.txt",
            "Gimbo Backup\\PC-B\\packs\\00\\x.pack"], Files(Dst));
        Assert.Equal(RepoJson(StoreA, 1), Read(Dst, "Gimbo Backup\\eigen\\gimbo-repo.json"));
        Assert.Equal("notiz", Read(Dst, "Gimbo Backup\\PC-B\\notiz.txt")); // in den fremden Speicher hineinkopieren bleibt erlaubt
        Assert.Contains(Log.Lines, l => l.Text.Contains(Util.L.T("Gimbo-Speicher im Ziel", "Gimbo store in the target")));
    }

    [Fact]
    public async Task Mirror_OwnStoreToSecondCopy_DeletesInside()
    {
        // E:\Speicher → F:\Speicher als zweite Kopie: sonst wüchse die Kopie mit jedem Aufräumen der Quelle weiter
        Write(Src, "gimbo-repo.json", RepoJson(StoreA, 1), T0.AddHours(1));
        Write(Src, "packs\\00\\neu.pack", "neu");
        Write(Dst, "gimbo-repo.json", RepoJson(StoreA));
        Write(Dst, "packs\\00\\alt.pack", "alt");
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.MaxDeletePercent = 0));
        Assert.NotEqual(RunOutcome.Failed, r.Outcome);
        Assert.Equal(["gimbo-repo.json", "packs\\00\\neu.pack"], Files(Dst));
        Assert.DoesNotContain(Log.Lines, l => l.Text.Contains(Util.L.T("Gimbo-Speicher im Ziel", "Gimbo store in the target")));
    }

    [Fact]
    public async Task Mirror_DifferentStoresAtSamePath_NothingTouched()
    {
        // D:\Gimbo Backup\System → E:\Gimbo Backup\System, aber zwei Abbild-Aufträge gleichen Namens: zwei verschiedene Speicher
        Write(Src, "a.txt", "A");
        Write(Src, "Gimbo Backup\\System\\gimbo-repo.json", RepoJson(StoreA), T0.AddHours(1));
        Write(Src, "Gimbo Backup\\System\\packs\\00\\a.pack", "a");
        Write(Dst, "Gimbo Backup\\System\\gimbo-repo.json", RepoJson(StoreB));
        Write(Dst, "Gimbo Backup\\System\\packs\\00\\b.pack", "b");
        Write(Dst, "Gimbo Backup\\Kaputt\\gimbo-repo.json", "{ unlesbar");
        Write(Dst, "Gimbo Backup\\Kaputt\\x.pack", "x");
        Write(Src, "Gimbo Backup\\Kaputt\\gimbo-repo.json", RepoJson(StoreB), T0.AddHours(1));
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.MaxDeletePercent = 0));
        Assert.NotEqual(RunOutcome.Failed, r.Outcome);
        Assert.Equal(["a.txt", "Gimbo Backup\\Kaputt\\gimbo-repo.json", "Gimbo Backup\\Kaputt\\x.pack", "Gimbo Backup\\System\\gimbo-repo.json",
            "Gimbo Backup\\System\\packs\\00\\b.pack"], Files(Dst));
        Assert.Equal(RepoJson(StoreB), Read(Dst, "Gimbo Backup\\System\\gimbo-repo.json"));
        Assert.Equal("{ unlesbar", Read(Dst, "Gimbo Backup\\Kaputt\\gimbo-repo.json")); // Kennung nicht lesbar: gilt als fremd
        Assert.Contains(Log.Lines, l => l.Text.Contains(Util.L.T("Zwei verschiedene Gimbo-Speicher", "Two different Gimbo stores"))
                                        && l.Text.Contains(Util.L.T("umbenennen oder löschen", "rename or delete")));
    }

    [Fact]
    public void StoreId_OversizedConfig_IsUnknown()
    {
        Write(Src, "klein\\gimbo-repo.json", RepoJson(StoreA));
        Write(Src, "gross\\gimbo-repo.json", RepoJson(StoreA) + new string(' ', 1 << 20));
        Assert.Equal(StoreA, SyncScanner.StoreId(P(Src, "klein")));
        Assert.Null(SyncScanner.StoreId(P(Src, "gross")));
    }

    /// <summary>Ordner als eigenes Laufwerk (subst, geht ohne Adminrechte) – höchster freier Buchstabe; null: nicht möglich.</summary>
    private static string? Subst(string folder)
    {
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        for (char c = 'Z'; c >= 'G'; c--)
        {
            if (used.Contains(c) || Directory.Exists(c + ":\\")) continue;
            if (SubstExe($"{c}: \"{folder}\"") && Directory.Exists(c + ":\\")) return c + ":\\";
            return null;
        }
        return null;
    }

    private static bool SubstExe(string args)
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("subst.exe", args) { CreateNoWindow = true, UseShellExecute = false })!;
            return p.WaitForExit(10000) && p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Theory]
    [InlineData(DeletionHandling.Versioning)]
    [InlineData(DeletionHandling.Permanent)]
    public async Task Mirror_DriveRootAsTarget_CopiesReplacesAndDeletes(DeletionHandling deletion)
    {
        // USB-Stick „E:\“ als Ziel: Dateien direkt in der Wurzel, neue Ordner und der Versionsordner auf der Wurzel
        string folder = P(Base, "stick");
        Directory.CreateDirectory(folder);
        if (Subst(folder) is not { } drive) return;
        try
        {
            Write(Src, "neu.txt", "neu");
            Write(Src, "geaendert.txt", "neuer Inhalt", T0.AddHours(1));
            Write(Src, @"sub\b.txt", "b");
            Write(folder, "geaendert.txt", "alt");
            Write(folder, "weg.txt", "weg");
            Write(folder, @"altsub\c.txt", "c");
            var job = Job(SyncMode.Mirror, s => { s.Deletion = deletion; s.Pairs[0].Target = drive; });
            var r = await RunAsync(job, confirm: true);
            Assert.Equal(RunOutcome.Success, r.Outcome);
            Assert.Equal(["geaendert.txt", "neu.txt", @"sub\b.txt"], Files(folder));
            Assert.Equal("neuer Inhalt", Read(folder, "geaendert.txt"));
            Assert.Equal((2, 1, 2), (r.Copied, r.Updated, r.Deleted));
            if (deletion == DeletionHandling.Versioning)
            {
                Assert.True(Directory.Exists(drive + SyncPaths.VersionFolderName));
                Assert.Equal(3, VersionFiles(folder).Count);
            }
            else
            {
                Assert.Empty(VersionFiles(folder));
            }
        }
        finally
        {
            SubstExe($"{drive[..2]} /d");
        }
    }

    [Fact]
    public async Task TwoWay_DriveRootAsLeftSide_CopiesAndVersionsOnTheRoot()
    {
        string folder = P(Base, "stick");
        Directory.CreateDirectory(folder);
        if (Subst(folder) is not { } drive) return;
        try
        {
            Write(folder, "links.txt", "L");
            Write(folder, "weg.txt", "w");
            Write(Dst, @"neu\rechts.txt", "R");
            var job = Job(SyncMode.TwoWay, s => s.Pairs[0].Source = drive);
            Assert.Equal(RunOutcome.Success, (await RunAsync(job)).Outcome);
            Assert.Equal(["links.txt", @"neu\rechts.txt", "weg.txt"], Files(folder));
            Assert.Equal(Files(folder), Files(Dst));

            File.Delete(P(Dst, "weg.txt"));
            Write(Dst, "links.txt", "rechts geändert", T0.AddHours(1));
            Assert.Equal(RunOutcome.Success, (await RunAsync(job)).Outcome);
            Assert.False(Exists(folder, "weg.txt"));
            Assert.Equal("rechts geändert", Read(folder, "links.txt"));
            Assert.Equal(2, VersionFiles(folder).Count);
        }
        finally
        {
            SubstExe($"{drive[..2]} /d");
        }
    }

    /// <summary>Ergebnis und Protokoll eines Laufs als Text (für Meldungen fehlgeschlagener Prüfungen).</summary>
    private string Describe(SyncResult r) =>
        $"{r.Outcome} c={r.Copied} u={r.Updated} d={r.Deleted} m={r.Moved} ren={r.Renamed} conf={r.Conflicts} sk={r.Skipped} f={r.Failed} vr={r.VersionsRemoved} {r.Message} | "
        + string.Join(" | ", r.Errors) + " | " + string.Join(" | ", Log.Lines.Select(l => l.Text));

    [Theory]
    [InlineData(DeletionHandling.RecycleBin, false)]
    [InlineData(DeletionHandling.RecycleBin, true)]
    [InlineData(DeletionHandling.Versioning, true)]
    public async Task Mirror_DriveRootAsTarget_RecyclesMovesAndRenamesCase(DeletionHandling deletion, bool verifyAndPermissions)
    {
        string folder = P(Base, "stick");
        Directory.CreateDirectory(folder);
        if (Subst(folder) is not { } drive) return;
        try
        {
            Write(Src, "neu.txt", "neu");
            Write(Src, "geaendert.txt", "neuer Inhalt", T0.AddHours(1));
            Write(Src, "Gross.txt", "case");
            WriteBytes(Src, "umbenannt.bin", 200_000, 7);
            WriteBytes(Src, @"Ordner2\x.bin", 100_000, 8);
            Directory.CreateDirectory(P(Src, "leer"));
            Write(folder, "geaendert.txt", "alt");
            Write(folder, "gross.txt", "case");
            WriteBytes(folder, "alt.bin", 200_000, 7);
            WriteBytes(folder, @"Ordner1\x.bin", 100_000, 8);
            Write(folder, "weg.txt", "weg");
            Write(folder, @"altsub\c.txt", "c");
            var rec = new FakeRecycler(P(Base, "papierkorb"));
            var job = Job(SyncMode.Mirror, s =>
            {
                s.Deletion = deletion;
                s.Pairs[0].Target = drive;
                s.CopyPermissions = s.VerifyCopies = verifyAndPermissions;
                s.VersionKeepCount = 1;
            });
            var r = await RunAsync(job, Engine(rec), confirm: true);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal(["geaendert.txt", "Gross.txt", "neu.txt", @"Ordner2\x.bin", "umbenannt.bin"], Files(folder));
            Assert.Equal("Gross.txt", Path.GetFileName(Directory.GetFiles(folder, "gross.txt")[0]));
            Assert.True(DirExists(folder, "leer"));
            Assert.False(DirExists(folder, "altsub"));
            Assert.False(DirExists(folder, "Ordner1"));
            Assert.Equal((1, 1), (r.Renamed, r.Updated));
            Assert.True(r.Moved >= 1, Describe(r));

            // zweiter Lauf ersetzt wieder (Versionen über der Grenze werden aufgeräumt)
            Write(Src, "geaendert.txt", "dritte", T0.AddHours(2));
            var r2 = await RunAsync(job, Engine(rec), confirm: true);
            Assert.True(r2.Outcome == RunOutcome.Success, Describe(r2));
            Assert.Equal("dritte", Read(folder, "geaendert.txt"));
        }
        finally
        {
            SubstExe($"{drive[..2]} /d");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomVersionFolderOnDriveRoot_KeepsOnlyTheNewest(bool twoWay)
    {
        string vfolder = P(Base, "versionen-stick");
        Directory.CreateDirectory(vfolder);
        if (Subst(vfolder) is not { } vdrive) return;
        try
        {
            Write(Src, "a.txt", "1", T0.AddHours(1));
            Write(Dst, "a.txt", "0");
            var job = Job(twoWay ? SyncMode.TwoWay : SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.VersionFolder = vdrive; s.VersionKeepCount = 1; });
            for (int k = 1; k < 5; k++)
            {
                Write(Src, "a.txt", k.ToString(), T0.AddHours(k));
                var r = await RunAsync(job, confirm: true);
                Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            }
            Assert.Equal("4", Read(Dst, "a.txt"));
            var versions = Directory.GetFiles(vfolder, "a *.txt", SearchOption.AllDirectories);
            Assert.True(versions.Length == 1, string.Join(", ", versions)); // Läufe in derselben Sekunde: welche bleibt, entscheidet der Zähler
        }
        finally
        {
            SubstExe($"{vdrive[..2]} /d");
        }
    }

    [Fact]
    public async Task TwoWay_BothSidesDriveRoots_ConflictKeepsBoth()
    {
        string lf = P(Base, "L"), rf = P(Base, "R");
        Directory.CreateDirectory(lf);
        Directory.CreateDirectory(rf);
        if (Subst(lf) is not { } l) return;
        string? rr = null;
        try
        {
            if ((rr = Subst(rf)) == null) return;
            Write(lf, "k.txt", "basis");
            var job = Job(SyncMode.TwoWay, s => { s.Pairs[0].Source = l; s.Pairs[0].Target = rr; });
            var r = await RunAsync(job);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Write(lf, "k.txt", "links", T0.AddHours(1));
            Write(rf, "k.txt", "rechts!", T0.AddHours(2));
            WriteBytes(lf, "gross.bin", (int)SyncExecutor.LargeFileThreshold + 1000, 3);
            var r2 = await RunAsync(job);
            Assert.True(r2.Outcome is RunOutcome.Success or RunOutcome.Warning, Describe(r2));
            Assert.Equal(1, r2.Conflicts);
            Assert.Equal(Files(lf), Files(rf));
            Assert.Equal(3, Files(lf).Count); // gross.bin, k.txt und die zweite Fassung von k.txt
            Assert.Equal(["links", "rechts!"], Files(lf).Where(f => f.StartsWith('k')).Select(f => Read(lf, f)).Order());
        }
        finally
        {
            SubstExe($"{l[..2]} /d");
            if (rr != null) SubstExe($"{rr[..2]} /d");
        }
    }

    [Fact]
    public async Task Mirror_DriveRootAsSource_WithVerifyAndPermissions()
    {
        string sf = P(Base, "S");
        Directory.CreateDirectory(sf);
        if (Subst(sf) is not { } s0) return;
        try
        {
            Write(sf, "a.txt", "a");
            Write(sf, @"d\b.txt", "b");
            var job = Job(SyncMode.Mirror, s => { s.Pairs[0].Source = s0; s.VerifyCopies = true; s.CopyPermissions = true; });
            var r = await RunAsync(job, confirm: true);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal(["a.txt", @"d\b.txt"], Files(Dst));
        }
        finally
        {
            SubstExe($"{s0[..2]} /d");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JunctionAboveTarget_IsUsedOnlyIfAnAdminMadeIt(bool viaSubst)
    {
        string real = P(Base, "echt");
        Directory.CreateDirectory(P(real, "Backup"));
        string j = P(Base, "j");
        if (!Tests.Rescue.RescueSafetyTests.MakeJunction(j, real)) return;
        string? drive = viaSubst ? Subst(j) : null;
        if (viaSubst && drive == null) return;
        try
        {
            string target = drive ?? P(j, "Backup");
            string realTarget = viaSubst ? real : P(real, "Backup");
            Write(Src, "a.txt", "1", T0.AddHours(1));
            Write(realTarget, "a.txt", "0");
            Write(realTarget, "weg.txt", "w");
            var job = Job(SyncMode.Mirror, s => s.Pairs[0].Target = target);
            var r = await RunAsync(job, confirm: true);

            // auch hinter einem subst-Laufwerk: nur eine Junction von Administratoren gilt
            if (AdminMade(j))
            {
                Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
                Assert.Equal("1", Read(realTarget, "a.txt"));
                Assert.False(Exists(realTarget, "weg.txt"));
            }
            else
            {
                Assert.Equal(RunOutcome.Failed, r.Outcome);
                Assert.Equal("0", Read(realTarget, "a.txt"));
                Assert.True(Exists(realTarget, "weg.txt"));
            }
        }
        finally
        {
            if (drive != null) SubstExe($"{drive[..2]} /d");
            Directory.Delete(j); // nur die Verknüpfung
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyReadOnlyAndAlternateStream_AreCopied(bool verifyAndPermissions)
    {
        File.WriteAllBytes(P(Src, "leer.txt"), []);
        File.SetLastWriteTimeUtc(P(Src, "leer.txt"), T0);
        Write(Src, "ro.txt", "ro");
        File.SetAttributes(P(Src, "ro.txt"), FileAttributes.ReadOnly);
        Write(Src, "ads.txt", "haupt");
        File.WriteAllText(P(Src, "ads.txt") + ":zone", "x");
        File.SetLastWriteTimeUtc(P(Src, "ads.txt"), T0);
        File.WriteAllBytes(P(Dst, "wird-leer.txt"), [1]);
        File.WriteAllBytes(P(Src, "wird-leer.txt"), []);
        File.SetLastWriteTimeUtc(P(Src, "wird-leer.txt"), T0.AddHours(1));
        var job = Job(SyncMode.Mirror, s => s.CopyPermissions = s.VerifyCopies = verifyAndPermissions);
        var r = await RunAsync(job, confirm: true);
        Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
        Assert.Equal(0, new FileInfo(P(Dst, "leer.txt")).Length);
        Assert.Equal(0, new FileInfo(P(Dst, "wird-leer.txt")).Length);
        Assert.True((File.GetAttributes(P(Dst, "ro.txt")) & FileAttributes.ReadOnly) != 0);
        Assert.Equal("x", File.ReadAllText(P(Dst, "ads.txt") + ":zone"));
    }

    [Fact]
    public async Task HardLinkedFiles_AreCopiedAndReplaced()
    {
        // feste Links in der Quelle (zwei Namen, ein Inhalt) und im Ziel (die ersetzte Datei hat einen zweiten Namen)
        Write(Src, @"a\eins.txt", "inhalt");
        Directory.CreateDirectory(P(Src, "b"));
        Directory.CreateDirectory(P(Dst, "y"));
        Write(Dst, @"x\alt.txt", "alt");
        if (!SyncNative.CreateHardLink(SyncPaths.Long(P(Src, @"b\zwei.txt")), SyncPaths.Long(P(Src, @"a\eins.txt")), 0)
            || !SyncNative.CreateHardLink(SyncPaths.Long(P(Dst, @"y\alt2.txt")), SyncPaths.Long(P(Dst, @"x\alt.txt")), 0)) return;
        Write(Src, @"x\alt.txt", "neu", T0.AddHours(1));
        var job = Job(SyncMode.Mirror, s => { s.VerifyCopies = true; s.CopyPermissions = true; });
        var r = await RunAsync(job, confirm: true);
        Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
        Assert.Equal("inhalt", Read(Dst, @"b\zwei.txt"));
        Assert.Equal("neu", Read(Dst, @"x\alt.txt"));
        Assert.False(Exists(Dst, @"y\alt2.txt"));
    }
}

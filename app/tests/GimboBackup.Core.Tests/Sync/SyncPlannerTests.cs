using GimboBackup.Core.Jobs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

/// <summary>Planer ohne Dateisystem: Bäume aus Listen.</summary>
public class SyncPlannerTests
{
    private static readonly DateTime T = new(2024, 5, 1, 10, 0, 0, DateTimeKind.Utc);

    private static ScanTree Tree(string root, params ScanItem[] items) => ScanTree.FromEntries(root, items);

    private static ScanItem F(string path, long size = 100, DateTime? t = null) => ScanItem.File(path, size, t ?? T);

    private static ScanItem D(string path) => ScanItem.Dir(path);

    private static SyncSettings S(SyncMode mode = SyncMode.Mirror, Action<SyncSettings>? c = null)
    {
        var s = new SyncSettings { Mode = mode };
        c?.Invoke(s);
        return s;
    }

    private static List<SyncActionInfo> Plan(ScanTree a, ScanTree b, SyncSettings s, SyncPlanInput? input = null) =>
        SyncPlanner.Plan(a, b, s, input).Describe().ToList();

    [Fact]
    public void TimeTolerance()
    {
        long t = T.Ticks;
        Assert.True(SyncPlanner.TimesEqual(t, t + TimeSpan.FromSeconds(2).Ticks, false));
        Assert.False(SyncPlanner.TimesEqual(t, t + TimeSpan.FromSeconds(3).Ticks, true));
        Assert.True(SyncPlanner.TimesEqual(t, t + TimeSpan.FromHours(1).Ticks, true));
        Assert.False(SyncPlanner.TimesEqual(t, t + TimeSpan.FromHours(1).Ticks, false)); // NTFS: eine Stunde ist eine echte Änderung
        Assert.True(SyncPlanner.TimesEqual(t, t - TimeSpan.FromHours(1).Ticks + TimeSpan.FromSeconds(1).Ticks, true));
        Assert.False(SyncPlanner.TimesEqual(t, t + TimeSpan.FromMinutes(61).Ticks, true));
        Assert.False(SyncPlanner.TimesEqual(t, t + TimeSpan.FromHours(2).Ticks, true));
    }

    [Fact]
    public void Mirror_NewChangedDeletedEqual()
    {
        var src = Tree("S:", F("neu.txt"), F("gleich.txt"), F("fat.txt", t: T.AddSeconds(2)), F("sommerzeit.txt", t: T.AddHours(1)),
            F("geändert.txt", 200), F("zeit.txt", t: T.AddSeconds(3)), D("leer"));
        var dst = Tree("D:", F("gleich.txt"), F("fat.txt"), F("sommerzeit.txt"), F("geändert.txt", 100), F("zeit.txt"), F("weg.txt"), D("alt"), F("alt\\x.txt"));
        var plan = SyncPlanner.Plan(src, dst, S(), new SyncPlanInput { AllowHourShift = true });
        var acts = plan.Describe().ToList();
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Copy && a.Path == "neu.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Path == "geändert.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Path == "zeit.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Delete && a.Path == "weg.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Delete && a.Path == "alt\\x.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.DeleteDir && a.Path == "alt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.CreateDir && a.Path == "leer");
        Assert.DoesNotContain(acts, a => a.Path is "gleich.txt" or "fat.txt" or "sommerzeit.txt");
        Assert.Equal(1, plan.Totals.Copies);
        Assert.Equal(2, plan.Totals.Updates);
        Assert.Equal(2, plan.Totals.Deletes);
        Assert.Equal(2.0 / 7 * 100, plan.DeletePercent, 3);
    }

    [Fact]
    public void HourShift_OnlyForLocalTimeFileSystems()
    {
        var src = Tree("S:", F("a.txt", t: T.AddHours(1)));
        var dst = Tree("D:", F("a.txt"));
        Assert.Single(Plan(src, dst, S()));            // NTFS auf beiden Seiten: geändert
        dst.LocalTimes = true;                        // Ziel ist FAT/exFAT
        Assert.Empty(Plan(src, dst, S()));
    }

    [Fact]
    public void MoveDetection_NeedsSameCreationTimeAndExtension()
    {
        var src = Tree("S:", F(@"neu\a.txt", 400, T), F(@"neu\b.doc", 500, T));
        var dst = Tree("D:", F(@"alt\x.txt", 400, T), F(@"alt\b.txt", 500, T));
        dst.Items[dst.Find(@"alt\x.txt")].CreateTicks = T.AddDays(-5).Ticks; // andere Erstellzeit: andere Datei
        var acts = Plan(src, dst, S());
        Assert.DoesNotContain(acts, a => a.Kind == SyncActionKind.Move);
        Assert.Equal(2, acts.Count(a => a.Kind == SyncActionKind.Copy));
    }

    [Fact]
    public void Update_NeverDeletes_TargetNewerKept()
    {
        var src = Tree("S:", F("a.txt", t: T.AddHours(3)), F("b.txt", 50, T), F("c.txt", 10, T));
        var dst = Tree("D:", F("a.txt"), F("b.txt", 60, T.AddDays(1)), F("c.txt", 20, T), F("nur-ziel.txt"));
        var plan = SyncPlanner.Plan(src, dst, S(SyncMode.Update));
        var acts = plan.Describe().ToList();
        Assert.Single(acts);
        Assert.Equal(SyncActionKind.Update, acts[0].Kind);
        Assert.Equal("a.txt", acts[0].Path);
        Assert.Equal(1, plan.Totals.TargetNewer);
        Assert.Equal(1, plan.Totals.Skipped); // gleiche Zeit, andere Größe
    }

    [Fact]
    public void CaseOnlyRename()
    {
        var src = Tree("S:", F("foto.jpg"), D("bilder"), F("bilder\\x.txt"));
        var dst = Tree("D:", F("Foto.JPG"), D("Bilder"), F("Bilder\\x.txt"));
        var acts = Plan(src, dst, S());
        Assert.Equal(2, acts.Count);
        Assert.Contains(acts, a => a.Kind == SyncActionKind.RenameCase && a.Path == "Foto.JPG" && a.NewPath == "foto.jpg");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.RenameCase && a.IsDirectory && a.NewPath == "bilder");
    }

    [Fact]
    public void MoveDetection_UniqueOnly()
    {
        var src = Tree("S:", F("neu\\film.mkv", 5000, T), F("kopie1\\x.bin", 7, T), F("kopie2\\y.bin", 7, T));
        var dst = Tree("D:", F("alt\\film.mkv", 5000, T), F("z\\a.bin", 7, T), F("z\\b.bin", 7, T));
        var plan = SyncPlanner.Plan(src, dst, S());
        var acts = plan.Describe().ToList();
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Move && a.Path == "alt\\film.mkv" && a.NewPath == "neu\\film.mkv");
        // zwei gleich große, gleich alte Kandidaten mit anderem Namen: nicht raten, kopieren
        Assert.Equal(2, acts.Count(a => a.Kind == SyncActionKind.Copy));
        Assert.Equal(2, acts.Count(a => a.Kind == SyncActionKind.Delete));
        Assert.Equal(1, plan.Totals.Moves);
        Assert.Equal(0, plan.Totals.CopyBytes - 14);

        var noMoves = SyncPlanner.Plan(src, dst, S(c: s => s.DetectMoves = false));
        Assert.Equal(0, noMoves.Totals.Moves);
        Assert.Equal(3, noMoves.Totals.Copies);
    }

    [Fact]
    public void MoveDetection_SameNamePreferred()
    {
        var src = Tree("S:", F("neu\\a.txt", 7, T));
        var dst = Tree("D:", F("alt\\a.txt", 7, T), F("alt\\b.txt", 7, T));
        var acts = Plan(src, dst, S());
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Move && a.Path == "alt\\a.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Delete && a.Path == "alt\\b.txt");
    }

    [Fact]
    public void MoveDetection_HugeSameSizeBucket_FallsBackToCopy()
    {
        // 1001 gleich große Waisen: keine Verschiebungssuche (sonst quadratisch), trotzdem richtig per Kopieren + Löschen
        var src = Tree("S:", F("neu\\a.txt", 7, T));
        var dst = Tree("D:", Enumerable.Range(0, 1001).Select(i => F($"alt\\f{i}.txt", 7, T)).Append(F("alt\\a.txt", 7, T)).ToArray());
        var plan = SyncPlanner.Plan(src, dst, S(c: s => s.MaxDeletePercent = 0));
        Assert.Equal(0, plan.Totals.Moves);
        Assert.Equal(1, plan.Totals.Copies);
        Assert.Equal(1002, plan.Totals.Deletes);
    }

    [Fact]
    public void SafetyBrake_CountsPermanentOverwrites()
    {
        // alles verschlüsselt (andere Größe): ohne Versionen wäre jede Zieldatei verloren wie gelöscht
        var src = Tree("S:", Enumerable.Range(0, 20).Select(i => F($"f{i}.txt", 200)).ToArray());
        var dst = Tree("D:", Enumerable.Range(0, 20).Select(i => F($"f{i}.txt", 100)).ToArray());
        var permanent = SyncPlanner.Plan(src, dst, S(c: s => { s.Deletion = DeletionHandling.Permanent; s.MaxDeletePercent = 50; }));
        Assert.Equal(20, permanent.Totals.Updates);
        Assert.True(permanent.TooManyDeletions);
        // mit Versionen bleibt die alte Fassung erhalten: keine Bremse
        var versioned = SyncPlanner.Plan(src, dst, S(c: s => { s.Deletion = DeletionHandling.Versioning; s.MaxDeletePercent = 50; }));
        Assert.False(versioned.TooManyDeletions);
    }

    [Fact]
    public void SourceMissing_IsError_NeverEmpty()
    {
        var src = new ScanTree(@"S:\fehlt") { RootState = ScanRootState.Missing };
        var dst = Tree("D:", F("a.txt"));
        var plan = SyncPlanner.Plan(src, dst, S());
        Assert.True(plan.SourceMissing);
        Assert.True(plan.HasError);
        Assert.Empty(plan.Actions);
    }

    [Fact]
    public void SafetyBrakes()
    {
        var empty = Tree("S:");
        var full = Tree("D:", Enumerable.Range(0, 20).Select(i => F($"f{i}.txt")).ToArray());
        var p1 = SyncPlanner.Plan(empty, full, S());
        Assert.True(p1.SuspiciousEmptySource);
        Assert.True(p1.NeedsConfirmation);
        Assert.Equal(100, p1.DeletePercent);

        var half = Tree("S:", Enumerable.Range(0, 8).Select(i => F($"f{i}.txt")).ToArray());
        var p2 = SyncPlanner.Plan(half, full, S(c: s => s.MaxDeletePercent = 50));
        Assert.False(p2.SuspiciousEmptySource);
        Assert.True(p2.TooManyDeletions); // 12 von 20 = 60 %

        var p3 = SyncPlanner.Plan(half, full, S(c: s => s.MaxDeletePercent = 0));
        Assert.False(p3.TooManyDeletions);

        // wenige Löschungen lösen die Prozent-Bremse nicht aus
        var small = SyncPlanner.Plan(Tree("S:", F("a.txt")), Tree("D:", F("a.txt"), F("b.txt"), F("c.txt")), S());
        Assert.False(small.TooManyDeletions);
        Assert.False(small.NeedsConfirmation);

        // Aktualisieren löscht nie
        Assert.False(SyncPlanner.Plan(empty, full, S(SyncMode.Update)).NeedsConfirmation);
    }

    [Fact]
    public void UnreadableSourceFolder_NothingDeletedThere()
    {
        var src = Tree("S:", ScanItem.Dir("gesperrt", flags: ScanFlags.Unreadable), F("ok.txt"));
        var dst = Tree("D:", F("gesperrt\\wichtig.txt"), F("gesperrt\\sub\\x.txt"), F("ok.txt"), F("weg.txt"));
        var acts = Plan(src, dst, S());
        Assert.Single(acts);
        Assert.Equal("weg.txt", acts[0].Path);
    }

    [Fact]
    public void LinksAndCaseDuplicatesAreNotTouched()
    {
        var src = Tree("S:", ScanItem.Dir("link", flags: ScanFlags.Link), new ScanItem("a.txt", false, 1, T, 0, ScanFlags.CaseDuplicate));
        var dst = Tree("D:", F("link\\x.txt"), F("a.txt", 5));
        var plan = SyncPlanner.Plan(src, dst, S());
        Assert.Empty(plan.Actions);
        Assert.Equal(1, plan.Totals.Skipped);
    }

    [Fact]
    public void AttributeExcludedOnEitherSide_IsNeitherCopiedNorDeleted()
    {
        var filter = SyncFilter.Create(new FilterSet { MaxAgeDays = 30 }, null, T.AddDays(10));
        var src = Tree("S:", F("neu.txt", t: T.AddDays(5)), F("alt.txt", t: T.AddDays(-100)));
        var dst = Tree("D:", F("alt.txt", t: T.AddDays(5)), F("altes-ziel.txt", t: T.AddDays(-100)));
        var acts = Plan(src, dst, S(), new SyncPlanInput { Filter = filter });
        Assert.Single(acts);
        Assert.Equal("neu.txt", acts[0].Path);
    }

    [Fact]
    public void FileReplacesFolder_InMirror()
    {
        var src = Tree("S:", F("x"));
        var dst = Tree("D:", D("x"), F("x\\a.txt"));
        var acts = Plan(src, dst, S());
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Delete && a.Path == "x\\a.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.DeleteDir && a.Path == "x");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Copy && a.Path == "x");
        // Aktualisieren: nicht entscheidbar → übersprungen
        Assert.Empty(Plan(src, dst, S(SyncMode.Update)));
    }

    [Fact]
    public void ContentCompare_UsesDifferences()
    {
        var src = Tree("S:", F("a.bin", 10), F("b.bin", 10), F("c.bin", 11));
        var dst = Tree("D:", F("a.bin", 10), F("b.bin", 10, T.AddDays(-1)), F("c.bin", 12));
        var cands = SyncPlanner.FindContentCandidates(src, dst);
        Assert.Equal(2, cands.Count);
        var aKey = cands.Single(c => src[c.Left].Name == "a.bin");
        var differs = new HashSet<long> { SyncPlanner.ContentKey(aKey.Left, aKey.Right) };
        var acts = Plan(src, dst, S(c: s => s.Compare = CompareMethod.Content), new SyncPlanInput { ContentDiffers = differs });
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Path == "a.bin");
        Assert.DoesNotContain(acts, a => a.Path == "b.bin"); // Zeit anders, Inhalt gleich
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Path == "c.bin");
    }

    [Fact]
    public void IncludeFilters_OnlyScopedFolders()
    {
        var src = Tree("S:", ScanItem.Dir("struktur"), F("struktur\\a.jpg"));
        // „struktur“ passt nicht auf die Einschluss-Muster: wird nicht ausdrücklich angelegt (nur beim Kopieren mit)
        src.Items[src.Find("struktur")].Flags &= ~ScanFlags.InScope;
        var acts = Plan(src, Tree("D:"), S());
        Assert.Single(acts);
        Assert.Equal(SyncActionKind.Copy, acts[0].Kind);
    }

    private const FileAttributes Recall = (FileAttributes)0x400000;

    [Fact]
    public void RenamedOnlineOnlyFolder_KeepsTheOnlyCopyInTheTarget()
    {
        // „Speicher freigeben“ und dann umbenannt: am neuen Ort nicht lesbar, die Kopie unter dem alten Namen ist die einzige gesicherte Fassung
        var src = Tree("S:", D("Urlaub"), ScanItem.File(@"Urlaub\a.jpg", 1000, T, Recall), ScanItem.File(@"Urlaub\b.jpg", 2000, T, Recall), F("rest.txt"));
        var dst = Tree("D:", D("Fotos"), D(@"Fotos\leer"), F(@"Fotos\a.jpg", 1000), F(@"Fotos\b.jpg", 2000), F(@"Fotos\weg.jpg", 3000), F("rest.txt"));
        foreach (bool moves in new[] { true, false })
        {
            var plan = SyncPlanner.Plan(src, dst, S(c: s => s.DetectMoves = moves));
            var gone = plan.Describe().Where(a => a.Kind is SyncActionKind.Delete or SyncActionKind.DeleteDir).Select(a => a.Path).Order().ToList();
            Assert.Equal([@"Fotos\leer", @"Fotos\weg.jpg"], gone); // wirklich Gelöschtes geht weiter weg, der Ordner bleibt
            Assert.Equal(1, plan.Totals.Deletes);
            Assert.Contains(plan.Warnings, w => w.Contains("Fotos"));
        }
    }

    [Fact]
    public void OnlineOnlyFileRenamedOntoAnExistingName_KeepsItsCopy()
    {
        // „x“ gelöscht, „y“ (nur online) in „x“ umbenannt: drüben ist „y“ die einzige Kopie des Inhalts
        var dst = Tree("D:", F("x.docx", 500), F("y.docx", 1000), F("z.docx", 1000));
        var src = Tree("S:", ScanItem.File("x.docx", 1000, T, Recall), F("z.docx", 1000));
        Assert.DoesNotContain(SyncPlanner.Plan(src, dst, S()).Describe(), a => a.Kind == SyncActionKind.Delete);

        // unverändert und nur online: schützt keine fremde Datei, die zufällig gleich groß und gleich alt ist
        src = Tree("S:", ScanItem.File("z.docx", 1000, T, Recall));
        Assert.Equal(2, SyncPlanner.Plan(src, dst, S()).Describe().Count(a => a.Kind == SyncActionKind.Delete));

        // zwei Wege, rechts nur online
        var st = State(("x.docx", 500, T, T), ("y.docx", 1000, T, T));
        var plan = SyncPlanner.Plan(Tree("L:", F("x.docx", 500), F("y.docx", 1000)), Tree("R:", ScanItem.File("x.docx", 1000, T, Recall)), S(SyncMode.TwoWay), new SyncPlanInput { State = st });
        Assert.DoesNotContain(plan.Describe(), a => a.Kind == SyncActionKind.Delete);
    }

    [Fact]
    public void OnlineOnlyFileRenamedAndOldNameReused_GoesToTheVersions()
    {
        var dst = Tree("D:", F("y.docx", 1000), F("Foo", 2000), F("weg.docx", 77));
        var src = Tree("S:", ScanItem.File("x.docx", 1000, T, Recall), F("y.docx", 300, T.AddDays(1)), D("Foo"), ScanItem.File(@"Foo\alt", 2000, T, Recall));
        var plan = SyncPlanner.Plan(src, dst, S(c: s => s.Deletion = DeletionHandling.Permanent));
        bool Kept(SyncActionKind kind, long size) => plan.Actions.Any(a => a.Kind == kind && dst[a.To].Size == size && (a.Flags & SyncActionFlags.KeepVersion) != 0);
        Assert.True(Kept(SyncActionKind.Update, 1000)); // die neue Datei wird gesichert, die alte Fassung bleibt als Version
        Assert.True(Kept(SyncActionKind.Delete, 2000));
        Assert.False(Kept(SyncActionKind.Delete, 77));
        Assert.Contains(plan.Warnings, w => w.Contains("y.docx") || w.Contains("Foo"));
    }

    [Fact]
    public void RenamedOnlineOnlyFile_TwoWay_StateKeepsIt()
    {
        var st = State((@"Alt\a.jpg", 1000, T, T));
        var l = Tree("L:", D("Neu"), ScanItem.File(@"Neu\a.jpg", 1000, T, Recall));
        var r = Tree("R:", D("Alt"), F(@"Alt\a.jpg", 1000));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay), new SyncPlanInput { State = st });
        Assert.DoesNotContain(plan.Describe(), a => a.Kind is SyncActionKind.Delete or SyncActionKind.DeleteDir);
        // stünde sie nicht mehr im Stand, kopierte der nächste Lauf sie als neu zurück nach links
        var rec = Assert.Single(plan.StateRecords!, x => x.Name == "a.jpg");
        Assert.True(rec.NewExists);
        Assert.Equal(1000, rec.NewSize);
        Assert.Equal(-1, rec.Action);
        Assert.True(Assert.Single(plan.StateRecords!, x => x.Name == "Alt").NewExists);
    }

    private static SyncState State(params (string Path, long Size, DateTime Left, DateTime Right)[] files)
    {
        var tree = ScanTree.FromEntries("", files.Select(f => new ScanItem(f.Path, false, f.Size, f.Left)));
        foreach (var f in files) tree.Items[tree.Find(f.Path)].CreateTicks = f.Right.Ticks;
        return new SyncState(tree, "L", "R", DateTime.UtcNow);
    }

    [Fact]
    public void TwoWay_FirstRun_OnlyMerges()
    {
        var l = Tree("L:", F("nur-links.txt"), F("beide.txt"), F("anders.txt", 1, T));
        var r = Tree("R:", F("nur-rechts.txt"), F("beide.txt"), F("anders.txt", 2, T.AddDays(1)));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.NewerWins));
        var acts = plan.Describe().ToList();
        Assert.True(plan.FirstTwoWayRun);
        Assert.DoesNotContain(acts, a => a.Kind is SyncActionKind.Delete or SyncActionKind.DeleteDir);
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Copy && a.Direction == SyncDirection.LeftToRight && a.Path == "nur-links.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Copy && a.Direction == SyncDirection.RightToLeft && a.Path == "nur-rechts.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Direction == SyncDirection.RightToLeft && a.Conflict);
    }

    [Fact]
    public void TwoWay_WithState_DetectsSides()
    {
        var st = State(("links-geändert.txt", 1, T, T), ("rechts-geändert.txt", 1, T, T), ("beide.txt", 1, T, T),
            ("links-gelöscht.txt", 1, T, T), ("rechts-gelöscht.txt", 1, T, T), ("beide-gelöscht.txt", 1, T, T),
            ("gelöscht-und-geändert.txt", 1, T, T), ("ruhig.txt", 1, T, T));
        var l = Tree("L:", F("links-geändert.txt", 2, T.AddHours(3)), F("rechts-geändert.txt", 1), F("beide.txt", 3, T.AddHours(3)),
            F("rechts-gelöscht.txt", 1), F("ruhig.txt", 1));
        var r = Tree("R:", F("links-geändert.txt", 1), F("rechts-geändert.txt", 5, T.AddHours(4)), F("beide.txt", 4, T.AddHours(5)),
            F("links-gelöscht.txt", 1), F("gelöscht-und-geändert.txt", 9, T.AddHours(2)), F("ruhig.txt", 1));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.KeepBoth), new SyncPlanInput { State = st });
        var acts = plan.Describe().ToList();
        Assert.False(plan.FirstTwoWayRun);
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Direction == SyncDirection.LeftToRight && a.Path == "links-geändert.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Direction == SyncDirection.RightToLeft && a.Path == "rechts-geändert.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.KeepBoth && a.Path == "beide.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Delete && a.Direction == SyncDirection.LeftToRight && a.Path == "links-gelöscht.txt");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Delete && a.Direction == SyncDirection.RightToLeft && a.Path == "rechts-gelöscht.txt");
        // links gelöscht, rechts geändert: Änderung gewinnt, kommt zurück nach links
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Copy && a.Direction == SyncDirection.RightToLeft && a.Path == "gelöscht-und-geändert.txt");
        Assert.DoesNotContain(acts, a => a.Path is "ruhig.txt" or "beide-gelöscht.txt");
        Assert.Equal(1, plan.Totals.Conflicts);
    }

    [Fact]
    public void TwoWay_UnchangedSinceState_ButDifferent_IsInSyncNotConflict()
    {
        // beim letzten Lauf als abgeglichen gemerkt (rechts andere Zeit), seither auf keiner Seite geändert
        var st = State(("a.txt", 100, T, T.AddSeconds(30)));
        var l = Tree("L:", F("a.txt", 100, T));
        var r = Tree("R:", F("a.txt", 100, T.AddSeconds(30)));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.KeepBoth), new SyncPlanInput { State = st });
        Assert.Empty(plan.Actions);
        Assert.Equal(0, plan.Totals.Conflicts);
        var rec = plan.StateRecords!.Single(x => x.Name == "a.txt");
        Assert.True(rec.NewExists);
        Assert.Equal(T.AddSeconds(30).Ticks, rec.NewRight);
    }

    [Fact]
    public void TwoWay_NoState_FixedWinner_NeverOverwritesNewerSide()
    {
        // ohne Stand: „links gewinnt“ würde die neuere rechte Fassung überschreiben
        var l = Tree("L:", F("a.txt", 1, T));
        var r = Tree("R:", F("a.txt", 2, T.AddDays(1)));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.LeftWins));
        var a = Assert.Single(plan.Actions);
        Assert.Equal(SyncActionKind.Update, a.Kind);
        Assert.Equal(SyncDirection.RightToLeft, a.Direction);
        Assert.True((a.Flags & SyncActionFlags.KeepVersion) != 0); // ältere Fassung bleibt als Version

        // mit Stand gilt die gewählte Regel
        var st = State(("a.txt", 3, T.AddDays(-1), T.AddDays(-1)));
        var withState = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.LeftWins), new SyncPlanInput { State = st });
        var b = Assert.Single(withState.Actions);
        Assert.Equal(SyncDirection.LeftToRight, b.Direction);
        Assert.True((b.Flags & SyncActionFlags.KeepVersion) == 0);
    }

    [Fact]
    public void TwoWay_RightRootMissing_ReportedAsTarget()
    {
        var l = Tree("L:", F("a.txt"));
        var r = new ScanTree(@"R:\fehlt") { RootState = ScanRootState.Missing };
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay));
        Assert.True(plan.TargetMissing);
        Assert.False(plan.SourceMissing);
        Assert.Contains(@"R:\fehlt", plan.Error);
    }

    [Fact]
    public void ContentUnknown_IsSkipped_NotOverwritten()
    {
        var src = Tree("S:", F("a.bin", 10), F("b.bin", 10));
        var dst = Tree("D:", F("a.bin", 10), F("b.bin", 10));
        var cands = SyncPlanner.FindContentCandidates(src, dst);
        var a = cands.Single(c => src[c.Left].Name == "a.bin");
        var b = cands.Single(c => src[c.Left].Name == "b.bin");
        var input = new SyncPlanInput
        {
            ContentDiffers = new HashSet<long> { SyncPlanner.ContentKey(b.Left, b.Right) },
            ContentUnknown = new HashSet<long> { SyncPlanner.ContentKey(a.Left, a.Right) },
        };
        var plan = SyncPlanner.Plan(src, dst, S(c: s => s.Compare = CompareMethod.Content), input);
        var act = Assert.Single(plan.Actions);
        Assert.Equal("b.bin", plan.PathOf(act));
        Assert.Equal(1, plan.Totals.Skipped);
        Assert.Contains(plan.Warnings, w => w.Contains("a.bin"));

        // Zwei-Wege: ebenfalls kein Konflikt, nichts überschrieben
        var two = SyncPlanner.Plan(src, dst, S(SyncMode.TwoWay, s => s.Compare = CompareMethod.Content), input);
        Assert.DoesNotContain(two.Describe(), x => x.Path == "a.bin");
    }

    [Fact]
    public void SafetyBrake_CountsOnlyFilesInScope()
    {
        // 100 alte (per Alter ausgeschlossene) Dateien im Ziel dürfen den Lösch-Anteil nicht verwässern
        var now = T.AddDays(10);
        var filter = SyncFilter.Create(new FilterSet { MaxAgeDays = 30 }, null, now);
        var old = Enumerable.Range(0, 100).Select(i => F($"alt{i}.txt", t: T.AddDays(-100)));
        var dst = Tree("D:", old.Concat(Enumerable.Range(0, 12).Select(i => F($"neu{i}.txt"))).ToArray());
        var src = Tree("S:", F("neu0.txt"), F("neu1.txt"));
        var plan = SyncPlanner.Plan(src, dst, S(c: s => s.MaxDeletePercent = 50), new SyncPlanInput { Filter = filter });
        Assert.Equal(10, plan.Totals.Deletes);
        Assert.Equal(10.0 / 12 * 100, plan.DeletePercent, 3);
        Assert.True(plan.TooManyDeletions);

        // Quelle hat nur ausgeschlossene Dateien: gilt als leer
        var srcOnlyOld = Tree("S:", F("alt0.txt", t: T.AddDays(-100)));
        var p2 = SyncPlanner.Plan(srcOnlyOld, dst, S(), new SyncPlanInput { Filter = filter });
        Assert.True(p2.SuspiciousEmptySource);
    }

    [Fact]
    public void FolderReplacesFile_IsNeverAMove()
    {
        // „daten“ war eine Datei und ist jetzt ein Ordner mit einer gleich großen, gleich alten Datei „daten\daten“
        var src = Tree("S:", D("daten"), F("daten\\daten", 100, T));
        var dst = Tree("D:", F("daten", 100, T));
        var acts = Plan(src, dst, S());
        Assert.DoesNotContain(acts, a => a.Kind == SyncActionKind.Move);
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Delete && a.Path == "daten");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.CreateDir && a.Path == "daten");
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Copy && a.Path == "daten\\daten");
    }

    [Fact]
    public void CaseRenameAndUpdate_UpdateKeepsSourceName()
    {
        var src = Tree("S:", F("Bericht.TXT", 200));
        var dst = Tree("D:", F("bericht.txt", 100));
        var plan = SyncPlanner.Plan(src, dst, S());
        Assert.Contains(plan.Actions, a => a.Kind == SyncActionKind.RenameCase);
        var u = plan.Actions.Single(a => a.Kind == SyncActionKind.Update);
        Assert.True((u.Flags & SyncActionFlags.UseSourceName) != 0);

        // ohne Umbenennung kein Namenswechsel
        var plain = SyncPlanner.Plan(Tree("S:", F("a.txt", 200)), Tree("D:", F("a.txt", 100)), S());
        Assert.True((plain.Actions.Single().Flags & SyncActionFlags.UseSourceName) == 0);
    }

    [Fact]
    public void TwoWay_StateWithoutEntry_FixedWinner_NeverOverwritesNewerSide()
    {
        // Stand vorhanden, aber ohne Eintrag für a.txt (z. B. erster Lauf abgebrochen): wie ohne Stand
        var st = State(("anderes.txt", 1, T, T));
        var l = Tree("L:", F("a.txt", 1, T), F("anderes.txt", 1));
        var r = Tree("R:", F("a.txt", 2, T.AddDays(1)), F("anderes.txt", 1));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.LeftWins), new SyncPlanInput { State = st });
        var a = Assert.Single(plan.Actions);
        Assert.Equal(SyncDirection.RightToLeft, a.Direction);
        Assert.True((a.Flags & SyncActionFlags.KeepVersion) != 0);
    }

    [Fact]
    public void TwoWay_NewerWins_AlwaysKeepsOlderAsVersion()
    {
        var st = State(("a.txt", 3, T.AddDays(-1), T.AddDays(-1)));
        var l = Tree("L:", F("a.txt", 1, T));
        var r = Tree("R:", F("a.txt", 2, T.AddDays(1)));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.NewerWins), new SyncPlanInput { State = st });
        var a = Assert.Single(plan.Actions);
        Assert.Equal(SyncDirection.RightToLeft, a.Direction);
        Assert.True((a.Flags & SyncActionFlags.KeepVersion) != 0);
    }

    [Fact]
    public void TwoWay_ContentDiffers_UnchangedSinceState_IsConflictWithVersion()
    {
        // Größe und Zeit wie im Stand, Inhalt aber verschieden (mit erhaltener Zeit geändert): nicht still als abgeglichen werten
        var st = State(("a.txt", 100, T, T));
        var l = Tree("L:", F("a.txt", 100, T));
        var r = Tree("R:", F("a.txt", 100, T));
        var c = Assert.Single(SyncPlanner.FindContentCandidates(l, r));
        var input = new SyncPlanInput { State = st, ContentDiffers = new HashSet<long> { SyncPlanner.ContentKey(c.Left, c.Right) } };
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => { s.Compare = CompareMethod.Content; s.Conflicts = ConflictPolicy.LeftWins; }), input);
        var a = Assert.Single(plan.Actions);
        Assert.Equal(SyncActionKind.Update, a.Kind);
        Assert.Equal(SyncDirection.LeftToRight, a.Direction);
        Assert.True((a.Flags & SyncActionFlags.Conflict) != 0);
        Assert.True((a.Flags & SyncActionFlags.KeepVersion) != 0);
        Assert.Equal(1, plan.Totals.Conflicts);

        // nur nach Größe und Zeit: abgeglichen
        var timeOnly = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.LeftWins), new SyncPlanInput { State = st });
        Assert.Empty(timeOnly.Actions);
    }

    [Fact]
    public void AgeFilter_ChangedSourceWithOldTarget_IsTransferred()
    {
        var filter = SyncFilter.Create(new FilterSet { MaxAgeDays = 30 }, null, T.AddDays(10));
        // Quelle frisch geändert, Ziel alt (außerhalb des Alters): Einweg – die Quelle entscheidet
        var src = Tree("S:", F("a.txt", 200, T.AddDays(5)), F("b.txt", 200, T.AddDays(-100)));
        var dst = Tree("D:", F("a.txt", 100, T.AddDays(-100)), F("b.txt", 100, T.AddDays(5)));
        var acts = Plan(src, dst, S(), new SyncPlanInput { Filter = filter });
        var a = Assert.Single(acts);
        Assert.Equal(SyncActionKind.Update, a.Kind);
        Assert.Equal("a.txt", a.Path);
        // Mindestgröße ebenso
        var sizeFilter = SyncFilter.Create(new FilterSet { MinSize = 150 });
        var bySize = Plan(Tree("S:", F("x.bin", 200, T.AddDays(1))), Tree("D:", F("x.bin", 100, T)), S(), new SyncPlanInput { Filter = sizeFilter });
        Assert.Single(bySize);

        // Zwei-Wege: eine Seite im Alter reicht, beide alt = ausgeschlossen
        var l = Tree("L:", F("a.txt", 200, T.AddDays(5)), F("c.txt", 1, T.AddDays(-100)));
        var r = Tree("R:", F("a.txt", 100, T.AddDays(-100)), F("c.txt", 2, T.AddDays(-90)));
        var two = Plan(l, r, S(SyncMode.TwoWay, s => s.Conflicts = ConflictPolicy.NewerWins), new SyncPlanInput { Filter = filter });
        Assert.Contains(two, x => x.Path == "a.txt" && x.Direction == SyncDirection.LeftToRight);
        Assert.DoesNotContain(two, x => x.Path == "c.txt");

        // versteckt/System: eine Seite reicht weiterhin
        var sysFilter = SyncFilter.Create(new FilterSet { SkipSystem = true });
        var sys = ScanItem.File("s.txt", 100, T, FileAttributes.System);
        Assert.Empty(Plan(Tree("S:", F("s.txt", 200, T.AddDays(1))), Tree("D:", sys), S(), new SyncPlanInput { Filter = sysFilter }));
    }

    [Fact]
    public void SafetyBrake_UnreadableSourceFolder_DoesNotDiluteShare()
    {
        // nicht lesbarer Quellordner mit vielen Zieldateien darin: diese Dateien behandelt der Abgleich nicht
        var gesperrt = Enumerable.Range(0, 100).Select(i => F($"gesperrt\\f{i}.txt"));
        var dst = Tree("D:", gesperrt.Concat(Enumerable.Range(0, 12).Select(i => F($"a{i}.txt"))).ToArray());
        var src = Tree("S:", ScanItem.Dir("gesperrt", flags: ScanFlags.Unreadable), F("a0.txt"), F("a1.txt"));
        var plan = SyncPlanner.Plan(src, dst, S(c: s => s.MaxDeletePercent = 50));
        Assert.Equal(10, plan.Totals.Deletes);
        Assert.Equal(10.0 / 12 * 100, plan.DeletePercent, 3);
        Assert.True(plan.TooManyDeletions);
    }

    [Fact]
    public void TwoWay_CaseDiffersWithoutState_NameUnconfirmed()
    {
        var l = Tree("L:", F("Foto.JPG"));
        var r = Tree("R:", F("foto.jpg"));
        var plan = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay));
        Assert.Empty(plan.Actions);
        Assert.True(plan.StateRecords!.Single(x => x.Name.Equals("foto.jpg", StringComparison.OrdinalIgnoreCase)).NameUnconfirmed);

        // unbestätigter Name im Stand: keine Umbenennung, auch wenn er einer Seite gleicht
        var st = State(("Foto.JPG", 100, T, T));
        st.Tree.Items[st.Tree.Find("Foto.JPG")].Flags |= ScanFlags.NameUnconfirmed;
        var again = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay), new SyncPlanInput { State = st });
        Assert.DoesNotContain(again.Actions, a => a.Kind == SyncActionKind.RenameCase);

        // bestätigter Name: die andere Seite hat umbenannt
        var confirmed = SyncPlanner.Plan(l, r, S(SyncMode.TwoWay), new SyncPlanInput { State = State(("Foto.JPG", 100, T, T)) });
        Assert.Contains(confirmed.Actions, a => a.Kind == SyncActionKind.RenameCase);
    }

    [Fact]
    public void TwoWay_MoveOnOneSide()
    {
        var st = State(("alt\\film.mkv", 5000, T, T));
        var l = Tree("L:", F("neu\\film.mkv", 5000, T));
        var r = Tree("R:", F("alt\\film.mkv", 5000, T));
        var acts = Plan(l, r, S(SyncMode.TwoWay), new SyncPlanInput { State = st });
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Move && a.Direction == SyncDirection.LeftToRight && a.Path == "alt\\film.mkv" && a.NewPath == "neu\\film.mkv");
        Assert.DoesNotContain(acts, a => a.Kind is SyncActionKind.Copy or SyncActionKind.Delete);
    }

    [Fact]
    public void ContentCompare_OnlineOnlyTargetFallsBackToTime()
    {
        // Inhalt nicht gelesen (würde den Download auslösen): dann zählt die Zeit, nie „gleich“ ohne Prüfung
        var src = Tree("S:", F("data.vhd", 10, T.AddDays(1)), F("same.vhd", 10));
        var dst = Tree("D:", ScanItem.File("data.vhd", 10, T, FileAttributes.Offline), ScanItem.File("same.vhd", 10, T, FileAttributes.Offline));
        Assert.Empty(SyncPlanner.FindContentCandidates(src, dst));
        var acts = Plan(src, dst, S(c: s => s.Compare = CompareMethod.Content), new SyncPlanInput { ContentDiffers = new HashSet<long>() });
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Update && a.Path == "data.vhd");
        Assert.DoesNotContain(acts, a => a.Path == "same.vhd");
    }

    [Fact]
    public void OnlineOnlySourceFiles_AreSkippedAndKeepTheirTargetCopy()
    {
        const FileAttributes recall = (FileAttributes)0x400000;
        var src = Tree("S:", ScanItem.File("cloud.docx", 100, T.AddDays(1), recall), ScanItem.File("alt.pdf", 100, T, FileAttributes.Offline),
            ScanItem.File("neu.txt", 100, T, recall), F("lokal.txt"));
        var dst = Tree("D:", F("cloud.docx"), F("alt.pdf", 50));
        var plan = SyncPlanner.Plan(src, dst, S());
        var acts = plan.Describe().ToList();
        Assert.Equal(["lokal.txt"], acts.Select(a => a.Path));
        Assert.Equal(3, plan.Totals.Skipped);
        Assert.Contains(plan.Warnings, w => w.StartsWith("3 "));
        Assert.Empty(SyncPlanner.FindContentCandidates(src, dst));
    }
}

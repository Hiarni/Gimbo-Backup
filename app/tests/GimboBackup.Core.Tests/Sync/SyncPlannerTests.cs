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

    // ------------------------------------------------------------ Zwei-Wege ohne Dateisystem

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
    public void TwoWay_MoveOnOneSide()
    {
        var st = State(("alt\\film.mkv", 5000, T, T));
        var l = Tree("L:", F("neu\\film.mkv", 5000, T));
        var r = Tree("R:", F("alt\\film.mkv", 5000, T));
        var acts = Plan(l, r, S(SyncMode.TwoWay), new SyncPlanInput { State = st });
        Assert.Contains(acts, a => a.Kind == SyncActionKind.Move && a.Direction == SyncDirection.LeftToRight && a.Path == "alt\\film.mkv" && a.NewPath == "neu\\film.mkv");
        Assert.DoesNotContain(acts, a => a.Kind is SyncActionKind.Copy or SyncActionKind.Delete);
    }
}

using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

public class FolderExclusionTests : SyncTestBase
{
    private static List<string> For(string folder, bool twoWay = false, string stored = @"E:\Fotos", string now = @"E:\Fotos") =>
        FolderExclusions.For([folder], twoWay, new FolderPair { Source = stored, Target = @"D:\Ziel" }, now, @"D:\Ziel");

    [Fact]
    public void OnlyFoldersInsideTheSourceCount()
    {
        Assert.Equal([@"2024\Roh"], For(@"e:\fotos\2024\Roh\"));
        Assert.Empty(For(@"E:\Fotos"));        // die Quelle selbst nennt die Aufgabe ausdrücklich
        Assert.Empty(For(@"E:\"));             // Quelle liegt darin
        Assert.Empty(For(@"E:\Fotos alt\x"));  // nur gleicher Anfang
        Assert.Equal(["Fotos"], For(@"E:\Fotos", stored: @"E:\", now: @"E:\"));
        // Einweg: ein Ordner im Ziel nähme sonst still den gleichnamigen der Quelle heraus
        Assert.Empty(For(@"D:\Ziel\x"));
        Assert.Equal(["x"], For(@"D:\Ziel\x", twoWay: true));
    }

    [Theory]
    [InlineData("\"C:\\Users\\Alex\\Eigene Programme\"", "C:\\Users\\Alex\\Eigene Programme")] // „Als Pfad kopieren“
    [InlineData("  \u202AC:\\Fotos ", "C:\\Fotos")]                                              // Eigenschaften-Fenster
    [InlineData("C:\\Fotos", "C:\\Fotos")]
    [InlineData("\"", "")]
    public void PastedPathsLoseQuotesAndInvisibleMarks(string pasted, string clean) => Assert.Equal(clean, SyncPaths.CleanInput(pasted));

    [Fact]
    public void AFolderChosenInTheEditorIsFoundThroughTheSource()
    {
        string real = P(Base, "echt"), link = P(Base, "weg"), game = P(real, "Spiel");
        Directory.CreateDirectory(game);
        Assert.Equal(game, FolderExclusions.Within(game, false, [(real, @"D:\Ziel")]));
        Assert.Null(FolderExclusions.Within(real, false, [(real, @"D:\Ziel")]));             // die Quelle selbst
        Assert.Null(FolderExclusions.Within(game, false, [(P(real, "Anderes"), @"D:\Ziel")]));
        Assert.Null(FolderExclusions.Within(game, false, [(P(Base, "x"), real)]));           // Einweg: nur die Quelle zählt
        Assert.Equal(game, FolderExclusions.Within(game, true, [(P(Base, "x"), real)]));
        if (!Rescue.RescueSafetyTests.MakeJunction(link, real)) return;
        // Quelle über eine Verknüpfung, gewählt über den echten Ort: kommt über die Quelle zurück und gilt dann auch im Lauf
        string found = FolderExclusions.Within(game, false, [(link, @"D:\Ziel")])!;
        Assert.Equal(P(link, "Spiel"), found);
        Assert.Equal(["Spiel"], FolderExclusions.For([found], false, new FolderPair { Source = link }, link, ""));
    }

    [Fact]
    public void AUsbDriveWithANewLetterKeepsItsExclusions()
    {
        Assert.Equal(["privat"], For(@"E:\Fotos\privat", now: @"F:\Fotos"));
        Assert.Equal(["privat"], For(@"F:\Fotos\privat", now: @"F:\Fotos"));
    }

    [Fact]
    public void GlobalExclusionFollowsAUsbDrive()
    {
        // als F: gewählt, beim Lauf heißt die Platte wieder E: wie in der Aufgabe
        var s = new Settings.AppSettings();
        s.AddExcludedFolders([@"F:\Backup\Alt\", @"C:\fest"], f => f.StartsWith('F') ? "vol" : null);
        s = System.Text.Json.JsonSerializer.Deserialize<Settings.AppSettings>(System.Text.Json.JsonSerializer.Serialize(s, Settings.AppSettings.Json), Settings.AppSettings.Json)!;
        s.Normalize();
        var now = s.ExcludedFoldersNow((p, id) => id == "vol" ? "E" + p[1..] : p);
        Assert.Equal([@"E:\Backup\Alt", @"C:\fest"], now);
        var pair = new FolderPair { Source = @"C:\Daten", Target = @"E:\Backup" };
        Assert.Equal(["Alt"], FolderExclusions.ForPair([], now, false, pair, pair.Source, pair.Target));
        s.RemoveExcludedFolder(@"F:\Backup\Alt");
        Assert.Equal([@"C:\fest"], s.ExcludedFolders);
        Assert.Empty(s.ExcludedFolderVolumes);
    }

    [Fact]
    public void TwoSticksWithTheSamePathStayExcluded()
    {
        var s = new Settings.AppSettings();
        s.AddExcludedFolders([@"E:\x"], _ => "a");
        s.AddExcludedFolders([@"e:\X"], _ => "b");
        Assert.Equal([@"E:\x"], s.ExcludedFolders);
        Assert.Equal([@"F:\x", @"E:\x"], s.ExcludedFoldersNow((p, id) => id == "a" ? "F" + p[1..] : p));
    }

    [Fact]
    public void WritingIntoAProtectedFolderIsFound()
    {
        Assert.NotNull(FolderExclusions.WritesInto([@"D:\Fotos\"], false, @"C:\Q", @"d:\fotos"));
        Assert.NotNull(FolderExclusions.WritesInto([@"D:\Fotos"], false, @"C:\Q", @"D:\Fotos\Sicherung"));
        Assert.Null(FolderExclusions.WritesInto([@"D:\Fotos\Alt"], false, @"C:\Q", @"D:\Fotos"));  // nur ein Teil des Ziels: wird ausgelassen
        Assert.Null(FolderExclusions.WritesInto([@"D:\Fotos"], false, @"D:\Fotos", @"E:\Z"));       // Quelle wird nur gelesen
        Assert.NotNull(FolderExclusions.WritesInto([@"D:\Fotos"], true, @"D:\Fotos", @"E:\Z"));
        Assert.Null(FolderExclusions.WritesInto([@"D:\Fotos"], false, @"C:\Q", @"D:\Fotos neu"));
    }

    [Theory]
    [InlineData(SyncMode.Mirror)]
    [InlineData(SyncMode.TwoWay)]
    public async Task AProtectedTargetIsRefusedAndStaysAsItIs(SyncMode mode)
    {
        Write(Src, "neu.txt", "neu");
        Write(Dst, "nur hier.txt", "Original");
        var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler(), ExcludedFolders = [Dst] });
        var r = await RunAsync(Job(mode), engine);
        Assert.False(r.Outcome.IsOk());
        Assert.Contains(Dst, r.Message);
        Assert.Equal(["nur hier.txt"], Files(Dst));
        Assert.Equal(["neu.txt"], Files(Src));
    }

    [Fact]
    public void AnUnreachableNetworkFolderDoesNotHoldUpALocalPair()
    {
        var pair = new FolderPair { Source = Src, Target = Dst };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Empty(FolderExclusions.ForPair([], [@"\\192.0.2.78\share\a\b"], false, pair, Src, Dst, resolve: true));
        Assert.True(sw.Elapsed.TotalSeconds < 2, "gewartet: " + sw.Elapsed);
    }

    [Fact]
    public void CleanDropsWhatIsNoFullPath() =>
        Assert.Equal([@"C:\a", @"C:\", @"\\nas\x\y"], FolderExclusions.Clean([@"C:\a\", null, " ", "relativ", @"c:\A", @"C:\", @"\\nas\x\y"]));

    [Theory]
    [InlineData(SyncMode.Mirror, false)]
    [InlineData(SyncMode.Mirror, true)]
    [InlineData(SyncMode.TwoWay, false)]
    [InlineData(SyncMode.TwoWay, true)]
    public async Task ExcludedFoldersAreNeitherCopiedNorDeleted(SyncMode mode, bool global)
    {
        Write(Src, @"Archiv\tief\neu.txt", "neu");
        Write(Src, @"Projekt\Archiv\bleibt.txt", "gleicher Name woanders");
        Write(Src, "a.txt", "a");
        Write(Dst, @"Archiv\alt.txt", "liegt schon am Ziel");
        var job = Job(mode, s => { if (!global) s.Filter.ExcludeFolders.Add(P(Src, "Archiv")); });
        var engine = new SyncEngine(new SyncEngineOptions
        {
            StateFolder = StateDir, Recycler = new NoRecycler(), ExcludedFolders = global ? [P(Src, "Archiv")] : [],
        });
        for (int run = 0; run < 2; run++)
        {
            var r = await RunAsync(job, engine);
            Assert.True(r.Outcome.IsOk(), r.Message);
            Assert.Equal(["a.txt", @"Archiv\alt.txt", @"Projekt\Archiv\bleibt.txt"], Files(Dst));
            Assert.Equal(["a.txt", @"Archiv\tief\neu.txt", @"Projekt\Archiv\bleibt.txt"], Files(Src));
        }
    }

    [Theory]
    [InlineData(SyncMode.Mirror)]
    [InlineData(SyncMode.Update)]
    public async Task GlobalExclusionInsideTheTargetIsNeverTouched(SyncMode mode)
    {
        // „nie abgleichen“ gilt auch für einen Ordner, der im Ziel liegt: nichts löschen und nichts hineinschreiben
        Write(Dst, @"Alt\nur hier.txt", "Original");
        Write(Dst, @"Alt\beide.txt", "Original");
        Write(Src, @"Alt\beide.txt", "anderer Inhalt");
        File.SetLastWriteTimeUtc(P(Dst, @"Alt\beide.txt"), DateTime.UtcNow.AddDays(-2));
        Write(Src, "a.txt", "a");
        var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler(), ExcludedFolders = [P(Dst, "Alt")] });
        var r = await RunAsync(Job(mode), engine);
        Assert.True(r.Outcome.IsOk(), r.Message);
        Assert.Equal(["a.txt", @"Alt\beide.txt", @"Alt\nur hier.txt"], Files(Dst));
        Assert.Equal("Original", File.ReadAllText(P(Dst, @"Alt\beide.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFolderPickedThroughAnotherPathIsSkippedToo(bool global)
    {
        Write(Src, @"Privat\x.txt", "x");
        Write(Src, "a.txt", "a");
        string link = Src + "-link";
        if (!Tests.Rescue.RescueSafetyTests.MakeJunction(link, Src)) return; // ohne mklink nicht prüfbar
        try
        {
            string picked = P(link, "Privat");
            var job = Job(SyncMode.Mirror, s => { if (!global) s.Filter.ExcludeFolders.Add(picked); });
            var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler(), ExcludedFolders = global ? [picked] : [] });
            await RunAsync(job, engine);
            Assert.Equal(["a.txt"], Files(Dst));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public async Task ExcludingAFolderLaterKeepsItOnBothSides()
    {
        // Zwei-Wege merkt sich den Ordner; ausgelassen darf er nicht als gelöscht gelten
        Write(Src, @"Archiv\x.txt", "x");
        Write(Src, "a.txt", "a");
        var job = Job(SyncMode.TwoWay);
        await RunAsync(job);
        job.Sync.Filter.ExcludeFolders.Add(P(Src, "Archiv"));
        Write(Src, "b.txt", "b");
        await RunAsync(job);
        Assert.True(Exists(Src, @"Archiv\x.txt"));
        Assert.True(Exists(Dst, @"Archiv\x.txt"));
        Assert.True(Exists(Dst, "b.txt"));
        // wieder dabei: beide Seiten sind gleich, nichts zu tun, nichts gelöscht
        job.Sync.Filter.ExcludeFolders.Clear();
        await RunAsync(job);
        Assert.True(Exists(Src, @"Archiv\x.txt"));
        Assert.True(Exists(Dst, @"Archiv\x.txt"));
    }
}

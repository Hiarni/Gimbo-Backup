using GimboBackup.Core.Automation;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Jobs;

public class ReportJournalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gimbo-report-tests-" + Guid.NewGuid().ToString("N")[..10]);

    public ReportJournalTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Journal_CountsBeyondTheCap()
    {
        var j = new RunJournal(maxEntries: 3);
        for (int i = 0; i < 5; i++) j.Add(new JournalEntry(JournalKind.Copied, $"f{i}", Bytes: 10));
        j.Add(new JournalEntry(JournalKind.Deleted, "x", Old: OldVersion.RecycleBin));
        Assert.Equal(3, j.Entries.Count);
        Assert.Equal(5, j.Count(JournalKind.Copied));
        Assert.Equal(50, j.Bytes(JournalKind.Copied));
        Assert.Equal(1, j.Count(JournalKind.Deleted));
        Assert.Equal(0, j.Entries.Count(e => e.Kind == JournalKind.Deleted));
        Assert.True(j.Truncated);
        Assert.True(j.HasChanges);
    }

    [Fact]
    public void Journal_IsThreadSafe()
    {
        var j = new RunJournal();
        Parallel.For(0, 10_000, i => j.Add(new JournalEntry(JournalKind.Copied, "f" + i, Bytes: 1)));
        Assert.Equal(10_000, j.Count(JournalKind.Copied));
        Assert.Equal(10_000, j.Entries.Count);
        Assert.False(j.Truncated);
    }

    [Theory]
    [InlineData(32, ProblemKinds.InUse)]
    [InlineData(33, ProblemKinds.InUse)]
    [InlineData(5, ProblemKinds.AccessDenied)]
    [InlineData(1920, ProblemKinds.AccessDenied)] // „Das System kann auf die Datei nicht zugreifen“ (z. B. App-Verknüpfungen)
    [InlineData(1921, ProblemKinds.AccessDenied)]
    [InlineData(2, ProblemKinds.Vanished)]
    [InlineData(3, ProblemKinds.Vanished)]
    [InlineData(112, ProblemKinds.None)] // Platte voll ist nie eine Ausnahme
    public void Problems_ClassifyByWin32Code(int code, ProblemKinds expected) =>
        Assert.Equal(expected, Problems.Classify(new CodedIOException(code, "x")));

    [Theory]
    [InlineData(0xA000000Cu, true)]  // symbolischer Link
    [InlineData(0xA0000003u, true)]  // Junction
    [InlineData(0x8000001Bu, true)]  // App-Verknüpfung (WindowsApps\python.exe …)
    [InlineData(0x9000001Au, false)] // OneDrive-Platzhalter: normale Datei
    [InlineData(0x80000013u, false)] // entdoppelte Datei: normale Datei
    [InlineData(0u, false)]
    public void Scanner_TreatsAppLinksLikeLinks(uint tag, bool linkLike) =>
        Assert.Equal(linkLike, GimboBackup.Core.Sync.SyncScanner.IsLinkLike(tag));

    [Fact]
    public void Problems_ClassifyPlainExceptions()
    {
        Assert.Equal(ProblemKinds.AccessDenied, Problems.Classify(new UnauthorizedAccessException()));
        Assert.Equal(ProblemKinds.Vanished, Problems.Classify(new FileNotFoundException()));
        Assert.Equal(ProblemKinds.None, Problems.Classify(new InvalidOperationException()));
    }

    [Fact]
    public void MetaTags_RoundTrip_WithSpecialCharacters()
    {
        string head = "<html><head>" + ReportFiles.MetaTags(ReportKind.Image, "Fotos \"alt\" & <neu>", "warning", "3 neu, 1 Fehler") + "</head>";
        var (kind, subject, outcome, summary) = ReportFiles.ParseHead(head);
        Assert.Equal(ReportKind.Image, kind);
        Assert.Equal("Fotos \"alt\" & <neu>", subject);
        Assert.Equal("warning", outcome);
        Assert.Equal("3 neu, 1 Fehler", summary);
    }

    [Fact]
    public void List_AndPrune_TouchOnlyOwnOldReports()
    {
        string Own(string name, DateTime time)
        {
            string p = Path.Combine(_dir, name);
            File.WriteAllText(p, "<html><head>" + ReportFiles.MetaTags(ReportKind.Sync, name, "success", "") + "</head></html>");
            File.SetLastWriteTime(p, time);
            return p;
        }
        var now = new DateTime(2026, 12, 8, 12, 0, 0);
        string fresh = Own("neu.html", now.AddDays(-2));
        string old = Own("alt.html", now.AddDays(-40));
        string foreign = Path.Combine(_dir, "fremd.html");
        File.WriteAllText(foreign, "<html>irgendwas</html>");
        File.SetLastWriteTime(foreign, now.AddDays(-400));
        File.WriteAllText(Path.Combine(_dir, "notiz.txt"), "x");

        var list = ReportFiles.List(_dir);
        Assert.Equal(3, list.Count);
        Assert.Equal("neu.html", list[0].Subject); // neueste zuerst
        Assert.Equal(ReportKind.Unknown, list.Single(r => r.Path == foreign).Kind);

        Assert.Equal(1, ReportFiles.Prune(_dir, 30, now));
        Assert.True(File.Exists(fresh));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(foreign));
        Assert.Equal(0, ReportFiles.Prune(_dir, 0, now)); // 0 = nie löschen
    }

    private sealed class Bin(string? locked = null) : GimboBackup.Core.Sync.IRecycler
    {
        public List<string> Seen { get; } = [];

        public bool CanRecycle(string fullPath) => true;

        public bool[] Recycle(IReadOnlyList<string> fullPaths)
        {
            Seen.AddRange(fullPaths);
            foreach (var p in fullPaths.Where(p => p != locked)) File.Delete(p);
            return fullPaths.Select(p => p != locked).ToArray();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Delete_RemovesOnlyTheGivenReportsInsideTheFolder(bool recycle)
    {
        string At(string name)
        {
            string p = Path.Combine(_dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, "x");
            return p;
        }
        string a = At("a.html"), b = At("b.html"), shown = At("nicht gewählt.html"), outside = At(@"tiefer\c.html"), other = At("notiz.txt");
        var bin = new Bin();
        Assert.Equal(0, ReportFiles.Delete(_dir, [a, b, outside, other, Path.Combine(_dir, "schon weg.html")], recycle ? bin : null));
        Assert.False(File.Exists(a));
        Assert.False(File.Exists(b));
        Assert.True(File.Exists(shown));
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(other));
        Assert.Equal(recycle ? [a, b] : [], bin.Seen);
    }

    [Fact]
    public void Delete_CountsWhatStays()
    {
        string a = Path.Combine(_dir, "a.html"), b = Path.Combine(_dir, "b.html");
        File.WriteAllText(a, "x");
        File.WriteAllText(b, "x");
        Assert.Equal(1, ReportFiles.Delete(_dir, [a, b], new Bin(locked: b)));
        // ohne Papierkorb: eine offene Datei bleibt ebenfalls und zählt
        using (new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(1, ReportFiles.Delete(_dir, [b], null));
        Assert.True(File.Exists(b));
    }

    [Fact]
    public void Prune_DeletesNothingOutsideWhenTheFolderIsSwappedForALink()
    {
        string Own(string dir, DateTime time)
        {
            Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, "alt.html");
            File.WriteAllText(p, "<html><head>" + ReportFiles.MetaTags(ReportKind.Sync, "alt", "success", "") + "</head></html>");
            File.SetLastWriteTime(p, time);
            return p;
        }
        var old = new DateTime(2020, 1, 1);
        string folder = Path.Combine(_dir, "berichte"), elsewhere = Path.Combine(_dir, "anderswo");
        Own(folder, old);
        string outside = Own(elsewhere, old);

        // wie in Prune: wirklichen Ort merken und Liste lesen, dann tauscht ein anderes Programm den Ordner gegen eine Junction
        string real = Util.RedirectionGuard.FinalDirectory(folder)!;
        var listed = ReportFiles.List(folder);
        Directory.Move(folder, folder + "-weg");
        if (!Tests.Rescue.RescueSafetyTests.MakeJunction(folder, elsewhere)) return; // ohne mklink nicht prüfbar
        foreach (var r in listed) Assert.False(ReportFiles.DeleteInside(real, r.Path));
        Assert.True(File.Exists(outside));

        // im echten Ordner wird gelöscht
        Assert.True(ReportFiles.DeleteInside(Util.RedirectionGuard.FinalDirectory(elsewhere)!, outside));
        Assert.False(File.Exists(outside));
    }

    [Fact]
    public void FinalDirectory_FindsPathsLongerThanTheFirstBuffer()
    {
        // über 1024 Zeichen: der erste Puffer ist zu klein, mit der genannten Größe klappt es
        string deep = Path.Combine([_dir, .. Enumerable.Repeat(new string('x', 100), 11)]);
        Directory.CreateDirectory(deep);
        string? real = Util.RedirectionGuard.FinalDirectory(@"\\?\" + deep);
        Assert.NotNull(real);
        Assert.True(real.Length > 1024);
        Assert.EndsWith(new string('x', 100), real);
        Assert.Equal(0, ReportFiles.Prune(@"\\?\" + deep, 30, DateTime.Now));
        Assert.Equal(0, ReportFiles.Prune(Path.Combine(_dir, "gibt-es-nicht"), 30, DateTime.Now));
    }

    [Fact]
    public void List_MissingFolder_IsEmpty() =>
        Assert.Empty(ReportFiles.List(Path.Combine(_dir, "gibt-es-nicht")));

    [Fact]
    public void SafeName_RemovesInvalidCharacters() =>
        Assert.Equal("Fotos a b 2026-12-08 120000", ReportFiles.SafeName("Fotos a/b  2026-12-08 120000"));

    [Fact]
    public void OnlyHtmlFilesDirectlyInTheReportFolderAreOpenedFromOutside()
    {
        Assert.True(ReportFiles.IsInFolder(@"C:\Berichte\", @"c:\berichte\Lauf 1.HTML"));
        Assert.True(ReportFiles.IsInFolder(@"E:\", @"E:\Lauf.html"));
        Assert.False(ReportFiles.IsInFolder(@"C:\Berichte", @"C:\Berichte\evil.exe"));
        Assert.False(ReportFiles.IsInFolder(@"C:\Berichte", @"C:\Berichte\..\Windows\x.html"));
        Assert.False(ReportFiles.IsInFolder(@"C:\Berichte", @"C:\Berichte2\x.html"));
        Assert.False(ReportFiles.IsInFolder(@"C:\Berichte", @"C:\Berichte\Unterordner\x.html"));
        Assert.False(ReportFiles.IsInFolder(@"C:\Berichte", "x.html\0"));
    }
}

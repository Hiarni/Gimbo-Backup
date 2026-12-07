using GimboBackup.Core.Jobs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

public class SyncFilterTests
{
    [Theory]
    [InlineData("*.tmp", "a.tmp", true)]
    [InlineData("*.tmp", "a.TMP", true)]
    [InlineData("*.tmp", "a.tmpx", false)]
    [InlineData("a?c", "abc", true)]
    [InlineData("a?c", "a\\c", false)]
    [InlineData("Proj*\\*.bak", "Projekte\\x\\y.bak", true)]
    [InlineData("*", "", true)]
    [InlineData("a*b*c", "aXbYc", true)]
    [InlineData("a*b*c", "aXbY", false)]
    public void Wildcards(string pattern, string text, bool expected) =>
        Assert.Equal(expected, SyncFilter.WildcardMatch(pattern, text));

    [Fact]
    public void NamePatternsApplyAtAnyDepth_PathPatternsFromRoot()
    {
        var f = SyncFilter.Create(new FilterSet { Exclude = { "*.log", "Cache\\", "Projekte\\alt", "/bin/" }, SkipJunk = false });
        Assert.True(f.ExcludedByName("", "a.log", false));
        Assert.True(f.ExcludedByName("x\\y", "a.log", false));
        Assert.True(f.ExcludedByName("x", "Cache", true));
        Assert.False(f.ExcludedByName("x", "Cache", false)); // „\“ am Ende = nur Ordner
        Assert.True(f.ExcludedByName("Projekte", "alt", true));
        Assert.False(f.ExcludedByName("Andere", "alt", true));
        Assert.True(f.ExcludedByName("", "bin", true));
        Assert.False(f.ExcludedByName("", "a.txt", false));
    }

    [Fact]
    public void AlwaysExcluded_And_Junk()
    {
        var f = SyncFilter.Create(new FilterSet());
        Assert.True(f.ExcludedByName("", "$RECYCLE.BIN", true));
        Assert.True(f.ExcludedByName("x", "System Volume Information", true));
        Assert.True(f.ExcludedByName("", SyncPaths.VersionFolderName, true));
        Assert.True(f.ExcludedByName("a", ".datei.txt" + SyncPaths.TempSuffix, false));
        Assert.True(f.ExcludedByName("", "pagefile.sys", false));
        Assert.False(f.ExcludedByName("Ordner", "pagefile.sys", false)); // nur in der Wurzel
        Assert.True(f.ExcludedByName("a", "Thumbs.db", false));
        Assert.True(f.ExcludedByName("a", "~$Bericht.docx", false));
        Assert.True(f.ExcludedByName("a", "~WRL0001.tmp", false));
        Assert.False(f.ExcludedByName("a", "desktop.ini", false)); // gehört zur Ordneranzeige
        Assert.False(f.ExcludedByName("a", "daten.tmp", false));   // *.tmp ist nicht eindeutig Müll

        var noJunk = SyncFilter.Create(new FilterSet { SkipJunk = false });
        Assert.False(noJunk.ExcludedByName("a", "Thumbs.db", false));
        Assert.True(noJunk.ExcludedByName("", "$RECYCLE.BIN", true)); // immer
    }

    [Fact]
    public void ExtraExcludedPaths()
    {
        var f = SyncFilter.Create(new FilterSet(), ["Backup\\Ziel"]);
        Assert.True(f.ExcludedByName("Backup", "ziel", true));
        Assert.False(f.ExcludedByName("Backup", "anderes", true));
    }

    [Fact]
    public void LeadingBackslash_AnchorsToRoot()
    {
        var f = SyncFilter.Create(new FilterSet { Exclude = { "\\Temp", "/Cache/", "Logs\\" }, SkipJunk = false });
        Assert.True(f.ExcludedByName("", "Temp", true));
        Assert.True(f.ExcludedByName("", "Temp", false));
        Assert.False(f.ExcludedByName("Projekt", "Temp", true)); // nur in der Wurzel
        Assert.True(f.ExcludedByName("", "Cache", true));
        Assert.False(f.ExcludedByName("x", "Cache", true));
        Assert.False(f.ExcludedByName("", "Cache", false));      // „\“ am Ende = nur Ordner
        Assert.True(f.ExcludedByName("x\\y", "Logs", true));     // ohne „\“ vorn: jede Tiefe
    }

    [Fact]
    public void Includes()
    {
        var f = SyncFilter.Create(new FilterSet { Include = { "*.jpg", "Dokumente\\" } });
        Assert.True(f.HasIncludes);
        Assert.True(f.MatchesInclude("Fotos", "a.JPG", false));
        Assert.False(f.MatchesInclude("Fotos", "a.png", false));
        Assert.True(f.MatchesInclude("", "Dokumente", true));
        Assert.False(f.MatchesInclude("", "Dokumente", false));
    }

    [Fact]
    public void AttributeFilters()
    {
        var now = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var f = SyncFilter.Create(new FilterSet { MinSize = 10, MaxSize = 1000, MaxAgeDays = 30, SkipHidden = true, SkipSystem = true }, null, now);
        ScanEntry E(long size, int ageDays, FileAttributes attr = FileAttributes.Archive, string name = "x.txt") =>
            new() { Name = name, Size = size, WriteTicks = now.AddDays(-ageDays).Ticks, Attributes = attr };
        Assert.False(f.ExcludedByAttributes(E(100, 1)));
        Assert.True(f.ExcludedByAttributes(E(5, 1)));
        Assert.True(f.ExcludedByAttributes(E(5000, 1)));
        Assert.True(f.ExcludedByAttributes(E(100, 40)));
        Assert.True(f.ExcludedByAttributes(E(100, 1, FileAttributes.Hidden)));
        Assert.True(f.ExcludedByAttributes(E(100, 1, FileAttributes.System)));
        Assert.False(f.ExcludedByAttributes(E(100, 1, FileAttributes.System | FileAttributes.Hidden, "desktop.ini") with { Attributes = FileAttributes.System }));
        // Ordner mit System-Attribut (angepasste Ordner) werden nie wegen „System“ ausgelassen
        var dir = new ScanEntry { Name = "Fotos", Attributes = FileAttributes.Directory | FileAttributes.System, Flags = ScanFlags.Directory };
        Assert.False(f.ExcludedByAttributes(dir));
    }
}

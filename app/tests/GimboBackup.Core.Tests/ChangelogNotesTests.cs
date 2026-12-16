using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class ChangelogNotesTests
{
    private static string Repo(string file)
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, file))) dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException(file);
        return File.ReadAllText(Path.Combine(dir, file));
    }

    [Fact]
    public void Parse_ReadsEveryVersionWithItsPointsAndFixes_InBothLanguages()
    {
        var de = ChangelogNotes.Parse(Repo("CHANGELOG.md"));
        var en = ChangelogNotes.Parse(Repo("CHANGELOG.en.md"));
        Assert.True(de.Count > 20);
        Assert.Equal(de.Select(e => e.Version), en.Select(e => e.Version));
        for (int i = 0; i < de.Count; i++)
        {
            Assert.Equal(de[i].Points.Length, en[i].Points.Length);
            Assert.Equal(de[i].Fixes.Length, en[i].Fixes.Length);
        }
        var v250 = de.Single(e => e.Version == "2.5.0");
        Assert.Equal(4, v250.Points.Length);
        Assert.Equal(17, v250.Fixes.Length);
        // ohne Markdown: kein Fettdruck, keine Backticks, keine Tabellenreste
        Assert.All(de.SelectMany(e => e.Points.Concat(e.Fixes)), t => Assert.DoesNotMatch(@"\*\*|`|<picture>|^\|", t));
    }

    [Fact]
    public void Highlights_TakesTheMainPointsOfTheRightLanguage()
    {
        const string notes = """
            ### <img src="x" alt="DE"> Deutsch

            - Erster **Punkt** mit `Code`
            - Zweiter Punkt, [Link](https://example.invalid)

            | <picture>x</picture> | eine Fehlerbehebung |

            **Installieren:** `Setup.exe` ausführen.

            ### <img src="x" alt="GB"> English

            - First point

            <!-- gimbo-signature
            Gimbo-Backup-v9.0.0.zip AAAA
            -->
            """;
        Assert.Equal(["Erster Punkt mit Code", "Zweiter Punkt, Link"], ChangelogNotes.Highlights(notes, german: true));
        Assert.Equal(["First point"], ChangelogNotes.Highlights(notes, german: false));
        Assert.Empty(ChangelogNotes.Highlights(null, german: true));
    }
}

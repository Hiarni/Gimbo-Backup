using System.Text.RegularExpressions;

namespace GimboBackup.Core.Util;

/// <summary>Eine Version im Changelog: Hauptpunkte und Fehlerbehebungen (aus der Tabelle).</summary>
public sealed record ChangelogEntry(string Version, string[] Points, string[] Fixes);

/// <summary>
/// Liest den in die App eingebauten Changelog (jede Version bleibt offline lesbar, auf GitHub steht nur das neueste Release)
/// und die Hauptpunkte aus den Notizen eines neuen Releases. Vorbild Gimbo Wall (Services/ChangelogNotes, ReleaseNotes).
/// </summary>
public static partial class ChangelogNotes
{
    public static IReadOnlyList<ChangelogEntry> Parse(string markdown)
    {
        var entries = new List<ChangelogEntry>();
        string? version = null;
        List<string> points = [], fixes = [];
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Flush();
                version = line[3..].Trim();
            }
            else if (version is null) continue;
            else if (line.StartsWith("- ", StringComparison.Ordinal)) points.Add(Clean(line[2..]));
            // Zeilen der Fehler-Tabelle: „| <picture>…</picture> | Text |“; Kopf- und Trennzeile haben kein Abzeichen
            else if (FixRowRx().Match(line) is { Success: true } row) fixes.Add(Clean(row.Groups["text"].Value));
        }
        Flush();
        return entries;

        void Flush()
        {
            if (version is not null) entries.Add(new ChangelogEntry(version, [.. points], [.. fixes]));
            points = [];
            fixes = [];
        }
    }

    /// <summary>Die Hauptpunkte (höchstens vier) aus dem deutschen bzw. englischen Teil der Release-Notizen.</summary>
    public static string[] Highlights(string? notes, bool german)
    {
        if (string.IsNullOrWhiteSpace(notes)) return [];
        var (wanted, other) = german ? ("Deutsch", "English") : ("English", "Deutsch");
        var section = Regex.Match(notes, $@"^#{{1,6}}[^\r\n]*\b{wanted}\b[^\r\n]*\r?\n(?<notes>.*?)(?=^#{{1,6}}[^\r\n]*\b{other}\b|\z)",
                                  RegexOptions.Singleline | RegexOptions.Multiline);
        var text = section.Success ? section.Groups["notes"].Value : notes;
        // der Bau schreibt die Punkte als „* “ (Changelog: „- “)
        return [.. text.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal) || l.StartsWith("* ", StringComparison.Ordinal))
                       .Select(l => Clean(l[2..])).Where(l => l.Length > 0).Take(4)];
    }

    private static string Clean(string line) =>
        LinkRx().Replace(line, "$1").Replace("*", "").Replace("`", "").Trim(); // auch Kursiv „*…*“

    [GeneratedRegex(@"^\|\s*<picture>.*?</picture>\s*\|(?<text>.*)\|\s*$")]
    private static partial Regex FixRowRx();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    private static partial Regex LinkRx();
}

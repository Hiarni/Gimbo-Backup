using GimboBackup.Core.Jobs;

namespace GimboBackup.Core.Sync;

/// <summary>
/// Umgesetzter <see cref="FilterSet"/>. Zwei Stufen:
/// <list type="bullet">
/// <item>Name/Pfad (im Scanner): Ausgeschlossenes taucht auf keiner Seite auf und wird daher weder kopiert noch gelöscht.</item>
/// <item>Attribute (im Planer): Größe, Alter, versteckt, System. Weil diese Werte je Seite verschieden sein können:
/// versteckt/System schließen aus, sobald eine Seite es ist. Bei Größe und Alter entscheidet beim Einweg-Abgleich die
/// Quellseite (fehlt sie, die Zielseite), bei Zwei-Wege erst, wenn beide Seiten außerhalb liegen – sonst würde eine frisch
/// geänderte Datei mit alter Gegenseite nie mehr übertragen.</item>
/// </list>
/// Muster: <c>*</c> = beliebig viele Zeichen (auch über Ordnergrenzen), <c>?</c> = genau ein Zeichen (kein „\“).
/// „\“ am Ende = nur Ordner. Muster ohne „\“ gelten für den Namen in jeder Tiefe, Muster mit „\“ (auch nur am Anfang, z. B.
/// „\Temp“) für den Pfad ab der Wurzel.
/// Ein ausgeschlossener Ordner schließt alles darin aus; ein eingeschlossener Ordner schließt alles darin ein.
/// </summary>
public sealed class SyncFilter
{
    // Immer ausgenommen, in jeder Tiefe (Ordner): Papierkorb, Systemwiederherstellung, eigene Versionen.
    private static readonly string[] AlwaysDirs = ["$RECYCLE.BIN", "System Volume Information", SyncPaths.VersionFolderName];

    // Immer ausgenommen, nur direkt in der Wurzel (Dateien): Auslagerungs-/Ruhezustandsdateien eines ganzen Laufwerks.
    private static readonly string[] AlwaysRootFiles = ["pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log", "DumpStack.log.tmp"];

    // Datenmüll (SkipJunk). Bewusst NICHT: desktop.ini (gehört zur Ordneranzeige) und allgemein *.tmp (manche Programme
    // legen echte Daten so ab); nur die eindeutigen Sperr-/Zwischendateien von Office, LibreOffice und Browsern.
    private static readonly string[] JunkFiles = ["Thumbs.db", "ehthumbs.db", "ehthumbs_vista.db", ".DS_Store", "~$*", "~*.tmp", ".~lock.*#", "*.crdownload"];

    // Datenmüll-Ordner, die macOS/Linux auf USB-Datenträgern hinterlassen.
    private static readonly string[] JunkDirs = [".Trashes", ".Trash-*", ".Spotlight-V100", ".fseventsd"];

    private readonly Pattern[] _exclude;
    private readonly Pattern[] _include;
    private readonly Pattern[] _junkFiles;
    private readonly Pattern[] _junkDirs;
    private readonly HashSet<string> _excludedKeys;
    private readonly FilterSet _set;
    private readonly long _minWriteTicks;

    private SyncFilter(FilterSet set, IEnumerable<string>? excludedRelativePaths, DateTime nowUtc)
    {
        _set = set;
        _exclude = Compile(set.Exclude);
        _include = Compile(set.Include);
        _junkFiles = set.SkipJunk ? Compile(JunkFiles) : [];
        _junkDirs = set.SkipJunk ? Compile(JunkDirs) : [];
        _excludedKeys = new HashSet<string>(SyncPaths.NameComparer);
        if (excludedRelativePaths != null)
            foreach (var p in excludedRelativePaths)
                if (!string.IsNullOrEmpty(p)) _excludedKeys.Add(p.Trim('\\'));
        _minWriteTicks = set.MaxAgeDays > 0 ? nowUtc.AddDays(-set.MaxAgeDays).Ticks : 0;
        NeedsRelativePath = _excludedKeys.Count > 0 || _exclude.Any(p => p.Anchored) || _include.Any(p => p.Anchored);
    }

    /// <summary>Filter bauen. excludedRelativePaths: zusätzlich ausgenommene Pfade relativ zur Wurzel (Versionsordner,
    /// verschachteltes Ziel), gelten für beide Seiten.</summary>
    public static SyncFilter Create(FilterSet? set, IEnumerable<string>? excludedRelativePaths = null, DateTime? nowUtc = null) =>
        new(set ?? new FilterSet(), excludedRelativePaths, nowUtc ?? DateTime.UtcNow);

    /// <summary>Gibt es Einschluss-Muster? Dann gehören nur passende Dateien (und alles in passenden Ordnern) dazu.</summary>
    public bool HasIncludes => _include.Length > 0;

    /// <summary>Brauchen die Muster den ganzen relativen Pfad (sonst reicht der Name, spart je Datei einen Text)?</summary>
    internal bool NeedsRelativePath { get; }

    /// <summary>Stufe 1: nach Name/Pfad ausgeschlossen (Eintrag wird gar nicht erst erfasst).</summary>
    public bool ExcludedByName(string parentRelative, string name, bool isDirectory)
    {
        bool atRoot = parentRelative.Length == 0;
        string rel = atRoot ? name : NeedsRelativePath ? parentRelative + "\\" + name : name;
        if (isDirectory)
        {
            foreach (var d in AlwaysDirs)
                if (name.Equals(d, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var p in _junkDirs)
                if (p.Matches(rel, name, true)) return true;
        }
        else
        {
            if (name.EndsWith(SyncPaths.TempSuffix, StringComparison.OrdinalIgnoreCase)) return true;
            if (atRoot)
                foreach (var f in AlwaysRootFiles)
                    if (name.Equals(f, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var p in _junkFiles)
                if (p.Matches(rel, name, false)) return true;
        }
        if (_excludedKeys.Count > 0 && _excludedKeys.Contains(rel)) return true;
        foreach (var p in _exclude)
            if (p.Matches(rel, name, isDirectory)) return true;
        return false;
    }

    /// <summary>Passt der Eintrag selbst auf ein Einschluss-Muster? (Ohne Einschluss-Muster immer true.)</summary>
    public bool MatchesInclude(string parentRelative, string name, bool isDirectory)
    {
        if (_include.Length == 0) return true;
        string rel = parentRelative.Length == 0 ? name : NeedsRelativePath ? parentRelative + "\\" + name : name;
        foreach (var p in _include)
            if (p.Matches(rel, name, isDirectory)) return true;
        return false;
    }

    /// <summary>Ist ein eigener Zwischenstand (abgebrochene Kopie eines früheren Laufs)?</summary>
    public static bool IsOwnTemp(string name) => name.EndsWith(SyncPaths.TempSuffix, StringComparison.OrdinalIgnoreCase) && name.StartsWith('.');

    /// <summary>Ordner, die wegen ihrer Attribute nicht durchsucht werden (versteckt bei SkipHidden).</summary>
    public bool PrunesDirectory(FileAttributes attributes) => _set.SkipHidden && (attributes & FileAttributes.Hidden) != 0;

    /// <summary>Stufe 2: nach Attributen ausgeschlossen (Größe, Alter, versteckt, System).</summary>
    public bool ExcludedByAttributes(in ScanEntry e) => ExcludedByFlags(e) || ExcludedBySizeOrAge(e);

    /// <summary>Versteckt/System (Ordner: versteckt bei SkipHidden). Schließt ein Paar aus, sobald eine Seite es ist.</summary>
    public bool ExcludedByFlags(in ScanEntry e)
    {
        if (e.IsDirectory) return PrunesDirectory(e.Attributes);
        if (_set.SkipHidden && (e.Attributes & FileAttributes.Hidden) != 0) return true;
        // System gilt nur für Dateien (Windows markiert angepasste Ordner als System) und nicht für desktop.ini.
        return _set.SkipSystem && (e.Attributes & FileAttributes.System) != 0 && !e.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Größe und Alter (nur Dateien). Welche Seite entscheidet, legt der Planer fest (siehe Klassenbeschreibung).</summary>
    public bool ExcludedBySizeOrAge(in ScanEntry e)
    {
        if (e.IsDirectory) return false;
        if (_set.MinSize > 0 && e.Size < _set.MinSize) return true;
        if (_set.MaxSize > 0 && e.Size > _set.MaxSize) return true;
        return _minWriteTicks > 0 && e.WriteTicks < _minWriteTicks;
    }

    private static Pattern[] Compile(IEnumerable<string>? patterns)
    {
        if (patterns == null) return [];
        var list = new List<Pattern>();
        foreach (var raw in patterns)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string p = raw.Trim().Replace('/', '\\');
            bool dirOnly = p.EndsWith('\\');
            // „\“ am Anfang (oder innen) bindet an die Wurzel – vor dem Kürzen bestimmen, sonst gälte „\Temp“ in jeder Tiefe
            bool anchored = p.TrimEnd('\\').Contains('\\');
            p = p.Trim('\\');
            if (p.Length == 0) continue;
            list.Add(new Pattern(p, dirOnly, anchored));
        }
        return list.ToArray();
    }

    /// <summary>Platzhalter-Vergleich ohne Beachtung der Groß-/Kleinschreibung (für Tests auch einzeln nutzbar).</summary>
    public static bool WildcardMatch(ReadOnlySpan<char> pattern, ReadOnlySpan<char> text)
    {
        int pi = 0, si = 0, star = -1, mark = 0;
        while (si < text.Length)
        {
            if (pi < pattern.Length && pattern[pi] != '*' && (pattern[pi] == '?' ? text[si] != '\\' : CharEq(pattern[pi], text[si])))
            {
                pi++;
                si++;
            }
            else if (pi < pattern.Length && pattern[pi] == '*')
            {
                star = pi++;
                mark = si;
            }
            else if (star >= 0)
            {
                pi = star + 1;
                si = ++mark;
            }
            else
            {
                return false;
            }
        }
        while (pi < pattern.Length && pattern[pi] == '*') pi++;
        return pi == pattern.Length;
    }

    private static bool CharEq(char a, char b) => a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

    private sealed class Pattern
    {
        private enum Kind { Exact, Suffix, Prefix, General }

        private readonly string _text;
        private readonly string _core;
        private readonly bool _dirOnly;
        private readonly bool _anchored;

        public bool Anchored => _anchored;
        private readonly Kind _kind;

        public Pattern(string text, bool dirOnly, bool anchored)
        {
            _text = text;
            _dirOnly = dirOnly;
            _anchored = anchored;
            int stars = text.Count(c => c == '*');
            bool q = text.Contains('?');
            if (stars == 0 && !q) { _kind = Kind.Exact; _core = text; }
            else if (!q && stars == 1 && text[0] == '*') { _kind = Kind.Suffix; _core = text[1..]; }
            else if (!q && stars == 1 && text[^1] == '*') { _kind = Kind.Prefix; _core = text[..^1]; }
            else { _kind = Kind.General; _core = text; }
        }

        public bool Matches(string relativePath, string name, bool isDirectory)
        {
            if (_dirOnly && !isDirectory) return false;
            string s = _anchored ? relativePath : name;
            return _kind switch
            {
                Kind.Exact => s.Equals(_core, StringComparison.OrdinalIgnoreCase),
                Kind.Suffix => s.EndsWith(_core, StringComparison.OrdinalIgnoreCase),
                Kind.Prefix => s.StartsWith(_core, StringComparison.OrdinalIgnoreCase),
                _ => WildcardMatch(_text, s),
            };
        }
    }
}

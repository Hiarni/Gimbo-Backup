namespace GimboBackup.Core.Jobs;

/// <summary>Dürfen zwei Läufe gleichzeitig? Nicht, wenn einer in Ordner schreibt, die der andere liest oder schreibt.</summary>
public static class RunOverlap
{
    /// <summary>Ist ein beschriebener Ordner gleich einem berührten, liegt darin oder enthält ihn? (Pfade schon aufgelöst)</summary>
    public static bool Touches(IEnumerable<string> written, IEnumerable<string> touched)
    {
        var t = touched.Where(p => p.Length > 0).Select(Norm).ToList();
        return written.Where(p => p.Length > 0).Select(Norm).Any(w => t.Any(o => Inside(w, o) || Inside(o, w)));
    }

    /// <summary>
    /// Erste andere Aufgabe, deren beschriebene Ordner die beschriebenen dieser Aufgabe berühren (null: keine). Gelesene Ordner
    /// zählen nicht: eine Kette (das Ziel der einen ist die Quelle der nächsten) ist erlaubt. Zwei Abbilder ins selbe Ziel
    /// auch, jedes hat dort seinen eigenen Speicherordner.
    /// </summary>
    public static BackupJob? Clash(bool image, IEnumerable<string> written, IEnumerable<BackupJob> others)
    {
        var mine = written.ToList();
        return others.FirstOrDefault(o => !(image && o.Kind == JobKind.Image) && Touches(mine, Written(o)));
    }

    private static List<string> Written(BackupJob j) => j.Kind == JobKind.Image
        ? [j.Image.Target]
        : [.. j.Sync.Pairs.Select(p => p.Target), Path.IsPathFullyQualified(j.Sync.VersionFolder) ? j.Sync.VersionFolder : "",
           .. j.Sync.Mode == SyncMode.TwoWay ? j.Sync.Pairs.Select(p => p.Source) : []];

    private static bool Inside(string inner, string outer) =>
        inner.Equals(outer, StringComparison.OrdinalIgnoreCase) || inner.StartsWith(outer + "\\", StringComparison.OrdinalIgnoreCase);

    private static string Norm(string p)
    {
        try { p = Path.GetFullPath(p); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        return p.Replace('/', '\\').TrimEnd('\\');
    }
}

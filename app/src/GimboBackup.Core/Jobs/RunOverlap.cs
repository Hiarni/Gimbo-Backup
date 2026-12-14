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

    private static bool Inside(string inner, string outer) =>
        inner.Equals(outer, StringComparison.OrdinalIgnoreCase) || inner.StartsWith(outer + "\\", StringComparison.OrdinalIgnoreCase);

    private static string Norm(string p)
    {
        try { p = Path.GetFullPath(p); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        return p.Replace('/', '\\').TrimEnd('\\');
    }
}

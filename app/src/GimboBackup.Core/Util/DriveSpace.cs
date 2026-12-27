namespace GimboBackup.Core.Util;

/// <summary>Freier Platz der Ziellaufwerke für Übersicht und Titelleiste.</summary>
public static class DriveSpace
{
    /// <summary>Das Laufwerk mit dem kleinsten freien Anteil; null, wenn keines bereit ist.</summary>
    public static (string Root, long Free, long Total)? Tightest(IEnumerable<string> paths, Func<string, (long Free, long Total)?>? read = null)
    {
        (string Root, long Free, long Total)? best = null;
        foreach (var root in paths.Select(RootOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if ((read ?? Read)(root) is not { Total: > 0 } s) continue;
            if (best is not { } b || (double)s.Free / s.Total < (double)b.Free / b.Total) best = (root, s.Free, s.Total);
        }
        return best;
    }

    private static string? RootOf(string path)
    {
        var root = path.Length > 0 ? Path.GetPathRoot(path) : null;
        return root is { Length: 3 } && root[1] == ':' ? root.ToUpperInvariant() : null;
    }

    private static (long Free, long Total)? Read(string root)
    {
        try
        {
            var d = new DriveInfo(root);
            return d.IsReady ? (d.AvailableFreeSpace, d.TotalSize) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

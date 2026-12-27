namespace GimboBackup.Core.Sync;

/// <summary>Echtzeit: Meldungen zu Dateien, die der Abgleich selbst schrieb. Stammt eine davon doch vom Benutzer?</summary>
public static class OwnWriteCheck
{
    /// <summary>Kopien behalten die Änderungszeit der Quelle; ist sie jünger als der Laufbeginn, hat jemand anderes geschrieben.</summary>
    public static bool ChangedSince(IEnumerable<string> files, DateTime startUtc)
    {
        foreach (var f in files)
            try
            {
                if (File.Exists(f) && File.GetLastWriteTimeUtc(f) > startUtc) return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        return false;
    }

    /// <summary>Nach einem gelungenen Zwei-Wege-Lauf gibt es jeden Pfad auf beiden Seiten oder auf keiner: fehlt er nur auf einer, hat ihn seither jemand gelöscht oder umbenannt. Die Größe zählt nicht, sonst löste eine ständig wachsende Datei Lauf um Lauf aus.</summary>
    public static bool MissingOnOneSide(IEnumerable<string> paths, IReadOnlyList<(string Left, string Right)> pairs)
    {
        foreach (var path in paths)
            foreach (var (left, right) in pairs)
            {
                if ((Counterpart(path, left, right) ?? Counterpart(path, right, left)) is not { } other) continue;
                if (Path.Exists(path) != Path.Exists(other)) return true;
            }
        return false;
    }

    private static string? Counterpart(string path, string from, string to)
    {
        from = from.TrimEnd('\\');
        return path.Length > from.Length + 1 && path[from.Length] == '\\' && path.StartsWith(from, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(to.TrimEnd('\\') + "\\", path[(from.Length + 1)..])
            : null;
    }
}

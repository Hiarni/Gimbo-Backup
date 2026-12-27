using GimboBackup.Core.Jobs;

namespace GimboBackup.Core.Sync;

/// <summary>Ausgelassene Ordner (vollständige Pfade, je Aufgabe oder für alle) auf ein Ordnerpaar umrechnen.</summary>
public static class FolderExclusions
{
    /// <summary>Relative Pfade der Ordner, die in der Quelle liegen (bei Zwei-Wege auf einer der beiden Seiten). Verglichen wird mit dem gespeicherten und dem jetzigen Pfad: ein USB-Laufwerk kann den Buchstaben gewechselt haben.
    /// Ist die Quelle selbst ausgelassen oder liegt sie darin, zählt das nicht: die Aufgabe nennt sie ausdrücklich.</summary>
    public static List<string> For(IEnumerable<string> folders, bool twoWay, FolderPair pair, string source, string target)
    {
        string[] roots = twoWay ? [pair.Source, source, pair.Target, target] : [pair.Source, source];
        var result = new List<string>();
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            foreach (var root in roots)
                if (root.Length > 0 && SyncPaths.TryGetRelative(root, folder, out string rel) && rel.Length > 0
                    && !result.Contains(rel, StringComparer.OrdinalIgnoreCase))
                    result.Add(rel);
        }
        return result;
    }

    /// <summary>Leere, ungültige und doppelte Einträge entfernen (Datei kann von Hand geändert sein), Schreibweise vereinheitlichen.</summary>
    public static List<string> Clean(IEnumerable<string?>? folders)
    {
        var result = new List<string>();
        foreach (var f in folders ?? [])
        {
            if (string.IsNullOrWhiteSpace(f)) continue;
            string full;
            try
            {
                if (!Path.IsPathFullyQualified(f.Trim())) continue;
                full = Path.GetFullPath(f.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            full = Path.TrimEndingDirectorySeparator(full);
            if (!result.Contains(full, StringComparer.OrdinalIgnoreCase)) result.Add(full);
        }
        return result;
    }
}

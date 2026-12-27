using GimboBackup.Core.Jobs;

namespace GimboBackup.Core.Sync;

/// <summary>Ausgelassene Ordner (vollständige Pfade, je Aufgabe oder für alle) auf ein Ordnerpaar umrechnen.</summary>
public static class FolderExclusions
{
    /// <summary>Relative Pfade der Ordner, die in der Quelle liegen (bei Zwei-Wege auf einer der beiden Seiten). Verglichen wird mit dem gespeicherten und dem jetzigen Pfad: ein USB-Laufwerk kann den Buchstaben gewechselt haben.
    /// Ist die Quelle selbst ausgelassen oder liegt sie darin, zählt das nicht: die Aufgabe nennt sie ausdrücklich.
    /// <paramref name="resolve"/>: auch andere Wege zum selben Ordner erkennen (Netzlaufwerk, subst, Verbindungspunkt); fragt das Laufwerk, darum nur im Lauf.</summary>
    public static List<string> For(IEnumerable<string> folders, bool twoWay, FolderPair pair, string source, string target, bool resolve = false)
    {
        string[] roots = twoWay ? [pair.Source, source, pair.Target, target] : [pair.Source, source];
        string[] current = !resolve ? [] : twoWay ? [source, target] : [source];
        var result = new List<string>();
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            foreach (var root in roots)
                if (root.Length > 0 && SyncPaths.TryGetRelative(root, folder, out string rel) && rel.Length > 0
                    && !result.Contains(rel, StringComparer.OrdinalIgnoreCase))
                    result.Add(rel);
            // Netzordner nur auflösen, wenn das Paar selbst im Netz liegt: ein ausgeschaltetes NAS hielte sonst jeden lokalen Lauf auf
            string local = resolve ? RunOverlap.LocalForm(folder) : folder;
            if (resolve && SyncPaths.IsNetwork(local) && !current.Any(r => r.Length > 0 && SyncPaths.IsNetwork(SyncPaths.FinalPath(r) ?? r))) continue;
            foreach (var root in current)
                if (root.Length > 0 && SyncPaths.TryGetRelativeResolved(root, local, out string rel) && rel.Length > 0
                    && !result.Contains(rel, StringComparer.OrdinalIgnoreCase))
                    result.Add(rel);
        }
        return result;
    }

    /// <summary>Alles, was ein Ordnerpaar auslässt. Die Liste der Aufgabe meint die Quelle; die aus den Einstellungen („nie abgleichen“) gilt auch für einen Ordner im Ziel,
    /// sonst löschte Spiegeln ihn dort als überzählig.</summary>
    public static List<string> ForPair(IEnumerable<string> ofJob, IEnumerable<string> global, bool twoWay, FolderPair pair, string source, string target, bool resolve = false) =>
        For(ofJob, twoWay, pair, source, target, resolve)
            .Union(For(global, true, pair, source, target, resolve), StringComparer.OrdinalIgnoreCase).ToList();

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

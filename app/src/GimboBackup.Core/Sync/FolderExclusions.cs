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
            if (!resolve || Reachable(folder, current) is not { } local) continue;
            foreach (var root in current)
                if (root.Length > 0 && SyncPaths.TryGetRelativeResolved(root, local, out string rel) && rel.Length > 0
                    && !result.Contains(rel, StringComparer.OrdinalIgnoreCase))
                    result.Add(rel);
        }
        return result;
    }

    /// <summary>Der gewählte Ordner in der Schreibweise der Aufgabe, wenn er in einer Quelle liegt (bei Zwei-Wege auf einer der beiden Seiten), sonst null.
    /// Führt die Quelle über eine Verknüpfung, Freigabe oder ein Netzlaufwerk dorthin, kommt der Weg über die Quelle zurück. Fragt das Laufwerk.</summary>
    public static string? Within(string folder, bool twoWay, IReadOnlyList<(string Source, string Target)> pairs)
    {
        var roots = pairs.SelectMany(p => twoWay ? new[] { p.Source, p.Target } : [p.Source]).Where(r => r.Length > 0).ToList();
        if (roots.Exists(r => SyncPaths.TryGetRelative(r, folder, out string rel) && rel.Length > 0)) return folder;
        if (Reachable(folder, roots) is not { } local) return null;
        foreach (var root in roots)
            if (SyncPaths.TryGetRelativeResolved(root, local, out string rel) && rel.Length > 0) return Path.Combine(root, rel);
        return null;
    }

    /// <summary>Alles, was ein Ordnerpaar auslässt. Die Liste der Aufgabe meint die Quelle; die aus den Einstellungen („nie abgleichen“) gilt auch für einen Ordner im Ziel,
    /// sonst löschte Spiegeln ihn dort als überzählig.</summary>
    public static List<string> ForPair(IEnumerable<string> ofJob, IEnumerable<string> global, bool twoWay, FolderPair pair, string source, string target, bool resolve = false) =>
        For(ofJob, twoWay, pair, source, target, resolve)
            .Union(For(global, true, pair, source, target, resolve), StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Netzordner nur auflösen, wenn das Paar selbst im Netz liegt: ein ausgeschaltetes NAS hielte sonst jeden lokalen Lauf auf. null: nicht auflösen.</summary>
    private static string? Reachable(string folder, IEnumerable<string> roots)
    {
        string local = RunOverlap.LocalForm(folder);
        return SyncPaths.IsNetwork(local) && !roots.Any(r => r.Length > 0 && SyncPaths.IsNetwork(SyncPaths.FinalPath(r) ?? r)) ? null : local;
    }

    /// <summary>Schreibt das Paar in einen „nie abgleichen“-Ordner (das Ziel ist er selbst oder liegt darin, bei Zwei-Wege jede Seite)? Dann der Eintrag und der beschriebene Ordner, sonst null.
    /// Eine Einweg-Quelle wird nur gelesen und zählt nicht.</summary>
    public static (string Folder, string Written)? WritesInto(IEnumerable<string> global, bool twoWay, string source, string target, bool resolve = false)
    {
        string[] written = twoWay ? [target, source] : [target];
        foreach (var entry in global)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            string folder = Path.TrimEndingDirectorySeparator(entry);
            string? local = resolve ? Reachable(folder, written) : null;
            foreach (var w in written)
                if (w.Length > 0 && (SyncPaths.TryGetRelative(folder, w, out _) || (local != null && SyncPaths.TryGetRelativeResolved(local, w, out _))))
                    return (folder, w);
        }
        return null;
    }

    public static string? WriteProblem(IEnumerable<string> global, bool twoWay, string source, string target, bool resolve = false) =>
        WritesInto(global, twoWay, source, target, resolve) is not { } hit ? null
        : Util.L.T($"In „{hit.Written}“ darf nichts geschrieben werden: „{hit.Folder}“ steht in den Einstellungen unter „Diese Ordner nie abgleichen“. Bitte einen anderen Ordner wählen oder den Eintrag dort entfernen.",
                   $"Nothing may be written to “{hit.Written}”: “{hit.Folder}” is listed under “Never sync these folders” in the settings. Please choose another folder or remove the entry there.");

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

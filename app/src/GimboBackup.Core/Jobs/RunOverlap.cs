using System.Text.RegularExpressions;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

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

    /// <summary>
    /// Ordner, in den ein Abbild schreibt: sein Speicherordner „Ziel\Name“, nicht das ganze Ziel. Ein Spiegel nach „E:\Dateien“
    /// neben einem Abbild nach „E:\“ stört es nicht; einer nach „E:\“ oder in den Speicherordner schon.
    /// </summary>
    // shortcut: Name ungefiltert (die App ersetzt verbotene Zeichen, bei Namensgleichheit „Name (id)“), bei Fehlalarmen den echten Ordner übergeben
    public static string ImageFolder(string target, string name) => target.Length == 0 ? "" : Path.Join(target, name.Trim());

    /// <summary>
    /// Grund, warum ein Spiegel oder Zwei-Wege-Abgleich hier nicht schreiben darf (er löschte dort alles, was nicht aus der
    /// Quelle kommt), sonst null. Gesperrt: Windows, Programme und Gimbos Datenordner samt Inhalt; ProgramData, der
    /// Benutzerordner und die Wurzel des Systemlaufwerks selbst; jeder Ordner darüber. Andere Laufwerke wie „E:\“ bleiben frei.
    /// </summary>
    public static string? ProtectedTarget(string path)
    {
        if (path.Trim().Length == 0) return null;
        string p = Norm(LocalForm(path.Trim()));
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string windows = F(Environment.SpecialFolder.Windows);
        string[] deep = [windows, F(Environment.SpecialFolder.ProgramFiles), F(Environment.SpecialFolder.ProgramFilesX86), AppSettings.Folder,
                         Path.Combine(F(Environment.SpecialFolder.CommonApplicationData), "GimboBackup")];
        string[] exact = [F(Environment.SpecialFolder.CommonApplicationData), F(Environment.SpecialFolder.UserProfile), Path.GetPathRoot(windows) ?? ""];
        var deepN = deep.Where(f => f.Length > 0).Select(Norm).ToList();
        bool hit = deepN.Any(f => Inside(p, f)) || deepN.Concat(exact.Where(f => f.Length > 0).Select(Norm)).Any(f => Inside(f, p));
        return hit ? L.T($"„{path.Trim()}“ ist ein Ordner von Windows, Programmen oder Gimbo Backup (oder enthält einen). Ein Spiegel oder Zwei-Wege-Abgleich löschte dort alles, was nicht aus der anderen Seite kommt. Bitte einen eigenen Ordner wählen, z. B. auf einer zweiten Platte.",
                         $"“{path.Trim()}” is a folder of Windows, programs or Gimbo Backup (or contains one). A mirror or two-way sync would delete everything there that does not come from the other side. Please choose a folder of its own, e.g. on a second drive.")
                   : null;
    }

    /// <summary>Gesperrter Ordner unter den Ordnern, die der Abgleich löschend beschreibt (Ziele, bei Zwei-Wege auch Quellen); null: keiner.</summary>
    public static string? ProtectedTarget(SyncSettings s) => s.Mode == SyncMode.Update ? null
        : s.Pairs.SelectMany(p => s.Mode == SyncMode.TwoWay ? new[] { p.Target, p.Source } : [p.Target]).Select(ProtectedTarget).FirstOrDefault(r => r != null);

    /// <summary>„\\?\C:\x“ als „C:\x“, „\\?\UNC\srv\s“ als „\\srv\s“ und Laufwerksfreigaben dieses PCs („\\localhost\C$\x“) als „C:\x“; sonst unverändert.</summary>
    public static string LocalForm(string path)
    {
        string p = path.Replace('/', '\\');
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) p = @"\\" + p[8..];
        else if (p.Length >= 6 && (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal)) && p[5] == ':') p = p[4..];
        var m = Regex.Match(p, @"^\\\\([^\\]+)\\([A-Za-z])\$(?=\\|$)");
        string host = m.Groups[1].Value.ToLowerInvariant();
        if (m.Success && (host is "localhost" or "127.0.0.1" or "." || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)))
            p = m.Groups[2].Value.ToUpperInvariant() + @":\" + p[m.Length..].TrimStart('\\');
        return p;
    }

    /// <summary>
    /// Volume („\\?\Volume{…}\“), auf dem der Pfad wirklich liegt, auch über subst, „\\?\C:\“ oder „\\localhost\C$\“; null im
    /// Netzwerk oder wenn unbekannt. Der Pfad muss nicht existieren (es zählt der nächste vorhandene Ordner darüber).
    /// </summary>
    public static string? VolumeOf(string path)
    {
        try
        {
            string? probe = Path.GetFullPath(LocalForm(path.Trim()));
            if (probe.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            while (probe != null && !Directory.Exists(probe)) probe = Path.GetDirectoryName(probe);
            return probe == null ? null : Native.VolumeGuidForPath(probe);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>Liegt das Ziel eines Abbilds auf einem Laufwerk, das es selbst sichert (beim System: das Windows-Laufwerk)?</summary>
    // shortcut: ganze Platten (ImageSourceKind.Disk, legt die App nicht an) werden nicht verglichen
    public static bool ImageTargetOnSource(ImageSettings img, string target) =>
        VolumeOf(target) is { } tv && img.Sources.Any(s => tv.Equals(s.Kind == ImageSourceKind.System
            ? VolumeOf(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) : s.Id, StringComparison.OrdinalIgnoreCase));

    private static List<string> Written(BackupJob j) => j.Kind == JobKind.Image
        ? [ImageFolder(j.Image.Target, j.Name)]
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

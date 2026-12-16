using System.Globalization;
using System.IO.Enumeration;
using System.Text.RegularExpressions;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

/// <summary>Ergebnis einer Aufräumrunde im Versionsordner.</summary>
public readonly record struct VersionCleanupResult(int FilesRemoved, long BytesRemoved, int FoldersRemoved, int Errors);

/// <summary>
/// Versionsordner: gelöschte und überschriebene Dateien landen dort als
/// „&lt;Versionsordner&gt;\&lt;relativer Ordner&gt;\&lt;Name&gt; &lt;yyyy-MM-dd HHmmss&gt;&lt;.ext&gt;“.
/// </summary>
public static partial class SyncVersions
{
    public const string StampFormat = "yyyy-MM-dd HHmmss";

    /// <summary>
    /// Merkdatei in einem selbst angelegten, frei gewählten Versionsordner. Nur dort (und im Standardordner
    /// <see cref="SyncPaths.VersionFolderName"/>) räumt <see cref="Cleanup"/> auf – ein vom Benutzer gewählter, schon
    /// vorhandener Ordner kann fremde Dateien enthalten, deren Namen zufällig wie Versionen aussehen.
    /// </summary>
    public const string MarkerName = ".gimbo-versionen.txt";

    [GeneratedRegex(@"^(?<base>.*) (?<stamp>\d{4}-\d{2}-\d{2} \d{6})(?: \((?<n>\d+)\))?(?<ext>\.[^.\\]*)?$")]
    private static partial Regex VersionName();

    /// <summary>Versionsordner einer Seite: konfiguriert (absolut, sonst relativ zur Seite) oder „&lt;Wurzel&gt;\.gimbo-versionen“.
    /// Bei mehreren Paaren bzw. Zwei-Wege mit eigenem Ordner je Paar/Seite ein Unterordner („2“, „left“/„right“).</summary>
    public static string RootFor(string sideRoot, string configured, int pairIndex, int pairCount, bool twoWay, bool leftSide)
    {
        if (string.IsNullOrWhiteSpace(configured)) return SyncPaths.Combine(sideRoot, SyncPaths.VersionFolderName);
        string root = Path.IsPathFullyQualified(configured) ? SyncPaths.NormalizeRoot(configured) : SyncPaths.Combine(sideRoot, configured.Trim('\\'));
        if (!Path.IsPathFullyQualified(configured)) return root;
        if (pairCount > 1) root = SyncPaths.Combine(root, (pairIndex + 1).ToString(CultureInfo.InvariantCulture));
        if (twoWay) root = SyncPaths.Combine(root, leftSide ? "left" : "right");
        return root;
    }

    /// <summary>Pfad der Version (ohne Prüfung, ob es ihn schon gibt).</summary>
    public static string VersionPath(string versionRoot, string relativePath, DateTime stampLocal, int counter = 0)
    {
        string name = SyncPaths.NameOf(relativePath);
        string dir = SyncPaths.ParentOf(relativePath);
        string ext = Path.GetExtension(name);
        string baseName = Path.GetFileNameWithoutExtension(name);
        if (baseName.Length == 0 || ext.Contains(' ')) { baseName = name; ext = ""; } // „.bashrc“ bzw. Endung mit Leerzeichen: ganzer Name
        string stamp = stampLocal.ToString(StampFormat, CultureInfo.InvariantCulture);
        string suffix = counter > 1 ? $" {stamp} ({counter}){ext}" : $" {stamp}{ext}";
        // Namen dürfen höchstens 255 Zeichen haben: sonst scheitert bei langen Namen jedes Löschen und Ersetzen mit Versionen.
        // Platz für den längsten Zähler „ (10001)“ immer frei: sonst kürzte erst „(2)“, und die Versionen einer Datei hießen verschieden.
        int keep = Math.Max(1, 255 - $" {stamp}{ext}".Length - 8);
        if (baseName.Length > keep)
        {
            // Kennung des ganzen Namens anhängen: sonst teilten sich lange Namen mit gleichem Anfang eine Gruppe beim Aufräumen
            string tag = "~" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name.ToUpperInvariant())), 0, 4);
            keep = Math.Max(1, keep - tag.Length);
            baseName = baseName[..(char.IsHighSurrogate(baseName[keep - 1]) ? keep - 1 : keep)] + tag;
        }
        string file = baseName + suffix;
        return SyncPaths.Combine(SyncPaths.Combine(versionRoot, dir), file);
    }

    /// <summary>Freier Versionspfad (bei mehreren Versionen derselben Datei im selben Lauf „(2)“, „(3)“ …).</summary>
    internal static string UniqueVersionPath(string versionRoot, string relativePath, DateTime stampLocal)
    {
        for (int i = 0; ; i++)
        {
            string p = VersionPath(versionRoot, relativePath, stampLocal, i == 0 ? 0 : i + 1);
            if (!SyncNative.TryStat(SyncPaths.Long(p), out _, out _)) return p;
            if (i > 10000) throw new IOException("version name");
        }
    }

    /// <summary>Versionsnamen zerlegen: (Originalname, Zeitpunkt, Zähler). false bei fremden Dateien.</summary>
    public static bool TryParse(string fileName, out string originalName, out DateTime stampLocal, out int counter)
    {
        originalName = "";
        stampLocal = default;
        counter = 0;
        var m = VersionName().Match(fileName);
        if (!m.Success) return false;
        if (!DateTime.TryParseExact(m.Groups["stamp"].Value, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out stampLocal)) return false;
        if (m.Groups["n"].Success) counter = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
        originalName = m.Groups["base"].Value + m.Groups["ext"].Value;
        return originalName.Length > 0;
    }

    private const string MarkerJobPrefix = "job=";

    /// <summary>Versionsordner als eigenen markieren (beim Anlegen durch den Abgleich). jobId: Aufgabe, die dort aufräumt;
    /// replace: vorhandene Merkdatei (ohne Aufgabe) neu schreiben.</summary>
    internal static void WriteMarker(string versionRoot, Guid? jobId = null, bool replace = false)
    {
        try
        {
            string p = SyncPaths.Long(SyncPaths.Combine(versionRoot, MarkerName));
            if (File.Exists(p))
            {
                if (!replace) return;
                // den Namen selbst entfernen (bei einer Verknüpfung nur sie, nie ihr Ziel) und neu anlegen
                File.SetAttributes(p, FileAttributes.Normal); // schreibgeschützt ließe sie sich sonst nicht löschen
                File.Delete(p);
            }
            string text = L.T("Versionsordner von Gimbo Backup. Alte Versionen hierin werden nach den Aufbewahrungsregeln entfernt.\r\n",
                              "Version folder of Gimbo Backup. Old versions in here are removed according to the retention rules.\r\n");
            if (jobId is { } id) text += MarkerJobPrefix + id.ToString("N") + "\r\n";
            // nur neu anlegen und keiner Verknüpfung folgen: ein inzwischen dort angelegter Link lenkte das Schreiben sonst woandershin
            using var h = SyncNative.CreateFile(p, 0x40000000 /* GENERIC_WRITE */, 0, 0, 1 /* CREATE_NEW */,
                SyncNative.FILE_FLAG_OPEN_REPARSE_POINT | (uint)FileAttributes.Hidden, 0);
            if (h.IsInvalid) return;
            using var fs = new FileStream(h, FileAccess.Write);
            fs.Write(System.Text.Encoding.UTF8.GetBytes(text));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // ohne Merkdatei räumt der Abgleich dort nicht auf (Hinweis im Protokoll)
        }
    }

    /// <summary>Aufgabe aus der Merkdatei (null: keine Merkdatei, ältere Merkdatei ohne Aufgabe oder nicht lesbar).</summary>
    internal static Guid? MarkerJob(string versionRoot)
    {
        try
        {
            string p = SyncPaths.Long(SyncPaths.Combine(versionRoot, MarkerName));
            if (!File.Exists(p)) return null;
            foreach (var line in File.ReadLines(p))
                if (line.StartsWith(MarkerJobPrefix, StringComparison.Ordinal) && Guid.TryParse(line.AsSpan(MarkerJobPrefix.Length).Trim(), out var id))
                    return id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    /// <summary>Gehört der Versionsordner sicher dem Abgleich? Standardname oder Merkdatei.</summary>
    private static bool Owned(string versionRoot) =>
        SyncPaths.NameOf(SyncPaths.Plain(versionRoot).TrimEnd('\\')).Equals(SyncPaths.VersionFolderName, StringComparison.OrdinalIgnoreCase)
        || File.Exists(SyncPaths.Long(SyncPaths.Combine(versionRoot, MarkerName)));

    // Versionsordner führt über eine Verknüpfung: zählt wie ein Fehler, damit der Lauf eine Warnung zeigt
    private static readonly VersionCleanupResult Refused = new(0, 0, 0, 1);

    /// <summary>
    /// Alte Versionen entfernen: älter als keepDays (0 = nie) und mehr als keepCount je Datei (0 = ohne Grenze; die neuesten
    /// bleiben). Fremde Dateien im Versionsordner bleiben unangetastet; leere Unterordner werden entfernt.
    /// Aufgeräumt wird nur ein eigener Versionsordner (Standardname oder Merkdatei <see cref="MarkerName"/>). Ein frei gewählter
    /// Ordner ohne Merkdatei bleibt unangetastet (mit Hinweis im Protokoll), auch wenn darin nur Namen wie Versionen liegen.
    /// jobId: Nennt die Merkdatei eine andere Aufgabe (frei gewählter Ordner, den sich Aufgaben teilen), räumt diese Aufgabe dort
    /// nicht auf; eine ältere Merkdatei ohne Aufgabe übernimmt die erste Aufgabe, die dort aufräumt. Unterordner mit eigener
    /// Merkdatei (Versionsordner eines anderen Paares bzw. einer anderen Aufgabe) bleiben unangetastet.
    /// sideRoot: Ordner der Seite; liegt der Versionsordner darin, muss er wirklich dort liegen (keine Verknüpfung auf dem Weg).
    /// </summary>
    public static VersionCleanupResult Cleanup(string versionRoot, int keepDays, int keepCount, DateTime nowLocal, IRunLog? log = null, CancellationToken ct = default,
        Guid? jobId = null, string? sideRoot = null)
    {
        if ((keepDays <= 0 && keepCount <= 0) || !Directory.Exists(SyncPaths.Long(versionRoot))) return default;
        bool hasMarker = File.Exists(SyncPaths.Long(SyncPaths.Combine(versionRoot, MarkerName)));
        Guid? markerJob = hasMarker ? MarkerJob(versionRoot) : null;
        if (jobId != null && markerJob != null && markerJob != jobId)
        {
            log.Info(L.T($"Der Versionsordner gehört einer anderen Aufgabe – diese Aufgabe räumt dort nicht auf: {SyncPaths.Plain(versionRoot)}",
                         $"The version folder belongs to another job – this job does not clean it up: {SyncPaths.Plain(versionRoot)}"));
            return default;
        }
        // Nie einen Ordner ohne Merkdatei übernehmen: Namen wie „Screenshot 2024-05-10 143012.png“ (Snipping Tool) sehen aus
        // wie Versionen, das Aufräumen löschte sonst die Bilder des Benutzers
        if (!Owned(versionRoot))
        {
            log.Warn(L.T($"Der Versionsordner {SyncPaths.Plain(versionRoot)} wird nicht aufgeräumt, weil Gimbo Backup ihn nicht selbst angelegt hat. Einen neuen, leeren Ordner als Versionsordner wählen, damit alte Versionen gelöscht werden.",
                         $"The version folder {SyncPaths.Plain(versionRoot)} is not cleaned up because Gimbo Backup did not create it. Choose a new, empty folder as the version folder so old versions get deleted."));
            return default; // auch ein eben gewählter, noch leerer Ordner: keine Warnung im Ergebnis
        }
        // shortcut: ohne ermittelbaren wirklichen Ort (manche Netz-Dateisysteme) wird ungeprüft gelöscht, prüfen, falls dort Links möglich werden
        string? finalRoot = RedirectionGuard.FinalDirectory(SyncPaths.Long(versionRoot));
        // ist die Seite prüfbar, muss es auch der Versionsordner darin sein (sonst ließe sich die Prüfung durch einen unlesbaren Link umgehen)
        if (sideRoot != null && SyncPaths.TryGetRelative(sideRoot, versionRoot, out string relInSide)
            && RedirectionGuard.FinalDirectory(SyncPaths.Long(sideRoot)) is { } finalSide
            && !string.Equals(SyncPaths.Combine(finalSide.TrimEnd('\\'), relInSide).TrimEnd('\\'), finalRoot?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            log.Warn(L.T($"Der Versionsordner {SyncPaths.Plain(versionRoot)} führt über eine Verknüpfung und wird nicht aufgeräumt.",
                         $"The version folder {SyncPaths.Plain(versionRoot)} leads through a link and is not cleaned up."));
            return Refused;
        }
        if (hasMarker && markerJob == null && jobId != null)
        {
            // ältere Merkdatei ohne Aufgabe: diese Aufgabe übernimmt den Ordner; festgehalten, damit er nicht gegen einen Link getauscht wird
            using var pin = RedirectionGuard.Pin(SyncPaths.Long(versionRoot), finalRoot, holdDir: true, out _);
            if (pin != null) WriteMarker(versionRoot, jobId, replace: true);
        }
        var groups = new Dictionary<string, List<(string Path, DateTime Stamp, int Counter, long Size)>>(StringComparer.OrdinalIgnoreCase);
        var dirs = new List<string>();
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0, BufferSize = 64 * 1024 };
        var files = new FileSystemEnumerable<(string Path, string Name, bool Dir, long Size, bool Link)>(SyncPaths.Long(versionRoot),
            (ref FileSystemEntry e) => (e.ToFullPath(), e.FileName.ToString(), e.IsDirectory, e.Length, IsLink(ref e)), opts)
        {
            // nicht in Verknüpfungen und nicht in Versionsordner mit eigener Merkdatei (gehören einem anderen Paar/einer anderen Aufgabe)
            ShouldRecursePredicate = (ref FileSystemEntry e) => !IsLink(ref e) && !HasOwnMarker(e.ToFullPath()),
        };
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            if (f.Dir)
            {
                if (!f.Link && !HasOwnMarker(f.Path)) dirs.Add(f.Path);
                continue;
            }
            if (f.Link || !TryParse(f.Name, out string original, out var stamp, out int counter)) continue;
            string key = Path.Combine(Path.GetDirectoryName(f.Path) ?? "", original);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new();
            list.Add((f.Path, stamp, counter, f.Size));
        }

        var limit = keepDays > 0 ? nowLocal.AddDays(-keepDays) : DateTime.MinValue;
        var old = new List<(string Path, long Size)>();
        foreach (var list in groups.Values)
        {
            list.Sort((a, b) => a.Stamp != b.Stamp ? b.Stamp.CompareTo(a.Stamp) : b.Counter.CompareTo(a.Counter));
            for (int i = 0; i < list.Count; i++)
                if ((keepCount > 0 && i >= keepCount) || (keepDays > 0 && list[i].Stamp < limit)) old.Add((list[i].Path, list[i].Size));
        }
        var r = Remove(versionRoot, finalRoot, old, dirs, log);
        if (r.FilesRemoved > 0)
            log.Info(L.T($"{r.FilesRemoved} alte Versionen entfernt ({Fmt.Bytes(r.BytesRemoved)}).", $"Removed {r.FilesRemoved} old versions ({Fmt.Bytes(r.BytesRemoved)})."));
        return r;
    }

    /// <summary>
    /// Gefundene alte Versionen und danach leere Unterordner (nie den Versionsordner selbst) entfernen. Vor jedem Löschen den
    /// Elternordner festhalten und prüfen, dass er wirklich unter finalRoot liegt: ein seit dem Einlesen gegen eine Verknüpfung
    /// getauschter Unterordner führte sonst mit vollen Rechten zu Dateien und leeren Ordnern woanders.
    /// </summary>
    internal static VersionCleanupResult Remove(string versionRoot, string? finalRoot, List<(string Path, long Size)> files, List<string> dirs, IRunLog? log)
    {
        int removed = 0, errors = 0, foldersRemoved = 0;
        long bytes = 0;
        string? pinnedDir = null;
        Microsoft.Win32.SafeHandles.SafeFileHandle? pin = null;
        try
        {
            foreach (var (path, size) in files)
            {
                // meist viele Versionen im selben Ordner: den Griff behalten, solange es derselbe ist
                string dir = Path.GetDirectoryName(path) ?? "";
                if (!string.Equals(dir, pinnedDir, StringComparison.OrdinalIgnoreCase))
                {
                    pin?.Dispose();
                    pin = PinDir(dir);
                    pinnedDir = dir;
                }
                if (pin != null && DeleteFile(path))
                {
                    removed++;
                    bytes += size;
                }
                else
                {
                    errors++;
                    log.Warn(L.T($"Alte Version ließ sich nicht entfernen: {SyncPaths.Plain(path)}", $"Could not remove old version: {SyncPaths.Plain(path)}"));
                }
            }
        }
        finally
        {
            pin?.Dispose(); // vor dem Entfernen der Ordner: ein offener Griff hielte den Ordner fest
        }

        // leere Ordner von unten nach oben entfernen
        dirs.Sort((a, b) => b.Length.CompareTo(a.Length));
        foreach (var d in dirs)
        {
            using var parent = PinDir(Path.GetDirectoryName(d) ?? "");
            if (parent != null && SyncNative.RemoveDirectory(SyncPaths.Long(d))) foldersRemoved++;
        }
        return new VersionCleanupResult(removed, bytes, foldersRemoved, errors);

        Microsoft.Win32.SafeHandles.SafeFileHandle? PinDir(string dir) =>
            RedirectionGuard.Pin(SyncPaths.Long(dir), finalRoot == null ? null
                : SyncPaths.TryGetRelative(versionRoot, dir, out string rel) ? SyncPaths.Combine(finalRoot.TrimEnd('\\'), rel) : "", holdDir: true, out _);
    }

    // nur echte Links (Kennung unlesbar: wie ein Link): OneDrive-Platzhalter und deduplizierte Dateien tragen auch ein Reparse-Attribut
    private static bool IsLink(ref FileSystemEntry e) =>
        (e.Attributes & FileAttributes.ReparsePoint) != 0 && SyncScanner.ReparseTag(e.ToFullPath()) is var tag && (tag == 0 || SyncScanner.IsLinkLike(tag));

    private static bool HasOwnMarker(string dir) => File.Exists(Path.Combine(dir, MarkerName));

    internal static bool DeleteFile(string path)
    {
        string lp = SyncPaths.Long(path);
        if (SyncNative.DeleteFile(lp)) return true;
        if (SyncNative.TryStat(lp, out var d, out _) && (d.Attributes & (uint)FileAttributes.ReadOnly) != 0)
        {
            SyncNative.SetFileAttributes(lp, d.Attributes & ~(uint)FileAttributes.ReadOnly);
            return SyncNative.DeleteFile(lp);
        }
        return false;
    }
}

using System.Text.RegularExpressions;

namespace GimboBackup.Core.Automation;

/// <summary>Art eines gespeicherten Berichts (steht als &lt;meta name="gimbo-report"&gt; in der HTML-Datei).</summary>
public enum ReportKind
{
    Sync,
    Image,
    Unknown,
}

/// <summary>Ein gespeicherter Bericht im Berichtsordner. Outcome: success, warning, failed, cancelled, skipped (leer = unbekannt).</summary>
public sealed record ReportFile(string Path, ReportKind Kind, string Subject, DateTime Created, long Size, string Outcome = "", string Summary = "")
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Liest den Berichtsordner: Art, Aufgabe, Ergebnis und Kurzfassung aus den Meta-Angaben am Anfang der Datei, neueste zuerst.</summary>
public static partial class ReportFiles
{
    public const string MetaKind = "gimbo-report";
    public const string MetaSubject = "gimbo-subject";
    public const string MetaOutcome = "gimbo-outcome";
    public const string MetaSummary = "gimbo-summary";

    public static string KindValue(ReportKind k) => k switch
    {
        ReportKind.Sync => "sync",
        ReportKind.Image => "image",
        _ => "unknown",
    };

    /// <summary>Meta-Zeilen für den Kopf eines Berichts.</summary>
    public static string MetaTags(ReportKind kind, string subject, string outcome, string summary) =>
        $"<meta name=\"{MetaKind}\" content=\"{KindValue(kind)}\"><meta name=\"{MetaSubject}\" content=\"{Enc(subject)}\">" +
        $"<meta name=\"{MetaOutcome}\" content=\"{Enc(outcome)}\"><meta name=\"{MetaSummary}\" content=\"{Enc(summary)}\">";

    private static string Enc(string s) => System.Net.WebUtility.HtmlEncode(s);

    /// <summary>Angaben aus dem Anfang einer HTML-Datei; fremde Dateien ergeben <see cref="ReportKind.Unknown"/>.</summary>
    public static (ReportKind Kind, string Subject, string Outcome, string Summary) ParseHead(string head)
    {
        var kind = ReportKind.Unknown;
        string subject = "", outcome = "", summary = "";
        foreach (Match m in MetaRx().Matches(head))
        {
            string name = m.Groups["n"].Value.ToLowerInvariant(), value = System.Net.WebUtility.HtmlDecode(m.Groups["v"].Value);
            switch (name)
            {
                case MetaKind:
                    kind = value switch { "sync" => ReportKind.Sync, "image" => ReportKind.Image, _ => ReportKind.Unknown };
                    break;
                case MetaSubject: subject = value; break;
                case MetaOutcome: outcome = value; break;
                case MetaSummary: summary = value; break;
            }
        }
        return (kind, subject, outcome, summary);
    }

    /// <summary>Alle Berichte im Ordner (nur *.html), neueste zuerst; der Ordner darf fehlen.</summary>
    public static List<ReportFile> List(string folder)
    {
        var list = new List<ReportFile>();
        IEnumerable<string> files;
        try
        {
            if (!Directory.Exists(folder)) return list;
            files = Directory.GetFiles(folder, "*.html");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return list; // Ordner gerade nicht erreichbar (Netzlaufwerk, Rechte)
        }
        foreach (var file in files)
            if (Read(file) is { } report) list.Add(report);
        return list.OrderByDescending(r => r.Created).ToList();
    }

    /// <summary>Angaben eines einzelnen Berichts (aus den Meta-Angaben im Kopf); null, wenn er nicht lesbar ist.</summary>
    public static ReportFile? Read(string file)
    {
        try
        {
            var fi = new FileInfo(file);
            string head;
            using (var r = new StreamReader(file))
            {
                var buf = new char[4096];
                int n = r.ReadBlock(buf, 0, buf.Length);
                head = new string(buf, 0, n);
            }
            var (kind, subject, outcome, summary) = ParseHead(head);
            if (subject.Length == 0) subject = System.IO.Path.GetFileNameWithoutExtension(file);
            return new ReportFile(file, kind, subject, fi.LastWriteTime, fi.Length, outcome, summary);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Eigene Berichte (mit Meta-Angabe) älter als <paramref name="days"/> Tage löschen; fremde Dateien bleiben. -1: der wirkliche
    /// Ort des Ordners ließ sich nicht bestimmen (manche NAS), es wird nichts gelöscht.
    /// </summary>
    public static int Prune(string folder, int days, DateTime now)
    {
        if (days <= 0 || !Directory.Exists(folder)) return 0;
        // wirklicher Ort vor dem Lesen: tauscht jemand den Ordner danach gegen eine Verknüpfung, liegen die Dateien woanders und bleiben
        if (Util.RedirectionGuard.FinalDirectory(folder) is not { } real) return -1;
        int n = 0;
        foreach (var r in List(folder))
            if (r.Kind != ReportKind.Unknown && r.Created < now.AddDays(-days) && DeleteInside(real, r.Path)) n++;
        return n;
    }

    /// <summary>
    /// Löscht die Datei nur, wenn sie wirklich direkt in <paramref name="finalDir"/> liegt: geprüft und gelöscht über denselben
    /// Griff, der einer Verknüpfung am Ende nicht folgt (dann verschwindet nur sie).
    /// </summary>
    internal static unsafe bool DeleteInside(string finalDir, string file)
    {
        const uint delete = 0x10000, readAttributes = 0x80;
        const int fileDispositionInfo = 4;
        using var h = Sync.SyncNative.CreateFile(file, delete | readAttributes, Sync.SyncNative.FILE_SHARE_ALL, 0, Sync.SyncNative.OPEN_EXISTING,
                                                 Sync.SyncNative.FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid || !Util.RedirectionGuard.DirectlyIn(h, finalDir)) return false;
        byte yes = 1;
        return Sync.SyncNative.SetFileInformationByHandle(h, fileDispositionInfo, &yes, 1);
    }

    /// <summary>
    /// Ist das eine .html-Datei direkt im Berichtsordner (nach Auflösen von „..“)? Für Pfade von außen wie aus einer
    /// Benachrichtigung: jedes Programm kann eine unter unserer App-Kennung zeigen, geöffnet wird aber mit Adminrechten.
    /// </summary>
    public static bool IsInFolder(string folder, string path)
    {
        try
        {
            string full = System.IO.Path.GetFullPath(path);
            return System.IO.Path.GetExtension(full).Equals(".html", StringComparison.OrdinalIgnoreCase)
                && string.Equals(System.IO.Path.GetDirectoryName(full)?.TrimEnd('\\'), System.IO.Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Dateiname ohne verbotene Zeichen.</summary>
    public static string SafeName(string name)
    {
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        return Regex.Replace(name, @"\s+", " ").Trim();
    }

    [GeneratedRegex("<meta\\s+name=\"(?<n>gimbo-[a-z]+)\"\\s+content=\"(?<v>[^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex MetaRx();
}

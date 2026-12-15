using System.Net;
using System.Text;
using System.Windows;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App;

/// <summary>
/// Bericht nach einem Lauf als eigenständige HTML-Datei (Bild eingebettet, hell und dunkel): was neu kopiert, ersetzt,
/// verschoben, umbenannt und gelöscht wurde (und wohin die alte Fassung kam), was übersprungen wurde oder scheiterte;
/// beim Abbild Laufwerke, Größen, neu gespeicherte Daten, Prüfung und Sicherungsstand.
/// </summary>
public static class ReportWriter
{
    /// <summary>Höchstens so viele Zeilen je Gruppe; der Rest steht im Protokoll.</summary>
    public const int MaxRowsPerGroup = 5000;

    /// <summary>Gruppen mit mehr Zeilen beginnen zugeklappt.</summary>
    private const int OpenUpTo = 200;

    /// <summary>Neben Einstellungen, Verlauf und Protokollen (%APPDATA%\GimboBackup), nicht mehr in „Dokumente“ (bis 1.1.6).</summary>
    public static string DefaultFolder => Path.Combine(AppSettings.Folder, "reports");

    /// <summary>Früherer Standardordner unter „Dokumente“; je nach Sprache „Berichte“ oder „Reports“.</summary>
    public static string OldDocumentsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Gimbo Backup");

    /// <summary>
    /// Berichte aus dem früheren Standardordner in den neuen holen und die leeren alten Ordner entfernen.
    /// Was schon da ist oder sich nicht verschieben lässt, bleibt liegen; gibt die Zahl der verschobenen Berichte zurück.
    /// </summary>
    public static int MoveOldReports(string oldRoot, string target)
    {
        int moved = 0;
        foreach (var old in new[] { Path.Combine(oldRoot, "Berichte"), Path.Combine(oldRoot, "Reports") })
        {
            if (!Directory.Exists(old)) continue;
            Directory.CreateDirectory(target);
            foreach (var f in Directory.GetFiles(old, "*.html"))
            {
                string to = Path.Combine(target, Path.GetFileName(f));
                if (File.Exists(to)) continue;
                try { File.Move(f, to); moved++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (!Directory.EnumerateFileSystemEntries(old).Any()) Directory.Delete(old);
        }
        if (Directory.Exists(oldRoot) && !Directory.EnumerateFileSystemEntries(oldRoot).Any()) Directory.Delete(oldRoot);
        return moved;
    }

    /// <summary>Bericht eines Laufs finden: am gespeicherten Ort oder, nach dem Umzug aus „Dokumente“, im Standardordner.</summary>
    public static string? Locate(string? path)
    {
        if (string.IsNullOrEmpty(path) || File.Exists(path)) return path;
        string moved = Path.Combine(DefaultFolder, Path.GetFileName(path));
        return File.Exists(moved) ? moved : null;
    }

    /// <summary>Nur für Screenshots: Berichte woanders ablegen, ohne die Anzeige des Ordners zu ändern.</summary>
    public static string? FolderOverride { get; set; }

    /// <summary>Berichtsordner laut Einstellung (leer = Standard unter %APPDATA%).</summary>
    public static string FolderFor(AppSettings s) => FolderOverride ?? ConfiguredFolder(s);

    public static string ConfiguredFolder(AppSettings s) => string.IsNullOrWhiteSpace(s.ReportFolder) ? DefaultFolder : s.ReportFolder!;

    /// <summary>Ordner zum Anzeigen: unter %APPDATA% oder „Dokumente“ ohne den Benutzerpfad davor.</summary>
    public static string Friendly(string folder)
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).TrimEnd('\\');
        if (roaming.Length > 0 && folder.StartsWith(roaming + "\\", StringComparison.OrdinalIgnoreCase))
            return "%APPDATA%" + folder[roaming.Length..];
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).TrimEnd('\\');
        if (docs.Length > 0 && folder.StartsWith(docs + "\\", StringComparison.OrdinalIgnoreCase))
            return L.T("Dokumente", "Documents") + folder[docs.Length..];
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
        if (home.Length > 0 && folder.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase))
            return "%USERPROFILE%" + folder[home.Length..];
        return folder;
    }

    /// <summary>Wert für die Meta-Angabe „gimbo-outcome“.</summary>
    public static string OutcomeValue(RunOutcome o) => o switch
    {
        RunOutcome.Success => "success",
        RunOutcome.Warning => "warning",
        RunOutcome.Failed => "failed",
        RunOutcome.Cancelled => "cancelled",
        _ => "skipped",
    };

    /// <summary>Bericht speichern; liefert den Dateipfad.</summary>
    public static string Write(BackupJob job, RunRecord run, RunJournal journal, AppSettings settings, string? folder = null)
    {
        string name = $"{job.Name} {run.Start:yyyy-MM-dd HHmmss}";
        return Save(folder ?? FolderFor(settings), name, Html(job, run, journal, settings.Theme));
    }

    private static string Save(string folder, string name, string html)
    {
        Directory.CreateDirectory(folder);
        string stem = Path.Combine(folder, ReportFiles.SafeName(name));
        // zwei Berichte in derselben Sekunde: nicht überschreiben, sondern durchnummerieren
        for (int n = 1; ; n++)
        {
            string file = n == 1 ? stem + ".html" : $"{stem} ({n}).html";
            try
            {
                using var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                using var w = new StreamWriter(fs, new UTF8Encoding(false));
                w.Write(html);
                return file;
            }
            catch (IOException) when (File.Exists(file) && n < 100)
            {
                // belegt: nächste Nummer
            }
        }
    }

    // ================= Aufbau =================

    /// <param name="theme">Design der App: der Bericht startet damit, im Bericht selbst lässt es sich umschalten (Auto · Hell · Dunkel).</param>
    public static string Html(BackupJob job, RunRecord run, RunJournal journal, ThemeChoice theme = ThemeChoice.System)
    {
        var sb = new StringBuilder(64 * 1024);
        bool image = job.Kind == JobKind.Image;
        var row = new HistoryRow(run);
        string kindText = image ? L.T("Abbild-Bericht", "Image report") : L.T("Abgleich-Bericht", "Sync report");
        string sub = L.T($"Lauf vom {Time(run.Start)} · {JobViewModel.KindOf(job)} · ausgelöst: {row.TriggerText}",
                         $"Run of {Time(run.Start)} · {JobViewModel.KindOf(job)} · trigger: {row.TriggerText}");
        Head(sb, image ? ReportKind.Image : ReportKind.Sync, job.Name, OutcomeValue(run.Outcome), run.Summary, kindText, job.Name, sub, theme);

        // Ergebnis
        string cls = Cls(run.Outcome);
        sb.Append($"<div class=\"card result {cls}\"><div class=\"status\"><span class=\"dot\"></span><b>{E(row.Outcome)}</b><span class=\"sum\">{E(run.Summary)}</span></div>");
        sb.Append("<div class=\"grid\">");
        if (image) ImageKpis(sb, run, journal.Image);
        else SyncKpis(sb, run, journal);
        sb.Append("</div></div>");

        if (image) ImageBody(sb, journal.Image);
        else SyncBody(sb, journal);

        if (run.Problems.Count > 0)
        {
            sb.Append($"<div class=\"card\"><h2>{E(L.T("Hinweise und Fehler", "Notes and errors"))}</h2><ul class=\"problems\">");
            foreach (var p in run.Problems) sb.Append($"<li>{E(p)}</li>");
            sb.Append("</ul></div>");
        }
        Foot(sb, run.LogFile);
        return sb.ToString();
    }

    private static void SyncKpis(StringBuilder sb, RunRecord run, RunJournal j)
    {
        long moved = j.Count(JournalKind.Moved) + j.Count(JournalKind.Renamed);
        Kpi(sb, L.T("Neu", "New"), N(j.Count(JournalKind.Copied)), Fmt.Bytes(j.Bytes(JournalKind.Copied)), "new");
        Kpi(sb, L.T("Ersetzt", "Replaced"), N(j.Count(JournalKind.Updated) + j.Count(JournalKind.Conflict)), Fmt.Bytes(j.Bytes(JournalKind.Updated) + j.Bytes(JournalKind.Conflict)), "upd");
        Kpi(sb, L.T("Verschoben/umbenannt", "Moved/renamed"), N(moved), L.T("statt neu kopiert", "instead of copied"), "mov");
        Kpi(sb, L.T("Gelöscht", "Deleted"), N(j.Count(JournalKind.Deleted)), DeletedHint(j), "del");
        Kpi(sb, L.T("Übersprungen", "Skipped"), N(j.Count(JournalKind.Skipped)), "", j.Count(JournalKind.Skipped) > 0 ? "warn" : "");
        Kpi(sb, L.T("Fehler", "Errors"), N(j.Count(JournalKind.Failed)), "", j.Count(JournalKind.Failed) > 0 ? "err" : "");
        if (j.Count(JournalKind.Excepted) > 0)
            Kpi(sb, L.T("Ausnahmen", "Exceptions"), N(j.Count(JournalKind.Excepted)), L.T("nicht als Fehler gewertet", "not counted as errors"));
        Kpi(sb, L.T("Übertragen", "Transferred"), Fmt.Bytes(run.BytesWritten), N(run.Files) + " " + L.T("Dateien", "files"));
        Kpi(sb, L.T("Dauer", "Duration"), Fmt.Duration(run.Duration), "");
    }

    private static string DeletedHint(RunJournal j)
    {
        var e = j.Entries.Where(x => x.Kind == JournalKind.Deleted).ToList();
        if (e.Count == 0) return "";
        var parts = new List<string>();
        int bin = e.Count(x => x.Old == OldVersion.RecycleBin), ver = e.Count(x => x.Old == OldVersion.Versions), perm = e.Count(x => x.Old == OldVersion.Permanent);
        if (bin > 0) parts.Add(L.T($"{N(bin)} Papierkorb", $"{N(bin)} recycle bin"));
        if (ver > 0) parts.Add(L.T($"{N(ver)} Versionen", $"{N(ver)} versions"));
        if (perm > 0) parts.Add(L.T($"{N(perm)} endgültig", $"{N(perm)} permanent"));
        return string.Join(" · ", parts);
    }

    private static void SyncBody(StringBuilder sb, RunJournal j)
    {
        var pairs = j.Pairs;
        bool multi = pairs.Count > 1;
        bool twoWay = pairs.Any(p => p.TwoWay);
        if (pairs.Count > 0)
        {
            sb.Append($"<div class=\"card\"><h2>{E(pairs.Count == 1 ? L.T("Ordner", "Folders") : L.T("Ordnerpaare", "Folder pairs"))}</h2><table>");
            sb.Append($"<tr>{(multi ? "<th>#</th>" : "")}<th>{E(twoWay ? L.T("Links", "Left") : L.T("Quelle", "Source"))}</th><th></th><th>{E(twoWay ? L.T("Rechts", "Right") : L.T("Ziel", "Target"))}</th></tr>");
            foreach (var p in pairs)
                sb.Append($"<tr>{(multi ? $"<td>{p.Index + 1}</td>" : "")}<td class=\"path\">{E(p.Left)}</td><td class=\"arrow\">{(p.TwoWay ? "⇄" : "→")}</td><td class=\"path\">{E(p.Right)}</td></tr>");
            sb.Append("</table></div>");
        }

        if (!j.HasChanges)
        {
            sb.Append($"<div class=\"card\"><p class=\"ok\">{E(L.T("Alles war schon aktuell – nichts geändert.", "Everything was already up to date – nothing changed."))}</p></div>");
            return;
        }
        if (j.Truncated)
            sb.Append($"<div class=\"card\"><p class=\"warn\">{E(L.T($"Sehr viele Änderungen: Der Bericht listet die ersten {N(j.MaxEntries)} einzeln, vollständig stehen alle im Protokoll.", $"Very many changes: the report lists the first {N(j.MaxEntries)} individually; the log has all of them."))}</p></div>");

        var all = j.Entries;
        string Where(JournalEntry e) => (multi ? $"<span class=\"pair\">{e.Pair + 1}</span>" : "") + (twoWay ? $"<span class=\"dir\">{(e.ToLeft ? "←" : "→")}</span>" : "");
        string whereHead = multi || twoWay ? "<th></th>" : "";

        Group(sb, all, j, JournalKind.Copied, "new", L.T("Neu kopiert", "Copied (new)"),
            $"{whereHead}<th>{E(L.T("Datei", "File"))}</th><th class=\"r\">{E(L.T("Größe", "Size"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}</td><td class=\"r\">{E(Fmt.Bytes(e.Bytes))}</td>");
        Group(sb, all, j, JournalKind.Updated, "upd", L.T("Ersetzt (neuere Fassung)", "Replaced (newer version)"),
            $"{whereHead}<th>{E(L.T("Datei", "File"))}</th><th class=\"r\">{E(L.T("Größe", "Size"))}</th><th>{E(L.T("Alte Fassung", "Old version"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}{NoteDiv(e)}</td><td class=\"r\">{E(Fmt.Bytes(e.Bytes))}</td><td>{OldCell(e)}</td>");
        Group(sb, all, j, JournalKind.Moved, "mov", L.T("Verschoben", "Moved"),
            $"{whereHead}<th>{E(L.T("Vorher", "From"))}</th><th></th><th>{E(L.T("Jetzt", "To"))}</th><th class=\"r\">{E(L.T("Größe", "Size"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Other)}</td><td class=\"arrow\">→</td><td class=\"path\">{E(e.Path)}{NoteDiv(e)}</td><td class=\"r\">{E(Fmt.Bytes(e.Bytes))}</td>");
        Group(sb, all, j, JournalKind.Renamed, "mov", L.T("Schreibweise angeglichen", "Letter case adjusted"),
            $"{whereHead}<th>{E(L.T("Vorher", "Before"))}</th><th></th><th>{E(L.T("Jetzt", "Now"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Other)}</td><td class=\"arrow\">→</td><td class=\"path\">{E(e.Path)}</td>");
        Group(sb, all, j, JournalKind.Deleted, "del", L.T("Gelöscht", "Deleted"),
            $"{whereHead}<th>{E(L.T("Datei", "File"))}</th><th class=\"r\">{E(L.T("Größe", "Size"))}</th><th>{E(L.T("Wohin", "Where to"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}{NoteDiv(e)}</td><td class=\"r\">{E(Fmt.Bytes(e.Bytes))}</td><td>{OldCell(e)}</td>");
        Group(sb, all, j, JournalKind.FolderRemoved, "del", L.T("Leere Ordner entfernt", "Empty folders removed"),
            $"{whereHead}<th>{E(L.T("Ordner", "Folder"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}</td>");
        Group(sb, all, j, JournalKind.Conflict, "upd", L.T("Konflikte (beide Fassungen behalten)", "Conflicts (both versions kept)"),
            $"{whereHead}<th>{E(L.T("Datei", "File"))}</th><th>{E(L.T("Zweite Fassung", "Second version"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}</td><td class=\"path\">{E(e.Other)}</td>");
        Group(sb, all, j, JournalKind.Skipped, "warn", L.T("Übersprungen", "Skipped"),
            $"{whereHead}<th>{E(L.T("Datei", "File"))}</th><th>{E(L.T("Grund", "Reason"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}</td><td>{E(e.Note)}</td>");
        Group(sb, all, j, JournalKind.Failed, "err", L.T("Fehler", "Errors"),
            $"{whereHead}<th>{E(L.T("Datei", "File"))}</th><th>{E(L.T("Meldung", "Message"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}</td><td class=\"err\">{E(e.Note)}</td>");
        Group(sb, all, j, JournalKind.Excepted, "exc", L.T("Ausnahmen (nicht als Fehler gewertet)", "Exceptions (not counted as errors)"),
            $"{whereHead}<th>{E(L.T("Datei oder Ordner", "File or folder"))}</th><th>{E(L.T("Was war", "What happened"))}</th>",
            e => $"{Td(Where(e), multi || twoWay)}<td class=\"path\">{E(e.Path)}</td><td>{E(e.Note)}</td>");
    }

    private static string Td(string inner, bool show) => show ? $"<td class=\"where\">{inner}</td>" : "";

    private static string NoteDiv(JournalEntry e) => string.IsNullOrEmpty(e.Note) ? "" : $"<div class=\"note\">{E(e.Note)}</div>";

    private static string OldCell(JournalEntry e) => e.Old switch
    {
        OldVersion.RecycleBin => $"<span class=\"tag bin\">{E(L.T("Papierkorb", "Recycle bin"))}</span>",
        OldVersion.Versions => $"<span class=\"tag ver\">{E(L.T("Versionsordner", "Version folder"))}</span>" + (e.Other is { Length: > 0 } v ? $"<div class=\"note path\">{E(v)}</div>" : ""),
        OldVersion.Permanent => $"<span class=\"tag perm\">{E(L.T("endgültig gelöscht", "deleted permanently"))}</span>",
        _ => "",
    };

    private static void Group(StringBuilder sb, IReadOnlyList<JournalEntry> all, RunJournal j, JournalKind kind, string cls, string title, string head, Func<JournalEntry, string> row)
    {
        long count = j.Count(kind);
        if (count == 0) return;
        var list = all.Where(e => e.Kind == kind).Take(MaxRowsPerGroup).ToList();
        string open = list.Count <= OpenUpTo ? " open" : "";
        sb.Append($"<details class=\"card sec {cls}\"{open}><summary><span class=\"badge\">{N(count)}</span>{E(title)}</summary><table><tr>{head}</tr>");
        foreach (var e in list) sb.Append("<tr>").Append(row(e)).Append("</tr>");
        sb.Append("</table>");
        if (count > list.Count)
            sb.Append($"<p class=\"more\">{E(L.T($"… und {N(count - list.Count)} weitere (vollständig im Protokoll)", $"… and {N(count - list.Count)} more (all of them in the log)"))}</p>");
        sb.Append("</details>");
    }

    private static void ImageKpis(StringBuilder sb, RunRecord run, ImageJournal? im)
    {
        Kpi(sb, L.T("Gesichert", "Backed up"), Fmt.Bytes(im?.BytesRead ?? run.BytesTotal), L.T("belegte Daten gelesen", "used data read"), "new");
        Kpi(sb, L.T("Neu gespeichert", "Newly stored"), Fmt.Bytes(im?.StoredBytes ?? run.BytesWritten), L.T("Rest war schon gesichert", "rest was already stored"), "upd");
        if (im != null)
        {
            Kpi(sb, L.T("Partitionen", "Partitions"), N(im.Parts.Count), N(im.Parts.Select(p => p.Disk).Distinct().Count()) + " " + L.T("Datenträger", "disk(s)"));
            string verify = im.Verified switch
            {
                true => im.DeepVerify ? L.T("alles geprüft", "all verified") : L.T("geprüft", "verified"),
                false => L.T($"{N(im.VerifyProblems)} Probleme", $"{N(im.VerifyProblems)} problems"),
                _ => L.T("nicht geprüft", "not verified"),
            };
            Kpi(sb, L.T("Prüfung", "Verification"), verify, "", im.Verified switch { true => "ok", false => "err", _ => "" });
            if (im.UnreadableRanges > 0)
                Kpi(sb, L.T("Unlesbar", "Unreadable"), Fmt.Bytes(im.UnreadableBytes), N(im.UnreadableRanges) + " " + L.T("Stellen", "areas"), "warn");
        }
        Kpi(sb, L.T("Dauer", "Duration"), Fmt.Duration(run.Duration), "");
    }

    private static void ImageBody(StringBuilder sb, ImageJournal? im)
    {
        if (im == null) return;
        if (im.Parts.Count > 0)
        {
            sb.Append($"<div class=\"card\"><h2>{E(L.T("Gesicherte Laufwerke", "Backed-up drives"))}</h2><table><tr><th>{E(L.T("Datenträger", "Disk"))}</th><th>{E(L.T("Partition", "Partition"))}</th><th>{E(L.T("Laufwerk", "Drive"))}</th><th>{E(L.T("Dateisystem", "File system"))}</th><th>{E(L.T("Art", "Type"))}</th><th class=\"r\">{E(L.T("Größe", "Size"))}</th></tr>");
            foreach (var p in im.Parts)
                sb.Append($"<tr><td>{E(p.Disk)}</td><td>{E(p.Name)}</td><td>{E(p.Letter is { Length: > 0 } l ? l.TrimEnd('\\') : "–")}</td><td>{E(p.FileSystem ?? "–")}</td><td>{E(RoleText(p.Role))}</td><td class=\"r\">{E(Fmt.Bytes(p.Size))}</td></tr>");
            sb.Append("</table></div>");
        }
        sb.Append($"<div class=\"card\"><h2>{E(L.T("Sicherungsstand", "Backup"))}</h2><table>");
        Line(L.T("Kennung", "ID"), im.SnapshotId ?? "–");
        Line(L.T("Gespeichert in", "Stored in"), im.Target ?? "–");
        Line(L.T("Verschlüsselt", "Encrypted"), im.Encrypted ? L.T("ja", "yes") : L.T("nein", "no"));
        if (im.RetentionRemoved > 0 || im.BytesFreed > 0)
            Line(L.T("Aufbewahrung", "Retention"), L.T($"{N(im.RetentionRemoved)} ältere Stände entfernt", $"{N(im.RetentionRemoved)} older backups removed")
                                                   + (im.BytesFreed > 0 ? L.T($", {Fmt.Bytes(im.BytesFreed)} freigegeben", $", {Fmt.Bytes(im.BytesFreed)} freed") : ""));
        sb.Append("</table></div>");

        void Line(string label, string value) => sb.Append($"<tr><td class=\"label\">{E(label)}</td><td class=\"path\">{E(value)}</td></tr>");
    }

    private static string RoleText(string? role) => role switch
    {
        "Efi" or "EFI" => L.T("EFI-System", "EFI system"),
        "Msr" or "MSR" => L.T("Reserviert (MSR)", "Reserved (MSR)"),
        "Recovery" => L.T("Wiederherstellung", "Recovery"),
        "Windows" => "Windows",
        _ => L.T("Daten", "Data"),
    };

    // ================= Bausteine =================

    private static string N(long n) => Fmt.Number(n);

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Time(DateTime t) => t.ToString(L.German ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm", L.Culture);

    private static string Cls(RunOutcome o) => o switch
    {
        RunOutcome.Success or RunOutcome.Skipped => "ok",
        RunOutcome.Warning or RunOutcome.Cancelled => "warn",
        _ => "err",
    };

    private static void Kpi(StringBuilder sb, string label, string value, string hint = "", string cls = "") =>
        sb.Append($"<div class=\"kpi {cls}\"><div class=\"l\">{E(label)}</div><div class=\"v\">{E(value)}</div><div class=\"h\">{E(hint)}</div></div>");

    // dunkle Farben: bei Windows dunkel (wenn nicht Hell gewählt) oder wenn Dunkel gewählt
    private const string DarkVars = "color-scheme: dark; --bg:#202020; --card:#2b2b2b; --text:#f3f3f3; --muted:#b4b4b4; --line:#3a3a3a; --ok:#56d364; --warn:#e3b341; --err:#ff7b72; --accent:#6cb6ff; " +
                                    "--new:#4fd1c5; --upd:#b392f0; --mov:#e3b341; --del:#ff7b72; --on-color:#1b1b1b;";

    private static void Head(StringBuilder sb, ReportKind kind, string subject, string outcome, string summary, string kindText, string title, string sub, ThemeChoice theme)
    {
        string icon = IconBase64();
        string start = theme switch { ThemeChoice.Light => " data-theme=\"light\"", ThemeChoice.Dark => " data-theme=\"dark\"", _ => "" };
        sb.Append($$"""
            <!DOCTYPE html>
            <html lang="{{(L.German ? "de" : "en")}}"{{start}}><head><meta charset="utf-8">
            {{ReportFiles.MetaTags(kind, subject, outcome, summary)}}
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Gimbo Backup – {{E(kindText)}}: {{E(title)}}</title>
            <style>
            :root { color-scheme: light; --bg:#f3f3f3; --card:#fff; --text:#1b1b1b; --muted:#5f6368; --line:#e3e3e3; --ok:#116329; --warn:#7d4e00; --err:#b42318; --accent:#0b5cad;
                    --new:#0b7a75; --upd:#6f42c1; --mov:#9a6700; --del:#b42318; --on-color:#fff; }
            :root[data-theme=dark] { {{DarkVars}} }
            @media (prefers-color-scheme: dark) { :root:not([data-theme=light]) { {{DarkVars}} } }
            body { font-family: "Segoe UI Variable", "Segoe UI", sans-serif; background: var(--bg); color: var(--text); margin: 0; padding: 32px; }
            .wrap { max-width: 1100px; margin: 0 auto; }
            header { display: flex; align-items: center; gap: 16px; margin-bottom: 20px; }
            header img { width: 56px; height: 56px; }
            .themes { margin-left: auto; align-self: flex-start; display: flex; border: 1px solid var(--line); border-radius: 6px; overflow: hidden; background: var(--card); }
            .themes button { font: inherit; font-size: 12px; background: transparent; color: var(--muted); border: 0; padding: 5px 12px; cursor: pointer; }
            .themes button:hover { color: var(--text); }
            .themes button.on { background: var(--accent); color: var(--on-color); font-weight: 600; }
            .kind { color: var(--accent); font-size: 12px; font-weight: 600; letter-spacing: .04em; text-transform: uppercase; }
            h1 { font-size: 26px; margin: 2px 0; font-weight: 600; } h2 { font-size: 16px; margin: 0 0 12px; font-weight: 600; }
            .sub { color: var(--muted); font-size: 13px; }
            .card { background: var(--card); border: 1px solid var(--line); border-radius: 8px; padding: 16px 18px; margin-bottom: 14px; }
            .result { border-left: 5px solid var(--ok); } .result.warn { border-left-color: var(--warn); } .result.err { border-left-color: var(--err); }
            .status { display: flex; align-items: center; gap: 10px; margin-bottom: 14px; font-size: 15px; flex-wrap: wrap; }
            .status .dot { width: 10px; height: 10px; border-radius: 50%; background: var(--ok); } .result.warn .dot { background: var(--warn); } .result.err .dot { background: var(--err); }
            .status .sum { color: var(--muted); }
            .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 10px; }
            .kpi { border: 1px solid var(--line); border-top: 3px solid var(--line); border-radius: 6px; padding: 8px 10px; }
            .kpi .l { color: var(--muted); font-size: 12px; } .kpi .v { font-size: 20px; font-weight: 600; } .kpi .h { color: var(--muted); font-size: 11px; min-height: 14px; }
            .kpi.new { border-top-color: var(--new); } .kpi.new .v { color: var(--new); }
            .kpi.upd { border-top-color: var(--upd); } .kpi.upd .v { color: var(--upd); }
            .kpi.mov { border-top-color: var(--mov); } .kpi.mov .v { color: var(--mov); }
            .kpi.del { border-top-color: var(--del); } .kpi.del .v { color: var(--del); }
            .kpi.ok { border-top-color: var(--ok); } .kpi.ok .v { color: var(--ok); }
            .kpi.warn { border-top-color: var(--warn); } .kpi.warn .v { color: var(--warn); }
            .kpi.err { border-top-color: var(--err); } .kpi.err .v { color: var(--err); }
            details.sec { border-left: 5px solid var(--line); padding-top: 12px; }
            details.sec.new { border-left-color: var(--new); } details.sec.upd { border-left-color: var(--upd); } details.sec.mov { border-left-color: var(--mov); }
            details.sec.del { border-left-color: var(--del); } details.sec.warn { border-left-color: var(--warn); } details.sec.err { border-left-color: var(--err); }
            details.sec.exc { border-left-color: var(--muted); }
            summary { cursor: pointer; font-size: 16px; font-weight: 600; margin-bottom: 10px; list-style-position: outside; }
            .badge { display: inline-block; min-width: 22px; padding: 1px 8px; margin-right: 8px; border-radius: 10px; font-size: 12px; text-align: center; color: var(--on-color); background: var(--muted); }
            .new .badge { background: var(--new); } .upd .badge { background: var(--upd); } .mov .badge { background: var(--mov); } .del .badge { background: var(--del); }
            .warn .badge { background: var(--warn); } .err .badge { background: var(--err); }
            table { width: 100%; border-collapse: collapse; font-size: 13px; }
            th { text-align: left; color: var(--muted); font-weight: 600; border-bottom: 1px solid var(--line); padding: 6px 8px; }
            td { border-bottom: 1px solid var(--line); padding: 6px 8px; vertical-align: top; } td.r, th.r { text-align: right; white-space: nowrap; }
            td.path, div.path { word-break: break-all; } td.arrow { color: var(--muted); width: 1%; } td.label { color: var(--muted); width: 180px; }
            td.where { width: 1%; white-space: nowrap; color: var(--muted); }
            .pair { display: inline-block; border: 1px solid var(--line); border-radius: 4px; padding: 0 5px; margin-right: 4px; font-size: 11px; }
            .note { color: var(--muted); font-size: 12px; margin-top: 2px; }
            .tag { display: inline-block; border-radius: 4px; padding: 0 6px; font-size: 12px; font-weight: 600; border: 1px solid; }
            .tag.bin { color: var(--mov); } .tag.ver { color: var(--upd); } .tag.perm { color: var(--del); }
            .more { color: var(--muted); font-size: 12px; margin: 8px 0 0; }
            .problems { margin: 0; padding-left: 20px; font-size: 13px; } .problems li { margin: 3px 0; word-break: break-word; }
            .ok { color: var(--ok); font-weight: 600; } .warn { color: var(--warn); } .err { color: var(--err); }
            p.warn { font-weight: 600; margin: 0; } p.ok { margin: 0; }
            footer { color: var(--muted); font-size: 12px; margin-top: 18px; word-break: break-all; }
            @media print { body { padding: 0; background: #fff; } .card { border-color: #ccc; break-inside: avoid; } details { display: block; } .themes { display: none; } }
            </style>
            <script>
            // Design: zuletzt im Bericht gewählt, sonst wie in der App (Auto = wie Windows)
            (function () {
              var d = document.documentElement, key = 'gimbo-report-theme', t = d.getAttribute('data-theme') || 'auto';
              try { t = localStorage.getItem(key) || t; } catch (e) { }
              function set(v) {
                t = v;
                if (v === 'auto') d.removeAttribute('data-theme'); else d.setAttribute('data-theme', v);
                var b = document.querySelectorAll('.themes button');
                for (var i = 0; i < b.length; i++) b[i].className = b[i].getAttribute('data-v') === v ? 'on' : '';
              }
              window.gimboTheme = function (v) { set(v); try { localStorage.setItem(key, v); } catch (e) { } };
              set(t);
              document.addEventListener('DOMContentLoaded', function () { set(t); });
            })();
            </script></head><body><div class="wrap">
            <header>{{(icon.Length > 0 ? $"<img src=\"data:image/png;base64,{icon}\" alt=\"\">" : "")}}<div>
            <div class="kind">{{E(kindText)}}</div>
            <h1>{{E(title)}}</h1>
            <div class="sub">{{E(sub)}} · {{E(L.T("erstellt", "created"))}} {{Time(DateTime.Now)}}</div>
            </div><div class="themes" role="group" aria-label="{{E(L.T("Design", "Theme"))}}"><button type="button" data-v="auto" onclick="gimboTheme('auto')" title="{{E(L.T("Wie Windows", "Like Windows"))}}">Auto</button><button type="button" data-v="light" onclick="gimboTheme('light')">{{E(L.T("Hell", "Light"))}}</button><button type="button" data-v="dark" onclick="gimboTheme('dark')">{{E(L.T("Dunkel", "Dark"))}}</button></div></header>
            """);
    }

    private static void Foot(StringBuilder sb, string? log) =>
        sb.Append($"<footer>Gimbo Backup {E(MainViewModel.AppVersion)}{(string.IsNullOrEmpty(log) ? "" : " · " + E(L.T("Protokoll: ", "Log: ")) + E(log))}</footer></div></body></html>");

    private static string? _icon;

    internal static string IconBase64()
    {
        if (_icon != null) return _icon;
        try
        {
            // auf 112 px verkleinert (56 px angezeigt, scharf bis 200 %): das 256-px-Bild kostete jeden Bericht rund 40 KB
            using var src = Application.GetResourceStream(new Uri("pack://application:,,,/GimboBackup;component/Assets/icon-256.png"))!.Stream;
            var img = new System.Windows.Media.Imaging.BitmapImage();
            img.BeginInit();
            img.StreamSource = src;
            img.DecodePixelWidth = 112;
            img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            img.EndInit();
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
            using var ms = new MemoryStream();
            png.Save(ms);
            return _icon = Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            // nicht merken: der nächste Bericht versucht es wieder
            return "";
        }
    }
}

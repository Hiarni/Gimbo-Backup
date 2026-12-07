using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GimboBackup.App.Controls;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Engine;
using GimboBackup.Core.Health;
using GimboBackup.Core.Model;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App;

/// <summary>
/// Berichte als eigenständige HTML-Dateien (Bilder eingebettet), zum Ansehen, Drucken oder Weitergeben:
/// Laufwerksbericht, Gesamtbericht über alle Laufwerke und Laufbericht über einen Zeitraum.
/// </summary>
public static class ReportWriter
{
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Gimbo Backup", L.T("Berichte", "Reports"));

    /// <summary>Nur für Screenshots: Berichte woanders ablegen, ohne die Anzeige des Ordners zu ändern.</summary>
    public static string? FolderOverride { get; set; }

    /// <summary>Berichtsordner laut Einstellung (leer = Standard unter Dokumente).</summary>
    public static string FolderFor(AppSettings s) => FolderOverride ?? ConfiguredFolder(s);

    public static string ConfiguredFolder(AppSettings s) => string.IsNullOrWhiteSpace(s.ReportFolder) ? DefaultFolder : s.ReportFolder!;

    /// <summary>Ordner zum Anzeigen: unter „Dokumente“ ohne den Benutzerpfad davor.</summary>
    public static string Friendly(string folder)
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).TrimEnd('\\');
        if (docs.Length > 0 && folder.StartsWith(docs + "\\", StringComparison.OrdinalIgnoreCase))
            return L.T("Dokumente", "Documents") + folder[docs.Length..];
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
        if (home.Length > 0 && folder.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase))
            return "%USERPROFILE%" + folder[home.Length..];
        return folder;
    }

    private static string Stamp => DateTime.Now.ToString("yyyy-MM-dd HHmmss");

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

    // ================= Laufwerk =================

    public static string WriteDrive(DriveViewModel d, IReadOnlyList<HistoryEntry> history, AppSettings settings, string? folder = null) =>
        Save(folder ?? FolderFor(settings), $"{L.T("Laufwerk", "Drive")} {d.Letter.TrimEnd(':')} {Stamp}", DriveHtml(d, history, settings));

    public static string DriveHtml(DriveViewModel d, IReadOnlyList<HistoryEntry> history, AppSettings settings)
    {
        var i = d.Info;
        var model = d.Model;
        var s = d.Stats;
        var h = d.Health;
        var sb = new StringBuilder();
        Head(sb, ReportKind.Drive, d.Name, L.T("Laufwerksbericht", "Drive report"), d.Name,
            $"{d.LongDetail} · {Fmt.Bytes(i.TotalBytes)}");

        // Zustand
        sb.Append($"<div class=\"card\"><h2>{E(L.T("Zustand", "Status"))}</h2><div class=\"grid\">");
        if (s == null && d.Supported)
        {
            // in dieser Sitzung nicht analysiert: den letzten bekannten Stand zeigen, sonst ausdrücklich „nicht analysiert“
            if (d.Known is { } k)
                Kpi(sb, L.T("Fragmentierung", "Fragmentation"), Fmt.Percent(k.Fragmentation), Advice(d, settings), FragClass(k.Fragmentation));
            else
                Kpi(sb, L.T("Fragmentierung", "Fragmentation"), "–", L.T("nicht analysiert", "not analysed"));
        }
        if (s != null)
        {
            if (d.FragUnknown)
                Kpi(sb, L.T("Fragmentierung", "Fragmentation"), L.T("unbekannt", "unknown"), Advice(d, settings));
            else
                Kpi(sb, L.T("Fragmentierung", "Fragmentation"), Fmt.Percent(s.Fragmentation), Advice(d, settings), FragClass(s.Fragmentation));
            if (!d.Blocked)
            {
                Kpi(sb, L.T("Dateien", "Files"), Fmt.Number(s.Files), L.T($"{Fmt.Number(s.Folders)} Ordner", $"{Fmt.Number(s.Folders)} folders"));
                Kpi(sb, L.T("Fragmentiert", "Fragmented"), Fmt.Number(s.FragmentedFiles), Fmt.Bytes(s.Bytes(s.FragmentedClusters)));
                Kpi(sb, L.T("Überzählige Teile", "Extra pieces"), Fmt.Number(s.ExcessFragments));
                Kpi(sb, L.T("Freie Lücken", "Free gaps"), Fmt.Number(s.FreeGaps), L.T($"größte {Fmt.Bytes(s.Bytes(s.LargestGap))}", $"largest {Fmt.Bytes(s.Bytes(s.LargestGap))}"));
                Kpi(sb, "MFT", Fmt.Bytes(s.Bytes(s.MftClusters)), MftPieces(model));
            }
        }
        Kpi(sb, L.T("Frei", "Free"), Fmt.Bytes(i.FreeBytes), Fmt.Percent((double)i.FreeBytes / Math.Max(1, i.TotalBytes), 0));
        if (h != null) Kpi(sb, L.T("Gesundheit", "Health"), h.Summary, h.Temperature is { } t ? $"{t} °C" : "", HealthClass(h.State));
        sb.Append("</div>");
        if (d.Blocked) sb.Append($"<p class=\"sub\">{E(d.BlockedText)}</p>");
        sb.Append("</div>");

        // Karte
        if (model?.Map is { } map)
        {
            sb.Append($"<div class=\"card\"><h2>{E(L.T("Karte", "Map"))}</h2><img class=\"map\" src=\"data:image/png;base64,{MapBase64(map, 100, 40, 9)}\" alt=\"\">");
            Legend(sb, map);
            sb.Append("</div>");
        }

        HealthCard(sb, h);

        // Am stärksten zersplittert
        if (model != null)
        {
            var top = model.MostFragmented(30);
            if (top.Count > 0)
            {
                sb.Append($"<div class=\"card\"><h2>{E(L.T("Am stärksten zersplittert", "Most fragmented"))}</h2><table><tr><th>{E(L.T("Datei", "File"))}</th><th class=\"r\">{E(L.T("Teile", "Pieces"))}</th><th class=\"r\">{E(L.T("Größe", "Size"))}</th></tr>");
                foreach (var f in top)
                    sb.Append($"<tr><td class=\"path\">{E(model.PathOf(f))}</td><td class=\"r\">{f.Fragments}</td><td class=\"r\">{E(Fmt.Bytes(f.Size > 0 ? f.Size : f.Clusters * i.ClusterSize))}</td></tr>");
                sb.Append("</table></div>");
            }
        }

        RunsTable(sb, L.T("Verlauf", "History"), history.Where(e => e.Drive == d.Letter).Take(50), withDrive: false);
        Foot(sb, model?.ScanMethod);
        return sb.ToString();
    }

    // ================= Gesamt =================

    public static string WriteOverall(IReadOnlyList<DriveViewModel> drives, IReadOnlyList<HistoryEntry> history, AppSettings settings, string? folder = null) =>
        Save(folder ?? FolderFor(settings), $"{L.T("Gesamtbericht", "Overall report")} {Stamp}", OverallHtml(drives, history, settings));

    public static string OverallHtml(IReadOnlyList<DriveViewModel> drives, IReadOnlyList<HistoryEntry> history, AppSettings settings)
    {
        var sb = new StringBuilder();
        string subject = L.T($"{drives.Count} Laufwerke", $"{drives.Count} drives");
        Head(sb, ReportKind.Overall, subject, L.T("Gesamtbericht", "Overall report"), L.T("Alle Laufwerke", "All drives"),
            string.Join(" · ", drives.Select(d => d.Letter)));

        // HDDs mit Wert aus dieser Sitzung oder dem letzten bekannten Stand
        var hdds = drives.Where(d => d.Supported && d.IsHdd && Frag(d) != null).ToList();
        var since = DateTime.Now.AddDays(-30);
        var recent = history.Where(e => e.Time >= since && !e.DryRun).ToList();
        int warn = drives.Count(d => d.Health is { State: HealthState.Warning or HealthState.Bad });
        var verdicts = drives.Select(d => NeedsOptimize(d, settings)).ToList();
        int todo = verdicts.Count(v => v == true);
        int unrated = verdicts.Count(v => v == null);

        sb.Append($"<div class=\"card\"><h2>{E(L.T("Auf einen Blick", "At a glance"))}</h2><div class=\"grid\">");
        int hddCount = drives.Count(d => d.IsHdd), ssdCount = drives.Count(d => d.IsSsd);
        Kpi(sb, L.T("Laufwerke", "Drives"), Fmt.Number(drives.Count),
            L.T($"{hddCount} HDD · {ssdCount} SSD", $"{hddCount} HDD · {ssdCount} SSD"));
        Kpi(sb, L.T("Speicher gesamt", "Total storage"), Fmt.Bytes(drives.Sum(d => d.Info.TotalBytes)),
            L.T($"{Fmt.Bytes(drives.Sum(d => d.Info.FreeBytes))} frei", $"{Fmt.Bytes(drives.Sum(d => d.Info.FreeBytes))} free"));
        if (hdds.Count > 0)
        {
            double avg = hdds.Average(d => Frag(d)!.Value);
            Kpi(sb, L.T("Fragmentierung HDDs", "HDD fragmentation"), Fmt.Percent(avg), L.T("Durchschnitt", "average"), FragClass(avg));
        }
        // „alles in Ordnung“ nur, wenn auch wirklich alle Festplatten bewertet sind
        string todoHint = unrated > 0 ? L.T($"{unrated} nicht analysiert", $"{unrated} not analysed")
            : todo == 0 ? L.T("alles in Ordnung", "all fine") : L.T("Laufwerke", "drives");
        Kpi(sb, L.T("Optimieren empfohlen", "Optimization advised"), Fmt.Number(todo), todoHint, todo > 0 ? "warn" : unrated > 0 ? "" : "ok");
        Kpi(sb, L.T("Gesundheit auffällig", "Health issues"), Fmt.Number(warn), warn == 0 ? L.T("alle gesund", "all healthy") : L.T("bitte prüfen", "please check"), warn == 0 ? "ok" : "err");
        Kpi(sb, L.T("Läufe (30 Tage)", "Runs (30 days)"), Fmt.Number(recent.Count),
            L.T($"{Fmt.Bytes(recent.Sum(e => e.BytesMoved))} verschoben", $"{Fmt.Bytes(recent.Sum(e => e.BytesMoved))} moved"));
        sb.Append("</div></div>");

        // Tabelle aller Laufwerke
        sb.Append($"<div class=\"card\"><h2>{E(L.T("Laufwerke", "Drives"))}</h2><table><tr><th>{E(L.T("Laufwerk", "Drive"))}</th><th>{E(L.T("Art", "Type"))}</th><th class=\"r\">{E(L.T("Größe", "Size"))}</th><th class=\"r\">{E(L.T("Frei", "Free"))}</th><th class=\"r\">{E(L.T("Fragmentierung", "Fragmentation"))}</th><th>{E(L.T("Gesundheit", "Health"))}</th><th>{E(L.T("Letzter Lauf", "Last run"))}</th><th>{E(L.T("Empfehlung", "Advice"))}</th></tr>");
        foreach (var d in drives)
        {
            var last = history.FirstOrDefault(e => e.Drive == d.Letter && !e.DryRun);
            string type = string.Join(" · ", new[] { d.Info.MediaText, d.Info.Bus }.Where(x => !string.IsNullOrEmpty(x)));
            double? fv = Frag(d);
            string frag = !d.Supported ? "–"
                : d.FragUnknown ? L.T("unbekannt", "unknown")
                : d.Stats is { } st ? Fmt.Percent(st.Fragmentation)
                : d.Known is { } k ? Fmt.Percent(k.Fragmentation) + " · " + DriveViewModel.KnownDate(k)
                : L.T("nicht analysiert", "not analysed");
            string health = d.Health is { } hh ? hh.Summary + (hh.Temperature is { } t ? $" · {t} °C" : "") : "–";
            sb.Append($"<tr><td><b>{E(d.Name)}</b><div class=\"sub\">{E(d.Info.Model)}</div></td><td>{E(type)}</td><td class=\"r\">{E(Fmt.Bytes(d.Info.TotalBytes))}</td><td class=\"r\">{E(Fmt.Bytes(d.Info.FreeBytes))}</td>" +
                      $"<td class=\"r {(fv is { } f2 ? FragClass(f2) : "")}\">{E(frag)}</td><td class=\"{HealthClass(d.Health?.State ?? HealthState.Unknown)}\">{E(health)}</td>" +
                      $"<td>{E(last != null ? Time(last.Time) + " · " + new HistoryRow(last).Job : "–")}</td><td>{E(Advice(d, settings))}</td></tr>");
        }
        sb.Append("</table></div>");

        // Karten nebeneinander
        var withMap = drives.Where(d => d.Model?.Map != null).ToList();
        if (withMap.Count > 0)
        {
            sb.Append($"<div class=\"card\"><h2>{E(L.T("Karten", "Maps"))}</h2><div class=\"maps\">");
            foreach (var d in withMap)
                sb.Append($"<figure><img class=\"map\" src=\"data:image/png;base64,{MapBase64(d.Model!.Map!, 60, 22, 6)}\" alt=\"\"><figcaption><b>{E(d.Name)}</b> · {E(d.Stats is { } st ? Fmt.Percent(st.Fragmentation) : "")}</figcaption></figure>");
            sb.Append("</div>");
            Legend(sb, withMap[0].Model!.Map!, all: true);
            sb.Append("</div>");
        }

        // Gesundheit kurz je Laufwerk mit Hinweisen
        var notes = drives.Where(d => d.Health is { Notes.Count: > 0 }).ToList();
        if (notes.Count > 0)
        {
            sb.Append($"<div class=\"card\"><h2>{E(L.T("Hinweise zur Gesundheit", "Health notes"))}</h2>");
            foreach (var d in notes)
                foreach (var n in d.Health!.Notes)
                    sb.Append($"<p><b>{E(d.Name)}:</b> <span class=\"warn\">{E(n)}</span></p>");
            sb.Append("</div>");
        }

        RunsTable(sb, L.T("Letzte Läufe", "Recent runs"), history.Take(25), withDrive: true);
        Foot(sb, null);
        return sb.ToString();
    }

    // ================= Läufe =================

    /// <summary>Laufbericht über die letzten <paramref name="days"/> Tage (0 = alle).</summary>
    public static string WriteRuns(IReadOnlyList<HistoryEntry> history, int days, AppSettings settings, string? folder = null) =>
        Save(folder ?? FolderFor(settings), $"{L.T("Läufe", "Runs")} {RangeText(days)} {Stamp}", RunsHtml(history, days));

    public static string RangeText(int days) => days switch
    {
        <= 0 => L.T("gesamt", "all time"),
        1 => L.T("heute", "today"),
        _ => L.T($"{days} Tage", $"{days} days"),
    };

    public static string RunsHtml(IReadOnlyList<HistoryEntry> history, int days)
    {
        var since = days <= 0 ? DateTime.MinValue : days == 1 ? DateTime.Today : DateTime.Now.AddDays(-days);
        var runs = history.Where(e => e.Time >= since).ToList();
        var real = runs.Where(e => !e.DryRun && !e.Failed).ToList();
        var sb = new StringBuilder();
        string range = days <= 0 ? L.T("alle Läufe", "all runs") : days == 1 ? L.T("heute", "today") : L.T($"letzte {days} Tage", $"last {days} days");
        Head(sb, ReportKind.Runs, L.T($"Läufe, {range}", $"Runs, {range}"), L.T("Laufbericht", "Run report"), L.T($"Läufe: {range}", $"Runs: {range}"),
            runs.Count > 0 ? $"{Time(runs[^1].Time)} – {Time(runs[0].Time)}" : L.T("keine Läufe im Zeitraum", "no runs in this period"));

        sb.Append($"<div class=\"card\"><h2>{E(L.T("Zusammenfassung", "Summary"))}</h2><div class=\"grid\">");
        Kpi(sb, L.T("Läufe", "Runs"), Fmt.Number(runs.Count), L.T($"{runs.Count(e => e.Automatic)} automatisch", $"{runs.Count(e => e.Automatic)} automatic"));
        Kpi(sb, L.T("Dateien verschoben", "Files moved"), Fmt.Number(real.Sum(e => e.FilesMoved)), Fmt.Bytes(real.Sum(e => e.BytesMoved)));
        Kpi(sb, L.T("Laufzeit gesamt", "Total time"), Fmt.Duration(TimeSpan.FromTicks(runs.Sum(e => e.Duration.Ticks))));
        // nur Läufe, die die Fragmentierung wirklich verändern (kein TRIM, keine Prüfung, nicht gestoppt)
        var opt = real.Where(e => HistoryRow.HasFragDelta(e) && e.FragmentationBefore > 0).ToList();
        if (opt.Count > 0)
            Kpi(sb, L.T("Fragmentierung gesenkt", "Fragmentation reduced"), Fmt.Percent(opt.Average(e => e.FragmentationBefore - e.FragmentationAfter)), L.T("im Schnitt je Lauf", "average per run"), "ok");
        Kpi(sb, "TRIM", Fmt.Number(real.Count(e => e.Job == JobKind.Retrim)), L.T("Läufe", "runs"));
        int problems = runs.Count(e => e.Failed) + runs.Count(e => e.Cancelled);
        Kpi(sb, L.T("Fehler / gestoppt", "Errors / stopped"), $"{runs.Count(e => e.Failed)} / {runs.Count(e => e.Cancelled)}", "", problems == 0 ? "ok" : "warn");
        sb.Append("</div></div>");

        // Je Laufwerk
        var byDrive = runs.GroupBy(e => e.Drive).OrderBy(g => g.Key).ToList();
        if (byDrive.Count > 0)
        {
            sb.Append($"<div class=\"card\"><h2>{E(L.T("Je Laufwerk", "Per drive"))}</h2><table><tr><th>{E(L.T("Laufwerk", "Drive"))}</th><th class=\"r\">{E(L.T("Läufe", "Runs"))}</th><th class=\"r\">{E(L.T("Dateien", "Files"))}</th><th class=\"r\">{E(L.T("Daten", "Data"))}</th><th class=\"r\">{E(L.T("Laufzeit", "Time"))}</th><th>{E(L.T("Fragmentierung", "Fragmentation"))}</th></tr>");
            foreach (var g in byDrive)
            {
                var ok = g.Where(e => !e.DryRun && !e.Failed).ToList();
                // wie in der Zusammenfassung: nur Läufe mit bekanntem Vorher-Wert (Windows-Optimierung ohne Messung hat dort 0)
                var optRuns = ok.Where(e => HistoryRow.HasFragDelta(e) && e.FragmentationBefore > 0).OrderBy(e => e.Time).ToList();
                string frag = optRuns.Count > 0 ? $"{Fmt.Percent(optRuns[0].FragmentationBefore)} → {Fmt.Percent(optRuns[^1].FragmentationAfter)}" : "–";
                string label = g.First().Label;
                sb.Append($"<tr><td><b>{E(string.IsNullOrEmpty(label) ? g.Key : $"{g.Key} {label}")}</b></td><td class=\"r\">{g.Count()}</td><td class=\"r\">{E(Fmt.Number(ok.Sum(e => e.FilesMoved)))}</td><td class=\"r\">{E(Fmt.Bytes(ok.Sum(e => e.BytesMoved)))}</td><td class=\"r\">{E(Fmt.Duration(TimeSpan.FromTicks(g.Sum(e => e.Duration.Ticks))))}</td><td>{E(frag)}</td></tr>");
            }
            sb.Append("</table></div>");
        }

        RunsTable(sb, L.T("Alle Läufe", "All runs"), runs, withDrive: true);
        if (runs.Count == 0) sb.Append($"<div class=\"card\"><p class=\"sub\">{E(L.T("In diesem Zeitraum gab es keine Läufe.", "There were no runs in this period."))}</p></div>");
        Foot(sb, null);
        return sb.ToString();
    }

    // ================= Bausteine =================

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Time(DateTime t) => t.ToString(L.German ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm", L.Culture);

    private static string FragClass(double f) => f >= 0.10 ? "err" : f >= 0.03 ? "warn" : "ok";

    private static string HealthClass(HealthState s) => s switch { HealthState.Good => "ok", HealthState.Warning => "warn", HealthState.Bad => "err", _ => "" };

    private static string MftPieces(VolumeModel? model)
    {
        var mft = model?.Files.FirstOrDefault(f => (f.Flags & FileFlags.Mft) != 0);
        if (mft == null) return "";
        return mft.Fragments <= 1 ? L.T("1 Stück", "1 piece") : L.T($"{mft.Fragments} Teile", $"{mft.Fragments} pieces");
    }

    /// <summary>Empfehlung wie auf der Laufwerksseite.</summary>
    private static string Advice(DriveViewModel d, AppSettings settings)
    {
        if (!d.Supported) return L.T("nicht unterstützt", "not supported");
        if (d.Blocked) return L.T("über Windows pflegen", "maintain via Windows");
        // SSD: hängt nicht von der Fragmentierung ab (TRIM oder nichts)
        if (d.IsSsd) return AutoPlan.Choose(d.Info, null, settings) == JobKind.Retrim ? "TRIM" : L.T("alles in Ordnung", "all fine");
        // mit Laufwerksregel und schonendem Modus: schließt der Lauf dort keine Lücken, zählt zersplitterter freier Platz nicht
        if (d.Stats is { } s)
            return AutoPlan.Choose(d.Info, s, settings, d.Effective(settings)) switch
            {
                JobKind.Optimize => L.T("Optimieren", "Optimize"),
                JobKind.Defragment => L.T("Defragmentieren", "Defragment"),
                JobKind.Retrim => "TRIM",
                _ => L.T("alles in Ordnung", "all fine"),
            };
        // nicht analysiert: nach dem letzten bekannten Stand (AutoPlan ohne Werte hieße bei HDDs immer „Optimieren“)
        if (d.Known is { } k)
        {
            string date = DriveViewModel.KnownDate(k);
            return NeedsOptimize(d, settings) == true
                ? L.T($"Optimieren ({date})", $"Optimize ({date})")
                : L.T($"alles in Ordnung ({date})", $"all fine ({date})");
        }
        return L.T("erst analysieren", "analyse first");
    }

    /// <summary>Fragmentierung aus dieser Sitzung, sonst der letzte bekannte Stand; null = unbekannt oder nicht analysiert.</summary>
    private static double? Frag(DriveViewModel d) =>
        !d.Supported || d.FragUnknown ? null : d.Stats?.Fragmentation ?? d.Known?.Fragmentation;

    /// <summary>Braucht die Festplatte Optimieren? null = nicht bewertbar (nicht analysiert, Wert unbekannt); SSDs nie.</summary>
    private static bool? NeedsOptimize(DriveViewModel d, AppSettings settings)
    {
        if (!d.Supported || d.IsSsd) return false;
        if (d.FragUnknown) return null;
        if (d.Stats is { } s) return AutoPlan.Choose(d.Info, s, settings, d.Effective(settings)) is JobKind.Optimize or JobKind.Defragment;
        if (d.Known is { } k) return k.Fragmentation * 100 >= settings.AutoMinFragmentation;
        return null;
    }

    private static void Kpi(StringBuilder sb, string label, string value, string hint = "", string cls = "") =>
        sb.Append($"<div class=\"kpi\"><div class=\"l\">{E(label)}</div><div class=\"v {cls}\">{E(value)}</div><div class=\"h\">{E(hint)}</div></div>");

    private static void Head(StringBuilder sb, ReportKind kind, string subject, string kindText, string title, string sub)
    {
        string icon = IconBase64();
        sb.Append($$"""
            <!DOCTYPE html>
            <html lang="{{(L.German ? "de" : "en")}}"><head><meta charset="utf-8">
            {{ReportFiles.MetaTags(kind, subject)}}
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Gimbo Backup – {{E(kindText)}}: {{E(title)}}</title>
            <style>
            :root { color-scheme: light dark; --bg:#f3f3f3; --card:#fff; --text:#1b1b1b; --muted:#5f6368; --line:#e3e3e3; --ok:#116329; --warn:#7d4e00; --err:#b42318; --accent:#0b7a75; }
            @media (prefers-color-scheme: dark) { :root { --bg:#202020; --card:#2b2b2b; --text:#f3f3f3; --muted:#b4b4b4; --line:#3a3a3a; --ok:#56d364; --warn:#e3b341; --err:#ff7b72; --accent:#4fd1c5; } }
            body { font-family: "Segoe UI Variable", "Segoe UI", sans-serif; background: var(--bg); color: var(--text); margin: 0; padding: 32px; }
            .wrap { max-width: 1100px; margin: 0 auto; }
            header { display: flex; align-items: center; gap: 16px; margin-bottom: 20px; }
            header img { width: 56px; height: 56px; }
            .kind { color: var(--accent); font-size: 12px; font-weight: 600; letter-spacing: .04em; text-transform: uppercase; }
            h1 { font-size: 26px; margin: 2px 0; font-weight: 600; } h2 { font-size: 16px; margin: 0 0 12px; font-weight: 600; }
            .sub { color: var(--muted); font-size: 13px; }
            .card { background: var(--card); border: 1px solid var(--line); border-radius: 8px; padding: 16px 18px; margin-bottom: 14px; break-inside: avoid; }
            .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 10px; }
            .kpi { border: 1px solid var(--line); border-radius: 6px; padding: 8px 10px; }
            .kpi .l { color: var(--muted); font-size: 12px; } .kpi .v { font-size: 18px; font-weight: 600; } .kpi .h { color: var(--muted); font-size: 11px; }
            table { width: 100%; border-collapse: collapse; font-size: 13px; }
            th { text-align: left; color: var(--muted); font-weight: 600; border-bottom: 1px solid var(--line); padding: 6px 8px; }
            td { border-bottom: 1px solid var(--line); padding: 6px 8px; vertical-align: top; } td.r, th.r { text-align: right; white-space: nowrap; }
            td.path { word-break: break-all; }
            .ok { color: var(--ok); font-weight: 600; } .warn { color: var(--warn); font-weight: 600; } .err { color: var(--err); font-weight: 600; }
            .legend { display: flex; flex-wrap: wrap; gap: 6px 16px; font-size: 12px; margin-top: 10px; }
            .legend span i { display: inline-block; width: 11px; height: 11px; border-radius: 2px; margin-right: 6px; vertical-align: -1px; }
            .map { width: 100%; image-rendering: pixelated; border-radius: 6px; }
            .maps { display: grid; grid-template-columns: repeat(auto-fill, minmax(420px, 1fr)); gap: 14px; }
            figure { margin: 0; } figcaption { font-size: 12px; color: var(--muted); margin-top: 4px; }
            footer { color: var(--muted); font-size: 12px; margin-top: 18px; }
            @media print { body { padding: 0; background: #fff; } .card { border-color: #ccc; } }
            </style></head><body><div class="wrap">
            <header><img src="data:image/png;base64,{{icon}}" alt=""><div>
            <div class="kind">{{E(kindText)}}</div>
            <h1>{{E(title)}}</h1>
            <div class="sub">{{E(sub)}} · {{E(L.T("erstellt", "created"))}} {{Time(DateTime.Now)}}</div>
            </div></header>
            """);
    }

    private static void Foot(StringBuilder sb, string? extra) =>
        sb.Append($"<footer>Gimbo Backup {E(MainViewModel.AppVersion)}{(string.IsNullOrEmpty(extra) ? "" : " · " + E(extra))}</footer></div></body></html>");

    private static void Legend(StringBuilder sb, ClusterMap map, bool all = false)
    {
        sb.Append("<div class=\"legend\">");
        var totals = map.Totals();
        foreach (var k in Palette.Legend)
        {
            if (!all && totals[(int)k] == 0) continue;
            var c = Palette.Of(k, false);
            string share = all ? "" : " " + Fmt.Percent((double)totals[(int)k] / Math.Max(1, map.TotalClusters));
            sb.Append($"<span><i style=\"background:#{c.R:X2}{c.G:X2}{c.B:X2}\"></i>{E(ClusterKinds.Name(k))}{E(share)}</span>");
        }
        sb.Append("</div>");
    }

    private static void HealthCard(StringBuilder sb, DriveHealth? h)
    {
        if (h == null) return;
        sb.Append($"<div class=\"card\"><h2>{E(L.T("Gesundheit (SMART)", "Health (SMART)"))}: <span class=\"{HealthClass(h.State)}\">{E(h.Summary)}</span></h2>");
        foreach (var n in h.Notes) sb.Append($"<p class=\"warn\">{E(n)}</p>");
        if (h.NvmeValues.Count > 0)
        {
            sb.Append($"<table><tr><th>{E(L.T("Wert", "Value"))}</th><th class=\"r\"></th><th></th></tr>");
            foreach (var v in h.NvmeValues)
                sb.Append($"<tr><td>{E(v.Name)}<div class=\"sub\">{E(v.Explain)}</div></td><td class=\"r\"><b>{E(v.Value)}</b></td><td class=\"{Cls(v.Status)}\">{E(StatusText(v.Status))}</td></tr>");
            sb.Append("</table>");
        }
        else if (h.Attributes.Count > 0)
        {
            sb.Append($"<table><tr><th>ID</th><th>{E(L.T("Attribut", "Attribute"))}</th><th class=\"r\">{E(L.T("Wert", "Value"))}</th><th class=\"r\">{E(L.T("Tiefst", "Worst"))}</th><th class=\"r\">{E(L.T("Grenze", "Thresh."))}</th><th class=\"r\">{E(L.T("Rohwert", "Raw"))}</th><th></th></tr>");
            foreach (var a in h.Attributes)
                sb.Append($"<tr><td>{a.Id}</td><td>{E(a.Name)}</td><td class=\"r\">{a.Current}</td><td class=\"r\">{a.Worst}</td><td class=\"r\">{a.Threshold}</td><td class=\"r\"><b>{E(a.RawText)}</b></td><td class=\"{Cls(a.Status)}\">{E(StatusText(a.Status))}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</div>");
    }

    private static void RunsTable(StringBuilder sb, string title, IEnumerable<HistoryEntry> entries, bool withDrive)
    {
        var list = entries.ToList();
        if (list.Count == 0) return;
        sb.Append($"<div class=\"card\"><h2>{E(title)}</h2><table><tr><th>{E(L.T("Zeit", "Time"))}</th>{(withDrive ? $"<th>{E(L.T("Laufwerk", "Drive"))}</th>" : "")}<th>{E(L.T("Aktion", "Action"))}</th><th>{E(L.T("Ergebnis", "Result"))}</th><th>{E(L.T("Details", "Details"))}</th></tr>");
        foreach (var e in list)
        {
            var row = new HistoryRow(e);
            string cls = e.Failed ? "err" : e.Cancelled ? "warn" : "ok";
            sb.Append($"<tr><td style=\"white-space:nowrap\">{E(Time(e.Time))}</td>{(withDrive ? $"<td style=\"white-space:nowrap\">{E(row.Drive)}</td>" : "")}<td>{E(row.Job)}</td><td class=\"{cls}\">{E(row.Outcome)}</td><td>{E(row.Detail)}</td></tr>");
        }
        sb.Append("</table></div>");
    }

    private static string Cls(SmartStatus s) => s switch { SmartStatus.Bad => "err", SmartStatus.Warn => "warn", _ => "ok" };

    private static string StatusText(SmartStatus s) => s switch
    {
        SmartStatus.Bad => L.T("kritisch", "critical"),
        SmartStatus.Warn => L.T("auffällig", "attention"),
        SmartStatus.Info => L.T("Hinweis", "note"),
        _ => "OK",
    };

    private static string IconBase64()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/GimboBackup;component/Assets/icon-256.png"));
            using var ms = new MemoryStream();
            info!.Stream.CopyTo(ms);
            return Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// Die Karte als flaches Bild (kräftige Farben, gut lesbar auf hellem wie dunklem Grund), höchstens
    /// <paramref name="cols"/> × <paramref name="maxRows"/> Kacheln. Mehr Kästchen werden gleichmäßig zusammengefasst:
    /// je Kachel die häufigste Art, Fragmentiertes gewinnt schon ab einem Viertel, damit nichts verschwindet.
    /// </summary>
    private static string MapBase64(ClusterMap map, int cols, int maxRows, int cell)
    {
        const int gap = 1;
        int cells = Math.Max(1, map.Cells);
        int tiles = Math.Min(cells, cols * maxRows);
        int rows = (tiles + cols - 1) / cols;
        int w = cols * (cell + gap) - gap, hgt = rows * (cell + gap) - gap;
        var px = new int[w * hgt];
        var kinds = Enum.GetValues<ClusterKind>();
        var count = new int[kinds.Max(k => (int)k) + 1];
        lock (map.Sync)
        {
            for (int idx = 0; idx < tiles; idx++)
            {
                int from = (int)((long)idx * cells / tiles), to = Math.Max(from + 1, (int)((long)(idx + 1) * cells / tiles));
                Array.Clear(count);
                for (int c = from; c < to && c < map.Cells; c++) count[(int)map.Dominant(c, out _)]++;
                int n = to - from, best = 0;
                for (int k = 1; k < count.Length; k++) if (count[k] > count[best]) best = k;
                if (count[(int)ClusterKind.Fragmented] * 4 >= n && count[(int)ClusterKind.Fragmented] > 0) best = (int)ClusterKind.Fragmented;
                var col = Palette.Of((ClusterKind)best, false);
                int argb = unchecked((int)(0xFF000000 | (uint)(col.R << 16 | col.G << 8 | col.B)));
                int x0 = idx % cols * (cell + gap), y0 = idx / cols * (cell + gap);
                for (int y = 0; y < cell; y++)
                    for (int x = 0; x < cell; x++)
                        px[(y0 + y) * w + x0 + x] = argb;
            }
        }
        var bmp = new WriteableBitmap(w, hgt, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, w, hgt), px, w * 4, 0);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return Convert.ToBase64String(ms.ToArray());
    }
}

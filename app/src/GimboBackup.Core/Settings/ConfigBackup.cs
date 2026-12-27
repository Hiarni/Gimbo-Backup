using System.IO.Compression;
using System.Text.Json;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Util;

// Nur in der App (nicht in der Rettungsumgebung): JSON per Reflection ist hier in Ordnung.
#pragma warning disable IL2026, IL3050

namespace GimboBackup.Core.Settings;

/// <summary>Zurückholen über eine wartende Datei, die der nächste Start vor dem Laden einspielt: das laufende Programm überschriebe sie sonst beim Beenden.</summary>
public static class ConfigBackup
{
    private const long MaxEntry = 50 * 1024 * 1024;

    private static (string Entry, string Path)[] Files =>
    [
        ("settings.json", AppSettings.OverridePath ?? AppSettings.FilePath),
        ("jobs.json", JobStore.FilePath),
    ];

    /// <summary>Neben den Aufgaben im geschützten Ordner: was hier wartet, spielt der nächste Start samt Befehlen ein.</summary>
    public static string PendingPath => Path.Combine(Path.GetDirectoryName(JobStore.FilePath)!, "import-pending.zip");

    /// <summary>Gewählte ZIP als <paramref name="copy"/> in den geschützten Ordner holen, ohne Schreibschutz (von CD, selbst geschützt): sonst ließe sie sich nach dem Einspielen nicht löschen und käme bei jedem Start wieder.</summary>
    public static void TakeCopy(string zipFile, string copy)
    {
        if (File.Exists(copy)) File.SetAttributes(copy, FileAttributes.Normal);
        File.Copy(zipFile, copy, true);
        File.SetAttributes(copy, FileAttributes.Normal);
    }

    public static void Export(string zipFile)
    {
        string tmp = zipFile + ".tmp";
        // Rest eines abgebrochenen Exports: Create scheiterte sonst bei diesem Namen immer
        File.Delete(tmp);
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var (entry, path) in Files)
            {
                if (!File.Exists(path)) continue;
                string text = SafeFile.ReadShared(path);
                // gespeicherte Kennwörter verschlüsselter Abbilder nicht mitgeben: die ZIP liegt oft dort, wo andere sie lesen können
                if (entry == "jobs.json" && JsonSerializer.Deserialize<List<BackupJob>>(text, JobStore.Json) is { } jobs)
                {
                    jobs.RemoveAll(j => j is null);
                    foreach (var j in jobs.Where(j => j.Image != null)) j.Image.ProtectedPassword = null;
                    text = JobStore.Serialize(jobs);
                }
                using var w = new StreamWriter(zip.CreateEntry(entry).Open());
                w.Write(text);
            }
        }
        File.Move(tmp, zipFile, true);
    }

    /// <summary>Wirft mit verständlicher Meldung, wenn die Sicherung nicht passt.</summary>
    public static Dictionary<string, string> Read(string zipFile)
    {
        var found = new Dictionary<string, string>();
        try
        {
            using var zip = ZipFile.OpenRead(zipFile);
            foreach (var (name, _) in Files)
            {
                if (zip.GetEntry(name) is not { } e) continue;
                if (e.Length > MaxEntry) throw new InvalidDataException(name);
                using var r = new StreamReader(e.Open());
                string text = r.ReadToEnd();
                // ganz lesen wie beim Laden: „[1,2]“ ist zwar ein Feld, aber keine Aufgabenliste
                object? parsed = name == "jobs.json" ? JsonSerializer.Deserialize<List<BackupJob>>(text, JobStore.Json) : JsonSerializer.Deserialize<AppSettings>(text, AppSettings.Json);
                if (parsed == null) throw new InvalidDataException(name);
                found[name] = text;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException)
        {
            throw new InvalidDataException(L.T("Die Datei ist keine lesbare Sicherung der Einstellungen von Gimbo Backup.",
                                               "The file is not a readable backup of Gimbo Backup settings."), ex);
        }
        if (found.Count == 0)
            throw new InvalidDataException(L.T("In der Datei stecken keine Einstellungen oder Aufgaben von Gimbo Backup.",
                                               "The file contains no Gimbo Backup settings or tasks."));
        return found;
    }

    /// <summary>Befehle davor und danach (laufen mit Administratorrechten), je „Aufgabe – vorher: Befehl“.</summary>
    public static List<string> Commands(Dictionary<string, string> found)
    {
        if (!found.TryGetValue("jobs.json", out var text)) return [];
        var list = new List<string>();
        foreach (var j in JsonSerializer.Deserialize<List<BackupJob>>(text, JobStore.Json)!.Where(j => j != null))
        {
            if (!string.IsNullOrWhiteSpace(j.BeforeCommand)) list.Add($"{j.Name} – {L.T("vorher", "before")}: {j.BeforeCommand.Trim()}");
            if (!string.IsNullOrWhiteSpace(j.AfterCommand)) list.Add($"{j.Name} – {L.T("danach", "after")}: {j.AfterCommand.Trim()}");
        }
        return list;
    }

    /// <summary>Ziele, an die Gimbo selbst schickt oder schreibt (Handy-Adresse, Berichtsordner), nur abweichende: eine fremde Datei leitete sonst Ergebnisse unbemerkt um.</summary>
    public static List<string> Destinations(Dictionary<string, string> found, AppSettings current)
    {
        if (!found.TryGetValue("settings.json", out var text) || JsonSerializer.Deserialize<AppSettings>(text, AppSettings.Json) is not { } s) return [];
        var list = new List<string>();
        string push = s.PushUrl?.Trim() ?? "";
        if (push.Length > 0 && push != (current.PushUrl?.Trim() ?? ""))
            list.Add(L.T("Aufs Handy (Adresse)", "To your phone (address)") + ": " + push);
        string report = s.ReportFolder?.Trim() ?? "";
        if (report.Length > 0 && !string.Equals(report, current.ReportFolder?.Trim() ?? "", StringComparison.OrdinalIgnoreCase))
            list.Add(L.T("Speicherort der Berichte", "Location of reports") + ": " + report);
        return list;
    }

    /// <summary>Alles oder nichts; bisherige Dateien bleiben als „.vor-import“. null = nichts wartete, sonst Erfolg.</summary>
    public static bool? ApplyPending()
    {
        string pending = PendingPath;
        if (!File.Exists(pending)) return null;
        var todo = new List<string>();
        var done = new List<(string Path, bool Existed)>();
        try
        {
            var found = Read(pending);
            // erst alle vollständig schreiben, dann ersetzen: ein Fehler beim Schreiben ändert so noch nichts
            foreach (var (entry, path) in Files)
            {
                if (!found.TryGetValue(entry, out var text)) continue;
                // eingespielte Aufgaben erst nach Prüfung einschalten: eine fremde Datei spiegelte sonst gleich nach dem Neustart in beliebige Ordner
                if (entry == "jobs.json") text = Disabled(text);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                todo.Add(path);
                File.WriteAllText(path + ".tmp", text);
            }
            foreach (var path in todo)
            {
                bool existed = File.Exists(path);
                // nicht „.bak“: das ersetzt jedes Speichern (SafeFile.Write) gleich wieder
                if (existed) File.Copy(path, BeforeImport(path), true);
                File.Move(path + ".tmp", path, true);
                done.Add((path, existed));
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // „die bisherigen Einstellungen bleiben“ soll stimmen: schon ersetzte Dateien zurückholen
            foreach (var (path, existed) in done)
            {
                try
                {
                    if (existed) File.Copy(BeforeImport(path), path, true);
                    else File.Delete(path);
                }
                catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { }
            }
            return false;
        }
        finally
        {
            foreach (var path in todo)
                try { File.Delete(path + ".tmp"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try
            {
                if (File.Exists(pending)) File.SetAttributes(pending, FileAttributes.Normal);
                File.Delete(pending);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Stand vor dem letzten Einspielen; kein Speichern dreht diese Datei weiter.</summary>
    public static string BeforeImport(string path) => path + ".vor-import";

    private static string Disabled(string jobsJson)
    {
        var jobs = JsonSerializer.Deserialize<List<BackupJob>>(jobsJson, JobStore.Json)!;
        jobs.RemoveAll(j => j is null);
        foreach (var j in jobs) j.Enabled = false;
        return JobStore.Serialize(jobs);
    }
}

using System.IO.Compression;
using System.Text.Json;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Util;

// Nur in der App (nicht in der Rettungsumgebung): JSON per Reflection ist hier in Ordnung.
#pragma warning disable IL2026, IL3050

namespace GimboBackup.Core.Settings;

/// <summary>
/// Einstellungen und Aufgaben in einer ZIP-Datei sichern und zurückholen. Das Zurückholen läuft über eine wartende Datei,
/// die beim nächsten Start vor dem Laden eingespielt wird: das laufende Programm würde sie sonst beim Beenden überschreiben.
/// </summary>
public static class ConfigBackup
{
    private const long MaxEntry = 50 * 1024 * 1024;

    // wie die Einstellungen selbst lesen (dort privat): zusätzlich NaN/Infinity als Zahl
    private static readonly JsonSerializerOptions SettingsJson = new(JobStore.Json) { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private static (string Entry, string Path)[] Files =>
    [
        ("settings.json", AppSettings.OverridePath ?? AppSettings.FilePath),
        ("jobs.json", JobStore.FilePath),
    ];

    public static string PendingPath => Path.Combine(Path.GetDirectoryName(Files[0].Path)!, "import-pending.zip");

    public static void Export(string zipFile)
    {
        string tmp = zipFile + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var (entry, path) in Files)
            {
                if (!File.Exists(path)) continue;
                using var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var dst = zip.CreateEntry(entry).Open();
                src.CopyTo(dst);
            }
        }
        File.Move(tmp, zipFile, true);
    }

    /// <summary>Liest die Sicherung und prüft sie; wirft mit verständlicher Meldung, wenn sie nicht passt.</summary>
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
                object? parsed = name == "jobs.json" ? JsonSerializer.Deserialize<List<BackupJob>>(text, JobStore.Json) : JsonSerializer.Deserialize<AppSettings>(text, SettingsJson);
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

    /// <summary>
    /// Spielt eine wartende Sicherung ein (die bisherigen Dateien bleiben als .bak daneben) und löscht sie danach.
    /// null = nichts wartete; sonst true/false für Erfolg.
    /// </summary>
    public static bool? ApplyPending()
    {
        string pending = PendingPath;
        if (!File.Exists(pending)) return null;
        try
        {
            var found = Read(pending);
            foreach (var (entry, path) in Files)
            {
                if (!found.TryGetValue(entry, out var text)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path)) File.Copy(path, path + ".bak", true);
                File.WriteAllText(path + ".tmp", text);
                File.Move(path + ".tmp", path, true);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
        finally
        {
            try { File.Delete(pending); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

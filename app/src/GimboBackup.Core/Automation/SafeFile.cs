using System.Text;

namespace GimboBackup.Core.Automation;

/// <summary>
/// Verlaufsdateien sicher schreiben und lesen: erst vollständig auf die Platte, dann ersetzen (die vorige Fassung bleibt als
/// „.bak“). Nach einem Stromausfall kann eine Datei sonst leer oder voller Nullen sein, und das nächste Speichern würde den
/// ganzen Verlauf still überschreiben.
/// </summary>
internal static class SafeFile
{
    public static string BackupOf(string path) => path + ".bak";

    /// <summary>
    /// Datei lesen und deuten, ersatzweise die Sicherung. damaged: es gibt eine Datei, aber keine ließ sich lesen
    /// (dann vor dem nächsten Schreiben <see cref="KeepDamaged"/> aufrufen).
    /// </summary>
    public static T? Load<T>(string path, Func<string, T?> parse, out bool damaged) where T : class
    {
        damaged = false;
        bool any = false;
        foreach (var f in new[] { path, BackupOf(path) })
        {
            try
            {
                if (!File.Exists(f)) continue;
                any = true;
                if (parse(File.ReadAllText(f)) is { } v) return v;
            }
            catch
            {
                // beschädigt oder gerade nicht lesbar: nächste Fassung versuchen
            }
        }
        damaged = any;
        return null;
    }

    /// <summary>Unlesbare Dateien beiseitelegen („.defekt-Zeit“), damit sie nicht ohne Spur überschrieben werden.</summary>
    public static void KeepDamaged(string path)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        foreach (var f in new[] { path, BackupOf(path) })
        {
            try { if (File.Exists(f)) File.Copy(f, f + ".defekt-" + stamp, true); } catch { }
        }
    }

    /// <summary>
    /// Text erst vollständig auf die Platte schreiben, dann die Datei ersetzen (vorige Fassung als „.bak“). dropOld: die neue
    /// Fassung entfernt abgelaufene Einträge; dann bekommt auch die Sicherung die gekürzte Fassung, sonst blieben die Einträge
    /// dort bis zum nächsten Schreiben liegen.
    /// </summary>
    public static void Write(string path, string text, bool dropOld = false)
    {
        WriteCore(path, text);
        if (dropOld)
        {
            try { File.Copy(path, BackupOf(path), true); } catch { }
        }
    }

    private static void WriteCore(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var bytes = new UTF8Encoding(false).GetBytes(text);
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(true);
        }
        if (File.Exists(path))
        {
            try
            {
                File.Replace(tmp, path, BackupOf(path), ignoreMetadataErrors: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // z. B. Dateisystem ohne Ersetzen: unten einfach verschieben
            }
        }
        File.Move(tmp, path, true);
    }

    /// <summary>Datei samt Sicherung und beiseitegelegten unlesbaren Fassungen („.defekt-…“) löschen.</summary>
    public static void Delete(string path)
    {
        try { File.Delete(path); } catch { }
        try { File.Delete(BackupOf(path)); } catch { }
        try
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, Path.GetFileName(path) + "*.defekt-*"))
                    try { File.Delete(f); } catch { }
        }
        catch
        {
            // Ordner nicht lesbar: dann bleiben die Kopien
        }
    }
}

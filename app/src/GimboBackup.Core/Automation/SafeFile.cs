using System.Text;

namespace GimboBackup.Core.Automation;

/// <summary>Erst vollständig auf die Platte, dann ersetzen (vorige Fassung als „.bak“): nach einem Stromausfall wäre die Datei sonst leer oder voller Nullen.</summary>
internal static class SafeFile
{
    public static string BackupOf(string path) => path + ".bak";

    /// <summary>Ersatzweise die Sicherung. damaged: Datei da, aber keine lesbar (dann vor dem Schreiben <see cref="KeepDamaged"/> aufrufen).</summary>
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
                if (parse(ReadShared(f)) is { } v) return v;
            }
            catch
            {
                // beschädigt oder länger gesperrt: nächste Fassung versuchen
            }
        }
        damaged = any;
        return null;
    }

    /// <summary>Hält ein anderes Programm (Virenscanner) die Datei fest, kurz warten statt auf die ältere Sicherung auszuweichen: das nächste Speichern schriebe sonst den alten Stand.</summary>
    public static string ReadShared(string file)
    {
        for (int i = 1; ; i++)
        {
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs);
                return r.ReadToEnd();
            }
            catch (IOException) when (i < 4 && File.Exists(file))
            {
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>Beiseitelegen („.defekt-Zeit“), damit sie nicht ohne Spur überschrieben werden.</summary>
    public static void KeepDamaged(string path)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        foreach (var f in new[] { path, BackupOf(path) })
        {
            try { if (File.Exists(f)) File.Copy(f, f + ".defekt-" + stamp, true); } catch { }
        }
    }

    /// <summary>dropOld: die neue Fassung entfernt abgelaufene Einträge, dann bekommt sie auch die Sicherung.</summary>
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

    /// <summary>Samt „.bak“ und „.defekt-…“-Fassungen.</summary>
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

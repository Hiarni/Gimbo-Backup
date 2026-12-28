using System.Runtime.InteropServices;

namespace GimboBackup.Core.Sync;

public static class SyncPaths
{
    /// <summary>Fest eingebautes Laufwerk (nur dort gibt es einen Papierkorb)?</summary>
    public static bool OnFixedDrive(string path) => Plain(path) is var p && !p.StartsWith('\\') && DriveType(p) == SyncNative.DRIVE_FIXED;

    /// <summary>Name des Standard-Versionsordners im Ziel (versteckt; wird beim Abgleich immer ausgelassen).</summary>
    public const string VersionFolderName = ".gimbo-versionen";

    /// <summary>Endung eigener Zwischendateien („.&lt;Name&gt;.gimbo-tmp“), die nach dem Kopieren atomar umbenannt werden.</summary>
    public const string TempSuffix = ".gimbo-tmp";

    public static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>Vollständiger Pfad ohne abschließenden Trenner (außer bei Laufwerkswurzeln wie „C:\“).</summary>
    public static string NormalizeRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(Util.L.T("Kein Ordner angegeben.", "No folder given."), nameof(path));
        string full = Path.GetFullPath(path.Trim().Replace('/', '\\'));
        return Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>Wurzel und relativen Pfad zusammensetzen (relativ leer = Wurzel).</summary>
    public static string Combine(string root, string relative)
    {
        if (relative.Length == 0) return root;
        return root.EndsWith('\\') ? root + relative : string.Concat(root, "\\", relative);
    }

    /// <summary>Pfad für Win32-Aufrufe mit \\?\-Präfix (lange Pfade über 260 Zeichen; Netzwerk als \\?\UNC\).</summary>
    public static string Long(string fullPath)
    {
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal)) return fullPath;
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + fullPath.Substring(2);
        return @"\\?\" + fullPath;
    }

    /// <summary>Pfad ohne \\?\-Präfix (für Anzeige und Shell-Funktionen, die das Präfix nicht kennen).</summary>
    public static string Plain(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path.Substring(8);
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path.Substring(4);
        return path;
    }

    /// <summary>Eingefügter Pfad ohne Beiwerk: Anführungszeichen („Als Pfad kopieren“ im Explorer) und unsichtbare Richtungszeichen (Eigenschaften-Fenster).</summary>
    public static string CleanInput(string path) =>
        path.Trim().Trim('"', '\u200E', '\u200F', '\u202A', '\u202B', '\u202C', '\u202D', '\u202E', '\u2066', '\u2067', '\u2068', '\u2069', '\uFEFF').Trim();

    /// <summary>Liegt <paramref name="path"/> in <paramref name="root"/> (oder ist gleich)? Liefert den relativen Teil.</summary>
    public static bool TryGetRelative(string root, string path, out string relative)
    {
        relative = "";
        root = Plain(root);
        path = Plain(path);
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
        string prefix = root.EndsWith('\\') ? root : root + "\\";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        relative = path.Substring(prefix.Length).TrimEnd('\\');
        return true;
    }

    /// <summary>Ordner für GetDiskFreeSpaceEx: der nächste vorhandene (ein Bereitstellungsordner ist ein eigenes Volume, nicht die Laufwerkswurzel), mit „\“ am Ende (bei Freigaben Pflicht).</summary>
    internal static string? FreeSpaceQuery(string root)
    {
        string? dir = Plain(root);
        while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
        if (string.IsNullOrEmpty(dir)) return null;
        return dir.EndsWith('\\') ? dir : dir + "\\";
    }

    /// <summary>Netzwerkpfad (UNC oder verbundenes Netzlaufwerk)?</summary>
    public static bool IsNetwork(string fullPath)
    {
        string p = Plain(fullPath);
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        return DriveType(p) == SyncNative.DRIVE_REMOTE;
    }

    internal static uint DriveType(string fullPath)
    {
        string? root = Path.GetPathRoot(Plain(fullPath));
        if (string.IsNullOrEmpty(root)) return 0;
        if (!root.EndsWith('\\')) root += "\\";
        try { return SyncNative.GetDriveType(root); }
        catch { return 0; }
    }

    /// <summary>Dateisystem des Laufwerks („NTFS“, „exFAT“ …); null, wenn nicht ermittelbar.</summary>
    internal static unsafe string? FileSystemName(string fullPath)
    {
        string? root = Path.GetPathRoot(Plain(fullPath));
        if (string.IsNullOrEmpty(root)) return null;
        if (!root.EndsWith('\\')) root += "\\";
        char* name = stackalloc char[64];
        try { return SyncNative.GetVolumeInformation(root, null, 0, null, null, null, name, 64) ? new string(name) : null; }
        catch { return null; }
    }

    /// <summary>FAT und FAT32 fassen je Datei höchstens 4 GiB − 1 Byte; Windows meldet Größeres als „Laufwerk voll“.</summary>
    internal static bool TooLargeFor(string? fileSystem, long size) =>
        size > uint.MaxValue && fileSystem != null && fileSystem.StartsWith("FAT", StringComparison.OrdinalIgnoreCase);

    /// <summary>FAT/exFAT speichern Ortszeit: nach der Zeitumstellung wirken alle Dateien um genau 1 h verschoben.</summary>
    internal static bool HasLocalTimes(string fullPath) =>
        FileSystemName(fullPath) is { } fs && fs.Contains("FAT", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gibt es das Laufwerk bzw. die Freigabe des Pfads (unabhängig vom Ordner selbst)?</summary>
    public static bool VolumeAvailable(string fullPath)
    {
        string? root = Path.GetPathRoot(Plain(fullPath));
        if (string.IsNullOrEmpty(root)) return false;
        try { return Directory.Exists(root); }
        catch { return false; }
    }

    /// <summary>Volume-ID („\\?\Volume{…}\“) des Laufwerks des Pfads; null, wenn es fehlt oder keine hat (Netzwerk). Gleiche Abfrage wie beim Merken der ID.</summary>
    public static unsafe string? VolumeIdOf(string fullPath)
    {
        string p = Plain(fullPath);
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        string? root = Path.GetPathRoot(p);
        if (string.IsNullOrEmpty(root)) return null;
        if (!root.EndsWith('\\')) root += "\\";
        char* buf = stackalloc char[128];
        try { return Disks.Native.GetVolumeNameForVolumeMountPoint(root, buf, 128) ? new string(buf) : null; }
        catch { return null; }
    }

    /// <summary>Gleiche Volume-ID (abschließender Trenner und Groß-/Kleinschreibung egal)?</summary>
    public static bool SameVolumeId(string? a, string? b) =>
        a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Datenträger-Seriennummer + Datei-Index, um Aliase zu erkennen (Netzlaufwerk, subst, Verknüpfung); null, wenn nicht ermittelbar.</summary>
    internal static (uint Volume, ulong Index)? FolderIdentity(string fullPath)
    {
        try
        {
            using var h = SyncNative.CreateFile(Long(fullPath), 0, SyncNative.FILE_SHARE_ALL, 0, SyncNative.OPEN_EXISTING, SyncNative.FILE_FLAG_BACKUP_SEMANTICS, 0);
            if (h.IsInvalid) return null;
            if (!SyncNative.GetFileInformationByHandle(h, out var info)) return null;
            ulong index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
            if (index == 0) return null; // manche Dateisysteme (FAT über Netz) liefern keinen Index
            return (info.VolumeSerialNumber, index);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Liegt <paramref name="inner"/> in <paramref name="outer"/> (oder ist gleich), auch über Aliase? Nach Pfadtext, dann nach echten Pfaden (subst, Verbindungspunkt, Link aufgelöst)
    /// und, liegt eine Seite im Netzwerk, nach der Ordnerkennung von outer gegen inner und dessen Elternordner. relative gilt unterhalb von outer.
    /// </summary>
    internal static bool TryGetRelativeResolved(string outer, string inner, out string relative)
    {
        if (TryGetRelative(outer, inner, out relative)) return true;
        string? fo = FinalPath(outer), fi = FinalPath(inner);
        if (fo != null && fi != null && TryGetRelative(fo, fi, out relative)) return true;
        relative = "";
        string o = fo ?? Plain(outer), p = fi ?? Plain(inner);
        if (!IsNetwork(o) && !IsNetwork(p)) return false;
        // Kennungen nur im Netzwerk: lokal reichen die echten Pfade, und geklonte Laufwerke können gleiche Kennungen haben
        var id = FolderIdentity(outer);
        if (id == null) return false;
        string rest = "";
        while (true)
        {
            if (FolderIdentity(p) == id)
            {
                relative = rest;
                return true;
            }
            string trimmed = Path.TrimEndingDirectorySeparator(p);
            string? parent = Path.GetDirectoryName(trimmed);
            if (string.IsNullOrEmpty(parent) || parent.Length >= trimmed.Length) return false;
            string name = Path.GetFileName(trimmed);
            rest = rest.Length == 0 ? name : name + "\\" + rest;
            p = parent;
        }
    }

    /// <summary>Echter Pfad eines Ordners ohne \\?\ (Verknüpfungen, subst- und Netzlaufwerke aufgelöst); fehlt er, wird der nächste vorhandene Elternordner aufgelöst und der Rest angehängt.</summary>
    internal static string? FinalPath(string fullPath)
    {
        string p = Plain(fullPath);
        string rest = "";
        for (int guard = 0; guard < 512; guard++)
        {
            string? f = FinalPathOf(p);
            if (f != null) return rest.Length == 0 ? f : Combine(f, rest);
            string trimmed = Path.TrimEndingDirectorySeparator(p);
            string? parent = Path.GetDirectoryName(trimmed);
            if (string.IsNullOrEmpty(parent) || parent.Length >= trimmed.Length) return null;
            string name = Path.GetFileName(trimmed);
            rest = rest.Length == 0 ? name : name + "\\" + rest;
            p = parent;
        }
        return null;
    }

    private static unsafe string? FinalPathOf(string path)
    {
        try
        {
            using var h = SyncNative.CreateFile(Long(path), 0, SyncNative.FILE_SHARE_ALL, 0, SyncNative.OPEN_EXISTING, SyncNative.FILE_FLAG_BACKUP_SEMANTICS, 0);
            if (h.IsInvalid) return null;
            char* buf = stackalloc char[1024];
            uint n = SyncNative.GetFinalPathNameByHandle(h, buf, 1024, 0); // FILE_NAME_NORMALIZED | VOLUME_NAME_DOS
            if (n == 0 || n >= 1024) return null;
            string s = Plain(new string(buf, 0, (int)n));
            return Path.GetPathRoot(s) == s ? s : Path.TrimEndingDirectorySeparator(s);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Name, unter dem die alte Fassung beim Ersetzen kurz beiseiteliegt; anders als jede Zwischendatei (bei „X.alt“ wäre es die von „X.alt“ gewesen).</summary>
    internal static string AsideNameFor(string name) => TempNameFor(name + ".gimbo-alt");

    /// <summary>Name der Zwischendatei für eine Zieldatei (bei zu langen Namen ein kurzer Zufallsname).</summary>
    internal static string TempNameFor(string name)
    {
        string t = "." + name + TempSuffix;
        if (t.Length <= 255) return t;
        return "." + Guid.NewGuid().ToString("N")[..12] + TempSuffix;
    }

    internal static string ParentOf(string relative)
    {
        int i = relative.LastIndexOf('\\');
        return i < 0 ? "" : relative[..i];
    }

    internal static string NameOf(string relative)
    {
        int i = relative.LastIndexOf('\\');
        return i < 0 ? relative : relative[(i + 1)..];
    }

    internal static int LastError() => Marshal.GetLastPInvokeError();
}

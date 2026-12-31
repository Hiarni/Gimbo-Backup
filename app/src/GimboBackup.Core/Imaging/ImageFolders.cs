using GimboBackup.Core.Disks;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Sync;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>Welche Ordner ein Abbild auslassen darf und auf welchem Volume sie liegen. Relative Pfade zählen immer ab der Wurzel des Volumes („Users\Alex\Downloads“).</summary>
public static class ImageFolders
{
    /// <summary>Mit allem darin gesperrt: ohne sie startet Windows nicht oder ein Konto ist kaputt. „*“ = ein beliebiger Ordner, „…*“ = Anfang des Namens.</summary>
    private static readonly string[][] Locked = Split(
        "Windows", "Boot", "EFI", "Recovery", "$*", "System Volume Information", "Config.Msi", "Documents and Settings",
        @"Program Files\Common Files", @"Program Files\WindowsApps", @"Program Files\ModifiableWindowsApps", @"Program Files\Windows *",
        @"Program Files (x86)\Common Files", @"Program Files (x86)\Windows *",
        @"ProgramData\Microsoft", @"ProgramData\Packages", @"Users\Default", @"Users\All Users",
        @"Users\*\AppData\Local\Microsoft\Windows", @"Users\*\AppData\Local\Microsoft\Credentials", @"Users\*\AppData\Local\Microsoft\Vault",
        @"Users\*\AppData\Roaming\Microsoft\Windows", @"Users\*\AppData\Roaming\Microsoft\Protect", @"Users\*\AppData\Roaming\Microsoft\Crypto",
        @"Users\*\AppData\Roaming\Microsoft\Credentials", @"Users\*\AppData\Roaming\Microsoft\Vault", @"Users\*\AppData\Roaming\Microsoft\SystemCertificates");

    /// <summary>Nur als Ganzes gesperrt, ein Ordner darin geht.</summary>
    private static readonly string[][] OnlyInside = Split(
        "Program Files", "Program Files (x86)", "ProgramData", "Users", @"Users\*", @"Users\*\AppData", @"Users\*\AppData\*",
        @"Users\*\AppData\*\Microsoft", @"Users\*\AppData\Local\Packages");

    /// <summary>Üblicher Ort bekannter Cloud-Programme. Andere erkennt <see cref="IsCloudFolder"/> am Kennzeichen, das Windows ihren Ordnern gibt.</summary>
    private static readonly string[][] Cloud = Split(@"Users\*\OneDrive*", @"Users\*\Dropbox*", @"Users\*\iCloudDrive*", @"Users\*\Nextcloud*", @"Users\*\ownCloud*");

    private static string[][] Split(params string[] paths) => paths.Select(p => p.Split('\\')).ToArray();

    public enum Verdict
    {
        Ok,
        /// <summary>Kein Ordner auf dem Volume („..“, leer, mit Laufwerk).</summary>
        Invalid,
        /// <summary>Das ganze Laufwerk.</summary>
        Root,
        /// <summary>Windows braucht ihn samt Inhalt.</summary>
        Locked,
        /// <summary>Nur Ordner darin.</summary>
        OnlyInside,
        /// <summary>Wird mit einer Cloud abgeglichen: nach dem Wiederherstellen leer, hielte das Cloud-Programm die Dateien für gelöscht und löschte sie auch dort.</summary>
        Cloud,
    }

    /// <summary>Darf dieser Ordner (relativ zur Wurzel des Volumes) fehlen? <paramref name="windows"/>: Windows-Ordner auf diesem Volume, falls er anders heißt.</summary>
    public static Verdict Judge(string relative, string? windows = null)
    {
        var parts = relative.Trim().Trim('\\').Split('\\');
        if (parts is [""]) return Verdict.Root;
        // Punkte und Leerzeichen am Ende schluckt Windows: „Windows.“ wäre sonst an der Liste vorbei derselbe Ordner
        if (relative.StartsWith('\\') || parts.Any(p => p.Length == 0 || p.TrimEnd('.', ' ') != p || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return Verdict.Invalid;
        var own = windows is { Length: > 0 } ? windows.Trim('\\').Split('\\') : null;
        if (Locked.Any(l => Starts(parts, l)) || (own != null && (Starts(parts, own) || Starts(own, parts)))) return Verdict.Locked;
        if (Cloud.Any(l => Starts(parts, l))) return Verdict.Cloud;
        return OnlyInside.Any(l => l.Length == parts.Length && Starts(parts, l)) ? Verdict.OnlyInside : Verdict.Ok;
    }

    private static bool Starts(string[] path, string[] pattern) => path.Length >= pattern.Length && pattern.Zip(path).All(x => Matches(x.First, x.Second));

    private static bool Matches(string pattern, string name) => pattern.EndsWith('*')
        ? name.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
        : name.Equals(pattern, StringComparison.OrdinalIgnoreCase);

    /// <summary>Begründung für die Oberfläche und das Protokoll; null = erlaubt.</summary>
    public static string? Problem(string folder, Verdict v) => v switch
    {
        Verdict.Ok => null,
        Verdict.Root => L.T($"„{folder}“ ist das ganze Laufwerk. Auslassen geht nur mit einem Ordner darin.", $"“{folder}” is the whole drive. Only a folder on it can be skipped."),
        Verdict.Locked => L.T($"„{folder}“ kann nicht ausgelassen werden: Windows braucht den Ordner, um nach dem Wiederherstellen zu starten.",
                              $"“{folder}” cannot be skipped: Windows needs this folder to start after a restore."),
        Verdict.OnlyInside => L.T($"„{folder}“ kann nicht als Ganzes ausgelassen werden, Windows braucht Teile davon. Bitte einzelne Ordner darin wählen.",
                                  $"“{folder}” cannot be skipped as a whole, Windows needs parts of it. Please choose individual folders inside it."),
        Verdict.Cloud => L.T($"„{folder}“ wird mit einer Cloud abgeglichen und kann nicht ausgelassen werden: Nach dem Wiederherstellen wäre der Ordner leer, und das Cloud-Programm könnte die Dateien auch online löschen.",
                             $"“{folder}” is synced with a cloud and cannot be skipped: after a restore the folder would be empty, and the cloud program could delete the files online as well."),
        _ => L.T($"„{folder}“ ist kein gültiger Ordner.", $"“{folder}” is not a valid folder."),
    };

    /// <summary>Volume und relativer Pfad eines Ordners. Zuerst über die gemerkte Kennung (Buchstaben können getauscht sein); gibt es das Volume nicht mehr, über den Buchstaben.
    /// <paramref name="byLetter"/> false (Aufgabe nennt ihre Laufwerke einzeln): dann nur über die Kennung, sonst träfe es bei einem abgesteckten Laufwerk das nächste mit seinem Buchstaben.</summary>
    public static (VolumeInfo Volume, string Relative)? Locate(ImageFolder folder, IReadOnlyList<VolumeInfo> volumes, bool byLetter = true)
    {
        string path = SyncPaths.Plain(folder.Path);
        var known = folder.VolumeId is { Length: > 0 } id ? volumes.FirstOrDefault(v => v.GuidPath.Equals(id, StringComparison.OrdinalIgnoreCase)) : null;
        var byPath = volumes.SelectMany(v => v.MountPoints.Select(m => (Volume: v, Mount: m)))
            .Where(x => SyncPaths.TryGetRelative(x.Mount, path, out _)).OrderByDescending(x => x.Mount.Length).ToList();
        if (known != null)
        {
            if (folder.InVolume is { Length: > 0 } inside) return (known, inside);
            string? mount = byPath.FirstOrDefault(x => x.Volume == known).Mount ?? Path.GetPathRoot(path);
            return mount != null && SyncPaths.TryGetRelative(mount, path, out string r) ? (known, r) : null;
        }
        if (byPath.Count == 0 || (!byLetter && folder.VolumeId is { Length: > 0 })) return null;
        SyncPaths.TryGetRelative(byPath[0].Mount, path, out string rel);
        return (byPath[0].Volume, rel);
    }

    /// <summary>Wirklicher Ort eines gewählten Ordners (Verknüpfungen und kurze Namen aufgelöst); fragt das Laufwerk.</summary>
    public static string RealPath(string folder) => SyncPaths.FinalPath(folder) ?? folder;

    /// <summary>Kennung des Volumes, auf dem der Ordner wirklich liegt (auch bei einem im Ordner eingehängten Laufwerk); null, wenn nicht ermittelbar.</summary>
    public static string? VolumeOf(string folder) => Native.VolumeGuidForPath(folder);

    /// <summary>Pfad ab dem Einhängepunkt des Volumes; null, wenn nicht ermittelbar.</summary>
    public static string? InVolume(string folder) =>
        Native.VolumeRootForPath(folder) is { } mount && SyncPaths.TryGetRelative(mount, folder, out string rel) && rel.Length > 0 ? rel : null;

    /// <summary>Gleicht ein Cloud-Programm den Ordner, einen darüber oder einen darin ab? Fragt Windows nach den angemeldeten Cloud-Ordnern und das Laufwerk nach dem Kennzeichen.</summary>
    public static bool IsCloudFolder(string folder) =>
        TouchesCloud(folder, CloudRoots()) ||
        Path.GetPathRoot(folder) is { Length: > 0 } root && ImageFolderFiles.OnCloud(root, folder[root.Length..].Trim('\\'));

    internal static bool TouchesCloud(string folder, IEnumerable<string> roots) =>
        roots.Any(r => SyncPaths.TryGetRelative(r, folder, out _) || SyncPaths.TryGetRelative(folder, r, out _));

    /// <summary>Bei Windows angemeldete Cloud-Ordner aller Konten (OneDrive, Dropbox, iCloud, Nextcloud und andere).</summary>
    internal static List<string> CloudRoots()
    {
        var result = new List<string>();
        try
        {
            using var all = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager");
            foreach (var name in all?.GetSubKeyNames() ?? [])
            {
                using var users = all!.OpenSubKey(name + @"\UserSyncRoots");
                foreach (var sid in users?.GetValueNames() ?? [])
                    if (users!.GetValue(sid) is string path && Path.IsPathFullyQualified(path)) result.Add(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // nicht lesbar: Name und Kennzeichen am Ordner bleiben
        }
        return result;
    }

    /// <summary>Windows-Ordner auf diesem Volume, wenn das laufende Windows darauf liegt.</summary>
    public static string? WindowsOn(VolumeInfo v) =>
        v.IsWindows && SyncPaths.TryGetRelative(v.Letter + "\\", Environment.GetFolderPath(Environment.SpecialFolder.Windows), out string rel) ? rel : null;

    /// <summary>Erlaubte Ordner je Volume (Kennung → relative Pfade, ohne ineinanderliegende); Abgelehntes und nicht Gefundenes steht in <paramref name="problems"/>.</summary>
    /// <param name="cloudRoots">Angemeldete Cloud-Ordner (<see cref="CloudRoots"/>): seit dem Wählen kann einer dazugekommen sein.</param>
    public static Dictionary<string, List<string>> Resolve(IEnumerable<ImageFolder> folders, IReadOnlyList<VolumeInfo> volumes, List<string> problems, IReadOnlyList<string> cloudRoots, bool byLetter = true)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in folders)
        {
            if (Locate(f, volumes, byLetter) is not { } at)
            {
                problems.Add(L.T($"„{f.Path}“ liegt auf keinem angeschlossenen Laufwerk, ausgelassen wird dafür nichts.", $"“{f.Path}” is not on any connected drive, nothing is skipped for it."));
                continue;
            }
            // am heutigen Laufwerksbuchstaben vergleichen, nicht am gespeicherten
            bool cloud = at.Volume.MountPoints.Any(m => TouchesCloud(SyncPaths.Combine(m, at.Relative), cloudRoots));
            if (Problem(f.Path, cloud ? Verdict.Cloud : Judge(at.Relative, WindowsOn(at.Volume))) is { } why)
            {
                problems.Add(why + L.T(" Er wird mitgesichert.", " It is backed up."));
                continue;
            }
            if (!result.TryGetValue(at.Volume.GuidPath, out var list)) result[at.Volume.GuidPath] = list = [];
            if (list.Exists(x => SyncPaths.TryGetRelative(x, at.Relative, out _))) continue;
            list.RemoveAll(x => SyncPaths.TryGetRelative(at.Relative, x, out _));
            list.Add(at.Relative);
        }
        return result;
    }

    /// <summary>Hinweis vor dem Wiederherstellen; null, wenn nichts fehlt.</summary>
    public static string? Notice(DiskImage disk, PartitionImage? part)
    {
        var names = Names(part != null ? [part] : disk.Partitions);
        if (names.Count == 0) return null;
        string list = string.Join(Environment.NewLine, names.Take(10)) + (names.Count > 10 ? Environment.NewLine + L.T($"und {names.Count - 10} weitere", $"and {names.Count - 10} more") : "");
        return names.Count == 1
            ? L.T($"In dieser Sicherung fehlt 1 Ordner. Er wurde ausgelassen und ist danach leer:{Environment.NewLine}{list}", $"1 folder is missing from this backup. It was skipped and will be empty afterwards:{Environment.NewLine}{list}")
            : L.T($"In dieser Sicherung fehlen {names.Count} Ordner. Sie wurden ausgelassen und sind danach leer:{Environment.NewLine}{list}", $"{names.Count} folders are missing from this backup. They were skipped and will be empty afterwards:{Environment.NewLine}{list}");
    }

    /// <summary>Ausgelassene Ordner mit dem Laufwerk zur Zeit der Sicherung („C:\Users\Alex\Downloads“).</summary>
    public static List<string> Names(IEnumerable<PartitionImage> parts) =>
        parts.SelectMany(p => (p.SkippedFolders ?? []).Select(f => (p.Letter is { Length: > 0 } l ? l.TrimEnd('\\') : p.Label ?? "") + "\\" + f.Path)).ToList();

    /// <summary>Leere, ungültige und doppelte Einträge entfernen (Datei kann von Hand geändert sein).</summary>
    public static List<ImageFolder> Clean(IEnumerable<ImageFolder?>? folders)
    {
        var result = new List<ImageFolder>();
        foreach (var f in folders ?? [])
            if (f != null && FolderExclusions.Clean([f.Path]) is [var path] && !result.Exists(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && string.Equals(r.VolumeId ?? f.VolumeId, f.VolumeId ?? r.VolumeId, StringComparison.OrdinalIgnoreCase)))
                result.Add(new ImageFolder
                {
                    Path = path, VolumeId = f.VolumeId,
                    InVolume = f.InVolume is { Length: > 0 } inside && FolderExclusions.Clean([@"C:\" + inside]) is [var full] ? full[3..] : null,
                });
        return result;
    }
}

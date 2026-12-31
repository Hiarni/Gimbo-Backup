using System.Runtime.InteropServices;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>Ausgelassene Ordner im Abbild: beim Sichern die Lage ihrer Dateien (deren Cluster gelten als frei), nach dem Zurückschreiben die nun inhaltslosen Einträge löschen.
/// Verknüpfungen wird nie gefolgt: weder beim Auslassen noch beim Löschen darf etwas außerhalb des Ordners getroffen werden.</summary>
internal static unsafe class ImageFolderFiles
{
    private readonly record struct Entry(string Name, bool IsFolder, bool IsLink, bool IsCloud, long Size);

    /// <summary>Was in einem Ordner ausgelassen wurde.</summary>
    internal sealed class Skipped
    {
        public readonly List<ClusterRange> Extents = new();
        public long Files;
        /// <summary>Feste Verknüpfungen: der Inhalt gehört vielleicht auch zu einer Datei außerhalb und bleibt deshalb im Abbild.</summary>
        public long Linked;
        /// <summary>Nicht abfragbar (Ordner oder Datei), wird mitgesichert.</summary>
        public long Unknown;
        /// <summary>Darin gleicht ein Cloud-Programm ab: der ganze Ordner darf nicht ausgelassen werden (<see cref="ImageFolders.Verdict.Cloud"/>).</summary>
        public bool Cloud;
    }

    /// <summary>Ist jeder Teil des Pfads ein echter Ordner (keine Verknüpfung)? null = ja, sonst der Win32-Fehler, bei einer Verknüpfung oder Datei ERROR_REQUEST_ABORTED.</summary>
    internal static int? Unusable(string root, string relative)
    {
        string at = root.TrimEnd('\\');
        foreach (var part in relative.Split('\\'))
        {
            at += "\\" + part;
            SyncNative.Win32FindData d;
            nint h = SyncNative.FindFirstFileEx(at, 1, &d, 0, 0, 0);
            if (h == -1) return Marshal.GetLastPInvokeError();
            SyncNative.FindClose(h);
            // kurzer Name („PROGRA~1“) käme an der Sperrliste vorbei
            if ((d.Attributes & (uint)FileAttributes.Directory) == 0 || IsLink(d) || !new string(d.FileName).Equals(part, StringComparison.OrdinalIgnoreCase))
                return SyncNative.ERROR_REQUEST_ABORTED;
        }
        return null;
    }

    private static bool IsLink(in SyncNative.Win32FindData d) =>
        (d.Attributes & (uint)FileAttributes.ReparsePoint) != 0 && SyncScanner.IsLinkLike(d.Reserved0);

    /// <summary>IO_REPARSE_TAG_CLOUD samt den 16 Spielarten: Ordner und Dateien, die ein Cloud-Programm verwaltet.</summary>
    internal static bool IsCloudTag(uint tag) => (tag & 0xFFFF0FFF) == 0x9000001A;

    private static bool IsCloud(in SyncNative.Win32FindData d) => (d.Attributes & (uint)FileAttributes.ReparsePoint) != 0 && IsCloudTag(d.Reserved0);

    /// <summary>Verwaltet ein Cloud-Programm den Ordner oder einen darüber?</summary>
    internal static bool OnCloud(string root, string relative)
    {
        string at = root.TrimEnd('\\');
        foreach (var part in relative.Split('\\'))
        {
            at += "\\" + part;
            SyncNative.Win32FindData d;
            nint h = SyncNative.FindFirstFileEx(at, 1, &d, 0, 0, 0);
            if (h == -1) return false;
            SyncNative.FindClose(h);
            if (IsCloud(d)) return true;
        }
        return false;
    }

    /// <summary>Einträge eines Ordners; false, wenn er nicht (ganz) lesbar ist.</summary>
    private static bool List(string folder, List<Entry> output)
    {
        output.Clear();
        SyncNative.Win32FindData d;
        nint h = SyncNative.FindFirstFileEx(folder + "\\*", 1, &d, 0, 0, 2 /* FIND_FIRST_EX_LARGE_FETCH */);
        if (h == -1) return Marshal.GetLastPInvokeError() == SyncNative.ERROR_FILE_NOT_FOUND;
        try
        {
            do
            {
                string name = new(d.FileName);
                if (name is "." or "..") continue;
                output.Add(new Entry(name, (d.Attributes & (uint)FileAttributes.Directory) != 0, IsLink(d), IsCloud(d), ((long)d.SizeHigh << 32) | d.SizeLow));
            } while (SyncNative.FindNextFile(h, &d));
            return Marshal.GetLastPInvokeError() == 18; // ERROR_NO_MORE_FILES
        }
        finally { SyncNative.FindClose(h); }
    }

    /// <summary>Cluster aller Dateien unter dem Ordner. <paramref name="root"/>: Schattenkopie oder Volume mit „\\?\“-Pfad.</summary>
    internal static Skipped Find(string root, string relative, CancellationToken ct)
    {
        Native.EnsureBackupPrivileges();
        var result = new Skipped { Cloud = OnCloud(root, relative) };
        if (result.Cloud) return result;
        var folders = new Stack<string>();
        folders.Push(root.TrimEnd('\\') + "\\" + relative);
        var entries = new List<Entry>();
        var files = new List<string>();
        while (folders.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            if (!List(folder, entries)) result.Unknown++;
            foreach (var e in entries)
            {
                if (e.IsCloud)
                {
                    result.Cloud = true;
                    return result;
                }
                if (e.IsLink) continue;
                if (e.IsFolder) folders.Push(folder + "\\" + e.Name);
                else if (e.Size > 0) files.Add(folder + "\\" + e.Name);
            }
            if (files.Count >= 4096 || (folders.Count == 0 && files.Count > 0))
            {
                Query(files, result, ct);
                files.Clear();
            }
        }
        return result;
    }

    private static void Query(List<string> files, Skipped result, CancellationToken ct) =>
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8), CancellationToken = ct }, file =>
        {
            List<ClusterRange>? ext = null;
            bool linked = false;
            try { ext = FileExtents.QueryUnlinked(file, out linked); }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
            {
                // nicht abfragbar: der Inhalt wird mitgesichert
            }
            lock (result)
            {
                if (linked) result.Linked++;
                else if (ext == null) result.Unknown++;
                else
                {
                    result.Files++;
                    result.Extents.AddRange(ext);
                }
            }
        });

    /// <summary>Leert den Ordner, er selbst bleibt. Rückgabe: Zahl der Einträge, die sich nicht löschen ließen.</summary>
    internal static long Empty(string root, string relative, Action<long>? deleted, CancellationToken ct)
    {
        Native.EnsureBackupPrivileges();
        long failed = 0, done = 0;
        // Ordner zweimal: erst Inhalt, dann er selbst
        var stack = new Stack<(string Path, bool Leave)>();
        string top = root.TrimEnd('\\') + "\\" + relative;
        stack.Push((top, false));
        var entries = new List<Entry>();
        while (stack.TryPop(out var at))
        {
            ct.ThrowIfCancellationRequested();
            if (at.Leave)
            {
                if (!Delete(at.Path)) failed++;
                continue;
            }
            if (at.Path != top) stack.Push((at.Path, true));
            if (!List(at.Path, entries)) failed++;
            foreach (var e in entries)
            {
                string path = at.Path + "\\" + e.Name;
                if (e.IsFolder && !e.IsLink) stack.Push((path, false));
                else if (!Delete(path)) failed++;
                else if (++done % 512 == 0) deleted?.Invoke(done);
            }
        }
        return failed;
    }

    /// <summary>Löscht den Eintrag selbst (bei Verknüpfungen nie das Ziel), auch schreibgeschützte.</summary>
    private static bool Delete(string path)
    {
        const uint delete = 0x00010000;
        using var h = SyncNative.CreateFile(path, delete, SyncNative.FILE_SHARE_ALL, 0, SyncNative.OPEN_EXISTING,
            SyncNative.FILE_FLAG_BACKUP_SEMANTICS | SyncNative.FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) return Marshal.GetLastPInvokeError() is SyncNative.ERROR_FILE_NOT_FOUND or SyncNative.ERROR_PATH_NOT_FOUND;
        uint flags = 0x1 | 0x2 | 0x10; // DELETE | POSIX_SEMANTICS | IGNORE_READONLY_ATTRIBUTE
        return SyncNative.SetFileInformationByHandle(h, 21 /* FileDispositionInfoEx */, &flags, sizeof(uint));
    }

    /// <summary>Nach dem Zurückschreiben: ausgelassene Ordner auf der Zielplatte leeren. Bis dahin stehen ihre Dateien mit alter Größe, aber falschem Inhalt da.</summary>
    internal static RestoreResult CleanUp(RestoreResult result, int diskNumber, IReadOnlyList<(PartitionImage Part, long Offset)> parts,
        IProgress<RunProgress>? progress, IRunLog? log, CancellationToken ct = default)
    {
        var open = new List<string>();
        foreach (var (part, offset) in parts)
        {
            if (part.SkippedFolders is not { Count: > 0 } folders) continue;
            var left = new List<string>();
            try
            {
                progress?.Report(new RunProgress(RunPhase.Cleanup, 0, 0));
                string? root = VolumeAt(diskNumber, offset, ct);
                if (root == null)
                {
                    log.Warn(L.T($"Partition {part.Number} ließ sich nicht öffnen, die ausgelassenen Ordner konnten nicht geleert werden.", $"Partition {part.Number} could not be opened, the skipped folders could not be emptied."));
                    open.AddRange(ImageFolders.Names([part]));
                    continue;
                }
                foreach (var f in folders)
                {
                    string name = ImageFolders.Names([new PartitionImage { Letter = part.Letter, Label = part.Label, SkippedFolders = [f] }])[0];
                    // der Stand kann aus fremder Hand sein: dieselbe Sperrliste wie beim Sichern
                    long? failed = ImageFolders.Judge(f.Path) == ImageFolders.Verdict.Ok && Unusable(root, f.Path) == null
                        ? Empty(root, f.Path, n => progress?.Report(new RunProgress(RunPhase.Cleanup, 0, 0, n, 0, name)), ct)
                        : null;
                    if (failed == 0)
                    {
                        log.Info(L.T($"Ausgelassener Ordner geleert: {name}", $"Skipped folder emptied: {name}"));
                        continue;
                    }
                    log.Warn(failed == null
                        ? L.T($"Ausgelassener Ordner nicht gefunden: {name}", $"Skipped folder not found: {name}")
                        : L.T($"Im ausgelassenen Ordner {name} ließen sich {failed:N0} Einträge nicht löschen.", $"{failed:N0} entries in the skipped folder {name} could not be deleted."));
                    left.Add(name);
                }
                WindowsVolumeAllocation.Flush(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                // zurückgeschrieben ist alles: ein Fehler hier darf den Lauf nicht als gescheitert melden
                log.Warn(L.T($"Partition {part.Number}: Ausgelassene Ordner nicht geleert: {ex.Message}", $"Partition {part.Number}: skipped folders not emptied: {ex.Message}"));
                left = ImageFolders.Names([part]);
            }
            open.AddRange(left);
        }
        if (open.Count == 0) return result;
        string list = string.Join(", ", open);
        return result.WithWarning(L.T($" · Nicht geleert: {list}. Dateien darin haben keinen gültigen Inhalt, bitte von Hand löschen.",
                                      $" · Not emptied: {list}. Files in there have no valid content, please delete them by hand."));
    }

    /// <summary>„\\?\Volume{…}\“ der Partition; wartet bis zu 10 s, bis Windows sie nach dem Schreiben wieder einhängt.</summary>
    private static string? VolumeAt(int disk, long offset, CancellationToken ct)
    {
        for (int i = 0; i < 40; i++)
        {
            var v = DiskCatalog.ReadVolumesOnly().FirstOrDefault(x => x.Extents.Any(e => e.Disk == disk && e.Offset == offset));
            if (v is { FileSystem.Length: > 0 }) return v.GuidPath;
            if (ct.WaitHandle.WaitOne(250)) ct.ThrowIfCancellationRequested();
        }
        return null;
    }
}

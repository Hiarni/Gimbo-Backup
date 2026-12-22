using System.Runtime.InteropServices;
using System.Text.Json;
using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Rescue;

/// <summary>Gefundener Sicherungsspeicher; <paramref name="Machine"/> und <paramref name="Latest"/> nur bei unverschlüsselten bekannt, sie unterscheiden gleichnamige Aufgaben mehrerer PCs.</summary>
public sealed record FoundStore(string Folder, string Name, bool Encrypted, string? Machine = null, DateTime? Latest = null);

/// <summary>Findet Sicherungsspeicher in der Rettungsumgebung: zuerst bekannte über die Seriennummer ihres Volumes (Buchstaben sind dort andere), dann alle Laufwerke bis in geringe Tiefe.</summary>
public static partial class StoreFinder
{
    /// <summary>So tief wird auf jedem Laufwerk gesucht (Gimbo legt „Ziel\Gimbo Backup\Aufgabe“ an, das Ziel kann „D:\Users\x\Documents“ sein).</summary>
    private const int MaxDepth = 6;

    /// <summary>Höchstens so viele Ordner je Laufwerk: die größere Tiefe darf die Suche auf vollen Platten nicht minutenlang machen.</summary>
    private const int MaxDirs = 20_000;

    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information", "$WinREAgent",
        "Recovery", "PerfLogs", "AppData", "node_modules", ".git", "$SysReset", "$Windows.~BT", "$Windows.~WS", "Config.Msi",
    };

    public static List<FoundStore> Find(RescueConfig? config, CancellationToken ct = default)
    {
        var found = new List<FoundStore>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string folder, string? name)
        {
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (!seen.Add(folder) || !Repository.Exists(folder)) return;
            found.Add(Describe(folder, name ?? Path.GetFileName(folder)));
        }

        var roots = new List<(string Root, uint Serial)>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Network)) continue;
                string root = d.RootDirectory.FullName;
                // Das RAM-Laufwerk der Rettungsumgebung (X:) enthält keine Sicherungen
                if (string.Equals(root, Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase) && IsRescueEnvironment()) continue;
                roots.Add((root, VolumeSerial(root)));
            }
            catch
            {
                // Laufwerk nicht lesbar (gesperrt, ohne Medium)
            }
        }

        if (config != null)
        {
            foreach (var h in config.Stores)
            {
                if (h.VolumeSerial != 0)
                {
                    foreach (var (root, serial) in roots.Where(r => r.Serial == h.VolumeSerial))
                        Add(Path.Combine(root, h.RelativePath), h.JobName);
                }
                else if (h.Path.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    try { if (Directory.Exists(h.Path)) Add(h.Path, h.JobName); } catch { }
                }
            }
        }

        foreach (var (root, _) in roots)
        {
            ct.ThrowIfCancellationRequested();
            Scan(root, f => Add(f, null), ct);
        }
        return found;
    }

    /// <summary>Sucht in einem Ordner (etwa einem verbundenen Netzwerkordner) nach Speichern.</summary>
    public static List<FoundStore> FindIn(string folder, CancellationToken ct = default)
    {
        var list = new List<FoundStore>();
        Scan(folder, f => list.Add(Describe(f, Path.GetFileName(f))), ct);
        return list;
    }

    /// <summary>Liegt in diesem Ordner (etwa der Wurzel eines Volumes) irgendwo ein Sicherungsspeicher oder ein Versionsordner des Abgleichs? Hört beim ersten auf.</summary>
    public static bool HasStore(string folder, CancellationToken ct = default) => HasStore(folder, out _, ct);

    /// <summary>Wie <see cref="HasStore(string, CancellationToken)"/>; ein nicht lesbarer Ordner heißt „nicht prüfbar“ und zählt wie ein Fund (<paramref name="unreadable"/>). Abgebrochen: wirft, statt „keiner“ zu sagen.</summary>
    public static bool HasStore(string folder, out string? unreadable, CancellationToken ct = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool found = false;
        string? denied = null;
        // ohne Budget, Tiefengrenze und ausgelassene Ordner („E:\Sicherung\Windows\…“): hier schützt die Suche Sicherungen vor dem Löschen
        Scan(folder, _ =>
        {
            found = true;
            stop.Cancel();
        }, stop.Token, int.MaxValue, skipSystemDirs: false, maxDepth: int.MaxValue, versions: true, denied: d =>
        {
            denied ??= d;
            stop.Cancel();
        });
        ct.ThrowIfCancellationRequested();
        unreadable = found ? null : denied;
        return found || denied != null;
    }

    /// <summary>Nur für Tests austauschbar (Lesefehler nachstellen).</summary>
    internal static Func<string, IEnumerable<string>> ListDirs = Directory.EnumerateDirectories;

    /// <summary>Nur für Tests austauschbar (Lesefehler nachstellen).</summary>
    internal static Func<string, FileAttributes> Attributes = File.GetAttributes;

    /// <param name="skipSystemDirs">Ordner aus <see cref="SkipDirs"/> auslassen (schnell, für die Suche); Verknüpfungen werden immer ausgelassen.</param>
    /// <param name="versions">Auch ein Versionsordner ist ein Treffer: daran erkennt man einen Ordner-Spiegel, dessen Aufgabe es nicht mehr gibt.</param>
    private static void Scan(string start, Action<string> hit, CancellationToken ct, int budget = MaxDirs, bool skipSystemDirs = true, int maxDepth = MaxDepth, bool versions = false, Action<string>? denied = null)
    {
        // Breite zuerst: reicht das Budget nicht, fehlen nur die tiefsten Ebenen, nicht ganze Teile des Laufwerks
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0 && budget-- > 0)
        {
            if (ct.IsCancellationRequested) return;
            var (dir, depth) = queue.Dequeue();
            if (File.Exists(Path.Combine(dir, RepoFormat.ConfigFile)) || File.Exists(Path.Combine(dir, RepoFormat.ConfigBackupFile))
                || versions && (Path.GetFileName(dir).Equals(Sync.SyncPaths.VersionFolderName, StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(dir, Sync.SyncVersions.MarkerName))))
            {
                hit(dir);
                continue; // in einem Speicher liegen keine weiteren
            }
            if (depth >= maxDepth) continue;
            IEnumerable<string> subs;
            try { subs = ListDirs(dir).ToList(); }
            catch (UnauthorizedAccessException) when (denied != null)
            {
                // Windows-eigene Ordner sind auch für Administratoren zu; Gimbo legt dort nie einen Speicher an
                if (!dir.Contains(@"\System Volume Information", StringComparison.OrdinalIgnoreCase) && !dir.Contains(@"\$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)) denied(dir);
                continue;
            }
            // Lesefehler (Ordner beschädigt): darunter kann ein Speicher liegen; nur ein eben verschwundener Ordner zählt nicht
            catch (IOException) when (denied != null && Directory.Exists(dir)) { denied(dir); continue; }
            catch { continue; }
            foreach (var s in subs)
            {
                if (queue.Count >= budget) break;
                string name = Path.GetFileName(s);
                if (skipSystemDirs && SkipDirs.Contains(name)) continue;
                try
                {
                    if ((Attributes(s) & FileAttributes.ReparsePoint) != 0) continue;
                }
                // wie beim Auflisten: ein Lesefehler heißt „nicht prüfbar“, nur ein eben verschwundener Ordner zählt nicht
                catch (IOException ex) when (denied != null && ex is not FileNotFoundException and not DirectoryNotFoundException)
                {
                    denied(s);
                    continue;
                }
                catch { continue; }
                queue.Enqueue((s, depth + 1));
            }
        }
    }

    /// <summary>Beschreibt einen Speicher: verschlüsselt? Bei offenen Speichern auch PC und Zeit des neuesten Stands.</summary>
    public static FoundStore Describe(string folder, string name)
    {
        if (IsEncrypted(folder)) return new FoundStore(folder, name, true); // verrät seinen PC erst nach dem Kennwort
        var (machine, latest) = PeekLatest(folder);
        return new FoundStore(folder, name, false, machine, latest);
    }

    /// <summary>PC-Name und Zeit (UTC) des neuesten Stands eines unverschlüsselten Speichers, ohne ihn zu öffnen; ist er beschädigt, gilt der nächstältere.</summary>
    internal static (string? Machine, DateTime? Created) PeekLatest(string folder)
    {
        try
        {
            string dir = Path.Combine(folder, RepoFormat.SnapshotsDir);
            if (!Directory.Exists(dir)) return (null, null);
            var ids = Directory.EnumerateFiles(dir, "*" + RepoFormat.SnapshotExt)
                .Select(Path.GetFileNameWithoutExtension)
                .Where(id => id != null && RepoFormat.IsSnapshotId(id))
                .OrderByDescending(id => id, StringComparer.Ordinal)
                .Take(3);
            foreach (var id in ids)
            {
                try
                {
                    byte[] data = File.ReadAllBytes(RepoFormat.SnapshotPath(folder, id!));
                    if (RepoCrypto.IsEnvelope(data)) return (null, null);
                    var m = JsonSerializer.Deserialize(data, GimboJson.Default.SnapshotManifest);
                    if (m == null) continue;
                    return (string.IsNullOrWhiteSpace(m.Machine) ? null : m.Machine.Trim(), Retention.ToUtc(m.Created));
                }
                catch
                {
                    // beschädigt oder gerade geschrieben: den nächstälteren probieren
                }
            }
        }
        catch
        {
            // Ordner nicht lesbar
        }
        return (null, null);
    }

    public static bool IsEncrypted(string folder)
    {
        foreach (var name in new[] { RepoFormat.ConfigFile, RepoFormat.ConfigBackupFile })
        {
            try
            {
                string p = Path.Combine(folder, name);
                if (!File.Exists(p)) continue;
                var cfg = JsonSerializer.Deserialize(File.ReadAllBytes(p), GimboJson.Default.RepoConfig);
                if (cfg != null) return cfg.Encryption != null;
            }
            catch
            {
                // beschädigt: die Sicherungskopie probieren
            }
        }
        return false;
    }

    /// <summary>Läuft das Programm in einer Windows-Vorinstallations- bzw. Wiederherstellungsumgebung (WinPE/WinRE)?</summary>
    public static bool IsRescueEnvironment()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT");
            return k != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Seriennummer des Volumes (0, wenn unbekannt, etwa bei Netzwerkordnern).</summary>
    public static uint VolumeSerial(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal) && !root.StartsWith(@"\\?\", StringComparison.Ordinal)) return 0;
        return GetVolumeInformation(root, null, 0, out uint serial, out _, out _, null, 0) ? serial : 0;
    }

    /// <summary>Volume-Wurzel des Ordners und Pfad darunter; ein Mount-Ordner („C:\Mounts\USB\“) zählt als Wurzel, sonst fände die Rettung den Speicher über Seriennummer und Pfad nicht.</summary>
    public static (string Root, string Relative) VolumeOf(string folder) => SplitAtVolume(folder, Disks.Native.VolumeRootForPath(folder));

    internal static (string Root, string Relative) SplitAtVolume(string folder, string? mountPoint)
    {
        string root = mountPoint != null && (folder + "\\").StartsWith(mountPoint, StringComparison.OrdinalIgnoreCase) ? mountPoint : Path.GetPathRoot(folder) ?? "";
        return (root, folder.Length > root.Length ? folder[root.Length..] : "");
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeInformation(string root, char[]? name, int nameSize, out uint serial, out uint maxComp, out uint flags, char[]? fs, int fsSize);
}

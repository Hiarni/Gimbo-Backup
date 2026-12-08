using System.Runtime.InteropServices;
using System.Text.Json;
using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Rescue;

/// <summary>Ein gefundener Sicherungsspeicher.</summary>
public sealed record FoundStore(string Folder, string Name, bool Encrypted, bool Known);

/// <summary>
/// Findet Sicherungsspeicher in der Rettungsumgebung: zuerst die bekannten (über die Seriennummer ihres Volumes, denn die
/// Laufwerksbuchstaben sind dort andere), dann alle Laufwerke bis in geringe Tiefe.
/// </summary>
public static partial class StoreFinder
{
    /// <summary>So tief wird auf jedem Laufwerk gesucht (Gimbo legt „Ziel\Gimbo Backup\Aufgabe“ an).</summary>
    private const int MaxDepth = 4;

    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information", "$WinREAgent",
        "Recovery", "PerfLogs", "AppData", "node_modules", ".git", "$SysReset", "$Windows.~BT", "$Windows.~WS", "Config.Msi",
    };

    public static List<FoundStore> Find(RescueConfig? config, CancellationToken ct = default)
    {
        var found = new List<FoundStore>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string folder, string? name, bool known)
        {
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (!seen.Add(folder) || !Repository.Exists(folder)) return;
            found.Add(new FoundStore(folder, name ?? Path.GetFileName(folder), IsEncrypted(folder), known));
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
                        Add(Path.Combine(root, h.RelativePath), h.JobName, true);
                }
                else if (h.Path.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    try { if (Directory.Exists(h.Path)) Add(h.Path, h.JobName, true); } catch { }
                }
            }
        }

        foreach (var (root, _) in roots)
        {
            ct.ThrowIfCancellationRequested();
            Scan(root, 0, f => Add(f, null, false), ct);
        }
        return found;
    }

    /// <summary>Sucht in einem Ordner (etwa einem verbundenen Netzwerkordner) nach Speichern.</summary>
    public static List<FoundStore> FindIn(string folder, CancellationToken ct = default)
    {
        var list = new List<FoundStore>();
        Scan(folder, 0, f => list.Add(new FoundStore(f, Path.GetFileName(f), IsEncrypted(f), false)), ct);
        return list;
    }

    /// <summary>Liegt in diesem Ordner (etwa der Wurzel eines Volumes) bis in die übliche Suchtiefe ein Sicherungsspeicher? Hört beim ersten auf.</summary>
    public static bool HasStore(string folder, CancellationToken ct = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool found = false;
        Scan(folder, 0, _ =>
        {
            found = true;
            stop.Cancel();
        }, stop.Token);
        return found;
    }

    private static void Scan(string dir, int depth, Action<string> hit, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        if (File.Exists(Path.Combine(dir, RepoFormat.ConfigFile)) || File.Exists(Path.Combine(dir, RepoFormat.ConfigBackupFile)))
        {
            hit(dir);
            return; // in einem Speicher liegen keine weiteren
        }
        if (depth >= MaxDepth) return;
        IEnumerable<string> subs;
        try { subs = Directory.EnumerateDirectories(dir).ToList(); }
        catch { return; }
        foreach (var s in subs)
        {
            string name = Path.GetFileName(s);
            if (SkipDirs.Contains(name)) continue;
            try
            {
                if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue;
            }
            catch { continue; }
            Scan(s, depth + 1, hit, ct);
        }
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

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeInformation(string root, char[]? name, int nameSize, out uint serial, out uint maxComp, out uint flags, char[]? fs, int fsSize);
}

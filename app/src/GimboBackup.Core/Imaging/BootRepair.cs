using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>Mit neuen IDs findet der Startmanager (BCD) Windows nicht mehr: bcdboot legt die Starteinträge auf der EFI- bzw. aktiven Partition neu an (auch in der Rettungsumgebung).</summary>
public static class BootRepair
{
    /// <summary>Repariert, wenn die Platte ein Windows enthält. Gescheitert heißt: Windows liegt darauf, startet aber so nicht (Grund im Protokoll).</summary>
    public static BootRepairOutcome TryRepair(int diskNumber, DiskImage image, IRunLog? log)
    {
        bool gpt = RestoreLayout.ParseStyle(image.Style) == DiskStyle.Gpt;
        var mounted = new List<string>();
        var warned = new HashSet<PartitionImage>();
        try
        {
            string? Mount(PartitionImage p)
            {
                string? root = MountPartition(diskNumber, p.Offset, mounted);
                if (root == null && warned.Add(p))
                    log.Warn(L.T($"Startreparatur: Partition {p.Number} ließ sich nicht einhängen. Liegt darauf ein Windows, startet es vielleicht nicht.",
                                 $"Boot repair: partition {p.Number} could not be mounted. If it contains Windows, it may not boot."));
                return root;
            }
            var win = FindWindows(image, Mount);
            if (win == null) return BootRepairOutcome.NotNeeded;
            var sys = gpt ? image.Partitions.FirstOrDefault(p => p.Role == "Efi") : image.Partitions.FirstOrDefault(p => p.MbrActive) ?? win;
            if (sys == null)
            {
                log.Warn(L.T("Startreparatur: keine EFI-Partition gefunden.", "Boot repair: no EFI partition found."));
                return BootRepairOutcome.Failed;
            }
            string? winRoot = MountPartition(diskNumber, win.Offset, mounted);
            string? sysRoot = sys.Offset == win.Offset ? winRoot : MountPartition(diskNumber, sys.Offset, mounted);
            if (winRoot == null || sysRoot == null)
            {
                log.Warn(L.T("Startreparatur: Partitionen ließen sich nicht einhängen.", "Boot repair: partitions could not be mounted."));
                return BootRepairOutcome.Failed;
            }
            string[] args = [Path.Combine(winRoot, "Windows"), "/s", sysRoot.TrimEnd('\\'), "/f", gpt ? "UEFI" : "BIOS"];
            ToolResult r = null!;
            foreach (string exe in Tools(winRoot, StoreFinder.IsRescueEnvironment()))
            {
                r = SystemTools.RunAsync(exe, args, TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
                if (r.Ok) break;
            }
            if (r.Ok) log.Info(L.T("Windows-Start (BCD) für die neuen IDs eingerichtet.", "Windows boot (BCD) set up for the new IDs."));
            else log.Warn(L.T($"Startreparatur mit bcdboot fehlgeschlagen: {r.Output.Trim()}", $"Boot repair with bcdboot failed: {r.Output.Trim()}"));
            if (!r.Ok) return BootRepairOutcome.Failed;
            var others = OtherWindows(image, win, Mount);
            if (others.Count == 0) return BootRepairOutcome.Repaired;
            string list = string.Join(", ", others.Select(p => p.Number));
            log.Warn(L.T($"Startreparatur: eingerichtet wurde nur das Windows auf Partition {win.Number}. Weiteres Windows auf Partition {list}: dort in Windows „bcdboot <Laufwerk>:\\Windows“ ausführen, damit es wieder im Startmenü steht.",
                         $"Boot repair: only Windows on partition {win.Number} was set up. Another Windows on partition {list}: run “bcdboot <drive>:\\Windows” to get it back into the boot menu."));
            return BootRepairOutcome.OnlyFirst;
        }
        catch (Exception ex)
        {
            log.Warn(L.T($"Startreparatur fehlgeschlagen: {ex.Message}", $"Boot repair failed: {ex.Message}"));
            return BootRepairOutcome.Failed;
        }
        finally
        {
            foreach (var m in mounted) Native.DeleteVolumeMountPoint(m);
        }
    }

    /// <summary>IsWindows trägt nur das beim Sichern laufende Windows: ein anderes (zweite Platte, umgesteckt) an seinen Dateien erkennen, sofern die Platte überhaupt starten könnte.</summary>
    internal static PartitionImage? FindWindows(DiskImage image, Func<PartitionImage, string?> mount)
    {
        if (image.Partitions.FirstOrDefault(p => p.IsWindows) is { } known) return known;
        if (!image.Partitions.Any(p => p.Role == "Efi" || p.MbrActive)) return null;
        return image.Partitions.FirstOrDefault(p => HasWindows(p, mount));
    }

    /// <summary>Weitere Windows auf derselben Platte: deren Starteinträge zeigen noch auf die alten IDs.</summary>
    internal static List<PartitionImage> OtherWindows(DiskImage image, PartitionImage repaired, Func<PartitionImage, string?> mount) =>
        image.Partitions.Where(p => p != repaired && HasWindows(p, mount)).ToList();

    private static bool HasWindows(PartitionImage p, Func<PartitionImage, string?> mount) =>
        p.Role == "Basic" && string.Equals(p.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase)
        && mount(p) is { } root && new[] { "winload.efi", "winload.exe" }.Any(f => File.Exists(Path.Combine(root, @"Windows\System32", f)));

    /// <summary>Welche bcdboot.exe in welcher Reihenfolge. Das des wiederhergestellten Windows passt zu dessen Startdateien, kommt aber aus dem Abbild:
    /// im laufenden Windows liefe es mit Adminrechten auf diesem PC, darum dort nur das eigene. Zweites: anderes Prozessor-Format (ARM64-Windows in der x64-Rettung).</summary>
    internal static IEnumerable<string> Tools(string winRoot, bool rescue)
    {
        string own = Path.Combine(winRoot, @"Windows\System32\bcdboot.exe");
        if (rescue && File.Exists(own)) yield return own;
        yield return SystemTools.Path("bcdboot.exe");
    }

    /// <summary>Gescheiterte oder unvollständige Startreparatur: Daten vollständig, aber (ein) Windows startet nicht; darf nicht als „Fertig, alles gleich“ erscheinen.</summary>
    public static RestoreResult Apply(RestoreResult result, BootRepairOutcome outcome, bool vhdx = false)
    {
        if (outcome is not (BootRepairOutcome.Failed or BootRepairOutcome.OnlyFirst) || result.Outcome == RunOutcome.Failed) return result;
        return new RestoreResult
        {
            Outcome = RunOutcome.Warning,
            BytesWritten = result.BytesWritten,
            VerifiedBytes = result.VerifiedBytes,
            VerifyErrors = result.VerifyErrors,
            Duration = result.Duration,
            Summary = result.Summary + (outcome == BootRepairOutcome.OnlyFirst
                ? L.T(" · Es liegt noch ein zweites Windows darauf, das so vielleicht nicht startet (Einzelheiten im Protokoll).",
                      " · There is a second Windows on it that may not boot as it is (details in the log).")
                : vhdx
                ? L.T(" · Windows-Start nicht eingerichtet – die Daten sind vollständig, aber Windows startet aus dieser VHDX so nicht (Einzelheiten im Protokoll).",
                      " · Windows boot not set up – the data is complete, but Windows will not boot from this VHDX as it is (details in the log).")
                : L.T(" · Windows-Start nicht eingerichtet – die Daten sind vollständig, aber Windows startet von dieser Platte so nicht (Einzelheiten im Protokoll).",
                      " · Windows boot not set up – the data is complete, but Windows will not boot from this disk as it is (details in the log).")),
        };
    }

    /// <summary>Hängt das Volume an diesem Offset unter einem freien Laufwerksbuchstaben ein (oder nutzt seinen vorhandenen).</summary>
    private static string? MountPartition(int disk, long offset, List<string> mounted)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            var v = DiskCatalog.ReadVolumesOnly().FirstOrDefault(x => x.Extents.Any(e => e.Disk == disk && e.Offset == offset));
            if (v != null)
            {
                if (v.Letter != null) return v.Letter + "\\";
                string? free = FreeLetter();
                if (free == null) return null;
                if (Native.SetVolumeMountPoint(free, v.GuidPath))
                {
                    mounted.Add(free);
                    return free;
                }
            }
            Thread.Sleep(250);
        }
        return null;
    }

    private static string? FreeLetter()
    {
        uint used = Native.GetLogicalDrives();
        for (int i = 25; i >= 3; i--) // von Z: abwärts, wie Windows-Werkzeuge
            if ((used & (1u << i)) == 0) return (char)('A' + i) + ":\\";
        return null;
    }
}

public enum BootRepairOutcome
{
    /// <summary>Kein Windows auf der Platte, nichts zu tun.</summary>
    NotNeeded,

    Repaired,

    /// <summary>Eingerichtet ist nur ein Windows, auf der Platte liegen weitere.</summary>
    OnlyFirst,

    /// <summary>Windows liegt darauf, die Starteinträge ließen sich aber nicht anlegen.</summary>
    Failed,
}

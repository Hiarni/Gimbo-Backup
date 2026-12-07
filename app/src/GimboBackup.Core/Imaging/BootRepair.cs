using System.Diagnostics;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>
/// Windows-Start nach einer Wiederherstellung mit neuen IDs reparieren: Der Startmanager (BCD) verweist über Datenträger- und
/// Partitions-GUIDs auf die Windows-Partition; mit neuen IDs findet er sie nicht mehr. bcdboot legt die Starteinträge auf der
/// EFI-Partition (GPT) bzw. der aktiven Partition (MBR) neu an. Läuft auch in der Rettungsumgebung (bcdboot ist dort enthalten).
/// </summary>
public static class BootRepair
{
    /// <summary>Repariert, wenn die Platte ein Windows enthält. false, wenn nichts zu tun war oder es scheiterte (steht im Protokoll).</summary>
    public static bool TryRepair(int diskNumber, DiskImage image, IRunLog? log)
    {
        var win = image.Partitions.FirstOrDefault(p => p.IsWindows);
        if (win == null) return false;
        bool gpt = RestoreLayout.ParseStyle(image.Style) == DiskStyle.Gpt;
        var sys = gpt ? image.Partitions.FirstOrDefault(p => p.Role == "Efi") : image.Partitions.FirstOrDefault(p => p.MbrActive) ?? win;
        if (sys == null)
        {
            log.Warn(L.T("Startreparatur: keine EFI-Partition gefunden.", "Boot repair: no EFI partition found."));
            return false;
        }
        var mounted = new List<string>();
        try
        {
            string? winRoot = MountPartition(diskNumber, win.Offset, mounted);
            string? sysRoot = sys.Offset == win.Offset ? winRoot : MountPartition(diskNumber, sys.Offset, mounted);
            if (winRoot == null || sysRoot == null)
            {
                log.Warn(L.T("Startreparatur: Partitionen ließen sich nicht einhängen.", "Boot repair: partitions could not be mounted."));
                return false;
            }
            string bcdboot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "bcdboot.exe");
            var psi = new ProcessStartInfo(bcdboot)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add(Path.Combine(winRoot, "Windows"));
            psi.ArgumentList.Add("/s");
            psi.ArgumentList.Add(sysRoot.TrimEnd('\\'));
            psi.ArgumentList.Add("/f");
            psi.ArgumentList.Add(gpt ? "UEFI" : "BIOS");
            using var p = Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(120_000);
            bool ok = p.HasExited && p.ExitCode == 0;
            if (ok) log.Info(L.T("Windows-Start (BCD) für die neuen IDs eingerichtet.", "Windows boot (BCD) set up for the new IDs."));
            else log.Warn(L.T($"Startreparatur mit bcdboot fehlgeschlagen: {output.Trim()}", $"Boot repair with bcdboot failed: {output.Trim()}"));
            return ok;
        }
        catch (Exception ex)
        {
            log.Warn(L.T($"Startreparatur fehlgeschlagen: {ex.Message}", $"Boot repair failed: {ex.Message}"));
            return false;
        }
        finally
        {
            foreach (var m in mounted) Native.DeleteVolumeMountPoint(m);
        }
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

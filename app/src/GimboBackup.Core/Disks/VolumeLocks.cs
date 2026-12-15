using System.Runtime.InteropServices;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Disks;

/// <summary>
/// Sperrt und hängt Volumes aus, bevor roh auf ihre Platte geschrieben wird: Windows lässt Schreibzugriffe auf Sektoren
/// eines eingehängten Volumes sonst nicht zu, und kein Programm darf währenddessen hineinschreiben. Die Sperre gilt, solange
/// das Handle offen ist; Dispose gibt sie frei (danach hängt Windows die Volumes neu ein).
/// </summary>
public sealed unsafe class VolumeLockSet : IDisposable
{
    private readonly List<(string Volume, SafeFileHandle Handle)> _locks = new();

    public IReadOnlyList<string> Locked => _locks.Select(l => l.Volume).ToList();

    /// <summary>
    /// Sperrt das Volume. Lässt es sich nicht sperren (Dateien offen), wird es mit force zwangsweise ausgehängt (offene
    /// Dateien anderer Programme werden ungültig) und erneut gesperrt.
    /// Nach einer neuen Partitionstabelle legt Windows Volumes unter demselben GUID-Pfad teils mehrmals neu an; eine Sperre
    /// auf das alte Gerät schützt das neue nicht. Darum zählt eine Sperre nur, solange ihr Handle noch zum Volume gehört.
    /// </summary>
    public void Lock(string guidPath, string display, bool force, IRunLog? log)
    {
        int existing = _locks.FindIndex(l => string.Equals(l.Volume, guidPath, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            if (StillPresent(_locks[existing].Handle)) return;
            _locks[existing].Handle.Dispose();
            _locks.RemoveAt(existing);
        }
        string dev = Native.VolumeDevicePath(guidPath);
        var h = Native.CreateFile(dev, Native.GENERIC_READ | Native.GENERIC_WRITE, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0, Native.OPEN_EXISTING, 0, 0);
        if (h.IsInvalid)
        {
            int e = Marshal.GetLastPInvokeError();
            // Volume gerade verschwunden (Layout geändert): nichts zu sperren
            if (e is Native.ERROR_FILE_NOT_FOUND or Native.ERROR_PATH_NOT_FOUND or Native.ERROR_NO_SUCH_DEVICE) return;
            throw Native.Error(e, L.T($"Laufwerk {display} lässt sich nicht öffnen", $"Cannot open volume {display}"));
        }
        bool locked = TryLock(h, 5);
        if (!locked && force)
        {
            log.Warn(L.T($"{display} wird noch benutzt, es wird zwangsweise ausgehängt.", $"{display} is in use and is being forcibly dismounted."));
            Native.DeviceIoControl(h, Native.FSCTL_DISMOUNT_VOLUME, null, 0, null, 0, out _, 0);
            locked = TryLock(h, 5);
        }
        if (!locked)
        {
            int e = Marshal.GetLastPInvokeError();
            h.Dispose();
            throw Native.Error(e, L.T($"Laufwerk {display} wird noch benutzt. Bitte Programme schließen, die darauf zugreifen.",
                                      $"Volume {display} is in use. Please close programs that access it."));
        }
        // Gesperrt: aushängen, damit das Dateisystem nichts mehr zwischenspeichert (Handle bleibt gültig, Sperre bleibt)
        Native.DeviceIoControl(h, Native.FSCTL_DISMOUNT_VOLUME, null, 0, null, 0, out _, 0);
        _locks.Add((guidPath, h));
        log.Info(L.T($"{display} gesperrt und ausgehängt.", $"{display} locked and dismounted."));
    }

    /// <summary>Gehört das Handle noch zu einem vorhandenen Volume-Gerät? (Bei einem entfernten Gerät scheitert jede Abfrage.)</summary>
    private static bool StillPresent(SafeFileHandle h)
    {
        if (h.IsClosed || h.IsInvalid) return false;
        byte* buf = stackalloc byte[64];
        if (Native.DeviceIoControl(h, Native.IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, null, 0, buf, 64, out _, 0)) return true;
        // ERROR_MORE_DATA: mehrere Bereiche (gestreut), das Gerät ist aber da
        return Marshal.GetLastPInvokeError() == Native.ERROR_MORE_DATA;
    }

    private static bool TryLock(SafeFileHandle h, int tries)
    {
        for (int i = 0; i < tries; i++)
        {
            if (Native.DeviceIoControl(h, Native.FSCTL_LOCK_VOLUME, null, 0, null, 0, out _, 0)) return true;
            Thread.Sleep(200);
        }
        return false;
    }

    /// <summary>Alle Volumes, die (auch nur teilweise) auf der Platte liegen. beforeWrite: Volumes mit unbekannter Lage brechen ab.</summary>
    public void LockDisk(int diskNumber, bool force, IRunLog? log, bool beforeWrite = true)
    {
        var volumes = DiskCatalog.ReadVolumesOnly();
        // Lage unbekannt: könnte auf dieser Platte liegen und bliebe ungesperrt, also vor dem ersten Schreiben abbrechen.
        // Nicht dabei: CD/DVD, RAM-Disk und das laufende Windows (in der Rettungsumgebung X: im Arbeitsspeicher).
        string? windows = Native.VolumeGuidForPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        if (beforeWrite && UnknownPlacement(volumes, v => Native.GetDriveType(v.GuidPath) is 2 or 3
                                                          && !string.Equals(v.GuidPath, windows, StringComparison.OrdinalIgnoreCase)) is { } unknown)
            throw new IOException(L.T($"Bei Laufwerk {unknown.Display} lässt sich nicht feststellen, auf welcher Platte es liegt. Es wurde nichts geschrieben; bitte das Laufwerk trennen oder auswerfen und erneut versuchen.",
                                      $"Cannot determine which disk volume {unknown.Display} is on. Nothing was written; please disconnect or eject the volume and try again."));
        foreach (var v in volumes)
            if (v.Extents.Any(e => e.Disk == diskNumber))
                Lock(v.GuidPath, v.Display, force, log);
    }

    /// <summary>Erstes Volume mit Dateisystem, das auf einer Platte liegen kann, dessen Lage aber nicht lesbar war (sonst null).</summary>
    // Nur ein eingebundenes Dateisystem kann beim Schreiben Schaden nehmen; ein leerer Kartenleser hat Buchstaben, aber keines
    internal static VolumeInfo? UnknownPlacement(IEnumerable<VolumeInfo> volumes, Func<VolumeInfo, bool> mayBeOnDisk) =>
        volumes.FirstOrDefault(v => v.Extents.Count == 0 && v.FileSystem.Length > 0 && mayBeOnDisk(v));

    public void Dispose()
    {
        foreach (var (_, h) in _locks)
        {
            if (!h.IsClosed) Native.DeviceIoControl(h, Native.FSCTL_UNLOCK_VOLUME, null, 0, null, 0, out _, 0);
            h.Dispose();
        }
        _locks.Clear();
    }
}

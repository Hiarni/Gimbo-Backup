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

    public bool IsLocked(string guidPath) => _locks.Any(l => string.Equals(l.Volume, guidPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Sperrt das Volume. Lässt es sich nicht sperren (Dateien offen), wird es mit force zwangsweise ausgehängt (offene
    /// Dateien anderer Programme werden ungültig) und erneut gesperrt.
    /// </summary>
    public void Lock(string guidPath, string display, bool force, IRunLog? log)
    {
        if (IsLocked(guidPath)) return;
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

    private static bool TryLock(SafeFileHandle h, int tries)
    {
        for (int i = 0; i < tries; i++)
        {
            if (Native.DeviceIoControl(h, Native.FSCTL_LOCK_VOLUME, null, 0, null, 0, out _, 0)) return true;
            Thread.Sleep(200);
        }
        return false;
    }

    /// <summary>Alle Volumes, die (auch nur teilweise) auf der Platte liegen.</summary>
    public void LockDisk(int diskNumber, bool force, IRunLog? log)
    {
        foreach (var v in DiskCatalog.ReadVolumesOnly())
            if (v.Extents.Any(e => e.Disk == diskNumber))
                Lock(v.GuidPath, v.Display, force, log);
    }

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

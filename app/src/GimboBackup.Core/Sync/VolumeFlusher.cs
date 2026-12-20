using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Sync;

/// <summary>Ein Leeren des ganzen Laufwerks für alle bis dahin fertigen Kopien statt eines je Datei: die Platte arbeitet Leer-Befehle nur nacheinander ab (gemessen rund 680 je Sekunde), bei vielen kleinen Dateien der Engpass. Geht das Laufwerk nicht, wird jede Datei für sich geleert.</summary>
internal sealed class VolumeFlusher : IDisposable
{
    private readonly Func<bool> _flush;
    private readonly IDisposable? _owner;
    private readonly object _gate = new();
    private long _ticket, _flushed;
    private bool _busy, _failed;

    internal VolumeFlusher(Func<bool> flush, IDisposable? owner = null)
    {
        _flush = flush;
        _owner = owner;
    }

    /// <summary>Wie oft das Laufwerk geleert wurde (für Tests und Messungen).</summary>
    internal int VolumeFlushes;

    /// <summary>Für das lokale Laufwerk, auf dem <paramref name="root"/> wirklich liegt; null bei Netzwerk oder ohne Adminrechte (ein Laufwerk zum Schreiben öffnen dürfen nur Administratoren).</summary>
    public static VolumeFlusher? TryOpen(string root)
    {
        try
        {
            string plain = SyncPaths.Plain(root);
            if (SyncPaths.IsNetwork(plain)) return null;
            string? guid = Disks.Native.VolumeGuidForPath(plain);
            if (guid == null) return null;
            var h = SyncNative.CreateFile(guid.TrimEnd('\\'), 0xC0000000 /* GENERIC_READ | GENERIC_WRITE */, 0x3 /* FILE_SHARE_READ | FILE_SHARE_WRITE */,
                                          0, SyncNative.OPEN_EXISTING, 0, 0);
            if (h.IsInvalid)
            {
                h.Dispose();
                return null;
            }
            return new VolumeFlusher(() => SyncNative.FlushFileBuffers(h.DangerousGetHandle()), h);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Kehrt zurück, wenn ein nach diesem Aufruf begonnenes Leeren fertig ist; <paramref name="file"/>: offener Griff für das Leeren je Datei, falls das Laufwerk nicht geht. 0 oder Win32-Fehler.</summary>
    public int Flush(nint file)
    {
        lock (_gate)
        {
            long mine = ++_ticket;
            while (_flushed < mine && !_failed)
            {
                if (_busy)
                {
                    Monitor.Wait(_gate);
                    continue;
                }
                _busy = true;
                long upTo = _ticket; // alle bis hierher sind fertig geschrieben: dieses Leeren deckt sie ab
                bool ok = false;
                Monitor.Exit(_gate);
                try
                {
                    ok = _flush();
                }
                finally
                {
                    Monitor.Enter(_gate);
                    _busy = false;
                    VolumeFlushes++;
                    if (ok) _flushed = upTo;
                    else _failed = true;
                    Monitor.PulseAll(_gate);
                }
            }
            if (_flushed >= mine) return 0;
        }
        return FlushOne(file);
    }

    /// <summary>Eine Datei leeren: 0 oder Win32-Fehler. Ziele, die nicht leeren können (WebDAV, manche NAS/Cloud), sind kein Fehler.</summary>
    internal static int FlushOne(nint file)
    {
        if (SyncNative.FlushFileBuffers(file)) return 0;
        int err = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
        return err is 1 or 50 ? 0 : err; // ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED
    }

    public void Dispose() => _owner?.Dispose();
}

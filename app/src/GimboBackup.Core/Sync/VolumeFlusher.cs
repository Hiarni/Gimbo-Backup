using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Sync;

/// <summary>Ein Leeren des ganzen Laufwerks für alle bis dahin fertigen Kopien statt eines je Datei: die Platte arbeitet Leer-Befehle nur nacheinander ab (gemessen rund 680 je Sekunde), bei vielen kleinen Dateien der Engpass. Geht das Laufwerk nicht, wird jede Datei für sich geleert.</summary>
internal sealed class VolumeFlusher : IDisposable
{
    private readonly Func<bool> _flush;
    private readonly IDisposable? _owner;
    private readonly object _gate = new();
    private readonly TimeSpan _slowLimit;
    private long _ticket, _flushed;
    private int _slow;
    private bool _busy, _failed, _disposed;

    /// <summary><paramref name="slowLimit"/>: länger wartet keine Kopie auf das Laufwerk, dann leert sie sich selbst; nach drei so langsamen Leerungen nur noch je Datei (beschäftigtes Systemlaufwerk: jedes Leeren schreibt alles Offene des ganzen Laufwerks).</summary>
    internal VolumeFlusher(Func<bool> flush, IDisposable? owner = null, TimeSpan? slowLimit = null)
    {
        _flush = flush;
        _owner = owner;
        _slowLimit = slowLimit ?? TimeSpan.FromMilliseconds(100);
    }

    /// <summary>Wie oft das Laufwerk geleert wurde (für Tests und Messungen).</summary>
    internal int VolumeFlushes;

    /// <summary>Für das lokale Laufwerk, auf dem <paramref name="root"/> wirklich liegt; null bei Netzwerk oder ohne Adminrechte (ein Laufwerk zum Schreiben öffnen dürfen nur Administratoren).</summary>
    public static VolumeFlusher? TryOpen(string root)
    {
        try
        {
            string plain = SyncPaths.Plain(root);
            // nach dem wirklichen Ort: ein lokaler Ordner kann eine Verknüpfung auf eine Freigabe sein, dann geriete das Leeren auf das lokale Laufwerk
            if (SyncPaths.IsNetwork(plain) || SyncPaths.IsNetwork(SyncPaths.FinalPath(plain) ?? plain)) return null;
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

    /// <summary>Einmal alles bisher Geschriebene samt Umbenennungen auf das Laufwerk bringen. Laufwerke, die das nicht kennen, gelten als erledigt.</summary>
    public bool FlushAll()
    {
        try
        {
            System.Runtime.InteropServices.Marshal.SetLastPInvokeError(0);
            return _flush() || System.Runtime.InteropServices.Marshal.GetLastPInvokeError() is 1 or 50; // ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Kehrt zurück, wenn ein nach diesem Aufruf begonnenes Leeren fertig ist; <paramref name="file"/>: offener Griff für das Leeren je Datei, falls das Laufwerk nicht geht. 0 oder Win32-Fehler.</summary>
    public int Flush(nint file)
    {
        lock (_gate)
        {
            long mine = ++_ticket;
            long deadline = Environment.TickCount64 + (long)_slowLimit.TotalMilliseconds;
            while (_flushed < mine && !_failed)
            {
                if (!_busy) Start(_ticket); // alle bis hierher sind fertig geschrieben: dieses Leeren deckt sie ab
                long left = deadline - Environment.TickCount64;
                if (left <= 0) break;
                Monitor.Wait(_gate, (int)Math.Min(left, int.MaxValue));
            }
            if (_flushed >= mine) return 0;
        }
        return FlushOne(file);
    }

    /// <summary>Eigener Thread: auch ein hängendes Leeren hält keine Kopie länger als die Grenze auf.</summary>
    private void Start(long upTo)
    {
        _busy = true;
        new Thread(() =>
        {
            bool ok = false;
            long start = Environment.TickCount64;
            try
            {
                ok = _flush();
            }
            catch (Exception)
            {
                // wie ein Fehler: ab jetzt je Datei
            }
            finally
            {
                bool dispose;
                lock (_gate)
                {
                    _busy = false;
                    VolumeFlushes++;
                    if (ok) _flushed = Math.Max(_flushed, upTo);
                    else _failed = true;
                    if (Environment.TickCount64 - start > _slowLimit.TotalMilliseconds && ++_slow >= 3) _failed = true;
                    dispose = _disposed;
                    Monitor.PulseAll(_gate);
                }
                if (dispose) _owner?.Dispose();
            }
        }) { IsBackground = true, Name = "Laufwerk leeren" }.Start();
    }

    /// <summary>Eine Datei leeren: 0 oder Win32-Fehler. Ziele, die nicht leeren können (WebDAV, manche NAS/Cloud), sind kein Fehler.</summary>
    internal static int FlushOne(nint file)
    {
        if (SyncNative.FlushFileBuffers(file)) return 0;
        int err = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
        return err is 1 or 50 ? 0 : err; // ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED
    }

    /// <summary>Läuft gerade ein Leeren, schließt dessen Thread das Laufwerk danach (sonst leerte er einen schon geschlossenen Griff).</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            if (_busy) return;
        }
        _owner?.Dispose();
    }
}

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Disks;

/// <summary>Meldet, bevor Windows das Laufwerk eines Ordners auswirft oder sperrt, damit offene Griffe darauf losgelassen werden; sonst scheitert „Hardware sicher entfernen“.</summary>
public sealed unsafe partial class RemovalNotice : IDisposable
{
    private const int FilterDeviceHandle = 1, FilterSize = 416, HandleOffset = 16;
    private const int QueryRemove = 2, RemovePending = 4, RemoveComplete = 5, CustomEvent = 6;
    private const int EventGuidOffset = 8;

    /// <summary>GUID_IO_VOLUME_LOCK: ein Programm will das Laufwerk sperren (so beginnt „Auswerfen“ im Explorer).</summary>
    private static readonly Guid VolumeLock = new("50708874-c9af-11d1-8fef-00a0c9a06d32");

    private readonly SafeFileHandle _dir;
    private readonly Action _release;
    private readonly NotifyCallback _callback; // hält den Rückruf am Leben, solange er angemeldet ist
    private nint _registration;
    private int _released;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint NotifyCallback(nint notify, nint context, int action, byte* data, int size);

    private RemovalNotice(SafeFileHandle dir, Action release)
    {
        _dir = dir;
        _release = release;
        _callback = OnNotify;
    }

    /// <summary>release läuft höchstens einmal, auf einem fremden Thread, und muss alle Griffe sofort schließen. null: Laufwerk ohne solche Meldungen (z. B. Netz).</summary>
    public static RemovalNotice? Register(string dir, Action release)
    {
        var h = Native.CreateFile(dir, Native.FILE_READ_ATTRIBUTES, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE | Native.FILE_SHARE_DELETE, 0,
            Native.OPEN_EXISTING, Native.FILE_FLAG_BACKUP_SEMANTICS, 0);
        var n = new RemovalNotice(h, release);
        if (!h.IsInvalid)
        {
            byte* filter = stackalloc byte[FilterSize];
            new Span<byte>(filter, FilterSize).Clear();
            *(int*)filter = FilterSize;
            *(int*)(filter + 8) = FilterDeviceHandle;
            *(nint*)(filter + HandleOffset) = h.DangerousGetHandle();
            if (CM_Register_Notification(filter, 0, Marshal.GetFunctionPointerForDelegate(n._callback), out n._registration) == 0) return n;
            n._registration = 0;
        }
        h.Dispose();
        return null;
    }

    private uint OnNotify(nint notify, nint context, int action, byte* data, int size)
    {
        bool leave = action is QueryRemove or RemovePending or RemoveComplete
            || (action == CustomEvent && size >= EventGuidOffset + sizeof(Guid) && *(Guid*)(data + EventGuidOffset) == VolumeLock);
        if (leave && Interlocked.Exchange(ref _released, 1) == 0)
        {
            _dir.Dispose();
            try { _release(); }
            catch { /* eine Ausnahme darf nicht in den Windows-Rückruf laufen */ }
        }
        return 0;
    }

    /// <summary>Nicht aus release heraus aufrufen: das Abmelden wartet auf laufende Rückrufe.</summary>
    public void Dispose()
    {
        Interlocked.Exchange(ref _released, 1);
        nint r = Interlocked.Exchange(ref _registration, 0);
        if (r != 0) _ = CM_Unregister_Notification(r);
        _dir.Dispose();
        GC.KeepAlive(_callback);
    }

    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Register_Notification(byte* filter, nint context, nint callback, out nint registration);

    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Unregister_Notification(nint registration);
}

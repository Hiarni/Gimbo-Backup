using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GimboBackup.Core.Sync;

/// <summary>Darf nie endgültig löschen: was nicht in den Papierkorb kann, bleibt liegen (der Aufrufer nimmt dann den Versionsordner).</summary>
public interface IRecycler
{
    /// <summary>Kann dieser Pfad grundsätzlich in den Papierkorb (lokales festes Laufwerk, Pfad kürzer als 260 Zeichen)?</summary>
    bool CanRecycle(string fullPath);

    /// <summary>In den Papierkorb verschieben; je Pfad true, wenn er dort gelandet ist.</summary>
    bool[] Recycle(IReadOnlyList<string> fullPaths);
}

/// <summary>Ein Fortschritts-Empfänger bricht ab, wenn Windows die Datei nicht in den Papierkorb legen würde (Papierkorb aus, zu groß), statt still endgültig zu löschen; COM über die Funktionstabellen (NativeAOT-tauglich).</summary>
public sealed unsafe partial class ShellRecycler : IRecycler
{
    private const uint FOF_SILENT = 0x4;
    private const uint FOF_NOCONFIRMATION = 0x10;
    private const uint FOF_ALLOWUNDO = 0x40;
    private const uint FOF_NOCONFIRMMKDIR = 0x200;
    private const uint FOF_NOERRORUI = 0x400;
    private const uint FOFX_RECYCLEONDELETE = 0x00080000;
    private const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;
    private const uint SIGDN_FILESYSPATH = 0x80058000;
    private const int S_OK = 0;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int HR_CANCELLED = unchecked((int)0x800704C7);

    private static readonly Guid ClsidFileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");
    private static readonly Guid IidFileOperation = new("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8");
    private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid IidSink = new("04b0f1a7-9490-44bc-96e1-4296a31252e2");
    private static readonly Guid IidUnknown = new("00000000-0000-0000-c000-000000000046");

    private static readonly nint* SinkVtbl = CreateSinkVtbl();

    /// <summary>Nur für Tests: jedes Löschen im Empfänger ablehnen (prüft die Verdrahtung, ohne den Papierkorb anzufassen).</summary>
    internal bool RefuseAllForTest { get; set; }

    /// <summary>Wie oft der Empfänger vor dem Löschen gefragt wurde (Tests).</summary>
    internal int PreDeleteCalls { get; private set; }

    public bool CanRecycle(string fullPath)
    {
        string p = SyncPaths.Plain(fullPath);
        if (p.Length >= 260 || p.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        // Die Shell bekommt den Pfad ohne \\?\ und kürzt Punkt/Leerzeichen am Ende eines Namens – sie träfe eine andere Datei.
        // Solche Pfade gehen in den Versionsordner (der arbeitet mit \\?\).
        foreach (var part in p.Split('\\'))
            if (part.Length > 0 && part[^1] is '.' or ' ') return false;
        return SyncPaths.DriveType(p) == SyncNative.DRIVE_FIXED;
    }

    /// <summary>Hat der Benutzer den Papierkorb für dieses Laufwerk abgeschaltet („Dateien sofort löschen“)? Dann lehnt <see cref="Recycle"/> alles ab.</summary>
    public static bool IsTurnedOff(string fullPath)
    {
        try
        {
            return IsTurnedOff(VolumeGuid(SyncPaths.Plain(fullPath)), (key, name) =>
                (Microsoft.Win32.Registry.GetValue(key, name, null) as int?) ?? 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return false;
        }
    }

    internal static bool IsTurnedOff(string? volumeGuid, Func<string, string, int> read)
    {
        const string explorer = @"\Software\Microsoft\Windows\CurrentVersion\", policy = explorer + @"Policies\Explorer";
        if (read("HKEY_CURRENT_USER" + policy, "NoRecycleFiles") == 1 || read("HKEY_LOCAL_MACHINE" + policy, "NoRecycleFiles") == 1) return true;
        return volumeGuid != null && read("HKEY_CURRENT_USER" + explorer + @"Explorer\BitBucket\Volume\" + volumeGuid, "NukeOnDelete") == 1;
    }

    /// <summary>„{…}“ des Laufwerks, auf dem der Pfad liegt (auch bei einem Bereitstellungsordner); null ohne.</summary>
    private static string? VolumeGuid(string path)
    {
        const int size = 1024;
        char* mount = stackalloc char[size], name = stackalloc char[size];
        if (!GetVolumePathName(path, mount, size) || !GetVolumeNameForVolumeMountPoint(new string(mount), name, size)) return null;
        string id = new(name);
        int from = id.IndexOf('{'), to = id.IndexOf('}');
        return from >= 0 && to > from ? id[from..(to + 1)] : null;
    }

    public bool[] Recycle(IReadOnlyList<string> fullPaths)
    {
        var result = new bool[fullPaths.Count];
        if (fullPaths.Count == 0) return result;
        // Eigener MTA-Thread: IFileOperation braucht COM, und der Aufrufer soll nicht von dessen Apartment abhängen.
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { RecycleOnThread(fullPaths, result); }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true, Name = "Gimbo recycle" };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        t.Join();
        if (error != null) throw new IOException(error.Message, error);
        return result;
    }

    private void RecycleOnThread(IReadOnlyList<string> paths, bool[] result)
    {
        int init = CoInitializeEx(0, 0x0 /* COINIT_MULTITHREADED */);
        try
        {
            var state = new SinkState { RefuseAll = RefuseAllForTest };
            var pending = new List<int>();
            for (int i = 0; i < paths.Count; i++) pending.Add(i);
            // Lehnt der Empfänger eine Datei ab, bricht die Shell alle folgenden ab: dann ohne die abgelehnten erneut
            for (int round = 0; round < 4 && pending.Count > 0; round++)
            {
                RunOperation(paths, pending, state);
                var next = new List<int>();
                foreach (int i in pending)
                {
                    string plain = SyncPaths.Plain(paths[i]);
                    bool exists = SyncNative.TryStat(SyncPaths.Long(plain), out _, out _);
                    if (!exists) result[i] = state.Recycled.Contains(plain) || !state.Refused.Contains(plain);
                    else if (!state.Refused.Contains(plain) && state.AnyRefused) next.Add(i);
                }
                if (next.Count == pending.Count) break;
                pending = next;
            }
            PreDeleteCalls += state.PreDeleteCalls;
        }
        finally
        {
            if (init >= 0) CoUninitialize();
        }
    }

    private static void RunOperation(IReadOnlyList<string> paths, List<int> indices, SinkState state)
    {
        state.AnyRefused = false;
        nint op = 0;
        Guid clsid = ClsidFileOperation, iid = IidFileOperation;
        int hr = CoCreateInstance(&clsid, 0, 0x1 | 0x4 /* INPROC | LOCAL */, &iid, &op);
        if (hr < 0) throw new IOException($"IFileOperation: 0x{hr:X8}");
        var gc = GCHandle.Alloc(state);
        Sink* sink = (Sink*)NativeMemory.AllocZeroed((nuint)sizeof(Sink));
        sink->Vtbl = SinkVtbl;
        sink->Refs = 1;
        sink->State = GCHandle.ToIntPtr(gc);
        uint cookie = 0;
        bool advised = false;
        try
        {
            nint* vt = *(nint**)op;
            hr = ((delegate* unmanaged[Stdcall]<nint, uint, int>)vt[5])(op, FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | FOF_NOERRORUI | FOFX_RECYCLEONDELETE);
            if (hr < 0) throw new IOException($"SetOperationFlags: 0x{hr:X8}");
            hr = ((delegate* unmanaged[Stdcall]<nint, nint, uint*, int>)vt[3])(op, (nint)sink, &cookie);
            if (hr < 0) throw new IOException($"Advise: 0x{hr:X8}");
            advised = true;
            int queued = 0;
            foreach (int i in indices)
            {
                nint item = 0;
                Guid iidItem = IidShellItem;
                if (SHCreateItemFromParsingName(SyncPaths.Plain(paths[i]), 0, &iidItem, &item) < 0 || item == 0) continue;
                try
                {
                    if (((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)vt[18])(op, item, 0) >= 0) queued++;
                }
                finally
                {
                    Release(item);
                }
            }
            if (queued > 0) ((delegate* unmanaged[Stdcall]<nint, int>)vt[21])(op); // PerformOperations; Ergebnis je Datei prüft der Aufrufer
        }
        finally
        {
            if (advised) ((delegate* unmanaged[Stdcall]<nint, uint, int>)(*(nint**)op)[4])(op, cookie);
            Release(op);
            if (Interlocked.Decrement(ref sink->Refs) <= 0) NativeMemory.Free(sink); // hält die Shell noch Verweise, lieber ein paar Bytes liegen lassen
            gc.Free();
        }
    }

    private sealed class SinkState
    {
        public readonly HashSet<string> Recycled = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase);
        public bool RefuseAll;
        public bool AnyRefused;
        public int PreDeleteCalls;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Sink
    {
        public nint* Vtbl;
        public int Refs;
        public nint State;
    }

    private static nint* CreateSinkVtbl()
    {
        var v = (nint*)NativeMemory.AllocZeroed(19, (nuint)sizeof(nint));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<Sink*, Guid*, nint*, int>)&QueryInterface;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint>)&AddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint>)&ReleaseSink;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int>)&Ok0;                                   // StartOperations
        v[4] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int, int>)&Ok1;                              // FinishOperations
        v[5] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, int>)&Ok3;                 // PreRenameItem
        v[6] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, int, nint, int>)&Ok5;      // PostRenameItem
        v[7] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, nint, int>)&Ok4;           // PreMoveItem
        v[8] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, nint, int, nint, int>)&Ok6; // PostMoveItem
        v[9] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, nint, int>)&Ok4;           // PreCopyItem
        v[10] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, nint, int, nint, int>)&Ok6; // PostCopyItem
        v[11] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, int>)&PreDeleteItem;
        v[12] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, int, nint, int>)&PostDeleteItem;
        v[13] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, int>)&Ok3;                // PreNewItem
        v[14] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, nint, nint, nint, uint, int, nint, int>)&Ok7; // PostNewItem
        v[15] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint, uint, int>)&Ok2;                      // UpdateProgress
        v[16] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int>)&Ok0;                                  // ResetTimer
        v[17] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int>)&Ok0;                                  // PauseTimer
        v[18] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int>)&Ok0;                                  // ResumeTimer
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Sink* self, Guid* riid, nint* ppv)
    {
        if (*riid == IidUnknown || *riid == IidSink)
        {
            Interlocked.Increment(ref self->Refs);
            *ppv = (nint)self;
            return S_OK;
        }
        *ppv = 0;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Sink* self) => (uint)Interlocked.Increment(ref self->Refs);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseSink(Sink* self) => (uint)Math.Max(0, Interlocked.Decrement(ref self->Refs));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PreDeleteItem(Sink* self, uint flags, nint item)
    {
        try
        {
            var st = (SinkState)GCHandle.FromIntPtr(self->State).Target!;
            st.PreDeleteCalls++;
            if (st.RefuseAll || (flags & TSF_DELETE_RECYCLE_IF_POSSIBLE) == 0)
            {
                st.AnyRefused = true;
                string? p = ItemPath(item);
                if (p != null) st.Refused.Add(p);
                return HR_CANCELLED; // würde endgültig gelöscht: ablehnen
            }
            return S_OK;
        }
        catch
        {
            return HR_CANCELLED;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PostDeleteItem(Sink* self, uint flags, nint item, int hrDelete, nint newlyCreated)
    {
        try
        {
            if (hrDelete >= 0 && newlyCreated != 0)
            {
                var st = (SinkState)GCHandle.FromIntPtr(self->State).Target!;
                string? p = ItemPath(item);
                if (p != null) st.Recycled.Add(p);
            }
        }
        catch
        {
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok0(Sink* s) => S_OK;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok1(Sink* s, int a) => S_OK;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok2(Sink* s, uint a, uint b) => S_OK;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok3(Sink* s, uint a, nint b, nint c) => S_OK;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok4(Sink* s, uint a, nint b, nint c, nint d) => S_OK;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok5(Sink* s, uint a, nint b, nint c, int d, nint e) => S_OK;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok6(Sink* s, uint a, nint b, nint c, nint d, int e, nint f) => S_OK;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Ok7(Sink* s, uint a, nint b, nint c, nint d, uint e, int f, nint g) => S_OK;

    private static string? ItemPath(nint item)
    {
        if (item == 0) return null;
        nint* vt = *(nint**)item;
        char* name = null;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, char**, int>)vt[5])(item, SIGDN_FILESYSPATH, &name);
        if (hr < 0 || name == null) return null;
        try { return new string(name); }
        finally { Marshal.FreeCoTaskMem((nint)name); }
    }

    private static void Release(nint unk)
    {
        if (unk == 0) return;
        ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)unk)[2])(unk);
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumePathName(string path, char* mountPoint, uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeNameForVolumeMountPoint(string mountPoint, char* volumeName, uint length);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* ppv);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindCtx, Guid* iid, nint* ppv);
}

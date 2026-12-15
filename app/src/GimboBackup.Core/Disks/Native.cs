using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Disks;

/// <summary>
/// Windows-Aufrufe für Platten und Volumes. Nur LibraryImport mit einfachen Typen: läuft unverändert unter NativeAOT
/// (Rettungsumgebung). Strukturen werden als Bytepuffer mit festen Offsets gelesen (siehe <see cref="DiskStructs"/>).
/// </summary>
internal static unsafe partial class Native
{
    public const uint GENERIC_READ = 0x80000000;
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_READ_ATTRIBUTES = 0x0080;
    public const uint SYNCHRONIZE = 0x00100000;
    public const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, FILE_SHARE_DELETE = 4;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_NO_BUFFERING = 0x20000000;
    public const uint FILE_FLAG_WRITE_THROUGH = 0x80000000;
    public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

    public const uint IOCTL_DISK_GET_DRIVE_GEOMETRY_EX = 0x000700A0;
    public const uint IOCTL_DISK_GET_DRIVE_LAYOUT_EX = 0x00070050;
    public const uint IOCTL_DISK_SET_DRIVE_LAYOUT_EX = 0x0007C054;
    public const uint IOCTL_DISK_CREATE_DISK = 0x0007C058;
    public const uint IOCTL_DISK_UPDATE_PROPERTIES = 0x00070140;
    public const uint IOCTL_DISK_GET_LENGTH_INFO = 0x0007405C;
    public const uint IOCTL_DISK_GET_DISK_ATTRIBUTES = 0x000700F0;
    public const uint IOCTL_DISK_SET_DISK_ATTRIBUTES = 0x0007C0F4;
    public const uint IOCTL_DISK_IS_WRITABLE = 0x00070024;
    public const uint IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x002D1080;
    public const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    public const uint IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS = 0x00560000;
    public const uint FSCTL_LOCK_VOLUME = 0x00090018;
    public const uint FSCTL_UNLOCK_VOLUME = 0x0009001C;
    public const uint FSCTL_DISMOUNT_VOLUME = 0x00090020;
    public const uint FSCTL_ALLOW_EXTENDED_DASD_IO = 0x00090083;
    public const uint FSCTL_GET_VOLUME_BITMAP = 0x0009006F;
    public const uint FSCTL_GET_RETRIEVAL_POINTERS = 0x00090073;
    public const uint FSCTL_GET_RETRIEVAL_POINTER_BASE = 0x00090234;
    public const uint FSCTL_SET_SPARSE = 0x000900C4;

    public const int ERROR_INVALID_FUNCTION = 1;
    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_PATH_NOT_FOUND = 3;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_INVALID_HANDLE = 6;
    public const int ERROR_NO_MORE_FILES = 18;
    public const int ERROR_WRITE_PROTECT = 19;
    public const int ERROR_NOT_READY = 21;
    public const int ERROR_CRC = 23;
    public const int ERROR_SEEK = 25;
    public const int ERROR_SECTOR_NOT_FOUND = 27;
    public const int ERROR_WRITE_FAULT = 29;
    public const int ERROR_READ_FAULT = 30;
    public const int ERROR_GEN_FAILURE = 31;
    public const int ERROR_SHARING_VIOLATION = 32;
    public const int ERROR_HANDLE_EOF = 38;
    public const int ERROR_NOT_SUPPORTED = 50;
    public const int ERROR_INVALID_PARAMETER = 87;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const int ERROR_MORE_DATA = 234;
    public const int ERROR_NO_SUCH_DEVICE = 433;
    public const int ERROR_DEVICE_HARDWARE_ERROR = 483;
    public const int ERROR_IO_DEVICE = 1117;
    public const int ERROR_DEVICE_NOT_CONNECTED = 1167;
    public const int ERROR_DEVICE_REMOVED = 1617;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint sa, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeviceIoControl(SafeFileHandle h, uint code, void* inBuf, int inSize, void* outBuf, int outSize, out int returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadFile(SafeFileHandle h, byte* buffer, int size, out int read, NativeOverlapped* ov);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WriteFile(SafeFileHandle h, byte* buffer, int size, out int written, NativeOverlapped* ov);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FlushFileBuffers(SafeFileHandle h);

    [LibraryImport("kernel32.dll", EntryPoint = "FindFirstVolumeW", SetLastError = true)]
    public static partial nint FindFirstVolume(char* name, int len);

    [LibraryImport("kernel32.dll", EntryPoint = "FindNextVolumeW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FindNextVolume(nint h, char* name, int len);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FindVolumeClose(nint h);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNamesForVolumeNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetVolumePathNamesForVolumeName(string volume, char* names, int len, out int needed);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetVolumeInformation(string root, char* name, int nameSize, out uint serial, out uint maxComp, out uint flags, char* fs, int fsSize);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetDiskFreeSpaceEx(string root, out ulong freeToCaller, out ulong total, out ulong free);

    /// <summary>2 = Wechseldatenträger, 3 = Festplatte, 4 = Netzwerk, 5 = CD/DVD, 6 = RAM-Disk.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint GetDriveType(string root);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetDiskFreeSpace(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint freeClusters, out uint totalClusters);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetVolumePathName(string path, char* buf, int len);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetVolumeNameForVolumeMountPoint(string mountPoint, char* buf, int len);

    [LibraryImport("kernel32.dll", EntryPoint = "SetVolumeMountPointW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetVolumeMountPoint(string mountPoint, string volume);

    [LibraryImport("kernel32.dll", EntryPoint = "DeleteVolumeMountPointW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteVolumeMountPoint(string mountPoint);

    [LibraryImport("kernel32.dll")]
    public static partial uint GetLogicalDrives();

    [LibraryImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int QueryDosDevice(string deviceName, char* target, int max);

    /// <summary>Gerätename eines Volumes („\\?\Volume{…}\“ → „\Device\HarddiskVolume3“); null, wenn nicht ermittelbar.</summary>
    public static string? DosDeviceOfVolume(string guidPath)
    {
        string name = guidPath.TrimEnd('\\');
        if (name.StartsWith(@"\\?\", StringComparison.Ordinal)) name = name[4..];
        return DosDeviceTarget(name);
    }

    /// <summary>Erstes Ziel eines DOS-Gerätenamens („D:“ → „\Device\HarddiskVolume3“, bei subst „\??\C:\Ordner“); null, wenn unbekannt.</summary>
    public static string? DosDeviceTarget(string name)
    {
        if (name.Length == 0) return null;
        char* buf = stackalloc char[1024];
        int n = QueryDosDevice(name, buf, 1024);
        return n > 0 ? new string(buf) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IO_STATUS_BLOCK
    {
        public nint Status;
        public nint Information;
    }

    [LibraryImport("ntdll.dll")]
    public static partial int NtQueryVolumeInformationFile(SafeFileHandle h, IO_STATUS_BLOCK* iosb, void* info, int len, int infoClass);

    // ---------------- Rechte ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES { public int Count; public LUID Luid; public int Attributes; }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, int access, out nint token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValue(string? system, string name, out LUID luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, TOKEN_PRIVILEGES* state, int len, nint prev, nint retLen);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint h);

    /// <summary>Schaltet Rechte frei, die Administratoren haben, aber erst einschalten müssen (Sicherung, Volumes verwalten).</summary>
    public static void EnablePrivileges(params string[] names)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x20 | 0x8, out var token)) return;
        try
        {
            foreach (var n in names)
            {
                if (!LookupPrivilegeValue(null, n, out var luid)) continue;
                var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attributes = 2 };
                AdjustTokenPrivileges(token, false, &tp, 0, 0, 0);
            }
        }
        finally { CloseHandle(token); }
    }

    private static int _privileges;

    /// <summary>Einmal je Prozess: Rechte für Sicherung, Wiederherstellung und Volume-Verwaltung einschalten.</summary>
    public static void EnsureBackupPrivileges()
    {
        if (Interlocked.Exchange(ref _privileges, 1) == 0)
            EnablePrivileges("SeBackupPrivilege", "SeRestorePrivilege", "SeManageVolumePrivilege");
    }

    public static Win32Exception Error(string what) => Error(Marshal.GetLastPInvokeError(), what);

    public static Win32Exception Error(int code, string what) => new(code, what + ": " + new Win32Exception(code).Message);

    /// <summary>Volume-GUID-Pfad („\\?\Volume{…}\“) des Volumes, auf dem der Pfad liegt; null, wenn nicht ermittelbar (z. B. Netzwerk).</summary>
    public static string? VolumeGuidForPath(string path)
    {
        char* buf = stackalloc char[1024];
        // Über ein Handle: folgt Verzeichnis-Verknüpfungen und Symlinks bis zum Volume, auf dem die Daten wirklich liegen
        using (var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0))
        {
            int n = h.IsInvalid ? 0 : GetFinalPathNameByHandle(h, buf, 1024, 1 /* VOLUME_NAME_GUID */);
            if (n is > 0 and < 1024)
            {
                string fp = new(buf, 0, n);
                int end = fp.IndexOf('\\', 4);
                if (fp.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) && end > 0) return fp[..(end + 1)];
            }
        }
        if (!GetVolumePathName(path, buf, 1024)) return null;
        string mp = new(buf);
        if (!mp.EndsWith('\\')) mp += "\\";
        if (!GetVolumeNameForVolumeMountPoint(mp, buf, 1024)) return null;
        return new string(buf);
    }

    /// <summary>Mount-Punkt („C:\“, „D:\Daten\“) des Pfads.</summary>
    public static string? VolumeRootForPath(string path)
    {
        char* buf = stackalloc char[1024];
        if (!GetVolumePathName(path, buf, 1024)) return null;
        string mp = new(buf);
        return mp.EndsWith('\\') ? mp : mp + "\\";
    }

    /// <summary>Gerätepfad zum Öffnen eines Volumes: „\\?\Volume{…}“ ohne abschließenden Backslash (sonst öffnet man den Stammordner).</summary>
    public static string VolumeDevicePath(string guidPath) => guidPath.TrimEnd('\\');

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static partial int GetFinalPathNameByHandle(SafeFileHandle h, char* buf, int size, int flags);

    [LibraryImport("virtdisk.dll")]
    private static partial int GetStorageDependencyInformation(SafeFileHandle h, int flags, int size, byte* info, out int used);

    /// <summary>
    /// Volumes, auf denen die Datei(en) einer eingebundenen virtuellen Platte liegen (HostVolumeName, auch die Eltern einer
    /// differenzierenden Platte); null, wenn nicht ermittelbar oder keine dateibasierte Platte.
    /// </summary>
    public static List<string>? VirtualDiskHostVolumes(int disk)
    {
        using var h = CreateFile(@"\\.\PhysicalDrive" + disk, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
        if (h.IsInvalid) return null;
        int size = 4096;
        for (int tries = 0; tries < 4; tries++)
        {
            var buf = new byte[size];
            fixed (byte* p = buf)
            {
                *(int*)p = 2; // STORAGE_DEPENDENCY_INFO_VERSION_2
                int err, used;
                // HOST_VOLUMES (1) | DISK_HANDLE (2): die ganze Kette bis zur echten Platte
                try { err = GetStorageDependencyInformation(h, 1 | 2, size, p, out used); }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
                if (err == ERROR_INSUFFICIENT_BUFFER && used > size) { size = used; continue; }
                if (err != 0) return null;
                // STORAGE_DEPENDENCY_INFO: Version@0, NumberEntries@4, Einträge ab 8; TYPE_2: Flags, Provider, StorageType (20), AncestorLevel, dann 4 Zeiger
                int count = *(int*)(p + 4), ptr = IntPtr.Size, entry = 32 + 4 * ptr;
                var list = new List<string>();
                for (int i = 0; i < count && 8 + (i + 1) * entry <= size; i++)
                {
                    nint host = *(nint*)(p + 8 + i * entry + 32 + ptr); // HostVolumeName
                    if (host != 0) list.Add(new string((char*)host));
                }
                return list;
            }
        }
        return null;
    }

    /// <summary>Öffnet ein Gerät nur für Abfragen (geht auch ohne Administratorrechte).</summary>
    public static SafeFileHandle OpenQuery(string path) =>
        CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0, OPEN_EXISTING, 0, 0);

    /// <summary>
    /// DeviceIoControl mit wachsendem Ausgabepuffer (für Antworten variabler Länge). Liefert die Antwort oder null samt Fehlercode.
    /// </summary>
    public static byte[]? QueryVariable(SafeFileHandle h, uint code, ReadOnlySpan<byte> input, out int error, int initial = 4096, int max = 16 << 20)
    {
        int size = initial;
        while (true)
        {
            var buf = new byte[size];
            bool ok;
            int ret;
            fixed (byte* pi = input)
            fixed (byte* po = buf)
                ok = DeviceIoControl(h, code, input.Length > 0 ? pi : null, input.Length, po, size, out ret, 0);
            if (ok)
            {
                error = 0;
                return ret == size ? buf : buf.AsSpan(0, ret).ToArray();
            }
            error = Marshal.GetLastPInvokeError();
            if ((error == ERROR_INSUFFICIENT_BUFFER || error == ERROR_MORE_DATA) && size < max)
            {
                size *= 4;
                continue;
            }
            return null;
        }
    }
}

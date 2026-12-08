using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Disks;

/// <summary>
/// Echtes Gerät: \\.\PhysicalDriveN, ein Volume („\\?\Volume{…}“) oder eine Schattenkopie
/// („\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopyN“). Ungepuffert (FILE_FLAG_NO_BUFFERING): große Anforderungen gehen ohne
/// Umweg über den Dateicache direkt an die Platte und verdrängen nichts aus dem Cache. Nicht ausgerichtete Puffer gehen über
/// einen internen, ausgerichteten Zwischenpuffer.
/// </summary>
public sealed unsafe class WindowsBlockDevice : IBlockDevice
{
    private readonly SafeFileHandle _handle;
    private readonly bool _ownsHandle;

    private WindowsBlockDevice(SafeFileHandle handle, string name, bool writable, bool ownsHandle, int minSectorSize = 0)
    {
        _handle = handle;
        _ownsHandle = ownsHandle;
        Name = name;
        CanWrite = writable;
        Length = QueryLength(handle) ?? throw Native.Error(name + ": Größe");
        // Schattenkopien melden die Sektorgröße nicht immer; die der Platte ist die Untergrenze (sonst 512er-Zugriffe auf 4Kn)
        SectorSize = Math.Max(QuerySectorSize(handle), minSectorSize);
        // Volumes: auch hinter dem Ende des Dateisystems lesen dürfen (NTFS-Sicherungs-Bootsektor im letzten Sektor)
        Native.DeviceIoControl(handle, Native.FSCTL_ALLOW_EXTENDED_DASD_IO, null, 0, null, 0, out _, 0);
    }

    public string Name { get; }

    public long Length { get; }

    public int SectorSize { get; }

    public bool CanWrite { get; }

    internal SafeFileHandle Handle => _handle;

    /// <summary>Nur lesend öffnen. minSectorSize: Sektorgröße der Platte darunter (für Volumes und Schattenkopien).</summary>
    public static WindowsBlockDevice OpenRead(string path, int minSectorSize = 0)
    {
        Native.EnsureBackupPrivileges();
        var h = Native.CreateFile(path, Native.GENERIC_READ, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0, Native.OPEN_EXISTING,
            Native.FILE_FLAG_NO_BUFFERING, 0);
        if (h.IsInvalid) throw Native.Error(path);
        try { return new WindowsBlockDevice(h, path, writable: false, ownsHandle: true, minSectorSize); }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    /// <summary>Zum Schreiben öffnen. Nur über die Wiederherstellungs-Ziele aufrufen (die vorher die Sicherheitsprüfung machen).</summary>
    internal static WindowsBlockDevice OpenWrite(string path)
    {
        Native.EnsureBackupPrivileges();
        var h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0,
            Native.OPEN_EXISTING, Native.FILE_FLAG_NO_BUFFERING | Native.FILE_FLAG_WRITE_THROUGH, 0);
        if (h.IsInvalid) throw Native.Error(path);
        try { return new WindowsBlockDevice(h, path, writable: true, ownsHandle: true); }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    /// <summary>Über ein schon geöffnetes Handle (Platte, die für Layout-Änderungen ohnehin offen ist).</summary>
    internal static WindowsBlockDevice FromHandle(SafeFileHandle handle, string name, bool writable, int minSectorSize = 0) =>
        new(handle, name, writable, ownsHandle: false, minSectorSize);

    internal static long? QueryLength(SafeFileHandle h)
    {
        long len;
        return Native.DeviceIoControl(h, Native.IOCTL_DISK_GET_LENGTH_INFO, null, 0, &len, 8, out _, 0) ? len : null;
    }

    /// <summary>Logische Sektorgröße: Plattengeometrie (geht auch auf Volumes), sonst Ausrichtungs-Eigenschaft, sonst 512.</summary>
    internal static int QuerySectorSize(SafeFileHandle h)
    {
        byte* g = stackalloc byte[256];
        if (Native.DeviceIoControl(h, Native.IOCTL_DISK_GET_DRIVE_GEOMETRY_EX, null, 0, g, 256, out int ret, 0) && ret >= 24)
        {
            int bps = *(int*)(g + 20);
            if (bps is >= 512 and <= 65536 && (bps & (bps - 1)) == 0) return bps;
        }
        var (logical, _) = QueryAlignment(h);
        return logical > 0 ? logical : 512;
    }

    /// <summary>StorageAccessAlignmentProperty: logische und physische Sektorgröße (0, wenn unbekannt).</summary>
    internal static (int Logical, int Physical) QueryAlignment(SafeFileHandle h)
    {
        int* q = stackalloc int[3];
        q[0] = 6; // StorageAccessAlignmentProperty
        q[1] = 0;
        q[2] = 0;
        byte* o = stackalloc byte[64];
        if (!Native.DeviceIoControl(h, Native.IOCTL_STORAGE_QUERY_PROPERTY, q, 12, o, 64, out int ret, 0) || ret < 24) return (0, 0);
        return (*(int*)(o + 16), *(int*)(o + 20));
    }

    private void Check(long offset, int length)
    {
        if (offset < 0 || length < 0 || offset + length > Length)
            throw new ArgumentOutOfRangeException(nameof(offset), $"{Name}: {offset}+{length} außerhalb (Länge {Length})");
        if (offset % SectorSize != 0 || length % SectorSize != 0)
            throw new ArgumentException($"{Name}: {offset}+{length} nicht auf Sektoren ({SectorSize}) ausgerichtet");
    }

    public void Read(long offset, Span<byte> dest)
    {
        Check(offset, dest.Length);
        fixed (byte* p = dest)
        {
            if (((nint)p & (AlignedBuffer.Alignment - 1)) == 0)
            {
                ReadAligned(offset, p, dest.Length);
                return;
            }
        }
        // Puffer nicht ausgerichtet: über einen Zwischenpuffer in Stücken
        using var bounce = new AlignedBuffer(Math.Min(dest.Length, 4 << 20));
        int done = 0;
        while (done < dest.Length)
        {
            int n = Math.Min(bounce.Length, dest.Length - done);
            ReadAligned(offset + done, bounce.Pointer, n);
            bounce.Span[..n].CopyTo(dest[done..]);
            done += n;
        }
    }

    private void ReadAligned(long offset, byte* p, int length)
    {
        int done = 0;
        while (done < length)
        {
            var ov = new NativeOverlapped { OffsetLow = (int)(uint)(offset + done), OffsetHigh = (int)((offset + done) >> 32) };
            if (!Native.ReadFile(_handle, p + done, length - done, out int n, &ov))
                throw new BlockDeviceException(Name, offset + done, length - done, Marshal.GetLastPInvokeError(), write: false);
            if (n <= 0) throw new BlockDeviceException(Name, offset + done, length - done, Native.ERROR_HANDLE_EOF, write: false);
            done += n;
        }
    }

    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        if (!CanWrite) throw new InvalidOperationException(Name + ": nur zum Lesen geöffnet");
        Check(offset, data.Length);
        fixed (byte* p = data)
        {
            if (((nint)p & (AlignedBuffer.Alignment - 1)) == 0)
            {
                WriteAligned(offset, p, data.Length);
                return;
            }
        }
        using var bounce = new AlignedBuffer(Math.Min(data.Length, 4 << 20));
        int done = 0;
        while (done < data.Length)
        {
            int n = Math.Min(bounce.Length, data.Length - done);
            data.Slice(done, n).CopyTo(bounce.Span);
            WriteAligned(offset + done, bounce.Pointer, n);
            done += n;
        }
    }

    private void WriteAligned(long offset, byte* p, int length)
    {
        int done = 0;
        while (done < length)
        {
            var ov = new NativeOverlapped { OffsetLow = (int)(uint)(offset + done), OffsetHigh = (int)((offset + done) >> 32) };
            if (!Native.WriteFile(_handle, p + done, length - done, out int n, &ov))
                throw new BlockDeviceException(Name, offset + done, length - done, Marshal.GetLastPInvokeError(), write: true);
            if (n <= 0) throw new BlockDeviceException(Name, offset + done, length - done, 0, write: true);
            done += n;
        }
    }

    public void Flush()
    {
        if (CanWrite && !Native.FlushFileBuffers(_handle))
            throw new BlockDeviceException(Name, 0, 0, Marshal.GetLastPInvokeError(), write: true);
    }

    public void Dispose()
    {
        if (_ownsHandle) _handle.Dispose();
    }
}

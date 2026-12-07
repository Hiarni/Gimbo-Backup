using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Disks;

/// <summary>Zusammenhängende Cluster [Start, Start + Count).</summary>
public readonly record struct ClusterRange(long Start, long Count)
{
    public long End => Start + Count;
}

/// <summary>
/// Belegung eines Dateisystems: welche Cluster benutzt sind. Cluster 0 beginnt <see cref="DataOffset"/> Bytes nach dem
/// Partitionsanfang (NTFS: 0; FAT: hinter Bootsektor und FAT-Tabellen). Alles davor und alles hinter dem letzten Cluster
/// (z. B. der NTFS-Sicherungs-Bootsektor) gehört nicht zur Bitmap und muss immer mitgesichert werden.
/// </summary>
public interface IVolumeAllocation
{
    int ClusterSize { get; }

    long ClusterCount { get; }

    long DataOffset { get; }

    /// <summary>
    /// Liest die Belegung ab <paramref name="startCluster"/> (Vielfaches von 8) nach <paramref name="dest"/>: Bit i von Byte j
    /// steht für Cluster startCluster + 8·j + i (1 = belegt). Liefert die Zahl gültiger Cluster (am Ende weniger).
    /// </summary>
    long ReadBitmap(long startCluster, Span<byte> dest);
}

/// <summary>Belegung im Speicher (Tests, Simulationen).</summary>
public sealed class BitmapAllocation : IVolumeAllocation
{
    private readonly byte[] _bits;

    public BitmapAllocation(int clusterSize, long clusterCount, long dataOffset = 0)
    {
        ClusterSize = clusterSize;
        ClusterCount = clusterCount;
        DataOffset = dataOffset;
        _bits = new byte[(clusterCount + 7) / 8];
    }

    public int ClusterSize { get; }

    public long ClusterCount { get; }

    public long DataOffset { get; }

    /// <summary>Zählt die ReadBitmap-Aufrufe (Tests: Bitmap wird stückweise gelesen).</summary>
    public int Reads { get; private set; }

    public void Set(long start, long count, bool used = true)
    {
        for (long c = start; c < start + count; c++)
        {
            if (used) _bits[c >> 3] |= (byte)(1 << (int)(c & 7));
            else _bits[c >> 3] &= (byte)~(1 << (int)(c & 7));
        }
    }

    public bool IsUsed(long c) => (_bits[c >> 3] & (1 << (int)(c & 7))) != 0;

    public long ReadBitmap(long startCluster, Span<byte> dest)
    {
        if (startCluster % 8 != 0) throw new ArgumentException("Start kein Vielfaches von 8", nameof(startCluster));
        Reads++;
        long valid = Math.Clamp(ClusterCount - startCluster, 0, (long)dest.Length * 8);
        int bytes = (int)((valid + 7) / 8);
        _bits.AsSpan((int)(startCluster / 8), bytes).CopyTo(dest);
        dest[bytes..].Clear();
        return valid;
    }
}

/// <summary>
/// Belegung eines echten Volumes (auch einer Schattenkopie) über FSCTL_GET_VOLUME_BITMAP, stückweise gelesen (auch bei mehr
/// als 2^32 Clustern). Clustergröße über NtQueryVolumeInformationFile, Lage von Cluster 0 über FSCTL_GET_RETRIEVAL_POINTER_BASE.
/// </summary>
public sealed unsafe class WindowsVolumeAllocation : IVolumeAllocation, IDisposable
{
    private readonly SafeFileHandle _volume;

    private WindowsVolumeAllocation(SafeFileHandle volume, string path, int clusterSize, int bytesPerSector, long clusterCount, long dataOffset)
    {
        _volume = volume;
        Path = path;
        ClusterSize = clusterSize;
        BytesPerSector = bytesPerSector;
        ClusterCount = clusterCount;
        DataOffset = dataOffset;
    }

    public string Path { get; }

    public int ClusterSize { get; }

    public int BytesPerSector { get; }

    public long ClusterCount { get; }

    public long DataOffset { get; }

    /// <summary>Öffnet das Volume (Gerätepfad ohne abschließenden Backslash) und liest die Eckdaten. Braucht Administratorrechte.</summary>
    public static WindowsVolumeAllocation Open(string devicePath)
    {
        Native.EnsureBackupPrivileges();
        devicePath = devicePath.TrimEnd('\\');
        var h = Native.CreateFile(devicePath, Native.GENERIC_READ, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0, Native.OPEN_EXISTING, 0, 0);
        if (h.IsInvalid) throw Native.Error(devicePath);
        try
        {
            // FILE_FS_SIZE_INFORMATION: TotalAllocationUnits, AvailableAllocationUnits, SectorsPerAllocationUnit, BytesPerSector
            byte* fs = stackalloc byte[24];
            Native.IO_STATUS_BLOCK io;
            int st = Native.NtQueryVolumeInformationFile(h, &io, fs, 24, 3 /* FileFsSizeInformation */);
            if (st < 0) throw new IOException($"{devicePath}: Volume-Größe nicht lesbar (NTSTATUS 0x{st:X8})");
            int spc = *(int*)(fs + 16);
            int bps = *(int*)(fs + 20);
            long clusterSize = (long)spc * bps;
            if (bps <= 0 || clusterSize <= 0 || clusterSize > 1 << 24) throw new IOException($"{devicePath}: ungültige Clustergröße {spc}×{bps}");

            // Lage von Cluster 0 in Sektoren (NTFS/ReFS 0, FAT/exFAT: Beginn des Datenbereichs)
            long baseSectors = 0;
            if (!Native.DeviceIoControl(h, Native.FSCTL_GET_RETRIEVAL_POINTER_BASE, null, 0, &baseSectors, 8, out _, 0))
            {
                int err = Marshal.GetLastPInvokeError();
                // nicht unterstützt (z. B. ReFS): dort beginnt Cluster 0 am Volume-Anfang
                if (err is not (Native.ERROR_INVALID_FUNCTION or Native.ERROR_NOT_SUPPORTED or Native.ERROR_INVALID_PARAMETER))
                    throw Native.Error(err, devicePath + ": FSCTL_GET_RETRIEVAL_POINTER_BASE");
                baseSectors = 0;
            }

            long count = QueryClusterCount(h, devicePath);
            return new WindowsVolumeAllocation(h, devicePath, (int)clusterSize, bps, count, baseSectors * bps);
        }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    private static long QueryClusterCount(SafeFileHandle h, string path)
    {
        long start = 0;
        byte* o = stackalloc byte[24];
        if (!Native.DeviceIoControl(h, Native.FSCTL_GET_VOLUME_BITMAP, &start, 8, o, 24, out _, 0))
        {
            int err = Marshal.GetLastPInvokeError();
            if (err != Native.ERROR_MORE_DATA) throw Native.Error(err, path + ": FSCTL_GET_VOLUME_BITMAP");
        }
        return *(long*)(o + 8);
    }

    public long ReadBitmap(long startCluster, Span<byte> dest)
    {
        if (startCluster % 8 != 0) throw new ArgumentException("Start kein Vielfaches von 8", nameof(startCluster));
        if (startCluster >= ClusterCount)
        {
            dest.Clear();
            return 0;
        }
        int outSize = 16 + dest.Length;
        byte* buf = (byte*)NativeMemory.Alloc((nuint)outSize);
        try
        {
            long input = startCluster;
            bool ok = Native.DeviceIoControl(_volume, Native.FSCTL_GET_VOLUME_BITMAP, &input, 8, buf, outSize, out int ret, 0);
            int err = ok ? 0 : Marshal.GetLastPInvokeError();
            if (!ok && err != Native.ERROR_MORE_DATA) throw Native.Error(err, Path + ": FSCTL_GET_VOLUME_BITMAP");
            long got = *(long*)buf;
            long size = *(long*)(buf + 8);
            if (got != startCluster) throw new IOException($"{Path}: Bitmap ab {got} statt {startCluster}");
            long valid = Math.Min(Math.Min(size, (long)(ret - 16) * 8), (long)dest.Length * 8);
            valid = Math.Min(valid, ClusterCount - startCluster);
            int bytes = (int)((valid + 7) / 8);
            new ReadOnlySpan<byte>(buf + 16, bytes).CopyTo(dest);
            dest[bytes..].Clear();
            // Bits hinter dem letzten gültigen Cluster im letzten Byte löschen
            if (valid % 8 != 0) dest[bytes - 1] &= (byte)((1 << (int)(valid % 8)) - 1);
            return valid;
        }
        finally { NativeMemory.Free(buf); }
    }

    public void Dispose() => _volume.Dispose();
}

/// <summary>Lage einer Datei auf dem Volume (FSCTL_GET_RETRIEVAL_POINTERS), z. B. pagefile.sys in einer Schattenkopie.</summary>
public static unsafe class FileExtents
{
    /// <summary>
    /// Cluster-Bereiche der Datei. null: Datei gibt es nicht; leere Liste: Datei ohne eigene Cluster (leer/resident).
    /// Wirft bei anderen Fehlern (Zugriff verweigert …).
    /// </summary>
    public static List<ClusterRange>? Query(string path)
    {
        Native.EnsureBackupPrivileges();
        using var h = Native.CreateFile(path, Native.FILE_READ_ATTRIBUTES | Native.SYNCHRONIZE,
            Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE | Native.FILE_SHARE_DELETE, 0, Native.OPEN_EXISTING,
            Native.FILE_FLAG_BACKUP_SEMANTICS | Native.FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid)
        {
            int e = Marshal.GetLastPInvokeError();
            if (e is Native.ERROR_FILE_NOT_FOUND or Native.ERROR_PATH_NOT_FOUND) return null;
            throw Native.Error(e, path);
        }
        var list = new List<ClusterRange>();
        const int outSize = 64 * 1024;
        byte* buf = (byte*)NativeMemory.Alloc(outSize);
        try
        {
            long vcn = 0;
            while (true)
            {
                long input = vcn;
                bool ok = Native.DeviceIoControl(h, Native.FSCTL_GET_RETRIEVAL_POINTERS, &input, 8, buf, outSize, out _, 0);
                int err = ok ? 0 : Marshal.GetLastPInvokeError();
                if (!ok && err == Native.ERROR_HANDLE_EOF) break;
                if (!ok && err != Native.ERROR_MORE_DATA) throw Native.Error(err, path + ": FSCTL_GET_RETRIEVAL_POINTERS");
                int count = *(int*)buf;
                long cur = *(long*)(buf + 8);
                long* ext = (long*)(buf + 16);
                for (int i = 0; i < count; i++)
                {
                    long next = ext[i * 2];
                    long lcn = ext[i * 2 + 1];
                    // LCN -1: nicht belegter (sparsamer/komprimierter) Abschnitt
                    if (lcn >= 0 && next > cur) list.Add(new ClusterRange(lcn, next - cur));
                    cur = next;
                }
                if (ok || count == 0) break;
                vcn = cur;
            }
        }
        finally { NativeMemory.Free(buf); }
        return list;
    }
}

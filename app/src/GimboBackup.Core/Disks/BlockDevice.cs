using System.Buffers;
using System.Runtime.InteropServices;
using GimboBackup.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Disks;

/// <summary>
/// Ein Gerät, das sich blockweise lesen und schreiben lässt: Platte, Volume, Schattenkopie oder (in Tests) eine Datei.
/// Offsets und Längen müssen Vielfache von <see cref="SectorSize"/> sein; Lesen und Schreiben sind synchron, weil je Gerät
/// genau ein Lese- bzw. Schreib-Thread arbeitet (große, sequenzielle Anforderungen sind schneller als viele parallele).
/// </summary>
public interface IBlockDevice : IDisposable
{
    /// <summary>Für Meldungen („\\.\PhysicalDrive1“).</summary>
    string Name { get; }

    long Length { get; }

    int SectorSize { get; }

    bool CanWrite { get; }

    /// <summary>Liest genau <c>dest.Length</c> Bytes. Wirft <see cref="BlockDeviceException"/> (Lesefehler, Gerät weg).</summary>
    void Read(long offset, Span<byte> dest);

    void Write(long offset, ReadOnlySpan<byte> data);

    void Flush();
}

/// <summary>Lese- oder Schreibfehler eines Geräts mit Position und Windows-Fehlercode.</summary>
public sealed class BlockDeviceException : IOException
{
    public BlockDeviceException(string device, long offset, int length, int error, bool write)
        : base(Describe(device, offset, length, error, write))
    {
        Device = device;
        Offset = offset;
        Length = length;
        Error = error;
        HResult = error == 0 ? HResult : unchecked((int)0x80070000 | (error & 0xFFFF));
    }

    public string Device { get; }

    public long Offset { get; }

    public int Length { get; }

    /// <summary>Windows-Fehlercode (0 = unbekannt, z. B. zu wenig gelesen).</summary>
    public int Error { get; }

    /// <summary>Defekter Sektor o. ä.: in kleineren Stücken erneut versuchen, Unlesbares überspringen.</summary>
    public bool IsMediaError => IsMediaErrorCode(Error);

    /// <summary>Das Gerät ist nicht mehr da (abgezogen, Schattenkopie gelöscht): weitermachen ist sinnlos.</summary>
    public bool IsDeviceLost => Error is Native.ERROR_NOT_READY or Native.ERROR_DEVICE_NOT_CONNECTED or Native.ERROR_NO_SUCH_DEVICE
        or Native.ERROR_DEVICE_REMOVED or Native.ERROR_INVALID_HANDLE or Native.ERROR_FILE_NOT_FOUND or Native.ERROR_PATH_NOT_FOUND;

    public static bool IsMediaErrorCode(int error) => error is Native.ERROR_CRC or Native.ERROR_SEEK or Native.ERROR_SECTOR_NOT_FOUND
        or Native.ERROR_READ_FAULT or Native.ERROR_WRITE_FAULT or Native.ERROR_GEN_FAILURE or Native.ERROR_IO_DEVICE
        or Native.ERROR_DEVICE_HARDWARE_ERROR;

    private static string Describe(string device, long offset, int length, int error, bool write)
    {
        string what = write
            ? L.T($"Schreiben auf {device} bei Byte {offset:N0} ({length:N0} Bytes) fehlgeschlagen", $"Writing to {device} at byte {offset:N0} ({length:N0} bytes) failed")
            : L.T($"Lesen von {device} bei Byte {offset:N0} ({length:N0} Bytes) fehlgeschlagen", $"Reading from {device} at byte {offset:N0} ({length:N0} bytes) failed");
        if (error == 0) return what;
        return what + ": " + new System.ComponentModel.Win32Exception(error).Message + $" ({error})";
    }
}

/// <summary>
/// Speicher, der auf 4096 Bytes ausgerichtet ist (Pflicht für ungepuffertes Lesen/Schreiben, deckt 512e und 4Kn ab).
/// Als <see cref="MemoryManager{T}"/>, damit er als Memory&lt;byte&gt; an IChunkSink/IChunkSource gehen kann.
/// </summary>
public sealed unsafe class AlignedBuffer : MemoryManager<byte>
{
    public const int Alignment = 4096;

    private byte* _ptr;

    public AlignedBuffer(int length)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        Length = length;
        _ptr = (byte*)NativeMemory.AlignedAlloc((nuint)length, Alignment);
    }

    public int Length { get; }

    public byte* Pointer => _ptr != null ? _ptr : throw new ObjectDisposedException(nameof(AlignedBuffer));

    public Span<byte> Span => new(Pointer, Length);

    public override Span<byte> GetSpan() => Span;

    public override MemoryHandle Pin(int elementIndex = 0) => new(Pointer + elementIndex);

    public override void Unpin() { }

    protected override void Dispose(bool disposing)
    {
        if (_ptr == null) return;
        NativeMemory.AlignedFree(_ptr);
        _ptr = null;
    }

    public void Free() => ((IDisposable)this).Dispose();
}

/// <summary>
/// Feste Anzahl ausgerichteter Puffer gleicher Größe: begrenzt den Speicher einer Sicherung/Wiederherstellung (wer keinen Puffer
/// bekommt, wartet). Thread-sicher.
/// </summary>
public sealed class AlignedBufferPool : IDisposable
{
    private readonly Stack<AlignedBuffer> _free = new();
    private readonly SemaphoreSlim _available;
    private readonly int _count;
    private bool _disposed;

    public AlignedBufferPool(int count, int bufferSize)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        _count = count;
        BufferSize = bufferSize;
        for (int i = 0; i < count; i++) _free.Push(new AlignedBuffer(bufferSize));
        _available = new SemaphoreSlim(count, count);
    }

    public int BufferSize { get; }

    public int Count => _count;

    public async ValueTask<AlignedBuffer> RentAsync(CancellationToken ct)
    {
        await _available.WaitAsync(ct).ConfigureAwait(false);
        return Take();
    }

    public AlignedBuffer Rent(CancellationToken ct)
    {
        _available.Wait(ct);
        return Take();
    }

    private AlignedBuffer Take()
    {
        lock (_free)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _free.Pop();
        }
    }

    public void Return(AlignedBuffer buffer)
    {
        lock (_free)
        {
            if (_disposed)
            {
                buffer.Free();
                return;
            }
            _free.Push(buffer);
        }
        _available.Release();
    }

    public void Dispose()
    {
        lock (_free)
        {
            if (_disposed) return;
            _disposed = true;
            while (_free.Count > 0) _free.Pop().Free();
        }
    }
}

/// <summary>
/// Gerät in einer Datei (Tests, Rohabbilder). Prüft die Ausrichtung so streng wie eine echte Platte, damit Fehler in der
/// Blockrechnung in Tests auffallen. Nicht geschriebene Bereiche einer kürzeren Datei lesen sich als Nullen.
/// </summary>
public sealed class FileBlockDevice : IBlockDevice
{
    private readonly SafeFileHandle _handle;

    private FileBlockDevice(SafeFileHandle handle, string name, long length, int sectorSize, bool writable)
    {
        _handle = handle;
        Name = name;
        Length = length;
        SectorSize = sectorSize;
        CanWrite = writable;
    }

    public string Name { get; }

    public long Length { get; }

    public int SectorSize { get; }

    public bool CanWrite { get; }

    /// <summary>Zählt Schreibvorgänge (Tests: „freie Blöcke wurden nicht geschrieben“).</summary>
    public long BytesWritten => Interlocked.Read(ref _written);

    private long _written;

    /// <summary>Legt eine (sparsame) Datei der angegebenen Länge an; vorhandene wird ersetzt.</summary>
    public static unsafe FileBlockDevice Create(string path, long length, int sectorSize = 512, bool sparse = true)
    {
        if (length % sectorSize != 0) throw new ArgumentException("Länge kein Vielfaches der Sektorgröße", nameof(length));
        var handle = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            if (sparse) Native.DeviceIoControl(handle, Native.FSCTL_SET_SPARSE, null, 0, null, 0, out _, 0);
            RandomAccess.SetLength(handle, length);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
        return new FileBlockDevice(handle, path, length, sectorSize, writable: true);
    }

    public static FileBlockDevice Open(string path, bool writable, int sectorSize = 512)
    {
        var handle = File.OpenHandle(path, FileMode.Open, writable ? FileAccess.ReadWrite : FileAccess.Read, writable ? FileShare.Read : FileShare.ReadWrite);
        long length = RandomAccess.GetLength(handle);
        return new FileBlockDevice(handle, path, length - length % sectorSize, sectorSize, writable);
    }

    private void Check(long offset, int length, bool write)
    {
        if (offset < 0 || offset % SectorSize != 0 || length % SectorSize != 0 || offset + length > Length)
            throw new ArgumentOutOfRangeException(nameof(offset), $"{Name}: {(write ? "Schreiben" : "Lesen")} {offset}+{length} nicht ausgerichtet oder außerhalb (Länge {Length}, Sektor {SectorSize})");
    }

    public void Read(long offset, Span<byte> dest)
    {
        Check(offset, dest.Length, write: false);
        int done = 0;
        while (done < dest.Length)
        {
            int n = RandomAccess.Read(_handle, dest[done..], offset + done);
            if (n <= 0)
            {
                dest[done..].Clear();
                break;
            }
            done += n;
        }
    }

    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        if (!CanWrite) throw new InvalidOperationException(Name + ": schreibgeschützt geöffnet");
        Check(offset, data.Length, write: true);
        RandomAccess.Write(_handle, data, offset);
        Interlocked.Add(ref _written, data.Length);
    }

    public void Flush()
    {
        if (CanWrite) RandomAccess.FlushToDisk(_handle);
    }

    public void Dispose() => _handle.Dispose();
}

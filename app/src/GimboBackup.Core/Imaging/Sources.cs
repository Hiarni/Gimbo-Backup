using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>
/// Eine geöffnete Partition zum Lesen: Gerät (Platte mit Offset oder Schattenkopie mit Offset 0), Belegung (null = roh) und
/// ausgeschlossene Cluster. Der Bereich hinter dem Ende des Geräts bzw. ein dort nicht lesbarer Rest hinter dem letzten Cluster
/// kommt aus <see cref="TailDevice"/> (Schattenkopien geben den NTFS-Sicherungs-Bootsektor nicht immer heraus).
/// </summary>
public sealed class PartitionSource : IDisposable
{
    public PartitionSource(IBlockDevice device, long deviceOffset, long length, IVolumeAllocation? allocation)
    {
        Device = device;
        DeviceOffset = deviceOffset;
        Length = length;
        Allocation = allocation;
    }

    public IBlockDevice Device { get; }

    public long DeviceOffset { get; }

    public long Length { get; }

    /// <summary>Belegung; null = jeder Sektor wird gesichert.</summary>
    public IVolumeAllocation? Allocation { get; set; }

    /// <summary>Cluster, die als frei gelten (Auslagerungs-/Ruhezustandsdatei).</summary>
    public List<ClusterRange> Excluded { get; } = new();

    /// <summary>Byte-Offsets in der Partition, deren Block immer gesichert wird (Anfang ausgelassener Dateien, dann genullt).</summary>
    public List<long> ForcedOffsets { get; } = new();

    public IBlockDevice? TailDevice { get; set; }

    public long TailDeviceOffset { get; set; }

    /// <summary>Was hier anders lief (für das Protokoll).</summary>
    public List<string> Notes { get; } = new();

    /// <summary>Wird mit der Quelle freigegeben (Geräte, Volume-Handles).</summary>
    public List<IDisposable> Owned { get; } = new();

    public int SectorSize => Device.SectorSize;

    private long PrimaryEnd => Math.Min(Length, Device.Length - DeviceOffset);

    private long DataEnd => Allocation != null ? BlockMath.DataEnd(Allocation.DataOffset, Allocation.ClusterSize, Allocation.ClusterCount) : Length;

    /// <summary>Liest [offset, offset + dest.Length) der Partition.</summary>
    public void Read(long offset, Span<byte> dest)
    {
        if (offset < 0 || offset + dest.Length > Length) throw new ArgumentOutOfRangeException(nameof(offset));
        long end = offset + dest.Length;
        long primaryEnd = PrimaryEnd;
        if (end <= primaryEnd)
        {
            try
            {
                Device.Read(DeviceOffset + offset, dest);
                return;
            }
            catch (BlockDeviceException ex) when (TailDevice != null && !ex.IsDeviceLost && end > DataEnd)
            {
                // Rest hinter dem Dateisystem nicht lesbar: Dateisystemteil vom Gerät, Rest von der Platte
                long split = Math.Max(offset, Math.Min(end, AlignDown(DataEnd)));
                if (split > offset) Device.Read(DeviceOffset + offset, dest[..(int)(split - offset)]);
                TailDevice.Read(TailDeviceOffset + split, dest[(int)(split - offset)..]);
                return;
            }
        }
        if (offset < primaryEnd)
        {
            int first = (int)(primaryEnd - offset);
            Read(offset, dest[..first]);
            Read(primaryEnd, dest[first..]);
            return;
        }
        if (TailDevice == null)
            throw new BlockDeviceException(Device.Name, DeviceOffset + offset, dest.Length, Native.ERROR_SECTOR_NOT_FOUND, write: false);
        TailDevice.Read(TailDeviceOffset + offset, dest);
    }

    private long AlignDown(long v) => v - v % SectorSize;

    public void Dispose()
    {
        for (int i = Owned.Count - 1; i >= 0; i--)
        {
            try { Owned[i].Dispose(); }
            catch
            {
                // Freigabe darf nicht scheitern
            }
        }
        Owned.Clear();
    }
}

/// <summary>Öffnet die Partitionen eines Plans zum Lesen (echt: Platten und Schattenkopien; Tests: Dateien).</summary>
public interface IImageSourceProvider
{
    /// <summary>Einmal vor dem Lesen (z. B. Schattenkopien anlegen).</summary>
    Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct);

    PartitionSource Open(PlannedPartition partition, ImageBackupOptions options, IRunLog? log);

    /// <summary>Erste Bytes der Platte (MBR-Bootcode); null, wenn nicht lesbar.</summary>
    byte[]? ReadDiskHead(DiskInfo disk, int length);
}

/// <summary>
/// Liest alles direkt von den Platten, Belegung vom eingehängten Volume (ohne Schattenkopie). Für die Rettungsumgebung
/// (dort ist nichts in Benutzung) und als Grundlage für <c>ShadowImageSourceProvider</c>, der Datenvolumes aus Schattenkopien liest.
/// </summary>
public class DirectImageSourceProvider : IImageSourceProvider, IDisposable
{
    private readonly Dictionary<int, WindowsBlockDevice> _disks = new();

    public virtual Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;

    protected WindowsBlockDevice DiskDevice(DiskInfo disk)
    {
        lock (_disks)
        {
            if (!_disks.TryGetValue(disk.Number, out var dev))
            {
                dev = WindowsBlockDevice.OpenRead(disk.Path);
                // Nummern können sich ändern: Größe muss zum Katalog passen
                if (dev.Length != disk.Size)
                {
                    dev.Dispose();
                    throw new IOException(L.T($"{disk.Path} hat sich geändert (Größe {dev.Length:N0} statt {disk.Size:N0}). Bitte erneut versuchen.",
                                              $"{disk.Path} has changed (size {dev.Length:N0} instead of {disk.Size:N0}). Please try again."));
                }
                _disks[disk.Number] = dev;
            }
            return dev;
        }
    }

    public virtual PartitionSource Open(PlannedPartition p, ImageBackupOptions options, IRunLog? log)
    {
        var disk = DiskDevice(p.Disk);
        var src = new PartitionSource(disk, p.Partition.Offset, p.Partition.Length, null);
        if (p.Method != ReadMethod.Raw && p.Partition.Volume != null)
        {
            try
            {
                var alloc = WindowsVolumeAllocation.Open(Native.VolumeDevicePath(p.Partition.Volume.GuidPath));
                src.Owned.Add(alloc);
                src.Allocation = alloc;
            }
            catch (Exception ex)
            {
                src.Notes.Add(L.T($"{p.Display}: Belegung nicht lesbar ({ex.Message}), es wird jeder Sektor gesichert.",
                                  $"{p.Display}: allocation not readable ({ex.Message}), every sector is backed up."));
            }
        }
        return src;
    }

    public byte[]? ReadDiskHead(DiskInfo disk, int length)
    {
        try
        {
            var dev = DiskDevice(disk);
            int len = Math.Max(dev.SectorSize, (length + dev.SectorSize - 1) / dev.SectorSize * dev.SectorSize);
            var buf = new byte[len];
            dev.Read(0, buf);
            return buf.AsSpan(0, length).ToArray();
        }
        catch
        {
            return null;
        }
    }

    protected virtual void Dispose(bool disposing)
    {
        lock (_disks)
        {
            foreach (var d in _disks.Values) d.Dispose();
            _disks.Clear();
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}

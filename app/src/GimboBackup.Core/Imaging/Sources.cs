using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

/// <summary>
/// Eine geöffnete Partition zum Lesen: Gerät (Platte mit Offset, Schattenkopie oder Volume mit Offset 0), Belegung (null = roh)
/// und ausgeschlossene Cluster. Der Bereich hinter dem Ende des Geräts bzw. ein dort nicht lesbarer Rest hinter dem letzten Cluster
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

    /// <summary>Einschränkungen, die das Ergebnis zur Warnung machen (z. B. im Betrieb ohne Schattenkopie gelesen).</summary>
    public List<string> Warnings { get; } = new();

    /// <summary>Nach dem Lesen: Warnung, wenn sich die festgehaltene Belegung inzwischen vergrößert hat (sonst null).</summary>
    public Func<string?>? Recheck { get; set; }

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
                // Nummern können sich ändern: es muss noch dieselbe Platte sein wie im Katalog (gleiche Prüfung wie vor dem Zurückschreiben)
                string? why = PhysicalDiskTarget.VerifyIdentity(dev.Handle, disk.Identity);
                if (why != null)
                {
                    dev.Dispose();
                    throw new IOException(L.T($"{disk.Path} ist nicht mehr die geplante Platte ({why}). Bitte erneut versuchen.",
                                              $"{disk.Path} is no longer the planned disk ({why}). Please try again."));
                }
                _disks[disk.Number] = dev;
            }
            return dev;
        }
    }

    public virtual PartitionSource Open(PlannedPartition p, ImageBackupOptions options, IRunLog? log)
    {
        var disk = DiskDevice(p.Disk);
        if (p.Method != ReadMethod.Raw && p.Partition.Volume != null && ImagePlanner.IsLiveDataVolume(p)) return OpenLive(p, disk);
        var src = new PartitionSource(disk, p.Partition.Offset, p.Partition.Length, null);
        if (p.Method != ReadMethod.Raw && p.Partition.Volume != null)
        {
            try
            {
                string dev = Native.VolumeDevicePath(p.Partition.Volume.GuidPath);
                var alloc = WindowsVolumeAllocation.Open(dev);
                src.Owned.Add(alloc);
                // EFI/Wiederherstellung im Betrieb: erst Zwischengespeichertes auf die Platte, sonst fehlt es im roh gelesenen Abbild
                bool live = p.Method == ReadMethod.DirectUsed;
                if (live) WindowsVolumeAllocation.Flush(dev);
                // Belegung einmal festhalten: Bestimmen der Blöcke und Nullen beim Lesen sehen dieselbe Bitmap
                src.Allocation = BitmapAllocation.Capture(alloc) ?? (IVolumeAllocation)alloc;
                if (live && src.Allocation is BitmapAllocation first)
                    src.Recheck = () =>
                    {
                        // Zwischengespeichertes auf die Platte, damit auch das erneute Lesen des Inhalts (ImageBackupEngine) es sieht
                        WindowsVolumeAllocation.Flush(dev);
                        long grown;
                        try { grown = BitmapAllocation.Capture(alloc)?.NewlyUsed(first) ?? 0; }
                        catch { return null; } // nicht mehr lesbar: nichts zu vergleichen
                        return grown == 0 ? null
                            : L.T($"{p.Display}: wurde während der Sicherung beschrieben ({grown:N0} neu belegte Cluster fehlen im Abbild). Bitte die Sicherung wiederholen.",
                                  $"{p.Display}: was written to during the backup ({grown:N0} newly used clusters are missing from the image). Please run the backup again.");
                    };
            }
            catch (Exception ex)
            {
                src.Notes.Add(L.T($"{p.Display}: Belegung nicht lesbar ({ex.Message}), es wird jeder Sektor gesichert.",
                                  $"{p.Display}: allocation not readable ({ex.Message}), every sector is backed up."));
            }
        }
        return src;
    }

    /// <summary>
    /// Datenvolume ohne Schattenkopie (FAT/exFAT, Wechseldatenträger): sperren (stimmig) oder wenigstens leeren (Warnung) und
    /// über das Volume lesen, mit demselben Handle wie die Sperre (ein zweites ließe die Sperre nicht zu). So passen Daten und
    /// Belegung zusammen, auch mit BitLocker (auf der Platte stünde dort nur Geheimtext). Ein Rest hinter dem Ende des Volumes
    /// kommt von der Platte; lässt sich das Volume nicht als Gerät lesen, alles wie bisher von der Platte.
    /// </summary>
    private static PartitionSource OpenLive(PlannedPartition p, WindowsBlockDevice disk)
    {
        string dev = Native.VolumeDevicePath(p.Partition.Volume!.GuidPath);
        string fs = p.Partition.Volume.FileSystem;
        bool fat = fs.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) || fs.Equals("exFAT", StringComparison.OrdinalIgnoreCase);
        string why = fat ? "FAT/exFAT" : L.T($"{fs} auf Wechseldatenträger", $"{fs} on removable media");
        WindowsVolumeAllocation alloc;
        LiveVolumeState state;
        try
        {
            alloc = WindowsVolumeAllocation.OpenForLiveRead(dev, out state);
        }
        catch (Exception ex)
        {
            var raw = new PartitionSource(disk, p.Partition.Offset, p.Partition.Length, null);
            raw.Notes.Add(L.T($"{p.Display}: Belegung nicht lesbar ({ex.Message}), es wird jeder Sektor gesichert.",
                              $"{p.Display}: allocation not readable ({ex.Message}), every sector is backed up."));
            raw.Warnings.Add(L.T($"{p.Display}: ohne Schattenkopie und ohne Sperre gesichert ({why}). Dateien, die sich währenddessen geändert haben, können im Abbild uneinheitlich sein.",
                                 $"{p.Display}: saved without a snapshot and without a lock ({why}). Files that changed meanwhile may be inconsistent in the image."));
            return raw;
        }
        WindowsBlockDevice? volume = null;
        string? volumeError = null;
        try { volume = WindowsBlockDevice.FromHandle(alloc.Handle, dev, writable: false, p.Disk.SectorSize); }
        catch (Exception ex) { volumeError = ex.Message; }
        var src = volume != null
            ? new PartitionSource(volume, 0, p.Partition.Length, null) { TailDevice = disk, TailDeviceOffset = p.Partition.Offset }
            : new PartitionSource(disk, p.Partition.Offset, p.Partition.Length, null);
        // Freigabe rückwärts: zuerst das Gerät (Handle gehört der Belegung), dann Sperre und Handle
        src.Owned.Add(alloc);
        if (volume != null) src.Owned.Add(volume);
        if (volumeError != null)
            src.Notes.Add(L.T($"{p.Display}: Volume nicht als Gerät lesbar ({volumeError}), es wird von der Platte gelesen.",
                              $"{p.Display}: volume not readable as a device ({volumeError}), reading from the disk."));
        if (state == LiveVolumeState.Locked)
            src.Notes.Add(L.T($"{p.Display}: ohne Schattenkopie ({why}), während der Sicherung gesperrt; der Stand ist stimmig.",
                              $"{p.Display}: no shadow copy ({why}), locked during the backup; the state is consistent."));
        else
            src.Warnings.Add(L.T($"{p.Display}: ohne Schattenkopie gesichert ({why}, in Benutzung und nicht sperrbar). Dateien, die sich währenddessen geändert haben, können im Abbild uneinheitlich sein.",
                                 $"{p.Display}: saved without a snapshot ({why}, in use and could not be locked). Files that changed meanwhile may be inconsistent in the image."));
        try
        {
            // Belegung einmal festhalten: Bestimmen der Blöcke und Nullen beim Lesen sehen dieselbe Bitmap
            src.Allocation = BitmapAllocation.Capture(alloc) ?? (IVolumeAllocation)alloc;
        }
        catch (Exception ex)
        {
            src.Notes.Add(L.T($"{p.Display}: Belegung nicht lesbar ({ex.Message}), es wird jeder Sektor gesichert.",
                              $"{p.Display}: allocation not readable ({ex.Message}), every sector is backed up."));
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

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Hashing;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Imaging;

/// <summary>Repository im Speicher (Ersatz für das echte Repository, das parallel entsteht): XxHash128 als Schlüssel, entdoppelt.</summary>
public sealed class MemoryChunkStore : IChunkSink, IChunkSource
{
    private readonly ConcurrentDictionary<ChunkId, byte[]> _chunks = new();
    private long _puts;

    /// <summary>Nur zählen und Schlüssel bilden, nichts behalten (Leistungstest).</summary>
    public bool HashOnly { get; init; }

    /// <summary>Wartezeit je PutAsync (Pause/Abbruch-Tests).</summary>
    public TimeSpan PutDelay { get; init; }

    public long Puts => Interlocked.Read(ref _puts);

    public int Count => _chunks.Count;

    public IEnumerable<byte[]> AllChunks => _chunks.Values;

    public static ChunkId Key(ReadOnlySpan<byte> data)
    {
        var h = XxHash128.HashToUInt128(data);
        return new ChunkId((ulong)(h >> 64), (ulong)h);
    }

    public async ValueTask<ChunkRef> PutAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        if (PutDelay > TimeSpan.Zero) await Task.Delay(PutDelay, ct);
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _puts);
        var id = Key(data.Span);
        if (!HashOnly) _chunks.TryAdd(id, data.ToArray());
        return new ChunkRef(id, data.Length);
    }

    public async ValueTask<IReadOnlyList<ChunkRef>> PutBlockListAsync(IReadOnlyList<BlockRef> blocks, CancellationToken ct = default)
    {
        // 28 Bytes je Eintrag, in Teilen zu höchstens 1000 Einträgen (prüft mehrteilige Listen)
        var parts = new List<ChunkRef>();
        for (int i = 0; i < blocks.Count; i += 1000)
        {
            int n = Math.Min(1000, blocks.Count - i);
            var buf = new byte[n * 28];
            for (int j = 0; j < n; j++)
            {
                var b = blocks[i + j];
                BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(j * 28), b.Index);
                b.Id.Write(buf.AsSpan(j * 28 + 8));
                BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(j * 28 + 24), b.Length);
            }
            var id = Key(buf);
            _chunks.TryAdd(id, buf);
            parts.Add(new ChunkRef(id, buf.Length));
        }
        await Task.Yield();
        return parts;
    }

    /// <summary>Wartezeit je ReadAsync (langsames Repository beim Wiederherstellen).</summary>
    public TimeSpan ReadDelay { get; set; }

    public async ValueTask ReadAsync(ChunkRef chunk, Memory<byte> dest, CancellationToken ct = default)
    {
        if (ReadDelay > TimeSpan.Zero) await Task.Delay(ReadDelay, ct);
        Read(chunk, dest);
    }

    private void Read(ChunkRef chunk, Memory<byte> dest)
    {
        if (!_chunks.TryGetValue(chunk.Id, out var data) || data.Length != chunk.Length)
            throw new RepoCorruptException($"Block {chunk.Id} fehlt");
        if (Key(data) != chunk.Id) throw new RepoCorruptException($"Block {chunk.Id} beschädigt");
        data.CopyTo(dest);
    }

    public ValueTask<IReadOnlyList<BlockRef>> ReadBlockListAsync(IReadOnlyList<ChunkRef> parts, CancellationToken ct = default)
    {
        var list = new List<BlockRef>();
        foreach (var p in parts)
        {
            if (!_chunks.TryGetValue(p.Id, out var buf)) throw new RepoCorruptException("Blockliste fehlt");
            for (int o = 0; o < buf.Length; o += 28)
                list.Add(new BlockRef(BinaryPrimitives.ReadInt64LittleEndian(buf.AsSpan(o)), ChunkId.Read(buf.AsSpan(o + 8)), BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(o + 24))));
        }
        return ValueTask.FromResult<IReadOnlyList<BlockRef>>(list);
    }

    public bool Remove(ChunkId id) => _chunks.TryRemove(id, out _);

    public bool Has(ChunkId id) => _chunks.ContainsKey(id);
}

/// <summary>Temporärer Ordner unter %TEMP%\gimbo-image-tests-&lt;zufall&gt;, wird beim Dispose gelöscht.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gimbo-image-tests-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
                return;
            }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}

/// <summary>Beschreibung einer Testpartition.</summary>
public sealed class TestPartition
{
    public long Offset { get; init; }
    public long Length { get; init; }
    public int ClusterSize { get; init; } = 4096;
    public long DataOffset { get; init; }
    /// <summary>Kein Dateisystem: wird roh gesichert.</summary>
    public bool Raw { get; init; }
    public PartitionRole Role { get; init; } = PartitionRole.Basic;
    public string FileSystem { get; init; } = "NTFS";
    /// <summary>Anteil belegter Cluster (zufällig verteilt, in Läufen).</summary>
    public double UsedFraction { get; init; } = 0.4;

    // nach dem Aufbau gefüllt
    public BitmapAllocation? Allocation { get; set; }
    public long ClusterCount => Raw ? 0 : (Length - DataOffset) / ClusterSize - (Length - DataOffset >= 2L * ClusterSize ? 1 : 0);
}

/// <summary>
/// Datei-Platte mit Partitionen: belegte Cluster, Kopf (vor Cluster 0) und Ende (hinter dem letzten Cluster) mit Zufallsdaten,
/// freie Cluster mit einem erkennbaren „gelöschten“ Muster (darf nie im Abbild landen).
/// </summary>
public sealed class TestDisk : IDisposable
{
    public static readonly byte[] DeletedMarker = "GELOESCHT-GEHEIM"u8.ToArray();

    public TestDisk(string path, long size, int sectorSize, IReadOnlyList<TestPartition> partitions, int seed = 1, DiskStyle style = DiskStyle.Gpt)
    {
        Device = FileBlockDevice.Create(path, size, sectorSize);
        Partitions = partitions;
        var rnd = new Random(seed);
        Info = new DiskInfo
        {
            Number = 7,
            Model = "Test Disk",
            Serial = "TEST-" + seed,
            Bus = "SATA",
            Size = size,
            SectorSize = sectorSize,
            Style = style,
            DiskId = style == DiskStyle.Gpt ? new Guid(seed, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10) : Guid.Empty,
            Signature = style == DiskStyle.Mbr ? 0x12345678u + (uint)seed : 0,
            LayoutKnown = true,
        };
        int num = 1;
        foreach (var tp in partitions)
        {
            var pi = new PartitionInfo
            {
                Number = num++,
                Offset = tp.Offset,
                Length = tp.Length,
                Role = tp.Role,
                Type = tp.Role switch { PartitionRole.Efi => PartitionTypes.Efi, PartitionRole.Msr => PartitionTypes.Msr, PartitionRole.Recovery => PartitionTypes.Recovery, _ => PartitionTypes.BasicData },
                Id = new Guid(seed, (short)num, 0, 1, 2, 3, 4, 5, 6, 7, 8),
                MbrType = style == DiskStyle.Mbr ? (byte)0x07 : (byte)0,
                Name = "Part " + num,
                Attributes = tp.Role == PartitionRole.Recovery ? 0x8000000000000001UL : 0,
                Volume = tp.Raw ? null : new VolumeInfo
                {
                    GuidPath = $@"\\?\Volume{{{Guid.NewGuid()}}}\",
                    FileSystem = tp.FileSystem,
                    Label = "TEST" + num,
                    Size = tp.Length,
                    ClusterSize = tp.ClusterSize,
                    Extents = [new VolumeExtent(7, tp.Offset, tp.Length)],
                },
            };
            Info.Partitions.Add(pi);
            Fill(tp, rnd);
        }
        Catalog = new DiskCatalogSnapshot { Disks = [Info], Volumes = Info.Partitions.Where(p => p.Volume != null).Select(p => p.Volume!).ToList() };
    }

    public FileBlockDevice Device { get; }

    public DiskInfo Info { get; }

    public DiskCatalogSnapshot Catalog { get; }

    public IReadOnlyList<TestPartition> Partitions { get; }

    private void Fill(TestPartition tp, Random rnd)
    {
        var buf = new byte[tp.Length];
        rnd.NextBytes(buf);
        if (!tp.Raw)
        {
            var alloc = new BitmapAllocation(tp.ClusterSize, tp.ClusterCount, tp.DataOffset);
            // Läufe belegter Cluster zufälliger Länge; Cluster 0 immer belegt (Bootsektor bei NTFS)
            long c = 0;
            while (c < tp.ClusterCount)
            {
                long run = 1 + rnd.Next(0, 300);
                bool used = c == 0 || rnd.NextDouble() < tp.UsedFraction;
                long n = Math.Min(run, tp.ClusterCount - c);
                if (used) alloc.Set(c, n);
                c += n;
            }
            tp.Allocation = alloc;
            // freie Cluster: „gelöschte“ Daten mit Marker
            for (long k = 0; k < tp.ClusterCount; k++)
            {
                if (alloc.IsUsed(k)) continue;
                var span = buf.AsSpan((int)(tp.DataOffset + k * tp.ClusterSize), tp.ClusterSize);
                for (int o = 0; o + DeletedMarker.Length <= span.Length; o += DeletedMarker.Length) DeletedMarker.CopyTo(span[o..]);
            }
        }
        Device.Write(tp.Offset, buf);
    }

    public PlannedPartition Planned(int index) => new() { Disk = Info, Partition = Info.Partitions[index], Method = Partitions[index].Raw ? ReadMethod.Raw : ReadMethod.DirectUsed };

    /// <summary>Plan für die ganze Platte (direktes Lesen mit Belegung).</summary>
    public ImagePlan WholePlan()
    {
        var plan = new ImagePlan();
        var pd = new PlannedDisk { Disk = Info, Whole = true };
        for (int i = 0; i < Partitions.Count; i++) pd.Partitions.Add(Planned(i));
        plan.Disks.Add(pd);
        return plan;
    }

    /// <summary>Bytes der Partition, die gesichert sein müssen (Kopf, belegte Cluster, Ende); Rest muss 0 sein.</summary>
    public bool[] MustMatch(int index)
    {
        var tp = Partitions[index];
        var m = new bool[tp.Length];
        if (tp.Raw)
        {
            Array.Fill(m, true);
            return m;
        }
        var a = tp.Allocation!;
        long dataEnd = tp.DataOffset + tp.ClusterCount * tp.ClusterSize;
        for (long i = 0; i < tp.DataOffset; i++) m[i] = true;
        for (long i = dataEnd; i < tp.Length; i++) m[i] = true;
        for (long c = 0; c < tp.ClusterCount; c++)
            if (a.IsUsed(c)) Array.Fill(m, true, (int)(tp.DataOffset + c * tp.ClusterSize), tp.ClusterSize);
        return m;
    }

    public byte[] ReadPartition(IBlockDevice dev, int index, long baseOffset = -1)
    {
        var tp = Partitions[index];
        var buf = new byte[tp.Length];
        dev.Read(baseOffset >= 0 ? baseOffset : tp.Offset, buf);
        return buf;
    }

    public void Dispose() => Device.Dispose();
}

/// <summary>Quellen aus einer Test-Platte (Gerät optional umhüllt, z. B. mit Lesefehlern).</summary>
public sealed class TestSourceProvider(TestDisk disk, IBlockDevice? device = null) : IImageSourceProvider
{
    public List<ClusterRange> Excluded { get; } = new();

    public List<long> Forced { get; } = new();

    public IBlockDevice? TailDevice { get; init; }

    public int Opened { get; private set; }

    public Task PrepareAsync(ImagePlan plan, ImageBackupOptions options, IRunLog? log, CancellationToken ct) => Task.CompletedTask;

    public PartitionSource Open(PlannedPartition partition, ImageBackupOptions options, IRunLog? log)
    {
        Opened++;
        int i = disk.Info.Partitions.IndexOf(partition.Partition);
        var tp = disk.Partitions[i];
        var src = new PartitionSource(device ?? disk.Device, tp.Offset, tp.Length, partition.Method == ReadMethod.Raw ? null : tp.Allocation);
        src.Excluded.AddRange(Excluded);
        src.ForcedOffsets.AddRange(Forced);
        if (TailDevice != null)
        {
            src.TailDevice = TailDevice;
            src.TailDeviceOffset = tp.Offset;
        }
        return src;
    }

    public byte[]? ReadDiskHead(DiskInfo d, int length)
    {
        var buf = new byte[disk.Device.SectorSize];
        disk.Device.Read(0, buf);
        return buf.AsSpan(0, length).ToArray();
    }
}

/// <summary>Gerät mit simulierten defekten Sektoren und optionalem „abgezogen“ nach n Lesevorgängen.</summary>
public sealed class FaultyDevice(IBlockDevice inner) : IBlockDevice
{
    public HashSet<long> BadSectors { get; } = new();

    /// <summary>Fehlercode der defekten Sektoren (23 = CRC).</summary>
    public int BadSectorError { get; init; } = 23;

    /// <summary>Ab dieser Stelle schlägt jedes Lesen fehl (USB-Adapter nach einem Reset, Fehler 1117).</summary>
    public long FailFrom { get; init; } = -1;

    public int LoseAfterReads { get; init; } = -1;

    /// <summary>Schreibvorgänge an dieser Stelle verfälschen (Prüfung nach dem Schreiben).</summary>
    public long CorruptWriteAt { get; init; } = -1;

    private int _reads;

    public string Name => "faulty:" + inner.Name;
    public long Length => inner.Length;
    public int SectorSize => inner.SectorSize;
    public bool CanWrite => inner.CanWrite;

    public void Read(long offset, Span<byte> dest)
    {
        if (LoseAfterReads >= 0 && Interlocked.Increment(ref _reads) > LoseAfterReads)
            throw new BlockDeviceException(Name, offset, dest.Length, 1167, write: false);
        if (FailFrom >= 0 && offset + dest.Length > FailFrom)
            throw new BlockDeviceException(Name, offset, dest.Length, 1117, write: false);
        for (long s = offset / SectorSize; s < (offset + dest.Length + SectorSize - 1) / SectorSize; s++)
            if (BadSectors.Contains(s)) throw new BlockDeviceException(Name, offset, dest.Length, BadSectorError, write: false);
        inner.Read(offset, dest);
    }

    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        if (CorruptWriteAt >= offset && CorruptWriteAt < offset + data.Length)
        {
            var copy = data.ToArray();
            copy[CorruptWriteAt - offset] ^= 0xFF;
            inner.Write(offset, copy);
            return;
        }
        inner.Write(offset, data);
    }

    public void Flush() => inner.Flush();
    public void Dispose() { }
}

/// <summary>Bereich eines Geräts als eigenes Gerät (für PartitionSource-Tests mit kürzerem „Schattenkopie“-Gerät).</summary>
public sealed class SliceDevice(IBlockDevice inner, long offset, long length) : IBlockDevice
{
    public string Name => $"slice:{inner.Name}";
    public long Length => length;
    public int SectorSize => inner.SectorSize;
    public bool CanWrite => false;
    public HashSet<long> FailFrom { get; } = new();

    public void Read(long o, Span<byte> dest)
    {
        if (o < 0 || o + dest.Length > length) throw new BlockDeviceException(Name, o, dest.Length, 27, write: false);
        foreach (var f in FailFrom)
            if (o + dest.Length > f) throw new BlockDeviceException(Name, o, dest.Length, 87, write: false);
        inner.Read(offset + o, dest);
    }

    public void Write(long o, ReadOnlySpan<byte> data) => throw new InvalidOperationException();
    public void Flush() { }
    public void Dispose() { }
}

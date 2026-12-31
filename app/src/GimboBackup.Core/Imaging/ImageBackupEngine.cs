using System.Diagnostics;
using System.IO.Hashing;
using System.Threading.Channels;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

public sealed class ImageBackupOptions
{
    /// <summary>Blockgröße (Zweierpotenz, Standard 1 MiB). Kleiner = feinere Entdoppelung, mehr Verwaltungsaufwand.</summary>
    public int BlockSize { get; set; } = BlockMath.DefaultBlockSize;

    /// <summary>Arbeiter für Nullsetzen und Speichern (0 = Prozessorkerne, höchstens 16).</summary>
    public int Workers { get; set; }

    /// <summary>Größe einer Leseanforderung (wird auf ganze Blöcke gerundet).</summary>
    public int ReadSize { get; set; } = 4 << 20;

    /// <summary>Auslagerungs-, Ruhezustands- und swapfile als frei behandeln.</summary>
    public bool SkipPageFiles { get; set; } = true;

    /// <summary>Auszulassende Ordner je Volume-Kennung, relativ zur Wurzel (<see cref="ImageFolders.Resolve"/>).</summary>
    public IReadOnlyDictionary<string, List<string>> SkipFolders { get; set; } = new Dictionary<string, List<string>>();

    public string JobId { get; set; } = "";

    public string JobName { get; set; } = "";

    /// <summary>So viele unlesbare Stellen werden einzeln protokolliert, danach nur noch gezählt.</summary>
    public int MaxLoggedReadErrors { get; set; } = 50;

    /// <summary>Summe ganz unlesbarer Anforderungen, ab der abgebrochen wird: eine sterbende Platte ergibt noch ein Teilabbild, ein USB-Adapter, der nach einem Reset alles mit Fehlern beantwortet, nicht.</summary>
    public long MaxDeadBytes { get; set; } = 64L << 20;

    public int EffectiveWorkers => Workers > 0 ? Workers : Math.Clamp(Environment.ProcessorCount, 1, 16);
}

public sealed class ImageBackupResult
{
    public required SnapshotManifest Manifest { get; init; }

    /// <summary>Success oder Warning (unlesbare Stellen, Partitionen roh statt belegt).</summary>
    public RunOutcome Outcome { get; init; }

    public long BytesRead { get; init; }

    public int UnreadableRanges { get; init; }

    public long UnreadableBytes { get; init; }

    public TimeSpan Duration { get; init; }

    /// <summary>„3 Partitionen · 42,1 GB gesichert · 812 MB/s“.</summary>
    public string Summary { get; init; } = "";
}

/// <summary>Sichert nur Blöcke mit belegten Clustern (freie darin genullt): ein Lese-Thread je Platte, N Arbeiter, fester Pufferbestand; Unlesbares wird stückweise erneut gelesen, sonst genullt und protokolliert.</summary>
public sealed class ImageBackupEngine
{
    private readonly IChunkSink _sink;
    private readonly IImageSourceProvider _sources;
    private readonly ImageBackupOptions _o;

    public ImageBackupEngine(IChunkSink sink, IImageSourceProvider sources, ImageBackupOptions? options = null)
    {
        _sink = sink;
        _sources = sources;
        _o = options ?? new ImageBackupOptions();
    }

    private sealed class PartWork
    {
        public required PlannedPartition Planned { get; init; }
        public required PartitionSource Source { get; init; }
        public IVolumeAllocation? Allocation { get; set; }
        public required BlockSet Blocks { get; init; }
        public long UsedClusters { get; init; }
        public long Bytes { get; init; }
        public readonly List<BlockRef> Refs = new();
        /// <summary>Im Betrieb gelesen (<see cref="PartitionSource.Recheck"/>): Prüfsumme je Leseanforderung (erster Block → Länge, Prüfsumme).</summary>
        public Dictionary<long, (int Length, UInt128 Hash)>? Hashes { get; init; }
    }

    private sealed class ReadJob
    {
        public required PartWork Part { get; init; }
        public long FirstBlock { get; init; }
        public int BlockCount { get; init; }
        public required AlignedBuffer Buffer { get; init; }
        public int Length { get; init; }
        public List<(int Offset, int Length)>? Zero { get; init; }
    }

    private sealed class ReadErrors
    {
        public int Ranges;
        public long Bytes;
        /// <summary>Unlesbare Sektoren nur in freien/ausgelassenen Clustern (werden ohnehin genullt, zählen nicht).</summary>
        public int Ignored;
        /// <summary>Summe der Anforderungen, die auch Stück für Stück ganz unlesbar waren.</summary>
        public long Dead;
    }

    /// <summary>Der Sicherungsstand im Ergebnis hat noch keine Id; der Aufrufer committet ihn im Repository.</summary>
    public async Task<ImageBackupResult> RunAsync(ImagePlan plan, IProgress<RunProgress>? progress = null, PauseGate? pause = null,
        IRunLog? log = null, CancellationToken ct = default)
    {
        if (plan.IsEmpty) throw new InvalidOperationException(L.T("Nichts zu sichern.", "Nothing to back up."));
        var sw = Stopwatch.StartNew();
        var created = DateTime.Now;
        int bs = _o.BlockSize;
        pause ??= new PauseGate();

        progress?.Report(new RunProgress(RunPhase.Snapshot, 0, 0));
        await _sources.PrepareAsync(plan, _o, log, ct).ConfigureAwait(false);

        var work = new List<PartWork>();
        bool degraded = false;
        bool warned = false;
        try
        {
            progress?.Report(new RunProgress(RunPhase.Scan, 0, 0, 0, plan.Partitions.Count()));
            foreach (var pd in plan.Disks)
            {
                foreach (var p in pd.Partitions)
                {
                    ct.ThrowIfCancellationRequested();
                    var src = _sources.Open(p, _o, log);
                    try
                    {
                        foreach (var n in src.Notes) log.Info(n);
                        foreach (var n in src.Warnings)
                        {
                            log.Warn(n);
                            warned = true;
                        }
                        BlockMath.ValidateBlockSize(bs, src.SectorSize);
                        if (p.Partition.Offset % src.SectorSize != 0 || p.Partition.Length % src.SectorSize != 0)
                            throw new IOException($"{p.Display}: Partition nicht auf Sektoren ({src.SectorSize}) ausgerichtet");
                        var alloc = src.Allocation;
                        if (alloc != null && !BlockMath.FitsPartition(src.Length, alloc.DataOffset, alloc.ClusterSize, alloc.ClusterCount))
                        {
                            log.Warn(L.T($"{p.Display}: Belegung passt nicht zur Partition (Cluster {alloc.ClusterCount:N0} × {alloc.ClusterSize}, Beginn {alloc.DataOffset:N0}); es wird jeder Sektor gesichert.",
                                         $"{p.Display}: allocation does not fit the partition ({alloc.ClusterCount:N0} × {alloc.ClusterSize} clusters, start {alloc.DataOffset:N0}); every sector is backed up."));
                            alloc = null;
                            src.Allocation = null;
                        }
                        if (p.Method != ReadMethod.Raw && alloc == null) degraded = true;
                        var cursor = alloc != null ? new BitmapCursor(alloc, src.Excluded) : null;
                        var set = SaveMap.Compute(src.Length, bs, alloc, cursor, src.ForcedOffsets, ct, out long used);
                        long bytes = 0;
                        foreach (var (start, count) in set.Runs())
                            bytes += Math.Min(src.Length, (start + count) * (long)bs) - start * (long)bs;
                        work.Add(new PartWork { Planned = p, Source = src, Allocation = alloc, Blocks = set, UsedClusters = used, Bytes = bytes, Hashes = src.Recheck != null ? new() : null });
                    }
                    catch
                    {
                        src.Dispose();
                        throw;
                    }
                }
            }

            long total = work.Sum(w => w.Bytes);
            log.Info(L.T($"Zu sichern: {Fmt.Bytes(total)} in {work.Count} Partitionen.", $"To back up: {Fmt.Bytes(total)} in {work.Count} partitions."));

            var errors = new ReadErrors();
            long done = await CopyAsync(work, total, progress, pause, log, errors, ct).ConfigureAwait(false);
            foreach (var w in work)
            {
                foreach (var changed in new[] { w.Source.Recheck?.Invoke(), ContentChanged(w, ct) }.OfType<string>())
                {
                    log.Warn(changed);
                    warned = true;
                }
            }

            progress?.Report(new RunProgress(RunPhase.Commit, done, total));
            var manifest = new SnapshotManifest
            {
                Created = created,
                JobId = _o.JobId,
                JobName = _o.JobName,
                Machine = Environment.MachineName,
                OsVersion = SystemInfo.OsVersion(),
                TotalBytes = total,
            };
            foreach (var pd in plan.Disks)
            {
                var d = pd.Disk;
                var di = new DiskImage
                {
                    Number = d.Number,
                    Model = d.Model,
                    Serial = d.Serial,
                    Bus = d.Bus,
                    Size = d.Size,
                    SectorSize = d.SectorSize,
                    Style = d.Style switch { DiskStyle.Gpt => "GPT", DiskStyle.Mbr => "MBR", _ => "RAW" },
                    DiskId = d.DiskId,
                    Signature = d.Signature,
                    IsSystem = d.IsSystem,
                    Partial = !pd.Whole,
                };
                foreach (var w in work.Where(w => w.Planned.Disk.Number == d.Number).OrderBy(w => w.Planned.Partition.Offset))
                {
                    ct.ThrowIfCancellationRequested();
                    var p = w.Planned.Partition;
                    w.Refs.Sort((a, b) => a.Index.CompareTo(b.Index));
                    var list = await _sink.PutBlockListAsync(w.Refs, ct).ConfigureAwait(false);
                    di.Partitions.Add(new PartitionImage
                    {
                        Number = p.Number,
                        Offset = p.Offset,
                        Length = p.Length,
                        Type = p.Type,
                        Id = p.Id,
                        MbrType = p.MbrType,
                        MbrActive = p.MbrActive,
                        Name = p.Name,
                        Attributes = p.Attributes,
                        Role = PartitionTypes.ToManifestRole(p.Role),
                        Letter = p.Volume?.Letter,
                        Label = p.Volume is { Label.Length: > 0 } ? p.Volume.Label : null,
                        FileSystem = p.Volume is { FileSystem.Length: > 0 } ? p.Volume.FileSystem : null,
                        IsWindows = p.Volume?.IsWindows == true,
                        ClusterSize = w.Allocation?.ClusterSize ?? p.Volume?.ClusterSize ?? 0,
                        BlockSize = bs,
                        UsedBytes = w.Allocation != null ? w.UsedClusters * w.Allocation.ClusterSize : p.Volume?.Used ?? p.Length,
                        BlockCount = w.Refs.Count,
                        BlockList = list.ToList(),
                        UsedOnly = w.Allocation != null,
                        // ohne Belegung wurde jeder Sektor gesichert, dann fehlt nichts
                        SkippedFolders = w.Allocation != null && w.Source.SkippedFolders.Count > 0 ? w.Source.SkippedFolders : null,
                    });
                }
                manifest.Disks.Add(di);
                if (d.Style == DiskStyle.Mbr && pd.Whole)
                {
                    // BIOS-Start braucht den Bootcode im MBR (die Partitionstabelle schreibt Windows beim Wiederherstellen neu)
                    var head = _sources.ReadDiskHead(d, 440);
                    if (head != null) manifest.Meta[ImageMeta.MbrCodeKey(d.Number)] = Convert.ToBase64String(head);
                    else
                    {
                        log.Warn(L.T($"{d.Display}: Bootcode im MBR nicht lesbar. Wird die ganze Platte wiederhergestellt, startet sie im BIOS-Modus womöglich nicht.",
                                     $"{d.Display}: MBR boot code not readable. If the whole disk is restored, it may not start in BIOS mode."));
                        warned = true;
                    }
                    if (d.HasExtendedPartitions)
                    {
                        manifest.Meta[ImageMeta.ExtendedKey(d.Number)] = "1";
                        bool win = di.IsSystem || di.Partitions.Any(p => p.IsWindows);
                        log.Warn(L.T($"{d.Display} hat eine erweiterte Partition. Als ganze Platte lässt sich diese Sicherung nicht zurückschreiben, nur Partition für Partition." + (win ? " Auf einer neuen, leeren Platte startet Windows daraus nicht." : ""),
                                     $"{d.Display} has an extended partition. This backup cannot be restored as a whole disk, only partition by partition." + (win ? " On a new, empty disk Windows will not start from it." : "")));
                        warned = true;
                    }
                }
            }
            if (errors.Ranges > 0)
                manifest.Meta[ImageMeta.UnreadableKey] = $"{errors.Ranges};{errors.Bytes}";
            var skipped = manifest.Disks.SelectMany(d => d.Partitions).SelectMany(p => p.SkippedFolders ?? []).ToList();
            if (skipped.Count > 0) manifest.Format = SnapshotManifest.FormatWithSkippedFolders;
            manifest.Seconds = sw.Elapsed.TotalSeconds;

            var outcome = errors.Ranges > 0 || degraded || warned ? RunOutcome.Warning : RunOutcome.Success;
            double speed = sw.Elapsed.TotalSeconds > 0 ? done / sw.Elapsed.TotalSeconds : 0;
            string summary = L.T($"{work.Count} Partitionen · {Fmt.Bytes(done)} gesichert · {Fmt.Speed(speed)}",
                                 $"{work.Count} partitions · {Fmt.Bytes(done)} backed up · {Fmt.Speed(speed)}");
            if (skipped.Count > 0)
                summary += L.T($" · {skipped.Count} Ordner ausgelassen ({Fmt.Bytes(skipped.Sum(f => f.Bytes))})",
                               $" · {skipped.Count} folder{(skipped.Count == 1 ? "" : "s")} skipped ({Fmt.Bytes(skipped.Sum(f => f.Bytes))})");
            if (errors.Ranges > 0)
                summary += L.T($" · {errors.Ranges} unlesbare Stellen ({Fmt.Bytes(errors.Bytes)}) mit Nullen gefüllt",
                               $" · {errors.Ranges} unreadable areas ({Fmt.Bytes(errors.Bytes)}) filled with zeros");
            progress?.Report(new RunProgress(RunPhase.Done, done, total, work.Sum(w => w.Refs.Count), work.Sum(w => w.Refs.Count), null, speed));
            return new ImageBackupResult
            {
                Manifest = manifest,
                Outcome = outcome,
                BytesRead = done,
                UnreadableRanges = errors.Ranges,
                UnreadableBytes = errors.Bytes,
                Duration = sw.Elapsed,
                Summary = summary,
            };
        }
        finally
        {
            foreach (var w in work) w.Source.Dispose();
        }
    }

    private async Task<long> CopyAsync(List<PartWork> work, long total, IProgress<RunProgress>? progress, PauseGate pause, IRunLog? log,
        ReadErrors errors, CancellationToken outer)
    {
        int bs = _o.BlockSize;
        int workers = _o.EffectiveWorkers;
        int readSize = Math.Max(bs, _o.ReadSize / bs * bs);
        int blocksPerRead = readSize / bs;
        var readers = work.GroupBy(w => w.Planned.Disk.Number).ToList();
        // Puffer: je Arbeiter einer in Arbeit, dazu die Warteschlange und je Leser einer im Lesen
        using var pool = new AlignedBufferPool(workers * 2 + readers.Count, readSize);
        var channel = Channel.CreateBounded<ReadJob>(new BoundedChannelOptions(workers) { SingleWriter = false, SingleReader = false });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = cts.Token;

        long done = 0;
        long items = 0;
        long itemsTotal = work.Sum(w => w.Blocks.Count);
        var sw = Stopwatch.StartNew();
        long lastReport = 0;
        string current = "";

        void Report(bool force)
        {
            if (progress == null) return;
            long now = sw.ElapsedMilliseconds;
            long last = Interlocked.Read(ref lastReport);
            if (!force && now - last < 250) return;
            if (!force && Interlocked.CompareExchange(ref lastReport, now, last) != last) return;
            long d = Interlocked.Read(ref done);
            double speed = sw.Elapsed.TotalSeconds > 0.2 ? d / sw.Elapsed.TotalSeconds : 0;
            progress.Report(new RunProgress(RunPhase.Backup, d, total, Interlocked.Read(ref items), itemsTotal, current, speed));
        }

        var readerTasks = readers.Select(group => Task.Factory.StartNew(() =>
        {
            // Fällt eine Platte aus, sofort alles anhalten: die übrigen läsen sonst erst stundenlang zu Ende
            try { ReadGroup(group); }
            catch
            {
                cts.Cancel();
                throw;
            }
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToList();

        void ReadGroup(IEnumerable<PartWork> group)
        {
            var zero = new List<(int, int)>();
            foreach (var w in group)
            {
                var src = w.Source;
                var cursor = w.Allocation != null ? new BitmapCursor(w.Allocation, src.Excluded) : null;
                foreach (var (runStart, runCount) in w.Blocks.Runs())
                {
                    for (long b = runStart; b < runStart + runCount; b += blocksPerRead)
                    {
                        ct.ThrowIfCancellationRequested();
                        pause.Wait(ct);
                        int count = (int)Math.Min(blocksPerRead, runStart + runCount - b);
                        long offset = b * bs;
                        int len = (int)(Math.Min(src.Length, (b + count) * (long)bs) - offset);
                        current = $"{w.Planned.Partition.Display} · {L.T("Block", "block")} {b:N0}";
                        var buf = pool.Rent(ct);
                        try
                        {
                            ReadResilient(w, cursor, offset, buf.Span[..len], errors, log, ct);
                            List<(int Offset, int Length)>? zr = null;
                            if (cursor != null)
                            {
                                for (int i = 0; i < count; i++)
                                {
                                    long blockStart = (b + i) * (long)bs;
                                    int blen = (int)Math.Min(bs, src.Length - blockStart);
                                    SaveMap.FreeRanges(blockStart, blen, w.Allocation!, cursor, zero);
                                    if (zero.Count == 0) continue;
                                    zr ??= new List<(int, int)>();
                                    foreach (var (o, l) in zero) zr.Add((i * bs + o, l));
                                }
                            }
                            var job = new ReadJob { Part = w, FirstBlock = b, BlockCount = count, Buffer = buf, Length = len, Zero = zr };
                            channel.Writer.WriteAsync(job, ct).AsTask().GetAwaiter().GetResult();
                        }
                        catch
                        {
                            pool.Return(buf);
                            throw;
                        }
                    }
                }
            }
        }

        var allRead = Task.WhenAll(readerTasks).ContinueWith(t =>
        {
            if (t.IsFaulted) cts.Cancel();
            channel.Writer.TryComplete(t.Exception?.GetBaseException());
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        var workerTasks = Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            try
            {
                while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                {
                    while (channel.Reader.TryRead(out var job))
                    {
                        try
                        {
                            if (job.Zero != null)
                                foreach (var (o, l) in job.Zero) job.Buffer.Span.Slice(o, l).Clear();
                            if (job.Part.Hashes is { } hs)
                            {
                                var h = XxHash128.HashToUInt128(job.Buffer.Span[..job.Length]);
                                lock (hs) hs[job.FirstBlock] = (job.Length, h);
                            }
                            for (int i = 0; i < job.BlockCount; i++)
                            {
                                await pause.WaitAsync(ct).ConfigureAwait(false);
                                int off = i * bs;
                                int blen = Math.Min(bs, job.Length - off);
                                var r = await _sink.PutAsync(job.Buffer.Memory.Slice(off, blen), ct).ConfigureAwait(false);
                                if (r.Length != blen) throw new RepoException($"Block {job.FirstBlock + i}: Länge {r.Length} statt {blen}");
                                lock (job.Part.Refs) job.Part.Refs.Add(new BlockRef(job.FirstBlock + i, r.Id, r.Length));
                                Interlocked.Add(ref done, blen);
                                Interlocked.Increment(ref items);
                                Report(false);
                            }
                        }
                        finally
                        {
                            pool.Return(job.Buffer);
                        }
                    }
                }
            }
            catch
            {
                cts.Cancel();
                throw;
            }
        }, CancellationToken.None)).ToList();

        try
        {
            await Task.WhenAll(workerTasks.Append(allRead)).ConfigureAwait(false);
            // Lesefehler, die erst beim Abschluss der Warteschlange ankommen
            await Task.WhenAll(readerTasks).ConfigureAwait(false);
        }
        catch
        {
            await Task.WhenAll(readerTasks.Concat(workerTasks).Select(t => t.ContinueWith(_ => { }, TaskScheduler.Default))).ConfigureAwait(false);
            while (channel.Reader.TryRead(out var left)) pool.Return(left.Buffer);
            outer.ThrowIfCancellationRequested();
            throw FirstError(readerTasks.Concat(workerTasks));
        }
        Report(true);
        return done;
    }

    /// <summary>Im Betrieb gelesene kleine Partitionen erneut lesen und vergleichen: Änderungen in schon belegten Clustern zeigt die Belegung nicht. Warnung oder null.</summary>
    private string? ContentChanged(PartWork w, CancellationToken ct)
    {
        if (w.Hashes is not { Count: > 0 } hs) return null;
        int bs = _o.BlockSize;
        var cursor = w.Allocation != null ? new BitmapCursor(w.Allocation, w.Source.Excluded) : null;
        var zero = new List<(int Offset, int Length)>();
        using var buf = new AlignedBuffer(hs.Values.Max(v => v.Length));
        long changed = 0;
        foreach (var (first, (len, hash)) in hs.OrderBy(e => e.Key))
        {
            ct.ThrowIfCancellationRequested();
            var span = buf.Span[..len];
            try { w.Source.Read(first * bs, span); }
            catch (IOException) { return null; } // nicht mehr lesbar: nichts zu vergleichen
            for (int off = 0; cursor != null && off < len; off += bs)
            {
                SaveMap.FreeRanges(first * bs + off, Math.Min(bs, len - off), w.Allocation!, cursor, zero);
                foreach (var (o, l) in zero) span.Slice(off + o, l).Clear();
            }
            if (XxHash128.HashToUInt128(span) != hash) changed += len;
        }
        return changed == 0 ? null
            : L.T($"{w.Planned.Display}: wurde während der Sicherung verändert ({Fmt.Bytes(changed)} gesicherte Daten lesen sich danach anders). Bitte die Sicherung wiederholen.",
                  $"{w.Planned.Display}: was changed during the backup ({Fmt.Bytes(changed)} of saved data reads differently afterwards). Please run the backup again.");
    }

    /// <summary>Die eigentliche Ursache (nicht die Folge-Abbrüche der anderen Threads).</summary>
    private static Exception FirstError(IEnumerable<Task> tasks)
    {
        var all = tasks.Where(t => t.IsFaulted).SelectMany(t => t.Exception!.InnerExceptions).ToList();
        return all.FirstOrDefault(e => e is not OperationCanceledException) ?? all.FirstOrDefault() ?? new OperationCanceledException();
    }

    /// <summary>Bei Medienfehlern erst in 64-KiB-Stücken, dann sektorweise erneut lesen; Unlesbares wird genullt und gezählt (außer in freien Clustern). Ist das Gerät weg, bricht die Sicherung ab. cursor null = roh.</summary>
    private void ReadResilient(PartWork w, BitmapCursor? cursor, long offset, Span<byte> dest, ReadErrors errors, IRunLog? log, CancellationToken ct)
    {
        try
        {
            w.Source.Read(offset, dest);
            return;
        }
        catch (BlockDeviceException ex) when (ex.IsMediaError)
        {
            log.Warn(L.T($"{w.Planned.Display}: Lesefehler bei Byte {offset:N0}, es wird in kleinen Stücken erneut gelesen.",
                         $"{w.Planned.Display}: read error at byte {offset:N0}, retrying in small pieces."));
        }
        catch (BlockDeviceException ex) when (ex.IsDeviceLost)
        {
            throw new IOException(L.T($"{w.Planned.Display}: Quelle nicht mehr erreichbar (abgezogen oder Schattenkopie von Windows gelöscht). {ex.Message}",
                                      $"{w.Planned.Display}: source no longer reachable (disconnected or shadow copy deleted by Windows). {ex.Message}"), ex);
        }
        int piece = Math.Max(w.Source.SectorSize, 64 * 1024);
        // Einzelne defekte Sektoren werden genullt; sind viele ganze Anforderungen oder über 1 GiB unlesbar, antwortet die Platte (oft ein USB-Adapter nach Reset) auf alles mit Fehlern: abbrechen statt ewig laufen
        if ((ReadPieces(w, cursor, offset, dest, piece, errors, log, ct) == dest.Length && dest.Length > piece
             && Interlocked.Add(ref errors.Dead, dest.Length) >= _o.MaxDeadBytes)
            || Interlocked.Read(ref errors.Bytes) > MaxUnreadableBytes)
            throw new IOException(L.T($"{w.Planned.Display}: Platte liefert dauerhaft Lesefehler (ab Byte {offset:N0}) – Sicherung abgebrochen, Verbindung/Kabel prüfen.",
                                      $"{w.Planned.Display}: disk keeps returning read errors (from byte {offset:N0}) – backup aborted, check connection/cable."));
    }

    private const long MaxUnreadableBytes = 1L << 30;

    /// <summary>Liest in Stücken; Rückgabe: unlesbare (genullte) Bytes, auch die in freiem Platz.</summary>
    private int ReadPieces(PartWork w, BitmapCursor? cursor, long offset, Span<byte> dest, int piece, ReadErrors errors, IRunLog? log, CancellationToken ct)
    {
        int sector = w.Source.SectorSize;
        int bad = 0;
        for (int done = 0; done < dest.Length; done += piece)
        {
            ct.ThrowIfCancellationRequested();
            int n = Math.Min(piece, dest.Length - done);
            var part = dest.Slice(done, n);
            try
            {
                w.Source.Read(offset + done, part);
            }
            catch (BlockDeviceException ex) when (ex.IsMediaError)
            {
                if (piece > sector)
                {
                    bad += ReadPieces(w, cursor, offset + done, part, sector, errors, log, ct);
                    continue;
                }
                part.Clear();
                bad += n;
                if (w.Allocation != null && cursor != null && !SaveMap.TouchesSavedData(offset + done, offset + done + n, w.Allocation, cursor))
                {
                    // nur freie/ausgelassene Cluster: werden ohnehin genullt, das Abbild ist vollständig
                    if (Interlocked.Increment(ref errors.Ignored) <= _o.MaxLoggedReadErrors)
                        log.Info(L.T($"{w.Planned.Display}: Sektor bei Byte {offset + done:N0} unlesbar, liegt aber in freiem Platz (wird ohnehin genullt).",
                                     $"{w.Planned.Display}: sector at byte {offset + done:N0} unreadable, but it is in free space (zeroed anyway)."));
                    continue;
                }
                int count = Interlocked.Increment(ref errors.Ranges);
                Interlocked.Add(ref errors.Bytes, n);
                if (count <= _o.MaxLoggedReadErrors)
                {
                    long abs = w.Source.DeviceOffset + offset + done;
                    log.Warn(L.T($"{w.Planned.Display}: Sektor bei Byte {offset + done:N0} (Gerät {abs:N0}) unlesbar, mit Nullen gefüllt.",
                                 $"{w.Planned.Display}: sector at byte {offset + done:N0} (device {abs:N0}) unreadable, filled with zeros."));
                }
                else if (count == _o.MaxLoggedReadErrors + 1)
                {
                    log.Warn(L.T("Weitere unlesbare Sektoren werden nur noch gezählt.", "Further unreadable sectors are only counted."));
                }
            }
        }
        return bad;
    }
}

/// <summary>Schlüssel in <see cref="SnapshotManifest.Meta"/> für Angaben, die der Vertrag nicht eigens vorsieht.</summary>
public static class ImageMeta
{
    /// <summary>MBR-Bootcode (440 Bytes, Base64) der Platte.</summary>
    public static string MbrCodeKey(int disk) => $"disk.{disk}.mbrcode";

    /// <summary>„1“: MBR-Platte mit erweiterten Partitionen (ganze Platte nicht wiederherstellbar).</summary>
    public static string ExtendedKey(int disk) => $"disk.{disk}.extended";

    /// <summary>„Anzahl;Bytes“ unlesbarer Stellen.</summary>
    public const string UnreadableKey = "image.unreadable";
}

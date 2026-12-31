using System.Diagnostics;
using System.IO.Hashing;
using System.Threading.Channels;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging;

public sealed class RestoreOptions
{
    /// <summary>Neue Datenträger- und Partitions-IDs (Standard im laufenden Windows, sonst Kollision mit der Originalplatte).</summary>
    public bool NewIds { get; set; } = true;

    /// <summary>Nach dem Schreiben alles zurücklesen und vergleichen.</summary>
    public bool Verify { get; set; } = true;

    /// <summary>Freie (nicht gesicherte) Blöcke mit Nullen beschreiben (sonst bleiben dort alte Daten des Ziels stehen).</summary>
    public bool ZeroFree { get; set; }

    /// <summary>Gleichzeitige Lesevorgänge aus dem Repository (0 = Prozessorkerne, höchstens 16).</summary>
    public int Workers { get; set; }

    /// <summary>Volumes des Ziels notfalls zwangsweise aushängen (offene Dateien anderer Programme werden ungültig).</summary>
    public bool ForceDismount { get; set; } = true;

    /// <summary>Nach dem Wiederherstellen mit neuen IDs den Windows-Start (BCD) mit bcdboot neu einrichten (nur Windows-Ziele).</summary>
    public bool RepairBoot { get; set; } = true;

    public int EffectiveWorkers => Workers > 0 ? Workers : Math.Clamp(Environment.ProcessorCount, 1, 16);
}

public sealed class RestoreResult
{
    public RunOutcome Outcome { get; init; }

    public long BytesWritten { get; init; }

    public long VerifiedBytes { get; init; }

    public int VerifyErrors { get; init; }

    public TimeSpan Duration { get; init; }

    public string Summary { get; init; } = "";

    /// <summary>Dasselbe Ergebnis als Warnung mit angehängtem Hinweis.</summary>
    internal RestoreResult WithWarning(string note) => new()
    {
        Outcome = Outcome == RunOutcome.Failed ? RunOutcome.Failed : RunOutcome.Warning,
        BytesWritten = BytesWritten,
        VerifiedBytes = VerifiedBytes,
        VerifyErrors = VerifyErrors,
        Duration = Duration,
        Summary = Summary + note,
    };
}

/// <summary>Abgebrochen, bevor am Ziel etwas verändert wurde.</summary>
public sealed class RestoreUntouchedException() : OperationCanceledException(L.T("Abgebrochen. Am Ziel wurde nichts verändert.", "Cancelled. Nothing was changed on the target."));

public sealed class RestoreRefusedException(IReadOnlyList<SafetyIssue> issues)
    : Exception(string.Join(Environment.NewLine, issues.Where(i => i.Severity == SafetySeverity.Blocker).Select(i => i.Text)))
{
    public IReadOnlyList<SafetyIssue> Issues { get; } = issues;
}

/// <summary>Ziel einer Wiederherstellung: Gerät, in das geschrieben wird, mit Vorbereitung (Sperren) und Abschluss.</summary>
public interface IRestoreTarget : IDisposable
{
    string Name { get; }

    IBlockDevice Device { get; }

    /// <summary>Vor dem ersten Schreiben: Volumes sperren und aushängen, Schreibschutz/Offline aufheben.</summary>
    void Prepare(IRunLog? log);

    /// <summary>Nach dem letzten Schreiben: Puffer leeren, Sperren lösen, Windows neu einlesen lassen.</summary>
    void Complete(IRunLog? log);
}

public interface IRestoreDiskTarget : IRestoreTarget
{
    /// <summary>Teil-Abbilder (einzelne Partitionen) erlaubt (eigene, neue VHDX).</summary>
    bool AllowPartial { get; }

    /// <summary>Schreibt die Partitionstabelle und prüft sie.</summary>
    void ApplyLayout(DiskLayout layout, IRunLog? log);
}

public interface IRestorePartitionTarget : IRestoreTarget
{
    /// <summary>Byte-Offset der Zielpartition im Gerät.</summary>
    long Offset { get; }

    long Length { get; }
}

/// <summary>Lädt erst alle Blocklisten (Schaden fällt auf, bevor das Ziel verändert ist), N Arbeiter lesen parallel, ein Schreiber schreibt aufsteigend; der Bootsektor jeder Partition kommt zuletzt, damit Windows kein halbes Dateisystem einhängt.</summary>
public sealed class ImageRestoreEngine
{
    private readonly IChunkSource _source;
    private readonly RestoreOptions _o;

    public ImageRestoreEngine(IChunkSource source, RestoreOptions? options = null)
    {
        _source = source;
        _o = options ?? new RestoreOptions();
    }

    private readonly record struct WriteItem(long Offset, int Length, ChunkRef? Chunk);


    public async Task<RestoreResult> RestoreDiskAsync(SnapshotManifest snapshot, DiskImage disk, IRestoreDiskTarget target,
        IProgress<RunProgress>? progress = null, PauseGate? pause = null, IRunLog? log = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (disk.Partial && !target.AllowPartial)
            throw new RestoreRefusedException([new SafetyIssue("partial", SafetySeverity.Blocker, L.T(
                "Diese Sicherung enthält nur einzelne Partitionen der Platte; eine ganze Platte lässt sich daraus nicht wiederherstellen.",
                "This backup only contains some partitions of the disk; a whole disk cannot be restored from it."))]);
        bool extended = snapshot.Meta.ContainsKey(ImageMeta.ExtendedKey(disk.Number));
        var wanted = RestoreLayout.Plan(disk, target.Device.Length, target.Device.SectorSize, _o.NewIds, extended);

        // Blocklisten vorher laden und prüfen: nichts schreiben, solange nicht feststeht, dass alles da ist
        progress?.Report(new RunProgress(RunPhase.Prepare, 0, 0));
        var lists = new List<(PartitionImage Part, IReadOnlyList<BlockRef> Blocks)>();
        foreach (var p in disk.Partitions.OrderBy(p => p.Offset))
            lists.Add((p, await LoadBlocks(p, ct).ConfigureAwait(false)));

        byte[]? mbrCode = null;
        if (wanted.Style == DiskStyle.Mbr && snapshot.Meta.TryGetValue(ImageMeta.MbrCodeKey(disk.Number), out var b64))
        {
            try { mbrCode = Convert.FromBase64String(b64); }
            catch (FormatException) { log.Warn(L.T("MBR-Bootcode im Sicherungsstand unlesbar, er wird nicht geschrieben.", "MBR boot code in the snapshot unreadable, not written.")); }
        }

        StopUntouched(ct);
        target.Prepare(log);
        StopUntouched(ct); // das Sperren kann viele Sekunden dauern: wer dabei abbricht, behält seine Partitionen
        target.ApplyLayout(wanted, log);
        log.Info(L.T($"Partitionstabelle geschrieben ({wanted.Style}, {wanted.Partitions.Count} Partitionen).",
                     $"Partition table written ({wanted.Style}, {wanted.Partitions.Count} partitions)."));

        bool done = false;
        try
        {
            var result = await WriteDiskAsync(target, lists, mbrCode, sw, progress, pause, log, ct).ConfigureAwait(false);
            done = true;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RestoreRefusedException)
        {
            throw PartlyWritten(ex, target.Name);
        }
        finally
        {
            if (!done) HideUnfinished(target.Device, disk.Partitions.Select(p => (p, p.Offset, p.Length)));
        }
    }

    /// <summary>Abgebrochen oder Fehler, auch erst beim Prüfen: Partitionen mit ausgelassenen Ordnern dürfen dann nicht einhängbar sein. Die Ordner sind noch nicht geleert, ihre Dateien sähen heil aus.</summary>
    private static void HideUnfinished(IBlockDevice device, IEnumerable<(PartitionImage Part, long Offset, long Length)> parts)
    {
        try { RestoreRegions.ClearStarts(device, parts.Where(p => p.Part.SkippedFolders is { Count: > 0 }).Select(p => (p.Offset, p.Length))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException or System.ComponentModel.Win32Exception)
        {
            // Ziel nicht mehr beschreibbar: der eigentliche Fehler zählt
        }
    }

    private async Task<RestoreResult> WriteDiskAsync(IRestoreDiskTarget target, List<(PartitionImage Part, IReadOnlyList<BlockRef> Blocks)> lists,
        byte[]? mbrCode, Stopwatch sw, IProgress<RunProgress>? progress, PauseGate? pause, IRunLog? log, CancellationToken ct)
    {
        if (mbrCode is { Length: > 0 })
        {
            // Bootcode (Bytes 0–439) in den neuen MBR übernehmen; Signatur und Tabelle dahinter bleiben, wie Windows sie schrieb
            int sec = target.Device.SectorSize;
            using var mbr = new AlignedBuffer(sec);
            target.Device.Read(0, mbr.Span);
            mbrCode.AsSpan(0, Math.Min(440, mbrCode.Length)).CopyTo(mbr.Span);
            target.Device.Write(0, mbr.Span);
        }

        var items = new List<WriteItem>();
        var deferred = new List<WriteItem>();
        var last = new List<WriteItem>();
        foreach (var (p, blocks) in lists)
            AddItems(p, blocks, p.Offset, items, p.SkippedFolders is { Count: > 0 } ? last : deferred);
        items.AddRange(deferred);
        lists.Clear(); // die Blocklisten stecken jetzt in items: bei großen Platten sonst ein zweites Mal im Speicher

        var (written, verified, verifyErrors) = await WriteAndVerifyAsync(target, items, last, progress, pause ?? new PauseGate(), log, ct).ConfigureAwait(false);
        target.Complete(log);
        return Result(written, verified, verifyErrors, sw.Elapsed);
    }

    public async Task<RestoreResult> RestorePartitionAsync(DiskImage disk, PartitionImage part, IRestorePartitionTarget target,
        IProgress<RunProgress>? progress = null, PauseGate? pause = null, IRunLog? log = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (target.Length < part.Length)
            throw new RestoreRefusedException([new SafetyIssue("partition-too-small", SafetySeverity.Blocker, L.T(
                $"Die Zielpartition ist zu klein: gebraucht {Fmt.Bytes(part.Length)}, vorhanden {Fmt.Bytes(target.Length)}.",
                $"The target partition is too small: {Fmt.Bytes(part.Length)} needed, it has {Fmt.Bytes(target.Length)}."))]);
        if (target.Device.SectorSize != disk.SectorSize)
            throw new RestoreRefusedException([new SafetyIssue("sector-size", SafetySeverity.Blocker, L.T(
                $"Sektorgröße passt nicht: Sicherung {disk.SectorSize} Bytes, Ziel {target.Device.SectorSize} Bytes.",
                $"Sector size mismatch: backup {disk.SectorSize} bytes, target {target.Device.SectorSize} bytes."))]);
        if (target.Offset % target.Device.SectorSize != 0 || target.Offset + target.Length > target.Device.Length)
            throw new ArgumentException($"{target.Name}: Zielbereich {target.Offset}+{target.Length} ungültig");

        progress?.Report(new RunProgress(RunPhase.Prepare, 0, 0));
        var items = new List<WriteItem>();
        var deferred = new List<WriteItem>();
        var last = new List<WriteItem>();
        AddItems(part, await LoadBlocks(part, ct).ConfigureAwait(false), target.Offset, items, part.SkippedFolders is { Count: > 0 } ? last : deferred);
        items.AddRange(deferred);
        StopUntouched(ct);
        target.Prepare(log);
        StopUntouched(ct);
        bool done = false;
        try
        {
            // Alten Startsektor löschen: bricht es ab, hängt Windows kein halb altes, halb neues Dateisystem ein. Ein Fehler ab hier heißt „teilweise beschrieben“.
            RestoreRegions.ClearStarts(target.Device, [(target.Offset, target.Length)]);
            var (written, verified, verifyErrors) = await WriteAndVerifyAsync(target, items, last, progress, pause ?? new PauseGate(), log, ct).ConfigureAwait(false);
            target.Complete(log);
            done = true;
            return Result(written, verified, verifyErrors, sw.Elapsed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RestoreRefusedException)
        {
            throw PartlyWritten(ex, target.Name);
        }
        finally
        {
            if (!done) HideUnfinished(target.Device, [(part, target.Offset, target.Length)]);
        }
    }

    private static void StopUntouched(CancellationToken ct)
    {
        if (ct.IsCancellationRequested) throw new RestoreUntouchedException();
    }

    /// <summary>Ab dem ersten Schreiben ist das Ziel verändert: jeder Fehler muss das sagen, sonst hält man es für unberührt.</summary>
    private static IOException PartlyWritten(Exception ex, string name) => new(L.T(
        $"{ex.Message} {name} ist nur teilweise beschrieben und so unbrauchbar: bitte noch einmal wiederherstellen.",
        $"{ex.Message} {name} is only partly written and unusable like this: please restore it again."), ex);

    private RestoreResult Result(long written, long verified, int verifyErrors, TimeSpan elapsed)
    {
        double speed = elapsed.TotalSeconds > 0 ? written / elapsed.TotalSeconds : 0;
        string summary = L.T($"{Fmt.Bytes(written)} geschrieben · {Fmt.Speed(speed)}", $"{Fmt.Bytes(written)} written · {Fmt.Speed(speed)}");
        if (_o.Verify)
            summary += verifyErrors == 0
                ? L.T(" · geprüft, alles gleich", " · verified, all identical")
                : L.T($" · {verifyErrors} Blöcke weichen ab!", $" · {verifyErrors} blocks differ!");
        return new RestoreResult
        {
            Outcome = verifyErrors > 0 ? RunOutcome.Failed : RunOutcome.Success,
            BytesWritten = written,
            VerifiedBytes = verified,
            VerifyErrors = verifyErrors,
            Duration = elapsed,
            Summary = summary,
        };
    }

    /// <summary>Blockliste laden und auf Plausibilität prüfen (aufsteigend, innerhalb der Partition, richtige Längen).</summary>
    private async Task<IReadOnlyList<BlockRef>> LoadBlocks(PartitionImage p, CancellationToken ct)
    {
        IReadOnlyList<BlockRef> blocks = Array.Empty<BlockRef>();
        // Die Blocklisten werden immer vor dem ersten Schreiben geladen
        try { if (p.BlockList.Count > 0) blocks = await _source.ReadBlockListAsync(p.BlockList, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw new RestoreUntouchedException(); }
        long count = BlockMath.BlockCount(p.Length, p.BlockSize);
        long prev = -1;
        foreach (var b in blocks)
        {
            if (b.Index <= prev || b.Index >= count || b.Length != BlockMath.BlockLength(b.Index, p.Length, p.BlockSize))
                throw new RepoCorruptException(L.T($"Blockliste von Partition {p.Number} ist beschädigt (Block {b.Index}).",
                                                   $"Block list of partition {p.Number} is damaged (block {b.Index})."));
            prev = b.Index;
        }
        if (p.BlockCount > 0 && blocks.Count != p.BlockCount)
            throw new RepoCorruptException(L.T($"Blockliste von Partition {p.Number}: {blocks.Count} statt {p.BlockCount} Blöcke.",
                                               $"Block list of partition {p.Number}: {blocks.Count} instead of {p.BlockCount} blocks."));
        int missing = blocks.Count(b => !_source.Has(b.Id));
        if (missing > 0)
            throw new RepoCorruptException(L.T($"Partition {p.Number}: {missing} Blöcke fehlen in der Sicherung. Es wurde nichts geschrieben; bitte die Sicherung prüfen.",
                                               $"Partition {p.Number}: {missing} blocks are missing from the backup. Nothing was written; please verify the backup."));
        return blocks;
    }

    private void AddItems(PartitionImage p, IReadOnlyList<BlockRef> blocks, long baseOffset, List<WriteItem> items, List<WriteItem> deferred)
    {
        long count = BlockMath.BlockCount(p.Length, p.BlockSize);
        int bi = 0;
        for (long idx = 0; idx < count; idx++)
        {
            WriteItem? item = null;
            if (bi < blocks.Count && blocks[bi].Index == idx)
            {
                var b = blocks[bi++];
                item = new WriteItem(baseOffset + idx * p.BlockSize, b.Length, new ChunkRef(b.Id, b.Length));
            }
            else if (_o.ZeroFree)
            {
                item = new WriteItem(baseOffset + idx * p.BlockSize, BlockMath.BlockLength(idx, p.Length, p.BlockSize), null);
            }
            else if (bi >= blocks.Count)
            {
                break;
            }
            if (item == null) continue;
            if (idx == 0) deferred.Add(item.Value);
            else items.Add(item.Value);
        }
    }

    /// <param name="last">Startblöcke von Partitionen mit ausgelassenen Ordnern: erst nach der Prüfung. Fällt vorher der Strom aus, hängt Windows sie nicht ein; ihre Dateien in den noch nicht geleerten Ordnern sähen heil aus.</param>
    private async Task<(long Written, long Verified, int Errors)> WriteAndVerifyAsync(IRestoreTarget target, List<WriteItem> items, List<WriteItem> last,
        IProgress<RunProgress>? progress, PauseGate pause, IRunLog? log, CancellationToken outer)
    {
        var dev = target.Device;
        long total = items.Sum(i => (long)i.Length);
        int maxLen = items.Concat(last).Select(i => i.Length).DefaultIfEmpty(dev.SectorSize).Max();
        int workers = _o.EffectiveWorkers;
        using var pool = new AlignedBufferPool(workers * 2 + 1, Math.Max(maxLen, dev.SectorSize));
        var channel = Channel.CreateBounded<(WriteItem Item, AlignedBuffer Buffer, Task Fetch)>(new BoundedChannelOptions(workers * 2) { SingleReader = true, SingleWriter = true });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = cts.Token;
        // je Eintrag in items nur der Hash: geschrieben wird in der Reihenfolge von items
        var hashes = _o.Verify ? new UInt128[items.Count] : null;
        var sw = Stopwatch.StartNew();
        long lastReport = -1000;

        var producer = Task.Run(async () =>
        {
            try
            {
                foreach (var item in items)
                {
                    var buf = await pool.RentAsync(ct).ConfigureAwait(false);
                    Task fetch;
                    if (item.Chunk is { } c)
                    {
                        fetch = Task.Run(async () => await _source.ReadAsync(c, buf.Memory[..item.Length], ct).ConfigureAwait(false), ct);
                    }
                    else
                    {
                        buf.Span[..item.Length].Clear();
                        fetch = Task.CompletedTask;
                    }
                    try { await channel.Writer.WriteAsync((item, buf, fetch), ct).ConfigureAwait(false); }
                    catch
                    {
                        await fetch.ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
                        pool.Return(buf);
                        throw;
                    }
                }
                channel.Writer.TryComplete();
            }
            catch (Exception ex)
            {
                channel.Writer.TryComplete(ex);
                throw;
            }
        }, CancellationToken.None);

        long written = 0;
        int n = 0;
        try
        {
            while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out var e))
                {
                    try
                    {
                        await e.Fetch.ConfigureAwait(false);
                        await pause.WaitAsync(ct).ConfigureAwait(false);
                        var data = e.Buffer.Span[..e.Item.Length];
                        dev.Write(e.Item.Offset, data);
                        if (hashes != null) hashes[n] = XxHash128.HashToUInt128(data);
                    }
                    finally { pool.Return(e.Buffer); }
                    written += e.Item.Length;
                    n++;
                    if (progress != null && sw.ElapsedMilliseconds - lastReport >= 250)
                    {
                        lastReport = sw.ElapsedMilliseconds;
                        progress.Report(new RunProgress(RunPhase.Restore, written, total, n, items.Count, target.Name, written / Math.Max(0.001, sw.Elapsed.TotalSeconds)));
                    }
                }
            }
            await producer.ConfigureAwait(false);
        }
        catch
        {
            cts.Cancel();
            await producer.ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
            while (channel.Reader.TryRead(out var left))
            {
                await left.Fetch.ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
                pool.Return(left.Buffer);
            }
            outer.ThrowIfCancellationRequested();
            var pe = producer.IsFaulted ? producer.Exception!.GetBaseException() : null;
            if (pe != null && pe is not OperationCanceledException) throw pe;
            throw;
        }
        dev.Flush();
        progress?.Report(new RunProgress(RunPhase.Restore, written, total, n, items.Count, target.Name, written / Math.Max(0.001, sw.Elapsed.TotalSeconds)));
        log.Info(L.T($"{Fmt.Bytes(written)} in {n:N0} Blöcken geschrieben.", $"{Fmt.Bytes(written)} written in {n:N0} blocks."));

        long verified = 0;
        int errors = 0;
        if (hashes == null)
        {
            await WriteLastAsync().ConfigureAwait(false);
            return (written, 0, 0);
        }
        var vsw = Stopwatch.StartNew();
        // Eigene Uhr fürs Prüfen: der letzte Stand der Schreib-Uhr würde die Anzeige sonst so lange zurückhalten, wie das Schreiben dauerte
        lastReport = -1000;
        var buffer = await pool.RentAsync(outer).ConfigureAwait(false);
        try
        {
            // items ist aufsteigend, nur die ersten Blöcke der Partitionen kommen zuletzt: kaum Sprünge auf Festplatten
            for (int k = 0; k < n; k++)
            {
                var h = items[k];
                outer.ThrowIfCancellationRequested();
                await pause.WaitAsync(outer).ConfigureAwait(false);
                var span = buffer.Span[..h.Length];
                dev.Read(h.Offset, span);
                if (XxHash128.HashToUInt128(span) != hashes[k])
                {
                    errors++;
                    if (errors <= 20)
                        log.Error(L.T($"Prüfung: Block bei Byte {h.Offset:N0} weicht nach dem Schreiben ab.", $"Verify: block at byte {h.Offset:N0} differs after writing."));
                }
                verified += h.Length;
                if (progress != null && vsw.ElapsedMilliseconds - lastReport >= 250)
                {
                    lastReport = vsw.ElapsedMilliseconds;
                    progress.Report(new RunProgress(RunPhase.Verify, verified, written, 0, 0, target.Name, verified / Math.Max(0.001, vsw.Elapsed.TotalSeconds)));
                }
            }
        }
        finally { pool.Return(buffer); }
        await WriteLastAsync().ConfigureAwait(false);
        if (errors == 0) log.Info(L.T("Prüfung: alles gleich.", "Verify: all identical."));
        return (written, verified, errors);

        async Task WriteLastAsync()
        {
            if (last.Count == 0) return;
            var buf = await pool.RentAsync(outer).ConfigureAwait(false);
            try
            {
                foreach (var item in last)
                {
                    if (item.Chunk is { } c) await _source.ReadAsync(c, buf.Memory[..item.Length], outer).ConfigureAwait(false);
                    else buf.Span[..item.Length].Clear();
                    dev.Write(item.Offset, buf.Span[..item.Length]);
                    written += item.Length;
                    if (hashes == null) continue;
                    var want = XxHash128.HashToUInt128(buf.Span[..item.Length]);
                    dev.Flush();
                    dev.Read(item.Offset, buf.Span[..item.Length]);
                    if (XxHash128.HashToUInt128(buf.Span[..item.Length]) != want)
                    {
                        errors++;
                        log.Error(L.T($"Prüfung: Block bei Byte {item.Offset:N0} weicht nach dem Schreiben ab.", $"Verify: block at byte {item.Offset:N0} differs after writing."));
                    }
                    verified += item.Length;
                }
                dev.Flush();
            }
            finally { pool.Return(buf); }
        }
    }
}

/// <summary>Ganze „Platte“ in einer Datei (Tests, Rohabbilder): das Layout wird nur gemerkt.</summary>
public sealed class FileDiskTarget(IBlockDevice device, bool allowPartial = false) : IRestoreDiskTarget
{
    public string Name => Device.Name;

    public IBlockDevice Device { get; } = device;

    public bool AllowPartial { get; } = allowPartial;

    public DiskLayout? AppliedLayout { get; private set; }

    public bool Prepared { get; private set; }

    public bool Completed { get; private set; }

    public void Prepare(IRunLog? log) => Prepared = true;

    public void ApplyLayout(DiskLayout layout, IRunLog? log)
    {
        if (!Prepared) throw new InvalidOperationException("ApplyLayout vor Prepare");
        AppliedLayout = layout;
    }

    public void Complete(IRunLog? log) => Completed = true;

    public void Dispose() { }
}

/// <summary>Bereich eines Geräts als Zielpartition (Tests, Rohabbilder).</summary>
public sealed class DeviceRegionTarget(IBlockDevice device, long offset, long length) : IRestorePartitionTarget
{
    public string Name => $"{Device.Name} @ {Offset:N0}";

    public IBlockDevice Device { get; } = device;

    public long Offset { get; } = offset;

    public long Length { get; } = length;

    public void Prepare(IRunLog? log) { }

    public void Complete(IRunLog? log) { }

    public void Dispose() { }
}

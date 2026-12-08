using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>
/// Schreibt eine Sicherung: Blöcke entdoppeln, komprimieren, verschlüsseln, in Packs anhängen; am Ende <see cref="Commit"/>.
/// Hält die Sperre bis Commit/Abort/Dispose. <see cref="PutAsync"/> ist thread-sicher: Hash, Kompression und Verschlüsselung
/// laufen auf dem aufrufenden Thread, nur das Kopieren in den Pack-Puffer unter einer kurzen Sperre.
/// Absturz an beliebiger Stelle: es entstehen höchstens Packs ohne Index bzw. ohne Stand, die das Aufräumen entfernt;
/// bestehende Stände bleiben unberührt (es wird nie eine vorhandene Datei verändert).
/// </summary>
public sealed class RepoWriter : IChunkSink, IDisposable
{
    private readonly record struct Pending(PackAppender Pack, int RawLength);

    private readonly Repository _repo;
    private readonly RepoLock _lock;
    private readonly ChunkCodec _codec;
    private readonly ChunkIndex _index;
    private readonly int _level;
    private readonly long _packSize;
    private readonly int _bufferSize;
    private readonly DateTime _started = DateTime.UtcNow;

    // _sync schützt _pending/_inflight/_sealedWithoutIndex und Zustandswechsel; Reihenfolge immer _appendLock → _sync.
    private readonly object _sync = new();
    private readonly object _appendLock = new();
    private readonly object _indexWriteLock = new();
    private readonly object _finishLock = new();
    private readonly Dictionary<ChunkId, Pending> _pending = new();
    private readonly Dictionary<ChunkId, TaskCompletionSource> _inflight = new();
    private readonly List<IndexPack> _sealedWithoutIndex = new();
    private readonly List<string> _sealedNames = new();
    private readonly string _runName = RepoFormat.NewName();
    private PackAppender? _current;
    private Exception? _failure;
    private volatile int _state; // 0 offen, 1 übernommen (Commit), 2 abgebrochen, 3 Commit läuft
    private int _activePuts;

    private long _newBytes, _dedupBytes, _storedBytes, _newChunks, _dedupChunks;

    internal RepoWriter(Repository repo, RepoLock lk, int zstdLevel)
    {
        _repo = repo;
        _lock = lk;
        _codec = repo.Codec;
        _index = repo.Index;
        _level = zstdLevel;
        _packSize = repo.PackSize;
        _bufferSize = (int)Math.Clamp(repo.PackSize, 64 * 1024, Math.Max(64 * 1024, repo.WriteBufferSize));
    }

    /// <summary>Neu gespeicherte Bytes (Originalgröße, nach Entdoppelung).</summary>
    public long NewBytes => Interlocked.Read(ref _newBytes);

    /// <summary>Durch Entdoppelung gesparte Bytes (Originalgröße).</summary>
    public long DedupBytes => Interlocked.Read(ref _dedupBytes);

    /// <summary>Tatsächlich in Packs geschriebene Bytes (komprimiert, ggf. verschlüsselt, mit Eintragsköpfen).</summary>
    public long StoredBytes => Interlocked.Read(ref _storedBytes);

    public long NewChunks => Interlocked.Read(ref _newChunks);

    public long DedupChunks => Interlocked.Read(ref _dedupChunks);

    public ValueTask<ChunkRef> PutAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        if (data.Length > RepoFormat.MaxChunkSize)
            throw new ArgumentException(L.T("Block zu groß", "Block too large") + " (" + data.Length + ")", nameof(data));
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _activePuts);
        bool async = false;
        try
        {
            ThrowIfUnusable();
            var id = _codec.Hash(data.Span);
            var r = new ChunkRef(id, data.Length);
            TaskCompletionSource? mine = null;
            Task? other = null;
            lock (_sync)
            {
                ThrowIfUnusableLocked();
                if (KnownLocked(id, data.Length))
                {
                    CountDedup(data.Length);
                    return ValueTask.FromResult(r);
                }
                if (_inflight.TryGetValue(id, out var t)) other = t.Task;
                else
                {
                    mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _inflight[id] = mine;
                }
            }
            if (mine != null)
            {
                StoreOwned(id, data.Span, mine);
                return ValueTask.FromResult(r);
            }
            async = true;
            return WaitForOtherAsync(other!, data, r, ct);
        }
        finally
        {
            if (!async) Interlocked.Decrement(ref _activePuts);
        }
    }

    // Gleicher Block wird gerade von einem anderen Thread gespeichert: warten, dann als entdoppelt zählen.
    private async ValueTask<ChunkRef> WaitForOtherAsync(Task other, ReadOnlyMemory<byte> data, ChunkRef r, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                try
                {
                    await other.WaitAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Der andere ist gescheitert: selbst versuchen (oder den Fehler des Schreibers sehen)
                }
                TaskCompletionSource? mine = null;
                lock (_sync)
                {
                    ThrowIfUnusableLocked();
                    if (KnownLocked(r.Id, r.Length))
                    {
                        CountDedup(r.Length);
                        return r;
                    }
                    if (_inflight.TryGetValue(r.Id, out var t)) other = t.Task;
                    else
                    {
                        mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        _inflight[r.Id] = mine;
                    }
                }
                if (mine != null)
                {
                    StoreOwned(r.Id, data.Span, mine);
                    return r;
                }
            }
        }
        finally
        {
            Interlocked.Decrement(ref _activePuts);
        }
    }

    private void CountDedup(int length)
    {
        Interlocked.Add(ref _dedupBytes, length);
        Interlocked.Increment(ref _dedupChunks);
    }

    private bool KnownLocked(ChunkId id, int length)
    {
        int raw;
        if (_pending.TryGetValue(id, out var p)) raw = p.RawLength;
        else if (_index.TryGet(id, out var loc)) raw = loc.RawLength;
        else return false;
        if (raw != length)
            throw new RepoCorruptException(L.T("Index widersprüchlich: Block ", "Index inconsistent: block ") + id
                + L.T(" mit abweichender Länge.", " with different length."));
        return true;
    }

    private void StoreOwned(ChunkId id, ReadOnlySpan<byte> data, TaskCompletionSource mine)
    {
        try
        {
            Store(id, data);
        }
        catch (Exception ex)
        {
            lock (_sync) _inflight.Remove(id);
            mine.TrySetException(ex);
            throw;
        }
        lock (_sync) _inflight.Remove(id);
        mine.TrySetResult();
        Interlocked.Add(ref _newBytes, data.Length);
        Interlocked.Increment(ref _newChunks);
    }

    private void Store(ChunkId id, ReadOnlySpan<byte> data)
    {
        var buf = _codec.Encode(data, id, _level, out int len, out var header);
        try
        {
            PackAppender? full = null;
            lock (_appendLock)
            {
                ThrowIfUnusable();
                try
                {
                    _current ??= new PackAppender(_repo.Folder, _codec.Encrypted, _packSize, _bufferSize);
                    _current.Append(buf.AsSpan(0, len), header);
                }
                catch (Exception ex)
                {
                    Fail(ex);
                    throw;
                }
                // noch unter _appendLock: beim Abschließen des Packs stehen so alle seine Einträge schon hier
                lock (_sync) _pending[id] = new Pending(_current, data.Length);
                if (_current.Length >= _packSize)
                {
                    full = _current;
                    _current = null;
                }
            }
            Interlocked.Add(ref _storedBytes, len);
            if (full != null) SealPack(full);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    /// <summary>Pack fertigstellen (auf die Platte gezwungen), seine Blöcke in den Index übernehmen.</summary>
    private void SealPack(PackAppender pack)
    {
        try
        {
            if (pack.Entries.Count == 0)
            {
                pack.Discard();
                return;
            }
            long length = pack.Seal();
            var ip = new IndexPack(pack.Name, length, pack.Entries.ToArray());
            bool writeIndex;
            lock (_sync)
            {
                int no = _index.AddPack(pack.Name, length);
                foreach (var e in ip.Entries)
                {
                    _index.Add(e.Id, new ChunkLocation(no, e.Offset, e.StoredLength, e.RawLength));
                    if (_pending.TryGetValue(e.Id, out var p) && ReferenceEquals(p.Pack, pack)) _pending.Remove(e.Id);
                }
                _sealedWithoutIndex.Add(ip);
                _sealedNames.Add(pack.Name);
                writeIndex = _sealedWithoutIndex.Count >= Math.Max(1, _repo.IndexEveryPacks);
            }
            if (writeIndex) WritePendingIndex();
        }
        catch (Exception ex)
        {
            Fail(ex);
            pack.Dispose();
            throw;
        }
    }

    /// <summary>Indexdatei für alle fertigen Packs ohne Index schreiben (dauerhaft).</summary>
    private void WritePendingIndex()
    {
        lock (_indexWriteLock)
        {
            List<IndexPack> batch;
            lock (_sync)
            {
                if (_sealedWithoutIndex.Count == 0) return;
                batch = new List<IndexPack>(_sealedWithoutIndex);
                _sealedWithoutIndex.Clear();
            }
            try
            {
                // Ohne gültige Sperre nichts Gemeinsames mehr schreiben (ein anderer Vorgang könnte gerade aufräumen)
                _lock.EnsureHeld();
                WriteUnfinishedMarker();
                string name = RepoFormat.NewName();
                Durable.WriteAtomic(RepoFormat.IndexPath(_repo.Folder, name), IndexFile.Build(batch, _codec.Keys), overwrite: false);
                _repo.AfterIndexFileWritten(name + RepoFormat.IndexExt);
            }
            catch
            {
                lock (_sync) _sealedWithoutIndex.InsertRange(0, batch);
                throw;
            }
        }
    }

    /// <summary>
    /// Merkt vor jeder Indexdatei alle bisher fertigen Packs dieses Laufs (unfinished\&lt;name&gt;.run). Bricht der Lauf ab oder
    /// stürzt er ab, lässt das Aufräumen diese Packs für den nächsten Versuch stehen, der dagegen entdoppelt; ein erfolgreicher
    /// Stand löscht die Merkdateien wieder. Gelingt das Schreiben nicht, fehlt nur diese Erleichterung.
    /// </summary>
    private void WriteUnfinishedMarker()
    {
        string text;
        lock (_sync) text = string.Join("\n", _sealedNames) + "\n";
        try
        {
            Durable.WriteAtomic(Path.Combine(_repo.Folder, RepoFormat.UnfinishedDir, _runName + RepoFormat.UnfinishedExt),
                System.Text.Encoding.ASCII.GetBytes(text), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // nur eine Erleichterung für den nächsten Versuch
        }
    }

    public async ValueTask<IReadOnlyList<ChunkRef>> PutBlockListAsync(IReadOnlyList<BlockRef> blocks, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        BlockListCodec.Validate(blocks);
        // Jeder Verweis muss auf einen gespeicherten Block zeigen – sonst entstünde ein Stand, der sich nicht wiederherstellen lässt.
        for (int i = 0; i < blocks.Count; i += 4096)
        {
            ct.ThrowIfCancellationRequested();
            lock (_sync)
            {
                ThrowIfUnusableLocked();
                int end = Math.Min(blocks.Count, i + 4096);
                for (int k = i; k < end; k++)
                {
                    var b = blocks[k];
                    if (!KnownLocked(b.Id, b.Length))
                        throw new RepoException(L.T("Blockliste verweist auf einen nicht gespeicherten Block: ", "Block list references a block that was not stored: ")
                            + b.Id + " (Index " + b.Index + ")");
                }
            }
        }
        var parts = BlockListCodec.Encode(blocks);
        var refs = new List<ChunkRef>(parts.Count);
        foreach (var part in parts) refs.Add(await PutAsync(part, ct).ConfigureAwait(false));
        return refs;
    }

    /// <summary>
    /// Schließt die Sicherung ab: offene Packs fertigstellen, Indizes schreiben, Verweise prüfen, dann das Manifest als
    /// letzten Schritt atomar anlegen. Vergibt Id, setzt NewBytes/StoredBytes (und Created/Seconds, falls leer), gibt die Sperre
    /// frei. Schlägt nur das Schreiben des Manifests fehl (z. B. Ziel voll), darf Commit erneut versucht werden.
    /// </summary>
    public string Commit(SnapshotManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        lock (_finishLock)
        {
            if (_state != 0) throw new InvalidOperationException(L.T("Die Sicherung ist bereits abgeschlossen.", "The backup is already finished."));
            if (Volatile.Read(ref _activePuts) != 0)
                throw new InvalidOperationException(L.T("Commit, während noch Blöcke gespeichert werden.", "Commit while blocks are still being stored."));
            ThrowIfUnusable();
            // Ab hier nimmt PutAsync nichts mehr an (sonst landete ein Block in einem Pack, das nie fertig wird).
            _state = 3;
            try
            {
                CommitCore(manifest);
            }
            catch
            {
                if (_state == 3) _state = 0; // z. B. Ziel voll: erneut versuchen oder abbrechen
                throw;
            }
            return manifest.Id;
        }
    }

    private void CommitCore(SnapshotManifest manifest)
    {
        PackAppender? cur;
        lock (_appendLock)
        {
            cur = _current;
            _current = null;
        }
        if (cur != null) SealPack(cur);
        WritePendingIndex();

        lock (_sync)
        {
            foreach (var disk in manifest.Disks)
                foreach (var part in disk.Partitions)
                    foreach (var r in part.BlockList)
                        if (!KnownLocked(r.Id, r.Length))
                            throw new RepoException(L.T("Der Stand verweist auf eine nicht gespeicherte Blockliste: ", "The snapshot references a block list that was not stored: ") + r.Id);
        }

        if (manifest.Created == default) manifest.Created = _started;
        if (manifest.Seconds <= 0) manifest.Seconds = Math.Round((DateTime.UtcNow - _started).TotalSeconds, 1);
        manifest.NewBytes = NewBytes;
        manifest.StoredBytes = StoredBytes;
        if (string.IsNullOrEmpty(manifest.Machine)) manifest.Machine = Environment.MachineName;

        DateTime utc = Retention.ToUtc(manifest.Created);
        // Sperre noch unsere? Sonst könnte ein anderer Vorgang inzwischen Packs gelöscht haben, auf die der Stand zeigt.
        _lock.EnsureHeld();
        for (int attempt = 0; ; attempt++)
        {
            manifest.Id = utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-"
                          + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(2));
            try
            {
                _repo.WriteManifest(manifest, overwrite: false);
                break;
            }
            catch (IOException) when (attempt < 5 && File.Exists(RepoFormat.SnapshotPath(_repo.Folder, manifest.Id)))
            {
                // Id schon vergeben (gleiche Sekunde): neue Endung
            }
        }
        _state = 1;
        // Ein erfolgreicher Stand hatte alle Packs abgebrochener Läufe im Index und konnte dagegen entdoppeln: was er nicht
        // braucht, darf das Aufräumen nun entfernen.
        Repository.ClearUnfinishedMarkers(_repo.Folder);
        Release();
    }

    /// <summary>Abbrechen: offenes Pack löschen, fertige Packs indizieren (ein neuer Versuch entdoppelt dagegen), Sperre frei.</summary>
    public void Abort()
    {
        lock (_finishLock)
        {
            if (_state is 1 or 2) return;
            _state = 2;
            PackAppender? cur;
            lock (_appendLock)
            {
                cur = _current;
                _current = null;
            }
            cur?.Discard();
            try
            {
                WritePendingIndex();
            }
            catch
            {
                // nur eine Erleichterung für den nächsten Lauf; ohne Index räumt Prune die Packs später weg
            }
            Release();
        }
    }

    /// <summary>Nur für Tests: Absturz nachstellen – Dateien schließen wie beim Prozessende, nichts aufräumen, kein Index.</summary>
    internal void SimulateCrash()
    {
        lock (_finishLock)
        {
            if (_state != 0) return;
            _state = 2;
            lock (_appendLock)
            {
                _current?.Dispose();
                _current = null;
            }
            Release(dropUnindexed: true);
        }
    }

    /// <summary>Nur für Tests: Sperre geht verloren (z. B. Netzverbindung getrennt, Sperrdatei vom Server entfernt).</summary>
    internal void SimulateLockLoss() => _lock.SimulateLoss();

    private void Release(bool dropUnindexed = false)
    {
        bool unindexed;
        lock (_sync)
        {
            _pending.Clear();
            unindexed = _sealedWithoutIndex.Count > 0;
            if (dropUnindexed) _sealedWithoutIndex.Clear();
        }
        // Fertige Packs ohne Indexdatei stehen schon im gemeinsamen Index im Speicher: verwerfen, sonst entdoppelte die
        // nächste Sicherung dagegen, und der neue Stand zeigte auf Packs, die das Aufräumen als unvollständig löscht.
        // Vor WriterFinished, damit kein neuer Schreiber den alten Index übernimmt.
        if (unindexed) _repo.InvalidateIndex();
        _lock.Dispose();
        _repo.WriterFinished(this);
    }

    private void Fail(Exception ex)
    {
        lock (_sync) _failure ??= ex;
    }

    private void ThrowIfUnusable()
    {
        lock (_sync) ThrowIfUnusableLocked();
    }

    private void ThrowIfUnusableLocked()
    {
        if (_state != 0) throw new ObjectDisposedException(nameof(RepoWriter), L.T("Die Sicherung ist bereits abgeschlossen.", "The backup is already finished."));
        if (_failure != null)
            throw new RepoException(L.T("Schreiben in die Sicherung fehlgeschlagen: ", "Writing to the backup failed: ") + _failure.Message, _failure);
    }

    public void Dispose() => Abort();
}

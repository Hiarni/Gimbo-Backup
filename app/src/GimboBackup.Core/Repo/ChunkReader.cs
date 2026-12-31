using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using GimboBackup.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Repo;

/// <summary>Liest und prüft Blöcke positionsgenau, thread-sicher. Fehlt ein Block oder Pack (ein anderer Prozess hat umgepackt), wird der Index einmal neu geladen.</summary>
public sealed class ChunkReader : IChunkSource, IDisposable
{
    private readonly Repository _repo;
    private readonly ChunkIndex? _fixedIndex;
    private readonly HandleCache _handles;
    private readonly ReaderMarker? _marker;
    private readonly bool _uncached;
    private readonly HandleCache _buffered;
    private volatile bool _uncachedFails;
    private int _disposed;

    /// <param name="fixedIndex">Fester Index (Prüfen, Aufräumen); null = jeweils der aktuelle der Sicherung.</param>
    /// <param name="marker">Lesemarke, die mit dem Leser endet (hält das Aufräumen in anderen Vorgängen zurück).</param>
    /// <param name="uncached">Am Zwischenspeicher vorbei lesen (FILE_FLAG_NO_BUFFERING), fürs Prüfen.</param>
    internal ChunkReader(Repository repo, ChunkIndex? fixedIndex = null, ReaderMarker? marker = null, bool uncached = false)
    {
        _repo = repo;
        _fixedIndex = fixedIndex;
        _marker = marker;
        _uncached = uncached;
        _handles = new HandleCache(64, uncached ? (FileOptions)NoBuffering : Buffered);
        _buffered = uncached ? new HandleCache(64, Buffered) : _handles;
    }

    private const int NoBuffering = 0x20000000;
    private const FileOptions Buffered = FileOptions.Asynchronous | FileOptions.RandomAccess;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _packExists = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Nur „vorhanden“ merken: File.Exists sagt bei einem kurzen Aussetzer (USB, Netz) auch „nein“, und das bliebe sonst bis zum Schließen.</summary>
    private bool PackExists(string name)
    {
        if (_packExists.ContainsKey(name)) return true;
        if (!File.Exists(RepoFormat.PackPath(_repo.Folder, name))) return false;
        _packExists[name] = true;
        return true;
    }

    /// <summary>Gibt es einen neueren Index als den eben benutzten? Auch, wenn ihn ein gleichzeitiger Leser geladen hat: der bekommt „neu geladen“, die übrigen nicht.</summary>
    private bool NewerThan(ChunkIndex used) => _repo.RefreshIndexIfChanged() || !ReferenceEquals(used, _repo.Index);

    public bool Has(ChunkId id)
    {
        for (int attempt = 0; ; attempt++)
        {
            var idx = _fixedIndex ?? _repo.Index;
            if (idx.TryGet(id, out var loc) && PackExists(idx.GetPack(loc.Pack).Name)) return true;
            // vielleicht inzwischen umgepackt: einmal mit neuem Index
            if (attempt > 0 || _fixedIndex != null || !NewerThan(idx)) return false;
        }
    }

    public async ValueTask ReadAsync(ChunkRef chunk, Memory<byte> dest, CancellationToken ct = default)
    {
        if (dest.Length < chunk.Length) throw new ArgumentException(L.T("Zielpuffer zu klein", "Destination buffer too small"), nameof(dest));
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        for (int attempt = 0; ; attempt++)
        {
            var idx = _fixedIndex ?? _repo.Index;
            if (!idx.TryGet(chunk.Id, out var loc))
            {
                if (attempt == 0 && _fixedIndex == null && NewerThan(idx)) continue;
                throw new RepoCorruptException(L.T("Block fehlt in der Sicherung: ", "Block is missing from the backup: ") + chunk.Id
                    + L.T(" (Sicherung prüfen)", " (verify the backup)"));
            }
            var pack = idx.GetPack(loc.Pack);
            if (loc.RawLength != chunk.Length)
                throw new RepoCorruptException(Where(pack.Name, loc.Offset) + L.T("Länge des Blocks passt nicht zum Verweis", "Block length does not match the reference"));
            try
            {
                await ReadLocatedAsync(pack.Name, loc, chunk.Id, dest, ct).ConfigureAwait(false);
                return;
            }
            catch (PackMissingException) when (attempt == 0 && _fixedIndex == null && NewerThan(idx))
            {
                // umgepackt: mit neuem Index erneut
            }
            catch (PackMissingException ex)
            {
                throw new RepoCorruptException(Where(pack.Name, loc.Offset) + L.T("Pack-Datei fehlt", "Pack file is missing"), ex.InnerException);
            }
        }
    }

    internal async ValueTask ReadLocatedAsync(string packName, ChunkLocation loc, ChunkId id, Memory<byte> dest, CancellationToken ct)
    {
        int total = RepoFormat.EntryHeaderSize + loc.StoredLength;
        var buf = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            int n = 0;
            RepoCorruptException? readError = null;
            try
            {
                n = await ReadRawAsync(packName, loc.Offset, buf.AsMemory(0, total), ct).ConfigureAwait(false);
            }
            catch (RepoCorruptException ex) when (ex.InnerException is IOException)
            {
                readError = ex;
            }
            if (n == total && TryDecode(loc, id, buf.AsSpan(0, total), dest.Span)) return;
            // Lesefehler, falsch oder zu kurz gelesen kann eine wackelige Verbindung sein: erst ein zweites, ungepuffertes Lesen entscheidet
            try
            {
                n = await RereadAsync(packName, loc.Offset, buf.AsMemory(0, total), ct).ConfigureAwait(false);
            }
            catch (PackMissingException) when (readError != null)
            {
                // Laufwerk inzwischen weg: der erste Fehler sagt mehr als „Pack fehlt“
                throw readError;
            }
            if (readError != null)
            {
                // nach einem Lesefehler ist falscher Inhalt kein Nachweis für einen Schaden: es bleibt beim Lesefehler
                if (n == total && TryDecode(loc, id, buf.AsSpan(0, total), dest.Span)) return;
                throw readError;
            }
            if (n < total)
                throw new RepoCorruptException(Where(packName, loc.Offset) + L.T("Pack ist abgeschnitten", "Pack is truncated"));
            Decode(packName, loc, id, buf.AsSpan(0, total), dest.Span);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private bool TryDecode(ChunkLocation loc, ChunkId id, ReadOnlySpan<byte> entry, Span<byte> dest)
    {
        try
        {
            _repo.Codec.DecodeEntry(entry, loc.StoredLength, loc.RawLength, id, dest);
            return true;
        }
        catch (ChunkDataException)
        {
            return false;
        }
    }

    /// <summary>Immer mit frisch geöffneter Datei: der alte Griff ist nach einem Aussetzer des NAS tot.</summary>
    private async ValueTask<int> RereadAsync(string packName, long offset, Memory<byte> buffer, CancellationToken ct)
    {
        _repo.BeforeReread?.Invoke();
        string path = RepoFormat.PackPath(_repo.Folder, packName);
        try
        {
            try
            {
                using var h = HandleCache.Open(path, (FileOptions)NoBuffering);
                return ReadUncached(h, offset, buffer.Span);
            }
            catch (IOException ex) when (ex.HResult == unchecked((int)0x80070057))
            {
                // Sektoren über 4 KiB: ungepuffert geht hier nicht, dann gepuffert
                using var h = HandleCache.Open(path, Buffered);
                return await ReadFullyAsync(h, offset, buffer, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            throw ReadError(packName, offset, ex);
        }
    }

    /// <summary>Lesen oder Öffnen gescheitert (auch gesperrt oder kein Zugriff), aber nicht „Pack fehlt“.</summary>
    private static bool IsReadError(Exception ex) =>
        ex is UnauthorizedAccessException or IOException and not (PackMissingException or FileNotFoundException or DirectoryNotFoundException);

    /// <summary>Innen immer eine IOException: daran erkennen die Aufrufer den Lesefehler, der kein nachgewiesener Schaden ist.</summary>
    private static RepoCorruptException ReadError(string packName, long offset, Exception ex) =>
        new(Where(packName, offset) + L.T("Lesefehler: ", "Read error: ") + ex.Message, ex as IOException ?? new IOException(ex.Message, ex));

    private void Decode(string packName, ChunkLocation loc, ChunkId id, ReadOnlySpan<byte> entry, Span<byte> dest)
    {
        try
        {
            _repo.Codec.DecodeEntry(entry, loc.StoredLength, loc.RawLength, id, dest);
        }
        catch (ChunkDataException ex)
        {
            throw new RepoCorruptException(Where(packName, loc.Offset) + ex.Message + " (" + id + ")");
        }
    }

    /// <summary>Liest ab Offset so viel wie möglich (weniger nur am Dateiende).</summary>
    internal async ValueTask<int> ReadRawAsync(string packName, long offset, Memory<byte> buffer, CancellationToken ct)
    {
        string path = RepoFormat.PackPath(_repo.Folder, packName);
        bool uncached = _uncached && !_uncachedFails;
        var cache = uncached ? _handles : _buffered;
        HandleCache.Lease? lease = null;
        try
        {
            lease = cache.Get(path);
            if (!uncached) return await ReadFullyAsync(lease.Handle, offset, buffer, ct).ConfigureAwait(false);
            try
            {
                return ReadUncached(lease.Handle, offset, buffer.Span);
            }
            catch (IOException ex) when (ex.HResult == unchecked((int)0x80070057))
            {
                // ERROR_INVALID_PARAMETER: das Ziel verlangt eine andere Ausrichtung (Sektoren über 4 KiB); ab jetzt gepuffert, sonst scheiterte jeder Block erneut
                _uncachedFails = true;
                var b = _buffered.Get(path);
                try { return await ReadFullyAsync(b.Handle, offset, buffer, ct).ConfigureAwait(false); }
                finally { _buffered.Release(b); }
            }
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            // der Griff kann nach einem Aussetzer tot sein: das nächste Lesen öffnet neu
            if (lease != null) cache.Drop(lease);
            throw ReadError(packName, offset, ex);
        }
        finally
        {
            if (lease != null) cache.Release(lease);
        }
    }

    private static async ValueTask<int> ReadFullyAsync(SafeFileHandle h, long offset, Memory<byte> buffer, CancellationToken ct)
    {
        int done = 0;
        while (done < buffer.Length)
        {
            int n = await RandomAccess.ReadAsync(h, buffer[done..], offset + done, ct).ConfigureAwait(false);
            if (n == 0) break;
            done += n;
        }
        return done;
    }

    /// <summary>Liest ungepuffert: ganze 4-KiB-Sektoren in einen ausgerichteten Puffer, davon den gewünschten Teil.</summary>
    private static unsafe int ReadUncached(SafeFileHandle h, long offset, Span<byte> dest)
    {
        const int Sector = 4096;
        long start = offset & ~(long)(Sector - 1);
        int skip = (int)(offset - start);
        int len = (skip + dest.Length + Sector - 1) & ~(Sector - 1);
        void* mem = NativeMemory.AlignedAlloc((nuint)len, Sector);
        try
        {
            var buf = new Span<byte>(mem, len);
            int n = 0;
            while (n < len)
            {
                int r = RandomAccess.Read(h, buf[n..], start + n);
                n += Math.Max(r, 0);
                // kein ganzer Sektor mehr: Dateiende (danach wäre der Offset nicht mehr ausgerichtet)
                if (r <= 0 || r % Sector != 0) break;
            }
            int got = Math.Clamp(n - skip, 0, dest.Length);
            buf.Slice(skip, got).CopyTo(dest);
            return got;
        }
        finally
        {
            NativeMemory.AlignedFree(mem);
        }
    }

    internal static string Where(string pack, long offset) =>
        "Pack " + pack + " @" + offset.ToString(CultureInfo.InvariantCulture) + ": ";

    public async ValueTask<IReadOnlyList<BlockRef>> ReadBlockListAsync(IReadOnlyList<ChunkRef> parts, CancellationToken ct = default)
    {
        var list = new List<BlockRef>();
        foreach (var p in parts)
        {
            var buf = ArrayPool<byte>.Shared.Rent(Math.Max(1, p.Length));
            try
            {
                await ReadAsync(p, buf.AsMemory(0, p.Length), ct).ConfigureAwait(false);
                try
                {
                    BlockListCodec.Decode(buf.AsSpan(0, p.Length), list);
                }
                catch (ChunkDataException ex)
                {
                    throw new RepoCorruptException(L.T("Blockliste beschädigt: ", "Block list damaged: ") + p.Id + " – " + ex.Message);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buf);
            }
        }
        return list;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _handles.Dispose();
        if (_buffered != _handles) _buffered.Dispose();
        _marker?.Dispose();
        _repo.ReaderDisposed(this);
    }
}

internal sealed class PackMissingException(string message, Exception inner) : IOException(message, inner);

/// <summary>Offene Pack-Dateien (zuletzt benutzte zuerst behalten). Geschlossen wird erst, wenn niemand mehr liest.</summary>
internal sealed class HandleCache(int capacity, FileOptions options) : IDisposable
{
    internal sealed class Lease
    {
        public required string Path { get; init; }
        public required SafeFileHandle Handle { get; init; }
        public int Refs;
        public bool Evicted;
        public LinkedListNode<Lease>? Node;
    }

    private readonly Dictionary<string, Lease> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Lease> _lru = new();
    private bool _disposed;

    public static SafeFileHandle Open(string path, FileOptions options)
    {
        try
        {
            // Delete teilen: Aufräumen in einem anderen Vorgang darf die Datei löschen, laufendes Lesen bleibt gültig.
            return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, options);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new PackMissingException(L.T("Pack-Datei fehlt: ", "Pack file is missing: ") + path, ex);
        }
    }

    public Lease Get(string path)
    {
        lock (_map)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_map.TryGetValue(path, out var l))
            {
                l.Refs++;
                _lru.Remove(l.Node!);
                _lru.AddFirst(l.Node!);
                return l;
            }
        }
        var h = Open(path, options);
        lock (_map)
        {
            if (_disposed)
            {
                h.Dispose();
                throw new ObjectDisposedException(nameof(HandleCache));
            }
            if (_map.TryGetValue(path, out var other))
            {
                // ein anderer Thread war schneller
                h.Dispose();
                other.Refs++;
                return other;
            }
            var l = new Lease { Path = path, Handle = h, Refs = 1 };
            l.Node = _lru.AddFirst(l);
            _map[path] = l;
            while (_map.Count > capacity && _lru.Last is { } last && !ReferenceEquals(last.Value, l))
            {
                var victim = last.Value;
                _lru.RemoveLast();
                _map.Remove(victim.Path);
                victim.Evicted = true;
                if (victim.Refs == 0) victim.Handle.Dispose();
            }
            return l;
        }
    }

    /// <summary>Nicht weiterverwenden; geschlossen wird mit dem letzten <see cref="Release"/>.</summary>
    public void Drop(Lease l)
    {
        lock (_map)
        {
            if (l.Evicted) return;
            l.Evicted = true;
            _map.Remove(l.Path);
            _lru.Remove(l.Node!);
        }
    }

    public void Release(Lease l)
    {
        lock (_map)
        {
            l.Refs--;
            if (l.Refs == 0 && l.Evicted) l.Handle.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_map)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var l in _map.Values)
            {
                l.Evicted = true;
                if (l.Refs == 0) l.Handle.Dispose();
            }
            _map.Clear();
            _lru.Clear();
        }
    }
}

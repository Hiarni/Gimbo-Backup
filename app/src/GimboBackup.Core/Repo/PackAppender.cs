using System.Buffers;
using System.Runtime.ExceptionServices;

namespace GimboBackup.Core.Repo;

/// <summary>
/// Ein Pack im Entstehen. Einträge werden in einen großen Puffer kopiert; ist er voll, schreibt ein Hintergrund-Task ihn
/// am Stück (gut für NAS/SMB), während der zweite Puffer weiter gefüllt wird. Nicht thread-sicher: der Aufrufer hält eine
/// Sperre. Ein Schreibfehler bleibt haften: jeder spätere Aufruf und vor allem <see cref="Seal"/> wirft ihn erneut, damit
/// nie ein Pack mit verlorenen Daten als fertig gilt.
/// </summary>
internal sealed class PackAppender : IDisposable
{
    private readonly FileStream _fs;
    private byte[] _cur;
    private byte[] _spare;
    private int _curLen;
    private long _flushed;
    private Task? _pending;
    private ExceptionDispatchInfo? _failure;
    private bool _closed;

    public string Name { get; }

    public string Path { get; }

    public List<IndexEntry> Entries { get; } = new();

    /// <summary>Logische Länge (geschrieben + gepuffert).</summary>
    public long Length => _flushed + _curLen;

    public PackAppender(string root, bool encrypted, long packSize, int bufferSize)
    {
        Name = RepoFormat.NewName();
        Path = RepoFormat.PackPath(root, Name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        _fs = new FileStream(Path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.Read,
            BufferSize = 0,
            // Platz vorab reservieren: weniger Zerstückelung; volles Ziel fällt sofort auf statt mitten im Pack.
            PreallocationSize = packSize + RepoFormat.MaxChunkSize / 16,
        });
        _cur = ArrayPool<byte>.Shared.Rent(bufferSize);
        _spare = ArrayPool<byte>.Shared.Rent(bufferSize);
        RepoFormat.WritePackHeader(_cur, Name, encrypted);
        _curLen = RepoFormat.PackHeaderSize;
    }

    /// <summary>Hängt einen fertigen Eintrag (Kopf + Nutzdaten) an und liefert seinen Offset.</summary>
    public uint Append(ReadOnlySpan<byte> entry, in EntryHeader h)
    {
        ThrowIfFailed();
        long off = Length;
        if (off + entry.Length > uint.MaxValue) throw new InvalidOperationException("Pack zu groß");
        if (_curLen + entry.Length > _cur.Length) Swap();
        if (entry.Length > _cur.Length)
        {
            // größer als der Puffer: direkt schreiben (nach dem vorigen Puffer, damit die Datei lückenlos wächst)
            WaitPending();
            try
            {
                RandomAccess.Write(_fs.SafeFileHandle, entry, _flushed);
            }
            catch (Exception ex)
            {
                _failure = ExceptionDispatchInfo.Capture(ex);
                throw;
            }
            _flushed += entry.Length;
        }
        else
        {
            entry.CopyTo(_cur.AsSpan(_curLen));
            _curLen += entry.Length;
        }
        Entries.Add(new IndexEntry(h.Id, (uint)off, h.StoredLength, h.RawLength));
        return (uint)off;
    }

    private void Swap()
    {
        WaitPending();
        if (_curLen == 0) return;
        var buf = _cur;
        int len = _curLen;
        long pos = _flushed;
        _cur = _spare;
        _spare = buf;
        _curLen = 0;
        _flushed += len;
        var handle = _fs.SafeFileHandle;
        _pending = Task.Run(() => RandomAccess.Write(handle, new ReadOnlySpan<byte>(buf, 0, len), pos));
    }

    private void WaitPending()
    {
        var p = _pending;
        if (p == null) return;
        try
        {
            p.GetAwaiter().GetResult();
            _pending = null;
        }
        catch (Exception ex)
        {
            _failure ??= ExceptionDispatchInfo.Capture(ex);
            _pending = null;
            throw;
        }
    }

    private void ThrowIfFailed()
    {
        _failure?.Throw();
        if (_closed) throw new ObjectDisposedException(nameof(PackAppender));
    }

    /// <summary>Restliche Daten schreiben, auf die Platte zwingen, schließen. Liefert die endgültige Länge.</summary>
    public long Seal()
    {
        ThrowIfFailed();
        try
        {
            Swap();
            WaitPending();
            _fs.Flush(true);
        }
        catch (Exception ex)
        {
            _failure ??= ExceptionDispatchInfo.Capture(ex);
            throw;
        }
        long len = _flushed;
        Close();
        return len;
    }

    /// <summary>Verwerfen: schließen und die Datei löschen (sie hat keinen Index und wird nie gebraucht).</summary>
    public void Discard()
    {
        Close();
        Durable.TryDelete(Path);
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        try
        {
            _pending?.Wait();
        }
        catch
        {
            // Fehler wurde schon gemeldet oder ist beim Verwerfen egal
        }
        _pending = null;
        try
        {
            _fs.Dispose();
        }
        catch
        {
            // z. B. Ziel weg: die Datei gilt ohne Index ohnehin als unvollständig
        }
        ArrayPool<byte>.Shared.Return(_cur);
        ArrayPool<byte>.Shared.Return(_spare);
    }

    public void Dispose() => Close();
}

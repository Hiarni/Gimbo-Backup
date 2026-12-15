using System.Globalization;
using System.Text;
using System.Text.Json;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>
/// Sicherungsspeicher eines Ordners: Packs mit entdoppelten, komprimierten, optional verschlüsselten Blöcken, Indizes und
/// Sicherungsstände. Lesen geht immer (auch parallel zu einer laufenden Sicherung und in der Rettungsumgebung); alles, was
/// schreibt oder löscht, nimmt die Sperrdatei. Format siehe <see cref="RepoFormat"/>.
/// </summary>
public sealed partial class Repository : IDisposable
{
    private readonly object _indexGate = new();
    private ChunkIndex? _index;
    private List<string> _indexProblems = new();
    private string _indexSignature = "";
    private HashSet<string> _indexFiles = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _snapGate = new();
    private readonly Dictionary<string, (long Length, DateTime Mtime, SnapshotInfo Info)> _infoCache = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _damagedSnapshots = new();

    private readonly object _writerGate = new();
    private RepoWriter? _writer;
    private bool _writerStarting;
    private readonly List<ChunkReader> _readers = new();
    private bool _disposed;

    public string Folder { get; }

    internal RepoConfig Config { get; private set; }

    internal RepoKeys Keys { get; }

    internal ChunkCodec Codec { get; }

    /// <summary>Puffer je Pack-Schreiber (zwei davon). Tests stellen kleiner ein.</summary>
    internal int WriteBufferSize { get; set; } = 8 << 20;

    /// <summary>Nach so vielen fertigen Packs schreibt eine laufende Sicherung schon eine Indexdatei (Wiederaufnahme nach Absturz
    /// entdoppelt dann gegen das bereits Geschriebene).</summary>
    internal int IndexEveryPacks { get; set; } = 32;

    /// <summary>Ab so vielen Indexdateien fasst das Aufräumen sie zusammen.</summary>
    internal int ConsolidateIndexAbove { get; set; } = 32;

    public bool Encrypted => Keys.Encrypted;

    public string RepoId => Config.RepoId;

    /// <summary>Kompressionsstufe für neue Sicherungen (0 schnell, 1 normal, 2 stark).</summary>
    public int Compression => Config.Compression;

    public long PackSize => Config.PackSize;

    private Repository(string folder, RepoConfig config, RepoKeys keys)
    {
        Folder = folder;
        Config = config;
        Keys = keys;
        Codec = new ChunkCodec(keys);
    }

    // ---------------- Anlegen und Öffnen ----------------

    public static bool Exists(string folder) =>
        File.Exists(Path.Combine(folder, RepoFormat.ConfigFile)) || File.Exists(Path.Combine(folder, RepoFormat.ConfigBackupFile));

    public static Repository Create(string folder, RepoCreateOptions? options = null)
    {
        options ??= new RepoCreateOptions();
        if (options.Compression is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(options), "Compression 0..2");
        if (options.PackSize < RepoFormat.MinPackSize || options.PackSize > RepoFormat.MaxPackSize)
            throw new ArgumentOutOfRangeException(nameof(options), "PackSize 64 KiB .. 1 GiB");
        if (options.Password != null && options.Password.Length == 0)
            throw new ArgumentException(L.T("Das Kennwort darf nicht leer sein.", "The password must not be empty."), nameof(options));
        if (options.KdfIterations < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "KdfIterations");

        folder = Path.GetFullPath(folder);
        if (Exists(folder))
            throw new RepoException(L.T("In diesem Ordner liegt schon eine Sicherung.", "This folder already contains a backup."));
        Directory.CreateDirectory(folder);
        foreach (var d in new[] { RepoFormat.PacksDir, RepoFormat.IndexDir, RepoFormat.SnapshotsDir })
            Directory.CreateDirectory(Path.Combine(folder, d));

        var cfg = new RepoConfig
        {
            RepoId = RepoFormat.NewName(),
            Created = DateTime.UtcNow,
            Compression = options.Compression,
            PackSize = options.PackSize,
        };
        RepoKeys keys;
        if (options.Password != null)
            cfg.Encryption = RepoCrypto.Create(options.Password, cfg.RepoId, options.KdfIterations, out keys);
        else
        {
            long seed = BitConverter.ToInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
            keys = new RepoKeys { HashSeed = seed };
            cfg.HashSeed = seed.ToString("x16", CultureInfo.InvariantCulture);
        }
        // Konfiguration zuletzt: erst mit ihr gilt der Ordner als Sicherung.
        WriteNewConfig(folder, cfg);
        return new Repository(folder, cfg, keys);
    }

    /// <summary>
    /// Konfiguration einer neuen Sicherung: Hauptdatei ohne Überschreiben (legen zwei Vorgänge gleichzeitig an, gewinnt genau
    /// einer; der andere ersetzt nie Seed und Schlüssel des ersten), erst danach die Kopie.
    /// </summary>
    private static void WriteNewConfig(string folder, RepoConfig cfg)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(cfg, GimboJson.Default.RepoConfig);
        string main = Path.Combine(folder, RepoFormat.ConfigFile);
        string backup = Path.Combine(folder, RepoFormat.ConfigBackupFile);
        try
        {
            Durable.WriteAtomic(main, bytes, overwrite: false);
        }
        catch (IOException) when (File.Exists(main))
        {
            throw new RepoException(L.T("In diesem Ordner liegt schon eine Sicherung.", "This folder already contains a backup."));
        }
        try
        {
            Durable.WriteAtomic(backup, bytes, overwrite: false);
        }
        catch
        {
            // ohne Kopie nicht als angelegt gelten lassen (die Hauptdatei ist unsere eigene, eben angelegte)
            Durable.TryDelete(main);
            throw;
        }
    }

    public static Repository Open(string folder, string? password)
    {
        folder = Path.GetFullPath(folder);
        bool any = false;
        Exception? parseError = null, ioError = null;
        WrongPasswordException? wrong = null;
        foreach (var name in new[] { RepoFormat.ConfigFile, RepoFormat.ConfigBackupFile })
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path)) continue;
            any = true;
            RepoConfig cfg;
            try
            {
                cfg = JsonSerializer.Deserialize(File.ReadAllBytes(path), GimboJson.Default.RepoConfig)
                      ?? throw new InvalidDataException("leer");
                if (!RepoFormat.IsName(cfg.RepoId)) throw new InvalidDataException("RepoId");
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                parseError = ex;
                continue;
            }
            catch (IOException ex)
            {
                ioError = ex;
                continue;
            }

            if (cfg.Format > RepoFormat.Version)
                throw new RepoException(L.T("Diese Sicherung stammt von einer neueren Version von Gimbo Backup. Bitte aktualisieren.",
                    "This backup was made by a newer version of Gimbo Backup. Please update."));
            if (cfg.Compression is < 0 or > 2) cfg.Compression = 1;
            if (cfg.PackSize < RepoFormat.MinPackSize || cfg.PackSize > RepoFormat.MaxPackSize) cfg.PackSize = RepoFormat.DefaultPackSize;

            if (cfg.Encryption != null)
            {
                if (string.IsNullOrEmpty(password))
                    throw new WrongPasswordException(L.T("Diese Sicherung ist verschlüsselt: Kennwort erforderlich.",
                        "This backup is encrypted: password required."));
                try
                {
                    return new Repository(folder, cfg, RepoCrypto.Unlock(cfg.Encryption, password, cfg.RepoId));
                }
                catch (WrongPasswordException ex)
                {
                    // Die Sicherungskopie der Konfiguration könnte das ältere Kennwort tragen oder unbeschädigt sein.
                    wrong = ex;
                    continue;
                }
                catch (RepoCorruptException ex)
                {
                    parseError = ex;
                    continue;
                }
            }

            if (cfg.HashSeed == null || !long.TryParse(cfg.HashSeed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long seed))
            {
                parseError = new InvalidDataException("HashSeed");
                continue;
            }
            return new Repository(folder, cfg, new RepoKeys { HashSeed = seed });
        }

        if (!any)
            throw new RepoException(L.T("In diesem Ordner liegt keine Sicherung: ", "This folder does not contain a backup: ") + folder);
        if (wrong != null) throw wrong;
        if (parseError != null)
            throw new RepoCorruptException(L.T("Die Konfiguration der Sicherung ist unlesbar.", "The backup configuration is unreadable."), parseError);
        throw ioError!;
    }

    /// <summary>
    /// Schreibt Konfiguration und Kopie. Erst die Kopie, dann die Hauptdatei: <see cref="Open"/> liest die Hauptdatei zuerst.
    /// Scheitert die Hauptdatei, kommt die Kopie wieder auf <paramref name="previous"/> (ohne: weg). So bleibt nie ein
    /// altes Kennwort über eine der beiden Dateien gültig, wenn die Änderung als gelungen gemeldet wurde, und nach einer
    /// gescheiterten Änderung öffnet auch kein halb übernommenes neues.
    /// </summary>
    private static void WriteConfig(string folder, RepoConfig cfg, byte[]? previous = null)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(cfg, GimboJson.Default.RepoConfig);
        string main = Path.Combine(folder, RepoFormat.ConfigFile);
        string backup = Path.Combine(folder, RepoFormat.ConfigBackupFile);
        // Zweite Kopie: ohne Konfiguration (Seed, Schlüssel) wäre die ganze Sicherung verloren.
        Durable.WriteAtomic(backup, bytes, overwrite: true);
        try
        {
            Durable.WriteAtomic(main, bytes, overwrite: true);
        }
        catch
        {
            if (previous == null) Durable.TryDelete(backup);
            else
            {
                try
                {
                    Durable.WriteAtomic(backup, previous, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Ziel nicht beschreibbar: der ursprüngliche Fehler zählt
                }
            }
            throw;
        }
    }

    private byte[] CurrentConfigBytes() => JsonSerializer.SerializeToUtf8Bytes(Config, GimboJson.Default.RepoConfig);

    /// <summary>Kennwort ändern (nur verschlüsselte Sicherungen). Die Daten bleiben, nur der Hauptschlüssel wird neu verpackt.</summary>
    public void ChangePassword(string newPassword, int iterations = RepoCrypto.DefaultIterations)
    {
        ThrowIfDisposed();
        if (!Encrypted) throw new InvalidOperationException(L.T("Diese Sicherung ist nicht verschlüsselt.", "This backup is not encrypted."));
        if (string.IsNullOrEmpty(newPassword)) throw new ArgumentException(L.T("Das Kennwort darf nicht leer sein.", "The password must not be empty."));
        using var guard = MetadataGuard(L.T("Kennwort ändern", "change password"));
        var cfg = JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(Config, GimboJson.Default.RepoConfig), GimboJson.Default.RepoConfig)!;
        cfg.Encryption = RepoCrypto.Wrap(Keys, newPassword, cfg.RepoId, iterations);
        WriteConfig(Folder, cfg, CurrentConfigBytes());
        Config = cfg;
    }

    // ---------------- Index ----------------

    internal ChunkIndex Index
    {
        get
        {
            lock (_indexGate)
            {
                if (_index == null) LoadIndexLocked();
                return _index!;
            }
        }
    }

    /// <summary>Indexdateien, die sich nicht lesen ließen (leer = alles in Ordnung).</summary>
    public IReadOnlyList<string> IndexProblems
    {
        get
        {
            lock (_indexGate)
            {
                if (_index == null) LoadIndexLocked();
                return _indexProblems.ToList();
            }
        }
    }

    private void LoadIndexLocked()
    {
        var (idx, problems, files, sig) = LoadIndexFromDisk();
        _index = idx;
        _indexProblems = problems;
        _indexFiles = files;
        _indexSignature = sig;
    }

    /// <summary>Liest alle Indexdateien. Eine defekte Datei wird ausgelassen und gemeldet (ganz oder gar nicht übernommen).</summary>
    internal (ChunkIndex Index, List<string> Problems, HashSet<string> Files, string Signature) LoadIndexFromDisk()
    {
        var idx = new ChunkIndex();
        var problems = new List<string>();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = ListIndexFiles();
        foreach (var f in list)
        {
            List<IndexPack> packs;
            try
            {
                packs = IndexFile.Parse(File.ReadAllBytes(f), Keys);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                problems.Add(Path.GetFileName(f) + ": " + ex.Message);
                continue;
            }
            files.Add(Path.GetFileName(f));
            foreach (var p in packs)
            {
                int no = idx.AddPack(p.Name, p.Length);
                foreach (var e in p.Entries)
                    idx.Add(e.Id, new ChunkLocation(no, e.Offset, e.StoredLength, e.RawLength));
            }
        }
        return (idx, problems, files, Signature(list));
    }

    internal List<string> ListIndexFiles()
    {
        string dir = Path.Combine(Folder, RepoFormat.IndexDir);
        if (!Directory.Exists(dir)) return new List<string>();
        var list = Directory.EnumerateFiles(dir, "*" + RepoFormat.IndexExt)
            .Where(f => f.EndsWith(RepoFormat.IndexExt, StringComparison.OrdinalIgnoreCase)
                        && RepoFormat.IsName(Path.GetFileNameWithoutExtension(f)))
            .ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    private static string Signature(List<string> files)
    {
        var sb = new StringBuilder();
        foreach (var f in files)
        {
            long len = 0;
            try { len = new FileInfo(f).Length; } catch (IOException) { }
            sb.Append(Path.GetFileName(f)).Append(':').Append(len).Append(';');
        }
        return sb.ToString();
    }

    /// <summary>Index neu laden, wenn sich die Indexdateien geändert haben (z. B. nach Aufräumen in einem anderen Prozess).
    /// Nicht während eines eigenen Schreibvorgangs: dessen frische Packs stehen nur im Speicher.</summary>
    internal bool RefreshIndexIfChanged(bool force = false, bool forWriterStart = false)
    {
        lock (_writerGate)
        {
            // Der Schreiber trägt neue Packs in genau dieses Index-Objekt ein: währenddessen nie austauschen.
            if ((_writer != null || _writerStarting) && !forWriterStart) return false;
        }
        lock (_indexGate)
        {
            if (_index != null && !force && Signature(ListIndexFiles()) == _indexSignature) return false;
            LoadIndexLocked();
            return true;
        }
    }

    internal void SetIndex(ChunkIndex idx, List<string> problems, HashSet<string> files, string signature)
    {
        lock (_indexGate)
        {
            _index = idx;
            _indexProblems = problems;
            _indexFiles = files;
            _indexSignature = signature;
        }
    }

    /// <summary>
    /// Index im Speicher verwerfen (beim nächsten Zugriff frisch von der Platte). Nach einem abgebrochenen Schreiber, dessen
    /// fertige Packs keine Indexdatei mehr bekamen: sonst entdoppelte eine spätere Sicherung gegen Blöcke in Packs ohne Index,
    /// die das Aufräumen als unvollständig löscht.
    /// </summary>
    internal void InvalidateIndex()
    {
        lock (_indexGate)
        {
            _index = null;
            _indexSignature = "";
        }
    }

    internal void AfterIndexFileWritten(string fileName)
    {
        lock (_indexGate)
        {
            _indexFiles.Add(fileName);
            _indexSignature = Signature(ListIndexFiles());
        }
    }

    // ---------------- Sicherungsstände ----------------

    internal string SnapshotsFolder => Path.Combine(Folder, RepoFormat.SnapshotsDir);

    internal byte[] SerializeManifest(SnapshotManifest m)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(m, GimboJson.Default.SnapshotManifest);
        return Encrypted ? RepoCrypto.SealEnvelope(Keys.DataKey!, RepoCrypto.KindManifest, json) : json;
    }

    /// <summary>Manifest aus Dateiinhalt; Fehler → InvalidDataException.</summary>
    internal SnapshotManifest ParseManifest(byte[] data, string expectedId)
    {
        byte[] json;
        if (Encrypted)
        {
            if (!RepoCrypto.IsEnvelope(data))
                throw new InvalidDataException(L.T("Unverschlüsselter Stand in verschlüsselter Sicherung", "Unencrypted snapshot in encrypted backup"));
            json = RepoCrypto.OpenEnvelope(Keys.DataKey!, RepoCrypto.KindManifest, data);
        }
        else json = data;
        SnapshotManifest? m;
        try
        {
            m = JsonSerializer.Deserialize(json, GimboJson.Default.SnapshotManifest);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            // Bitfehler im Stand: nur dieser Stand ist unlesbar, nie die ganze Liste
            throw new InvalidDataException(ex.Message, ex);
        }
        if (m == null || m.Id != expectedId) throw new InvalidDataException(L.T("Id im Stand passt nicht zum Dateinamen", "Snapshot id does not match file name"));
        if (m.Disks == null || m.Disks.Any(d => d?.Partitions == null || d.Partitions.Any(p => p?.BlockList == null)))
            throw new InvalidDataException(L.T("Stand ist unvollständig", "Snapshot is incomplete"));
        // neueres Format verstünden wir vielleicht falsch: lieber unlesbar (das Aufräumen bricht dann ab) als Blöcke falsch zählen
        if (m.Format > RepoFormat.Version)
            throw new InvalidDataException(L.T("Stand stammt von einer neueren Version von Gimbo Backup", "Snapshot was made by a newer version of Gimbo Backup"));
        if (m.Disks.Any(d => d.Partitions.Any(p => p.BlockSize <= 0)))
            throw new InvalidDataException(L.T("Stand ist beschädigt (Blockgröße)", "Snapshot is damaged (block size)"));
        return m;
    }

    internal void WriteManifest(SnapshotManifest m, bool overwrite) =>
        Durable.WriteAtomic(RepoFormat.SnapshotPath(Folder, m.Id), SerializeManifest(m), overwrite);

    private static SnapshotInfo InfoOf(SnapshotManifest m) =>
        new(m.Id, Retention.ToUtc(m.Created), m.JobName, m.TotalBytes, m.StoredBytes, m.Pinned, m.Note, m.Machine ?? "");

    private List<(string Id, string Path)> ListSnapshotFiles()
    {
        var result = new List<(string, string)>();
        // Kein Exists-Abkürzer: ein kurz unerreichbarer Ordner hieße sonst „keine Stände“, und das Aufräumen löschte alles
        foreach (var f in Directory.EnumerateFiles(SnapshotsFolder, "*" + RepoFormat.SnapshotExt))
        {
            if (!f.EndsWith(RepoFormat.SnapshotExt, StringComparison.OrdinalIgnoreCase)) continue;
            string id = Path.GetFileNameWithoutExtension(f);
            if (RepoFormat.IsSnapshotId(id)) result.Add((id, f));
        }
        result.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return result;
    }

    /// <summary>Alle lesbaren Stände, älteste zuerst. Unlesbare stehen danach in <see cref="DamagedSnapshots"/>.</summary>
    public IReadOnlyList<SnapshotInfo> ListSnapshots()
    {
        ThrowIfDisposed();
        var list = new List<SnapshotInfo>();
        var damaged = new List<string>();
        lock (_snapGate)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, path) in ListSnapshotFiles())
            {
                seen.Add(path);
                try
                {
                    var fi = new FileInfo(path);
                    if (_infoCache.TryGetValue(path, out var c) && c.Length == fi.Length && c.Mtime == fi.LastWriteTimeUtc)
                    {
                        list.Add(c.Info);
                        continue;
                    }
                    var m = ParseManifest(File.ReadAllBytes(path), id);
                    var info = InfoOf(m);
                    _infoCache[path] = (fi.Length, fi.LastWriteTimeUtc, info);
                    list.Add(info);
                }
                catch (FileNotFoundException)
                {
                    // gerade gelöscht
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    damaged.Add(id);
                }
            }
            foreach (var k in _infoCache.Keys.Where(k => !seen.Contains(k)).ToList()) _infoCache.Remove(k);
            _damagedSnapshots = damaged;
        }
        list.Sort((a, b) => a.Created != b.Created ? a.Created.CompareTo(b.Created) : string.CompareOrdinal(a.Id, b.Id));
        return list;
    }

    /// <summary>Stände, deren Datei sich beim letzten <see cref="ListSnapshots"/> nicht lesen ließ.</summary>
    public IReadOnlyList<string> DamagedSnapshots
    {
        get { lock (_snapGate) return _damagedSnapshots.ToList(); }
    }

    public SnapshotManifest LoadSnapshot(string id)
    {
        ThrowIfDisposed();
        CheckId(id);
        string path = RepoFormat.SnapshotPath(Folder, id);
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new RepoException(L.T("Sicherungsstand nicht gefunden: ", "Snapshot not found: ") + id);
        }
        try
        {
            return ParseManifest(data, id);
        }
        catch (InvalidDataException ex)
        {
            throw new RepoCorruptException(L.T("Sicherungsstand ist beschädigt: ", "Snapshot is damaged: ") + id + " (" + ex.Message + ")", ex);
        }
    }

    private static void CheckId(string id)
    {
        if (id == null || !RepoFormat.IsSnapshotId(id))
            throw new ArgumentException(L.T("Ungültige Id eines Sicherungsstands: ", "Invalid snapshot id: ") + id, nameof(id));
    }

    public void SetPinned(string id, bool pinned) => UpdateManifest(id, m => m.Pinned = pinned);

    public void SetNote(string id, string? note) =>
        UpdateManifest(id, m => m.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim());

    /// <summary>
    /// Ändert ein Manifest unter der Sperre (oder, wenn dieser Prozess gerade sichert, unter dem prozessweiten Schloss: eine
    /// Sicherung legt nur Neues an). So kann ein gleichzeitiges Löschen den Stand nie „wiederbeleben“.
    /// </summary>
    private void UpdateManifest(string id, Action<SnapshotManifest> change)
    {
        ThrowIfDisposed();
        CheckId(id);
        using var guard = MetadataGuard(L.T("Stand bearbeiten", "edit snapshot"));
        lock (RepoLock.Monitor(Folder))
        {
            string path = RepoFormat.SnapshotPath(Folder, id);
            if (!File.Exists(path)) throw new RepoException(L.T("Sicherungsstand nicht gefunden: ", "Snapshot not found: ") + id);
            var m = LoadSnapshot(id);
            change(m);
            WriteManifest(m, overwrite: true);
            // Zeitstempel auf FAT/exFAT sind grob: Zwischenspeicher nicht darauf verlassen
            lock (_snapGate) _infoCache.Remove(path);
        }
    }

    /// <summary>Sperre für kurze Änderungen an Metadaten. null, wenn dieser Prozess die Sperre schon hält.</summary>
    private RepoLock? MetadataGuard(string purpose)
    {
        try
        {
            return RepoLock.Acquire(Folder, purpose, takeOverForeign: false);
        }
        catch (RepoLockedException) when (RepoLock.HeldByThisProcess(Folder))
        {
            return null;
        }
    }

    /// <summary>
    /// Löscht Stände (nur die Beschreibung; den Platz gibt erst <see cref="PruneAsync"/> frei). Auch Angeheftete, denn das ist
    /// eine ausdrückliche Entscheidung. Liefert die Zahl gelöschter Stände.
    /// </summary>
    public Task<int> DeleteSnapshotsAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var list = ids.ToList();
        foreach (var id in list) CheckId(id);
        return Task.Run(() =>
        {
            using var guard = MetadataGuard(L.T("Stände löschen", "delete snapshots"));
            int n = 0;
            foreach (var id in list)
            {
                ct.ThrowIfCancellationRequested();
                lock (RepoLock.Monitor(Folder))
                {
                    string path = RepoFormat.SnapshotPath(Folder, id);
                    if (!File.Exists(path)) continue;
                    File.Delete(path);
                    n++;
                }
            }
            return n;
        }, ct);
    }

    // ---------------- Schreiben und Lesen ----------------

    /// <summary>Beginnt eine Sicherung: nimmt die Sperre und lädt den aktuellen Index. Ende mit Commit oder Abort/Dispose.</summary>
    public RepoWriter BeginWrite(bool takeOverForeignLock = false, int? compression = null)
    {
        ThrowIfDisposed();
        int level = compression ?? Config.Compression;
        if (level is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(compression));
        lock (_writerGate)
        {
            if (_writer != null || _writerStarting)
                throw new RepoLockedException(L.T("In diese Sicherung wird bereits geschrieben.", "This backup is already being written."));
            _writerStarting = true;
        }
        try
        {
            var lk = RepoLock.Acquire(Folder, L.T("Sicherung", "backup"), takeOverForeignLock);
            try
            {
                // Unter der Sperre ist der Stand auf dem Ziel fest: Index neu laden, falls andere Prozesse geschrieben haben
                // (Indexdateien werden nie verändert, nur neu angelegt oder gelöscht: Namen und Längen genügen als Vergleich).
                RefreshIndexIfChanged(forWriterStart: true);
                var w = new RepoWriter(this, lk, ChunkCodec.ZstdLevel(level));
                lock (_writerGate) _writer = w;
                return w;
            }
            catch
            {
                lk.Dispose();
                throw;
            }
        }
        finally
        {
            lock (_writerGate) _writerStarting = false;
        }
    }

    internal void WriterFinished(RepoWriter w)
    {
        lock (_writerGate)
        {
            if (ReferenceEquals(_writer, w)) _writer = null;
        }
    }

    /// <summary>
    /// Leser für Blöcke und Blocklisten (thread-sicher). Wird mit der Sicherung entsorgt, darf aber auch selbst. Solange er
    /// offen ist, liegt eine Lesemarke im Ordner: Aufräumen und Aufbewahrung (auch in anderen Prozessen) warten dann.
    /// </summary>
    public ChunkReader OpenReader()
    {
        ThrowIfDisposed();
        var r = new ChunkReader(this, null, ReaderMarker.TryCreate(Folder, L.T("Lesen", "reading")));
        lock (_readers) _readers.Add(r);
        return r;
    }

    /// <summary>Zahl laufender Lesevorgänge auf dieser Sicherung (alle Prozesse und Rechner, die eine Lesemarke halten).</summary>
    internal int LiveReaders() => ReaderMarker.CountLive(Folder);

    /// <summary>Nur für Tests: läuft vor dem zweiten Lesen eines beim ersten Mal falsch gelesenen Blocks.</summary>
    internal Action? BeforeReread { get; set; }

    internal void ReaderDisposed(ChunkReader r)
    {
        lock (_readers) _readers.Remove(r);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        RepoWriter? w;
        lock (_writerGate) w = _writer;
        w?.Dispose();
        List<ChunkReader> readers;
        lock (_readers) readers = _readers.ToList();
        foreach (var r in readers) r.Dispose();
        _disposed = true;
    }
}

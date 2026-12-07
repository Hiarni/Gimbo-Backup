using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

/// <summary>Gesammelte Änderungen für einen Echtzeit-Abgleich.</summary>
public sealed class SyncWatchBatch
{
    internal SyncWatchBatch(IReadOnlyList<string> paths, bool fullRescan)
    {
        Paths = paths;
        FullRescan = fullRescan;
    }

    /// <summary>Geänderte Pfade (vollständig; höchstens 10 000, sonst <see cref="FullRescan"/>).</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>Änderungen sind nicht vollständig bekannt (Pufferüberlauf, Laufwerk war weg): vollständig abgleichen.</summary>
    public bool FullRescan { get; }
}

/// <summary>
/// Echtzeit-Beobachtung: meldet Änderungen, sobald nach der letzten Änderung <c>delay</c> Ruhe war (spätestens nach
/// <c>maxDelay</c>, damit Dauer-Schreiber den Abgleich nicht ewig aufschieben). Wegfallende Laufwerke werden erkannt und nach
/// ihrer Rückkehr wieder beobachtet (dann mit vollständigem Abgleich). Der Rückruf läuft nie doppelt gleichzeitig.
/// </summary>
public sealed class SyncWatcher : IDisposable
{
    private const int MaxPaths = 10000;

    private readonly object _lock = new();
    private readonly Func<SyncWatchBatch, Task> _onChanges;
    private readonly IRunLog? _log;
    private readonly TimeSpan _delay;
    private readonly TimeSpan _maxDelay;
    private readonly TimeSpan _retry;
    private readonly List<Root> _roots;
    private readonly Timer _fire;
    private readonly Timer _check;
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private bool _fullRescan;
    private DateTime? _firstPending;
    private bool _running;
    private bool _disposed;

    /// <summary>Höchstzahl gemerkter eigener Pfade (darüber zählen weitere eigene Änderungen wie fremde: höchstens ein Lauf zu viel).</summary>
    private const int MaxOwn = 200_000;

    /// <summary>Nachlauf: so lange nach der letzten eigenen Änderung bzw. dem Laufende gelten Meldungen dazu noch als eigene.</summary>
    private static readonly TimeSpan OwnGrace = TimeSpan.FromSeconds(3);

    private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _ownUntil;
    private readonly string[] _ignored;

    /// <param name="ignoredFolders">Ordner, deren Änderungen nie zählen (eigene Versionsordner, auch frei benannte).</param>
    public SyncWatcher(IEnumerable<string> roots, TimeSpan delay, Func<SyncWatchBatch, Task> onChanges, IRunLog? log = null,
        TimeSpan? maxDelay = null, TimeSpan? retryInterval = null, IEnumerable<string>? ignoredFolders = null)
    {
        _ignored = (ignoredFolders ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => Key(SyncPaths.NormalizeRoot(f)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _roots = roots.Select(SyncPaths.NormalizeRoot).Distinct(StringComparer.OrdinalIgnoreCase).Select(r => new Root(r)).ToList();
        _delay = delay < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : delay;
        _maxDelay = maxDelay ?? TimeSpan.FromTicks(Math.Max(_delay.Ticks * 10, TimeSpan.FromMinutes(5).Ticks));
        _retry = retryInterval ?? TimeSpan.FromSeconds(30);
        _onChanges = onChanges;
        _log = log;
        _fire = new Timer(_ => Fire());
        _check = new Timer(_ => CheckRoots());
    }

    /// <summary>Werden gerade alle Ordner beobachtet?</summary>
    public bool IsWatching
    {
        get { lock (_lock) return _roots.All(r => r.Watcher != null); }
    }

    public void Start()
    {
        lock (_lock)
        {
            foreach (var r in _roots) Attach(r, announce: false);
            _check.Change(_retry, _retry);
        }
    }

    /// <summary>Vollständigen Abgleich anfordern (z. B. nach dem Start, damit Verpasstes übernommen wird).</summary>
    public void RequestFullSync()
    {
        lock (_lock)
        {
            _fullRescan = true;
            Schedule();
        }
    }

    private void Attach(Root r, bool announce)
    {
        if (_disposed || r.Watcher != null) return;
        try
        {
            if (!RootAvailable(r.Path)) return;
            var w = new FileSystemWatcher(r.Path)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            w.Created += (_, e) => OnEvent(e.FullPath);
            w.Changed += (_, e) => OnEvent(e.FullPath);
            w.Deleted += (_, e) => OnEvent(e.FullPath);
            w.Renamed += (_, e) =>
            {
                OnEvent(e.OldFullPath);
                OnEvent(e.FullPath);
            };
            w.Error += (_, e) => OnError(r, w, e.GetException());
            w.EnableRaisingEvents = true;
            r.Watcher = w;
            if (announce)
            {
                _log.Info(L.T($"Ordner wieder erreichbar, Echtzeit-Beobachtung läuft: {r.Path}", $"Folder available again, real-time watching resumed: {r.Path}"));
                _fullRescan = true;
                Schedule();
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            _log.Warn(L.T($"Echtzeit-Beobachtung nicht möglich ({ex.Message}): {r.Path}", $"Real-time watching not possible ({ex.Message}): {r.Path}"));
        }
    }

    private void Detach(Root r)
    {
        var w = r.Watcher;
        r.Watcher = null;
        if (w == null) return;
        try
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        catch
        {
        }
    }

    /// <summary>
    /// Eigene Änderung des Abgleichs melden (vor dem Schreiben; <see cref="SyncRunOptions.OwnWrite"/>). Meldungen zu diesem Pfad
    /// (und zum Ordner darüber) zählen während des Laufs und kurz danach nicht als Änderung des Benutzers – sonst löste jeder
    /// Echtzeit-Abgleich mit seinen eigenen Kopien gleich den nächsten aus.
    /// </summary>
    public void NoteOwnWrite(string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath)) return;
        string p = Key(fullPath);
        lock (_lock)
        {
            if (_disposed) return;
            _ownUntil = DateTime.UtcNow + OwnGrace;
            if (_own.Count >= MaxOwn) return;
            _own.Add(p);
            int i = p.LastIndexOf('\\');
            if (i > 0) _own.Add(p[..i]);
        }
    }

    private static string Key(string path) => SyncPaths.Plain(path).TrimEnd('\\');

    private bool InIgnoredFolder(string path)
    {
        foreach (var f in _ignored)
            if (path.StartsWith(f, StringComparison.OrdinalIgnoreCase) && (path.Length == f.Length || path[f.Length] == '\\')) return true;
        return false;
    }

    private void OnEvent(string fullPath)
    {
        // eigene Zwischendateien und Versionen sind keine Änderungen des Benutzers
        if (fullPath.EndsWith(SyncPaths.TempSuffix, StringComparison.OrdinalIgnoreCase)) return;
        if (fullPath.Contains("\\" + SyncPaths.VersionFolderName, StringComparison.OrdinalIgnoreCase)) return;
        if (fullPath.EndsWith("\\" + SyncVersions.MarkerName, StringComparison.OrdinalIgnoreCase)) return;
        if (_ignored.Length > 0 && InIgnoredFolder(Key(fullPath))) return;
        lock (_lock)
        {
            if (_disposed) return;
            if (_own.Count > 0)
            {
                if (_running || DateTime.UtcNow < _ownUntil)
                {
                    if (_own.Contains(Key(fullPath))) return;
                }
                else
                {
                    _own.Clear();
                }
            }
            if (_pending.Count < MaxPaths) _pending.Add(fullPath);
            else _fullRescan = true;
            Schedule();
        }
    }

    private void OnError(Root r, FileSystemWatcher w, Exception ex)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _fullRescan = true;
            if (ex is InternalBufferOverflowException)
            {
                _log.Info(L.T($"Zu viele Änderungen auf einmal – es wird vollständig abgeglichen: {r.Path}", $"Too many changes at once – a full sync follows: {r.Path}"));
            }
            else if (ReferenceEquals(r.Watcher, w))
            {
                // Laufwerk weg oder Ordner gelöscht: neu verbinden, sobald er wieder da ist
                Detach(r);
                _log.Warn(L.T($"Echtzeit-Beobachtung unterbrochen ({ex.Message}): {r.Path}", $"Real-time watching interrupted ({ex.Message}): {r.Path}"));
                Attach(r, announce: true);
            }
            Schedule();
        }
    }

    private void CheckRoots()
    {
        lock (_lock)
        {
            if (_disposed) return;
            foreach (var r in _roots)
            {
                bool exists = RootAvailable(r.Path);
                if (!exists && r.Watcher != null)
                {
                    Detach(r);
                    _log.Warn(L.T($"Ordner nicht mehr erreichbar, Echtzeit-Beobachtung pausiert: {r.Path}", $"Folder no longer available, real-time watching paused: {r.Path}"));
                }
                else if (exists && r.Watcher == null)
                {
                    Attach(r, announce: true);
                }
            }
        }
    }

    /// <summary>
    /// Ordner wirklich lesbar? Ein gelöschter Ordner, den die Beobachtung noch offen hält, steht weiter in der Liste
    /// („Löschen ausstehend“), lässt sich aber nicht mehr auflisten – dann loslassen, damit er verschwinden kann.
    /// </summary>
    private static bool RootAvailable(string path)
    {
        try
        {
            using var e = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            e.MoveNext();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Zeitgeber neu stellen (Aufrufer hält die Sperre).</summary>
    private void Schedule()
    {
        if (_disposed || _running) return;
        var now = DateTime.UtcNow;
        _firstPending ??= now;
        var due = now - _firstPending.Value >= _maxDelay ? TimeSpan.Zero : _delay;
        _fire.Change(due, Timeout.InfiniteTimeSpan);
    }

    private void Fire()
    {
        SyncWatchBatch batch;
        lock (_lock)
        {
            if (_disposed || _running) return;
            if (_pending.Count == 0 && !_fullRescan) return;
            batch = new SyncWatchBatch(_pending.ToList(), _fullRescan);
            _pending.Clear();
            _fullRescan = false;
            _firstPending = null;
            _running = true;
            _own.Clear(); // Pfade des vorigen Laufs
        }
        Task t;
        try { t = _onChanges(batch); }
        catch (Exception ex) { t = Task.FromException(ex); }
        t.ContinueWith(task =>
        {
            if (task.IsFaulted) _log.Error(L.T($"Echtzeit-Abgleich fehlgeschlagen: {task.Exception?.GetBaseException().Message}", $"Real-time sync failed: {task.Exception?.GetBaseException().Message}"));
            lock (_lock)
            {
                _running = false;
                _ownUntil = DateTime.UtcNow + OwnGrace; // verspätete Meldungen der eigenen Änderungen
                if (_pending.Count > 0 || _fullRescan) Schedule(); // während des Laufs Geändertes
            }
        }, TaskScheduler.Default);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var r in _roots) Detach(r);
        }
        _fire.Dispose();
        _check.Dispose();
    }

    private sealed class Root(string path)
    {
        public string Path { get; } = path;

        public FileSystemWatcher? Watcher { get; set; }
    }
}

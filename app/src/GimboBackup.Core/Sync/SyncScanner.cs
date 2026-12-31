using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

public sealed class ScanOptions
{
    /// <summary>Gleichzeitig gelesene Ordner (0 = automatisch: Netzwerk 8, lokal 4).</summary>
    public int Parallelism { get; set; }

    /// <summary>Puffer je Ordnerabfrage; groß hilft vor allem im Netzwerk (weniger Rundreisen).</summary>
    public int BufferSize { get; set; } = 64 * 1024;

    public IRunLog? Log { get; set; }

    public PauseGate? Pause { get; set; }

    /// <summary>Fortschritt (Items = bisher erfasste Einträge).</summary>
    public IProgress<RunProgress>? Progress { get; set; }

    /// <summary>Nicht lesbare Ordner nur als Hinweis protokollieren (vom Nutzer als Ausnahme eingestellt).</summary>
    public bool QuietUnreadable { get; set; }

    /// <summary>Große Dateien einzeln nachlesen (Quellseite: offene Dateien sonst scheinbar unverändert).</summary>
    public bool RefreshLargeFiles { get; set; }
}

/// <summary>Je Ordner eine Abfrage mit großem Puffer (ohne FileInfo-Objekte), mehrere Ordner gleichzeitig; Links und Junctions werden nicht verfolgt, nicht lesbare Ordner markiert statt abzubrechen.</summary>
public static class SyncScanner
{
    private const uint NameSurrogateBit = 0x20000000;

    public static Task<ScanTree> ScanAsync(string root, SyncFilter filter, ScanOptions? options = null, CancellationToken ct = default) =>
        Task.Run(() => Scan(root, filter, options, ct), ct);

    public static ScanTree Scan(string root, SyncFilter filter, ScanOptions? options = null, CancellationToken ct = default)
    {
        options ??= new ScanOptions();
        var sw = Stopwatch.StartNew();
        root = SyncPaths.NormalizeRoot(root);
        var tree = new ScanTree(root);

        if (!SyncNative.TryStat(SyncPaths.Long(root), out var rootData, out int err))
        {
            tree.RootState = err is SyncNative.ERROR_ACCESS_DENIED or Util.RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT ? ScanRootState.Unreadable : ScanRootState.Missing;
            tree.RootError = err;
            return tree;
        }
        if ((rootData.Attributes & (uint)FileAttributes.Directory) == 0)
        {
            tree.RootState = ScanRootState.Missing;
            tree.RootError = SyncNative.ERROR_PATH_NOT_FOUND;
            return tree;
        }
        tree.Items[0].Attributes = (FileAttributes)rootData.Attributes;
        tree.FinalRoot = Util.RedirectionGuard.FinalDirectory(SyncPaths.Long(root));
        // alle späteren Prüfungen vergleichen mit diesem Ort: führt schon der Weg dorthin über eine fremde Verknüpfung, gar nicht anfassen
        if (Util.RedirectionGuard.CheckPath(root, tree.FinalRoot) is var linkErr and not 0)
        {
            tree.RootState = ScanRootState.Unreadable;
            tree.RootError = linkErr;
            return tree;
        }
        if (filter.HasIncludes) tree.Items[0].Flags &= ~ScanFlags.InScope;
        tree.LocalTimes = SyncPaths.HasLocalTimes(root);
        tree.TimesFollowZone = tree.LocalTimes && !SyncPaths.IsNetwork(root) && SyncPaths.FileSystemName(root)!.StartsWith("FAT", StringComparison.OrdinalIgnoreCase);

        int workers = options.Parallelism > 0 ? options.Parallelism : SyncPaths.IsNetwork(root) ? 8 : 4;
        var state = new ScanState(tree, filter, options, ct);
        state.Push(new Work(0, root, ""));
        var tasks = new Task[workers];
        for (int i = 0; i < workers; i++)
            tasks[i] = Task.Factory.StartNew(state.Worker, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Task.WaitAll(tasks);
        }
        catch (AggregateException ae)
        {
            var oce = ae.InnerExceptions.OfType<OperationCanceledException>().FirstOrDefault();
            if (oce != null) throw oce;
            throw ae.InnerExceptions[0];
        }
        ct.ThrowIfCancellationRequested();

        if (tree[0].Has(ScanFlags.Unreadable))
        {
            tree.RootState = ScanRootState.Unreadable;
            tree.RootError = state.RootError;
        }
        tree.Duration = sw.Elapsed;
        return tree;
    }

    /// <summary>Reparse-Kennung eines Eintrags (nur bei gesetztem Reparse-Attribut nötig, daher selten).</summary>
    internal static unsafe uint ReparseTag(string fullPath)
    {
        SyncNative.Win32FindData data;
        nint h = SyncNative.FindFirstFileEx(SyncPaths.Long(fullPath), 1, &data, 0, 0, 0);
        if (h == -1) return 0;
        SyncNative.FindClose(h);
        return (data.Attributes & (uint)FileAttributes.ReparsePoint) != 0 ? data.Reserved0 : 0;
    }

    /// <summary>Name eines Eintrags so, wie das Dateisystem ihn gespeichert hat (Groß/klein); null, wenn es ihn nicht gibt.</summary>
    internal static unsafe string? StoredName(string fullPath)
    {
        SyncNative.Win32FindData data;
        nint h = SyncNative.FindFirstFileEx(SyncPaths.Long(fullPath), 1, &data, 0, 0, 0);
        if (h == -1) return null;
        SyncNative.FindClose(h);
        return new string(data.FileName);
    }

    /// <summary>Echter Link (Symlink, Junction, Mount-Punkt …) statt z. B. OneDrive-Platzhalter oder deduplizierter Datei?</summary>
    internal static bool IsNameSurrogate(uint tag) => tag != 0 && (tag & NameSurrogateBit) != 0;

    /// <summary>IO_REPARSE_TAG_APPEXECLINK (z. B. in AppData\Local\Microsoft\WindowsApps): verweist auf eine Store-App, ist nicht lesbar (Fehler 1920) und wird von Windows selbst neu angelegt.</summary>
    internal const uint AppExecLinkTag = 0x8000001B;

    /// <summary>Wie ein Link behandeln: nicht folgen, nicht kopieren, nur im Protokoll vermerken.</summary>
    internal static bool IsLinkLike(uint tag) => IsNameSurrogate(tag) || tag == AppExecLinkTag;

    /// <summary>Kennung des Gimbo-Speichers im Ordner (gimbo-repo.json, sonst .bak); null, wenn keine lesbar ist.</summary>
    internal static string? StoreId(string folder)
    {
        foreach (var name in new[] { Repo.RepoFormat.ConfigFile, Repo.RepoFormat.ConfigBackupFile })
        {
            try
            {
                string path = SyncPaths.Long(SyncPaths.Combine(folder, name));
                // Link oder riesig (fremder Ordner, untergeschoben): Kennung unbekannt, statt fremden Inhalt zu lesen
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length > 1 << 20) continue;
                var cfg = System.Text.Json.JsonSerializer.Deserialize(fs, Repo.GimboJson.Default.RepoConfig);
                if (cfg != null && Repo.RepoFormat.IsName(cfg.RepoId)) return cfg.RepoId;
            }
            catch
            {
                // fehlt oder beschädigt: die Sicherungskopie probieren
            }
        }
        return null;
    }

    private readonly record struct Work(int Index, string FullPath, string Relative);

    private readonly struct RawEntry
    {
        public readonly string Name;
        public readonly FileAttributes Attributes;
        public readonly long Size;
        public readonly long Write;
        public readonly long Create;

        public RawEntry(ref FileSystemEntry e)
        {
            Name = e.FileName.ToString();
            Attributes = e.Attributes;
            Size = e.IsDirectory ? 0 : e.Length;
            Write = Create = 0;
            try
            {
                Write = e.LastWriteTimeUtc.UtcTicks;
                Create = e.CreationTimeUtc.UtcTicks;
            }
            catch (ArgumentOutOfRangeException)
            {
                // unsinniger Zeitstempel (jenseits des Jahres 9999): roh nehmen, sonst bräche eine einzige Datei den ganzen Lauf ab
                if (SyncNative.TryStat(SyncPaths.Long(e.ToFullPath()), out var raw, out _))
                {
                    Write = SyncNative.TicksFromFileTime(raw.LastWrite);
                    Create = SyncNative.TicksFromFileTime(raw.Creation);
                }
            }
        }
    }

    private sealed class DirReader : FileSystemEnumerator<RawEntry>
    {
        public DirReader(string longPath, EnumerationOptions options) : base(longPath, options) { }

        public int Error { get; private set; }

        protected override RawEntry TransformEntry(ref FileSystemEntry entry) => new(ref entry);

        protected override bool ContinueOnError(int error)
        {
            // Jeder Fehler macht den Ordner „unbekannt“ (auch mitten in der Liste): lieber nichts löschen als falsch löschen.
            Error = error;
            return true;
        }
    }

    private sealed class ScanState
    {
        private readonly ScanTree _tree;
        private readonly SyncFilter _filter;
        private readonly ScanOptions _options;
        private readonly CancellationToken _ct;
        private readonly ConcurrentStack<Work> _stack = new();
        private readonly SemaphoreSlim _signal = new(0);
        private readonly object _treeLock = new();
        private readonly EnumerationOptions _enumOptions;
        private readonly long _staleBefore = DateTime.UtcNow.AddDays(-1).Ticks;
        private readonly Stopwatch _progressClock = Stopwatch.StartNew();
        private long _lastProgress;
        private int _pending;
        private int _workers;
        private volatile bool _stop;

        public int RootError;

        public ScanState(ScanTree tree, SyncFilter filter, ScanOptions options, CancellationToken ct)
        {
            _tree = tree;
            _filter = filter;
            _options = options;
            _ct = ct;
            _enumOptions = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = false,
                AttributesToSkip = 0,
                ReturnSpecialDirectories = false,
                BufferSize = Math.Max(4096, options.BufferSize),
            };
        }

        public void Push(Work w)
        {
            Interlocked.Increment(ref _pending);
            _stack.Push(w);
        }

        public void Worker()
        {
            Interlocked.Increment(ref _workers);
            var children = new List<ScanEntry>(256);
            var subdirs = new List<(int Offset, string Name)>(32);
            try
            {
                while (!_stop)
                {
                    if (_stack.TryPop(out var w))
                    {
                        try
                        {
                            Process(w, children, subdirs);
                        }
                        catch
                        {
                            _stop = true;
                            throw;
                        }
                        finally
                        {
                            if (Interlocked.Decrement(ref _pending) == 0)
                            {
                                _stop = true;
                                _signal.Release(Volatile.Read(ref _workers) + 1);
                            }
                        }
                        continue;
                    }
                    if (Volatile.Read(ref _pending) == 0) break;
                    _signal.Wait(50);
                }
            }
            finally
            {
                _signal.Release(Volatile.Read(ref _workers) + 1);
            }
        }

        private void Process(Work w, List<ScanEntry> children, List<(int Offset, string Name)> subdirs)
        {
            _ct.ThrowIfCancellationRequested();
            _options.Pause?.Wait(_ct);
            children.Clear();
            subdirs.Clear();

            bool parentInScope;
            lock (_treeLock) parentInScope = _tree.Items[w.Index].Has(ScanFlags.InScope);

            int error = 0;
            bool store = false;
            try
            {
                using var reader = new DirReader(SyncPaths.Long(w.FullPath), _enumOptions);
                while (reader.MoveNext())
                {
                    var raw = reader.Current;
                    bool isDir = (raw.Attributes & FileAttributes.Directory) != 0;
                    // gimbo-repo.json (oder .bak): hier liegt ein Gimbo-Speicher, vielleicht der eines anderen PCs
                    if (!isDir && raw.Name.StartsWith(Repo.RepoFormat.ConfigFile, StringComparison.OrdinalIgnoreCase)) store = true;
                    if (!isDir && SyncFilter.IsOwnTemp(raw.Name))
                    {
                        // Rest einer abgebrochenen Kopie; erst nach einem Tag als verwaist werten (ein langer Lauf könnte ihn noch schreiben)
                        if (raw.Create < _staleBefore && raw.Write < _staleBefore) _tree.NoteTemp(SyncPaths.Combine(w.FullPath, raw.Name));
                        continue;
                    }
                    if (_filter.ExcludedByName(w.Relative, raw.Name, isDir)) continue;

                    var e = new ScanEntry
                    {
                        Name = raw.Name,
                        Size = raw.Size,
                        WriteTicks = raw.Write,
                        CreateTicks = raw.Create,
                        Attributes = raw.Attributes,
                        Flags = isDir ? ScanFlags.Directory : ScanFlags.None,
                    };

                    bool inScope = parentInScope || _filter.MatchesInclude(w.Relative, raw.Name, isDir);
                    if (inScope) e.Flags |= ScanFlags.InScope;
                    else if (!isDir) continue; // Datei außerhalb der Einschluss-Muster

                    if ((raw.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        string full = SyncPaths.Combine(w.FullPath, raw.Name);
                        uint tag = ReparseTag(full);
                        // Kennung eines Ordners nicht lesbar: könnte ein Link sein, also nicht hinein (sonst doppelt oder im Kreis)
                        if (IsLinkLike(tag) || (tag == 0 && isDir))
                        {
                            e.Flags |= ScanFlags.Link;
                            _tree.NoteLink(Rel(w.Relative, raw.Name));
                            children.Add(e);
                            continue;
                        }
                    }

                    if (isDir && _filter.PrunesDirectory(raw.Attributes)) e.Flags |= ScanFlags.Pruned;
                    // shortcut: nur Dateien ab 16 MB werden nachgelesen, bei Bedarf senken. Der Ordnereintrag hinkt bei offen
                    // gehaltenen Dateien (Outlook-PST, Datenbanken) hinterher; die Datei selbst liefert Größe und Zeit aktuell.
                    if (!isDir && _options.RefreshLargeFiles && raw.Size >= 16L * 1024 * 1024
                        && SyncNative.TryStat(SyncPaths.Long(SyncPaths.Combine(w.FullPath, raw.Name)), out var live, out _))
                    {
                        e.Size = live.Size;
                        e.WriteTicks = SyncNative.TicksFromFileTime(live.LastWrite);
                    }
                    children.Add(e);
                }
                error = reader.Error;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = ex.HResult & 0xFFFF;
                if (error == 0) error = SyncNative.ERROR_ACCESS_DENIED;
            }

            string? storeId = store ? StoreId(w.FullPath) : null;
            ScanTree.SortChildren(children);
            for (int i = 0; i < children.Count; i++)
            {
                var c = children[i];
                if (c.IsDirectory && (c.Flags & (ScanFlags.Link | ScanFlags.Pruned | ScanFlags.CaseDuplicate)) == 0) subdirs.Add((i, c.Name));
            }

            int start;
            lock (_treeLock)
            {
                start = _tree.AppendChildren(w.Index, children);
                if (error != 0) _tree.SetFlag(w.Index, ScanFlags.Unreadable);
                if (store)
                {
                    _tree.SetFlag(w.Index, ScanFlags.GimboStore);
                    _tree.StoreIds[w.Index] = storeId;
                }
                long files = 0, bytes = 0, dirs = 0;
                foreach (var c in children)
                {
                    if (c.IsDirectory) dirs++;
                    else if (!c.Has(ScanFlags.Link))
                    {
                        files++;
                        bytes += c.Size;
                    }
                }
                _tree.FileCount += files;
                _tree.TotalBytes += bytes;
            }

            if (error != 0)
            {
                if (w.Index == 0) RootError = error;
                _tree.NoteUnreadable(w.Relative);
                _options.Log?.Write(_options.QuietUnreadable ? LogLevel.Info : LogLevel.Warning, L.T(
                    $"{(_options.QuietUnreadable ? "Ausnahme (nicht als Fehler gewertet): " : "")}Ordner nicht lesbar (Fehler {error}), dort wird nichts gelöscht: {w.FullPath}",
                    $"{(_options.QuietUnreadable ? "Exception (not counted as an error): " : "")}Folder not readable (error {error}), nothing will be deleted there: {w.FullPath}"));
            }

            foreach (var (offset, name) in subdirs)
                Push(new Work(start + offset, SyncPaths.Combine(w.FullPath, name), Rel(w.Relative, name)));
            if (subdirs.Count > 0) _signal.Release(Math.Min(subdirs.Count, Volatile.Read(ref _workers)));

            ReportProgress(w.FullPath);
        }

        private void ReportProgress(string current)
        {
            if (_options.Progress == null) return;
            long now = _progressClock.ElapsedMilliseconds;
            long last = Interlocked.Read(ref _lastProgress);
            if (now - last < 200 || Interlocked.CompareExchange(ref _lastProgress, now, last) != last) return;
            int count;
            lock (_treeLock) count = _tree.Count - 1;
            _options.Progress.Report(new RunProgress(RunPhase.Scan, 0, 0, count, 0, current));
        }

        private static string Rel(string parent, string name) => parent.Length == 0 ? name : parent + "\\" + name;
    }
}

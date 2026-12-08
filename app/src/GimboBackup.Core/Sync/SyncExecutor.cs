using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

/// <summary>Umgebung eines Laufs (alles optional).</summary>
public sealed class SyncRunContext
{
    public IProgress<RunProgress>? Progress { get; init; }

    public PauseGate? Pause { get; init; }

    public IRunLog? Log { get; init; }

    /// <summary>Für gesperrte Quelldateien (nur mit <see cref="SyncSettings.UseShadowCopy"/>).</summary>
    public ISourceSnapshotProvider? Snapshots { get; init; }

    /// <summary>Papierkorb; Standard: <see cref="ShellRecycler"/>.</summary>
    public IRecycler? Recycler { get; init; }

    /// <summary>Hinweis „drehende Festplatte“ für die automatische Thread-Zahl (Pfad → true bei HDD).</summary>
    public Func<string, bool>? IsRotational { get; init; }

    /// <summary>Zeitstempel der Versionen (Ortszeit); Standard: Beginn des Laufs.</summary>
    public DateTime? StampLocal { get; init; }

    /// <summary>Für Konflikt-Namen; Standard: Rechnername.</summary>
    public string? MachineName { get; init; }

    /// <summary>Anzahl der Paare der Aufgabe (für Unterordner im gemeinsamen Versionsordner).</summary>
    public int PairCount { get; init; } = 1;

    /// <summary>Wird vor jedem eigenen Schreiben, Umbenennen oder Löschen mit dem vollständigen Pfad aufgerufen (z. B. damit die
    /// Echtzeit-Beobachtung die eigenen Änderungen nicht als neue Änderungen des Benutzers wertet).</summary>
    public Action<string>? OwnWrite { get; init; }

    /// <summary>Aufgabe des Laufs: steht in der Merkdatei eines frei gewählten Versionsordners, damit nur sie dort aufräumt.</summary>
    public Guid? JobId { get; init; }
}

/// <summary>
/// Führt einen <see cref="SyncPlan"/> aus. Reihenfolge: Schreibweise angleichen → Dateien löschen → Ordner anlegen →
/// verschieben → leere Ordner entfernen → kopieren (parallel). Jede Kopie entsteht unter einem Zwischennamen und ersetzt das
/// Ziel erst danach in einem Schritt; vor jedem Löschen/Ersetzen wird geprüft, dass sich die Datei seit dem Vergleich nicht
/// geändert hat.
/// </summary>
public static class SyncExecutor
{
    /// <summary>Ab dieser Größe nacheinander statt parallel kopieren.</summary>
    public const long LargeFileThreshold = 64L * 1024 * 1024;

    /// <summary>Automatische Thread-Zahl: Netzwerk 4, drehende Platte 2, sonst (SSD/NVMe) 8.</summary>
    public static int AutoThreads(string fromRoot, string toRoot, Func<string, bool>? isRotational = null)
    {
        if (SyncPaths.IsNetwork(fromRoot) || SyncPaths.IsNetwork(toRoot)) return 4;
        if (isRotational != null && (isRotational(fromRoot) || isRotational(toRoot))) return 2;
        return 8;
    }

    public static Task<SyncResult> ExecuteAsync(SyncPlan plan, SyncSettings settings, SyncRunContext? context = null, CancellationToken ct = default) =>
        Task.Run(() => new Exec(plan, settings, context ?? new SyncRunContext(), ct).Run(), CancellationToken.None);

    private enum Status : byte { Pending, Done, Failed, Skipped }

    private enum TargetState { Same, Missing, Changed }

    private sealed class Exec
    {
        private readonly SyncPlan _plan;
        private readonly SyncSettings _s;
        private readonly SyncRunContext _c;
        private readonly IRunLog? _log;
        private readonly SyncResult _r = new();
        private readonly Status[] _status;
        private readonly CancellationToken _userCt;
        private readonly CancellationTokenSource _cts;
        private readonly CancellationToken _ct;
        private readonly DateTime _stamp;
        private readonly string[] _versionRoots = new string[2];
        private readonly bool[] _versionRootReady = new bool[2];
        private readonly bool[] _fallbackLogged = new bool[2];
        private readonly object _lock = new();
        private readonly Dictionary<string, ISourceSnapshot?> _snapshots = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte> _dirs = new(StringComparer.OrdinalIgnoreCase);
        private readonly RateLimiter? _limiter;
        private readonly IRecycler _recycler;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _bytesDone, _bytesTotal, _itemsDone, _itemsTotal, _lastReport, _speedBytes, _speedTime;
        private double _speed;
        private volatile string? _fatal;
        private bool _versioningUsed;

        public Exec(SyncPlan plan, SyncSettings settings, SyncRunContext context, CancellationToken ct)
        {
            _plan = plan;
            _s = settings;
            _c = context;
            _log = context.Log;
            _userCt = ct;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _ct = _cts.Token;
            _status = new Status[plan.Actions.Count];
            _stamp = context.StampLocal ?? DateTime.Now;
            _limiter = settings.BandwidthLimit > 0 ? new RateLimiter(settings.BandwidthLimit) : null;
            _recycler = context.Recycler ?? new ShellRecycler();
            bool twoWay = plan.Mode == SyncMode.TwoWay;
            _versionRoots[0] = SyncVersions.RootFor(plan.Source.Root, settings.VersionFolder, plan.PairIndex, context.PairCount, twoWay, leftSide: true);
            _versionRoots[1] = SyncVersions.RootFor(plan.Target.Root, settings.VersionFolder, plan.PairIndex, context.PairCount, twoWay, leftSide: false);
        }

        public SyncResult Run()
        {
            try
            {
                if (_plan.HasError)
                {
                    _r.Outcome = RunOutcome.Failed;
                    _r.Message = _plan.Error ?? L.T("Plan enthält Fehler.", "Plan contains errors.");
                    return _r;
                }
                foreach (var a in _plan.Actions)
                {
                    _itemsTotal++;
                    if (a.Kind is SyncActionKind.Copy or SyncActionKind.Update or SyncActionKind.KeepBoth) _bytesTotal += a.Bytes;
                }
                Report(RunPhase.Prepare, null, force: true);
                CheckFreeSpace();
                CleanStaleTemps();

                var acts = _plan.Actions;
                var idx = Enumerable.Range(0, acts.Count);
                Sequential(idx.Where(i => acts[i].Kind == SyncActionKind.RenameCase).OrderBy(i => acts[i].IsDirectory ? 0 : 1).ThenBy(i => acts[i].Depth), Rename);
                Deletes(idx.Where(i => acts[i].Kind == SyncActionKind.Delete).ToList());
                Sequential(idx.Where(i => acts[i].Kind == SyncActionKind.CreateDir).OrderBy(i => acts[i].Depth), CreateDir);
                Sequential(idx.Where(i => acts[i].Kind == SyncActionKind.Move), Move);
                Sequential(idx.Where(i => acts[i].Kind == SyncActionKind.DeleteDir).OrderByDescending(i => acts[i].Depth), DeleteDir);
                Copies(idx.Where(i => acts[i].Kind is SyncActionKind.Copy or SyncActionKind.Update or SyncActionKind.KeepBoth).ToList());

                if (_versioningUsed || _s.Deletion == DeletionHandling.Versioning) CleanupVersions();
            }
            catch (OperationCanceledException)
            {
                // Abbruch durch den Benutzer: unten auswerten
            }
            catch (FatalException)
            {
                // Ziel voll: Meldung steht schon in _fatal
            }
            catch (Exception ex)
            {
                _fatal ??= ex.Message;
                _log.Error(L.T($"Abgleich abgebrochen: {ex.Message}", $"Sync aborted: {ex.Message}"));
            }
            finally
            {
                foreach (var snap in _snapshots.Values)
                {
                    try { snap?.Dispose(); } catch { }
                }
                SaveState();
                Finish();
            }
            return _r;
        }

        private void Finish()
        {
            _r.Duration = _clock.Elapsed;
            if (_r.Outcome == RunOutcome.Failed) return;
            if (_fatal != null)
            {
                _r.Outcome = RunOutcome.Failed;
                _r.Message = _fatal;
            }
            else if (_userCt.IsCancellationRequested)
            {
                _r.Outcome = RunOutcome.Cancelled;
                _r.Message = L.T("Abgebrochen.", "Cancelled.");
            }
            else if (_r.FailedN > 0 || _r.SkippedN > 0 || _r.ErrorCount > 0 || _plan.Totals.Skipped > 0 || _plan.Source.UnreadableCount > 0 || _plan.Target.UnreadableCount > 0)
            {
                _r.Outcome = RunOutcome.Warning;
            }
            else
            {
                _r.Outcome = _plan.Actions.Count == 0 ? RunOutcome.Skipped : RunOutcome.Success;
            }
            Report(RunPhase.Done, null, force: true);
        }

        // ------------------------------------------------------------ Hilfen

        private ScanTree Tree(int side) => side == 0 ? _plan.Source : _plan.Target;

        private static int ToSide(in SyncAction a) => a.Direction == SyncDirection.LeftToRight ? 1 : 0;

        private static int FromSide(in SyncAction a) => a.Direction == SyncDirection.LeftToRight ? 0 : 1;

        private void Checkpoint()
        {
            _ct.ThrowIfCancellationRequested();
            _c.Pause?.Wait(_ct);
        }

        private void Sequential(IEnumerable<int> indices, Action<int> work)
        {
            foreach (int i in indices)
            {
                Checkpoint();
                Guarded(i, work);
            }
        }

        private void Guarded(int i, Action<int> work)
        {
            try
            {
                work(i);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Fail(i, ex);
            }
            finally
            {
                Interlocked.Increment(ref _itemsDone);
                Report(RunPhase.Copy, null);
            }
        }

        private void Fail(int i, Exception ex)
        {
            if (_status[i] == Status.Pending) _status[i] = Status.Failed;
            string path = SafePath(i);
            if (ex is FatalException) throw ex;
            Interlocked.Increment(ref _r.FailedN);
            string msg = ex.Message;
            _r.AddError(path, msg);
            _log.Error(L.T($"Fehler bei {path}: {msg}", $"Error with {path}: {msg}"));
        }

        private string SafePath(int i)
        {
            try { return _plan.PathOf(_plan.Actions[i]); }
            catch { return "?"; }
        }

        private void Skip(int i, string path, string reason)
        {
            _status[i] = Status.Skipped;
            Interlocked.Increment(ref _r.SkippedN);
            _log.Warn(L.T($"Übersprungen ({reason}): {path}", $"Skipped ({reason}): {path}"));
        }

        private static string ChangedReason() => L.T("seit dem Vergleich geändert", "changed since comparison");

        private void Ok(int i) => _status[i] = Status.Done;

        /// <summary>Win32-Fehler als Ausnahme; „Laufwerk voll“ stoppt den ganzen Lauf.</summary>
        private Exception Win32(int code, string what)
        {
            if (code is SyncNative.ERROR_DISK_FULL or SyncNative.ERROR_HANDLE_DISK_FULL)
            {
                _r.DiskFull = true;
                _fatal = L.T("Das Ziel-Laufwerk ist voll. Der Abgleich wurde sauber angehalten – bitte Platz schaffen und erneut starten.",
                             "The target drive is full. The sync was stopped cleanly – please free up space and start again.");
                _log.Error(_fatal);
                _cts.Cancel();
                return new FatalException(_fatal);
            }
            return new IOException($"{what}: {new Win32Exception(code).Message} ({code})");
        }

        private sealed class FatalException(string message) : Exception(message);

        private static TargetState CheckTarget(string fullPath, in ScanEntry expected, out SyncNative.FileAttributeData data)
        {
            if (!SyncNative.TryStat(SyncPaths.Long(fullPath), out data, out _)) return TargetState.Missing;
            if ((data.Attributes & (uint)FileAttributes.Directory) != 0) return TargetState.Changed;
            if (data.Size != expected.Size || SyncNative.TicksFromFileTime(data.LastWrite) != expected.WriteTicks) return TargetState.Changed;
            return TargetState.Same;
        }

        private void EnsureDir(string fullDir)
        {
            if (_dirs.ContainsKey(fullDir)) return;
            Own(fullDir);
            // mit \\?\: Namen mit Punkt oder Leerzeichen am Ende würden sonst still gekürzt
            Directory.CreateDirectory(SyncPaths.Long(fullDir));
            _dirs.TryAdd(fullDir, 0);
        }

        /// <summary>Eigene Änderung melden (vor dem Schreiben).</summary>
        private void Own(string full) => _c.OwnWrite?.Invoke(SyncPaths.Plain(full));

        private static string ParentOf(string full)
        {
            int i = full.LastIndexOf('\\');
            return i <= 0 ? full : full[..i];
        }

        private void UpdateRecord(in SyncAction a, long size, long leftTicks, long rightTicks)
        {
            var recs = _plan.StateRecords;
            if (recs == null || a.StateRecord < 0) return;
            ref var r = ref recs[a.StateRecord];
            r.NewSize = size;
            r.NewLeft = leftTicks;
            r.NewRight = rightTicks;
        }

        private void Report(string phase, string? current, bool force = false)
        {
            var p = _c.Progress;
            if (p == null) return;
            long now = _clock.ElapsedMilliseconds;
            long last = Interlocked.Read(ref _lastReport);
            if (!force && (now - last < 150 || Interlocked.CompareExchange(ref _lastReport, now, last) != last)) return;
            long done = Interlocked.Read(ref _bytesDone);
            lock (_lock)
            {
                long dt = now - _speedTime;
                if (dt >= 500)
                {
                    double inst = (done - _speedBytes) * 1000.0 / dt;
                    _speed = _speed <= 0 ? inst : _speed * 0.6 + inst * 0.4;
                    _speedBytes = done;
                    _speedTime = now;
                }
            }
            p.Report(new RunProgress(phase, done, _bytesTotal, Interlocked.Read(ref _itemsDone), _itemsTotal, current, _speed));
        }

        private void AddBytes(long delta)
        {
            Interlocked.Add(ref _bytesDone, delta);
            Report(RunPhase.Copy, null);
        }

        // ------------------------------------------------------------ Vorbereitung

        private void CheckFreeSpace()
        {
            long toRight = 0, toLeft = 0;
            foreach (var a in _plan.Actions)
            {
                if (a.Kind is not (SyncActionKind.Copy or SyncActionKind.Update)) continue;
                if (a.Direction == SyncDirection.LeftToRight) toRight += a.Bytes;
                else toLeft += a.Bytes;
            }
            Check(_plan.Target.Root, toRight);
            Check(_plan.Source.Root, toLeft);

            void Check(string root, long need)
            {
                if (need <= 0) return;
                string? vol = Path.GetPathRoot(SyncPaths.Plain(root));
                if (string.IsNullOrEmpty(vol)) return;
                if (SyncNative.GetDiskFreeSpaceEx(vol, out ulong free, out _, out _) && (ulong)need > free)
                    _log.Warn(L.T($"Auf {vol} sind nur {Fmt.Bytes((long)free)} frei, zu kopieren sind {Fmt.Bytes(need)}.",
                                  $"Only {Fmt.Bytes((long)free)} free on {vol}, {Fmt.Bytes(need)} to copy."));
            }
        }

        private void CleanStaleTemps()
        {
            foreach (var t in _plan.StaleTemps)
                if (SyncVersions.DeleteFile(t)) _log.Info(L.T($"Rest einer abgebrochenen Kopie entfernt: {t}", $"Removed leftover of an interrupted copy: {t}"));
        }

        // ------------------------------------------------------------ Schreibweise

        private void Rename(int i)
        {
            var a = _plan.Actions[i];
            var to = Tree(ToSide(a));
            string oldFull = to.FullPath(a.To);
            string newFull = SyncPaths.Combine(ParentOf(oldFull), Tree(FromSide(a))[a.From].Name);
            Own(oldFull);
            Own(newFull);
            if (!SyncNative.MoveFileEx(SyncPaths.Long(oldFull), SyncPaths.Long(newFull), 0))
                throw Win32(SyncPaths.LastError(), L.T("Umbenennen", "Rename"));
            Interlocked.Increment(ref _r.RenamedN);
            Ok(i);
            _log.Info(L.T($"Schreibweise angeglichen: {SyncPaths.NameOf(oldFull)} → {SyncPaths.NameOf(newFull)}", $"Letter case adjusted: {SyncPaths.NameOf(oldFull)} → {SyncPaths.NameOf(newFull)}"));
        }

        // ------------------------------------------------------------ Löschen

        private DeletionHandling Handling(int side, string fullPath)
        {
            var h = _s.Deletion;
            if (h == DeletionHandling.RecycleBin && !_recycler.CanRecycle(fullPath))
            {
                lock (_lock)
                {
                    if (!_fallbackLogged[side])
                    {
                        _fallbackLogged[side] = true;
                        _log.Info(L.T($"Kein Papierkorb für {Tree(side).Root} (Netzwerk, Wechseldatenträger oder langer Pfad) – gelöschte Dateien kommen in den Versionsordner {_versionRoots[side]}.",
                                      $"No recycle bin for {Tree(side).Root} (network, removable drive or long path) – deleted files go to the version folder {_versionRoots[side]}."));
                    }
                }
                return DeletionHandling.Versioning;
            }
            return h;
        }

        private void Deletes(List<int> list)
        {
            if (list.Count == 0) return;
            var recycle = new List<(int Index, string Full)>();
            foreach (int i in list)
            {
                Checkpoint();
                var a = _plan.Actions[i];
                int side = ToSide(a);
                var tree = Tree(side);
                string full = tree.FullPath(a.To);
                var st = CheckTarget(full, tree[a.To], out _);
                if (st == TargetState.Missing)
                {
                    Ok(i); // schon weg: Ziel erreicht
                    Interlocked.Increment(ref _itemsDone);
                    continue;
                }
                if (st == TargetState.Changed)
                {
                    Skip(i, tree.RelativePath(a.To), ChangedReason());
                    Interlocked.Increment(ref _itemsDone);
                    continue;
                }
                Own(full);
                if (Handling(side, full) == DeletionHandling.RecycleBin)
                {
                    recycle.Add((i, full));
                    continue;
                }
                Guarded(i, k => DeleteOne(k, full, Handling(side, full)));
            }

            for (int start = 0; start < recycle.Count; start += 200)
            {
                Checkpoint();
                var chunk = recycle.GetRange(start, Math.Min(200, recycle.Count - start));
                bool[] done;
                try { done = _recycler.Recycle(chunk.Select(c => c.Full).ToList()); }
                catch (Exception ex)
                {
                    _log.Warn(L.T($"Papierkorb nicht nutzbar ({ex.Message}) – Versionsordner wird verwendet.", $"Recycle bin not usable ({ex.Message}) – using the version folder."));
                    done = new bool[chunk.Count];
                }
                for (int k = 0; k < chunk.Count; k++)
                {
                    var (i, full) = chunk[k];
                    if (done[k])
                    {
                        Ok(i);
                        Interlocked.Increment(ref _r.DeletedN);
                        Interlocked.Increment(ref _itemsDone);
                        _log.Info(L.T($"In den Papierkorb: {SyncPaths.Plain(full)}", $"Moved to recycle bin: {SyncPaths.Plain(full)}"));
                        continue;
                    }
                    if (!SyncNative.TryStat(SyncPaths.Long(full), out _, out _))
                    {
                        // weg, aber nicht als „im Papierkorb“ bestätigt: melden statt still als Erfolg werten
                        _status[i] = Status.Done;
                        Interlocked.Increment(ref _r.DeletedN);
                        Interlocked.Increment(ref _itemsDone);
                        _log.Warn(L.T($"Datei ist weg, der Papierkorb hat sie aber nicht bestätigt: {SyncPaths.Plain(full)}", $"File is gone but the recycle bin did not confirm it: {SyncPaths.Plain(full)}"));
                        continue;
                    }
                    int side = ToSide(_plan.Actions[i]);
                    lock (_lock)
                    {
                        if (!_fallbackLogged[side])
                        {
                            _fallbackLogged[side] = true;
                            _log.Info(L.T("Nicht alles ließ sich in den Papierkorb legen (Papierkorb aus oder Datei zu groß) – diese Dateien kommen in den Versionsordner.",
                                          "Not everything could be moved to the recycle bin (disabled or file too large) – these files go to the version folder."));
                        }
                    }
                    Guarded(i, x => DeleteOne(x, full, DeletionHandling.Versioning));
                }
            }
        }

        private void DeleteOne(int i, string full, DeletionHandling handling)
        {
            var a = _plan.Actions[i];
            int side = ToSide(a);
            string rel = Tree(side).RelativePath(a.To);
            RemoveFile(side, full, rel, handling);
            Ok(i);
            Interlocked.Increment(ref _r.DeletedN);
            _log.Info(handling == DeletionHandling.Permanent
                ? L.T($"Gelöscht: {full}", $"Deleted: {full}")
                : L.T($"Gelöscht (in den Versionen): {full}", $"Deleted (kept in versions): {full}"));
        }

        /// <summary>Datei nach Löschregel entfernen (Papierkorb hier nicht – das macht <see cref="Deletes"/> gebündelt).</summary>
        private void RemoveFile(int side, string full, string rel, DeletionHandling handling)
        {
            if (handling == DeletionHandling.Permanent)
            {
                if (!SyncVersions.DeleteFile(full)) throw Win32(SyncPaths.LastError(), L.T("Löschen", "Delete"));
                return;
            }
            if (handling == DeletionHandling.RecycleBin && _recycler.CanRecycle(full))
            {
                bool[] r;
                try { r = _recycler.Recycle([full]); } catch { r = [false]; }
                if (r[0]) return;
                if (!SyncNative.TryStat(SyncPaths.Long(full), out _, out _)) return;
            }
            MoveToVersions(side, full, rel);
        }

        private string VersionRoot(int side)
        {
            lock (_lock)
            {
                string root = _versionRoots[side];
                if (!_versionRootReady[side])
                {
                    bool existed = Directory.Exists(SyncPaths.Long(root));
                    Directory.CreateDirectory(SyncPaths.Long(root));
                    // eigener Ordner (nicht vom Benutzer vorgegeben und schon vorhanden): markieren, damit das Aufräumen ihn kennt
                    if (!existed && !string.IsNullOrWhiteSpace(_s.VersionFolder)) SyncVersions.WriteMarker(root, _c.JobId);
                    if (string.IsNullOrWhiteSpace(_s.VersionFolder))
                    {
                        string lp = SyncPaths.Long(root);
                        if (SyncNative.TryStat(lp, out var d, out _) && (d.Attributes & (uint)FileAttributes.Hidden) == 0)
                            SyncNative.SetFileAttributes(lp, d.Attributes | (uint)FileAttributes.Hidden);
                    }
                    _versionRootReady[side] = true;
                    _versioningUsed = true;
                }
                return root;
            }
        }

        private string MoveToVersions(int side, string full, string rel)
        {
            string root = VersionRoot(side);
            string vp;
            lock (_lock) vp = SyncVersions.UniqueVersionPath(root, rel, _stamp); // Sperre: zwei Threads dürfen nicht denselben Namen wählen
            EnsureDir(ParentOf(vp));
            string from = SyncPaths.Long(full), to = SyncPaths.Long(vp);
            if (SyncNative.MoveFileEx(from, to, SyncNative.MOVEFILE_COPY_ALLOWED)) return vp;
            int err = SyncPaths.LastError();
            // schreibgeschützt über Laufwerksgrenzen: Kopie liegt evtl. schon dort, Original ließ sich nicht löschen
            if (SyncNative.TryStat(from, out var d, out _) && (d.Attributes & (uint)FileAttributes.ReadOnly) != 0)
            {
                SyncNative.SetFileAttributes(from, d.Attributes & ~(uint)FileAttributes.ReadOnly);
                if (SyncNative.MoveFileEx(from, to, SyncNative.MOVEFILE_COPY_ALLOWED | SyncNative.MOVEFILE_REPLACE_EXISTING)) return vp;
                err = SyncPaths.LastError();
                SyncNative.SetFileAttributes(from, d.Attributes);
            }
            throw Win32(err, L.T("In den Versionsordner verschieben", "Move to version folder"));
        }

        // ------------------------------------------------------------ Ordner

        private void CreateDir(int i)
        {
            var a = _plan.Actions[i];
            var from = Tree(FromSide(a));
            string full = SyncPaths.Combine(Tree(ToSide(a)).Root, from.RelativePath(a.From));
            string lp = SyncPaths.Long(full);
            if (SyncNative.TryStat(lp, out var d, out _) && (d.Attributes & (uint)FileAttributes.Directory) == 0)
                throw new IOException(L.T("Es gibt dort bereits eine Datei mit diesem Namen.", "A file with this name already exists there."));
            Own(full);
            Directory.CreateDirectory(lp); // \\?\: Punkt/Leerzeichen am Ende bleiben erhalten
            _dirs.TryAdd(full, 0);
            var attr = from[a.From].Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.NotContentIndexed);
            if (attr != 0 && a.From != 0 && SyncNative.TryStat(lp, out d, out _)) SyncNative.SetFileAttributes(lp, d.Attributes | (uint)attr);
            Interlocked.Increment(ref _r.DirsCreatedN);
            Ok(i);
        }

        private void DeleteDir(int i)
        {
            var a = _plan.Actions[i];
            var tree = Tree(ToSide(a));
            string full = tree.FullPath(a.To);
            string lp = SyncPaths.Long(full);
            if (!SyncNative.TryStat(lp, out var d, out _))
            {
                Ok(i);
                return;
            }
            Own(full);
            if ((d.Attributes & (uint)FileAttributes.ReadOnly) != 0) SyncNative.SetFileAttributes(lp, d.Attributes & ~(uint)FileAttributes.ReadOnly);
            // nie rekursiv: liegt noch etwas darin (ausgeschlossen, neu, gesperrt), bleibt der Ordner
            if (SyncNative.RemoveDirectory(lp))
            {
                Interlocked.Increment(ref _r.DirsDeletedN);
                Ok(i);
                _log.Info(L.T($"Ordner entfernt: {full}", $"Folder removed: {full}"));
                return;
            }
            int err = SyncPaths.LastError();
            if ((d.Attributes & (uint)FileAttributes.ReadOnly) != 0) SyncNative.SetFileAttributes(lp, d.Attributes);
            if (err == SyncNative.ERROR_DIR_NOT_EMPTY)
            {
                _status[i] = Status.Skipped;
                Interlocked.Increment(ref _r.KeptDirsN);
                _log.Info(L.T($"Ordner bleibt, weil noch Dateien darin liegen (z. B. ausgeschlossene): {full}", $"Folder kept because it still contains files (e.g. excluded ones): {full}"));
                return;
            }
            throw Win32(err, L.T("Ordner entfernen", "Remove folder"));
        }

        // ------------------------------------------------------------ Verschieben

        private void Move(int i)
        {
            var a = _plan.Actions[i];
            int side = ToSide(a);
            var to = Tree(side);
            var from = Tree(FromSide(a));
            string orphan = to.FullPath(a.To);
            string newRel = from.RelativePath(a.From);
            string newFull = SyncPaths.Combine(to.Root, newRel);
            string fromFull = from.FullPath(a.From);

            bool ok = CheckTarget(orphan, to[a.To], out _) == TargetState.Same;
            if (ok)
            {
                ok = (a.Flags & SyncActionFlags.VerifyContent) != 0
                    ? ContentComparer.SameContent(fromFull, orphan, _ct, _c.Pause)
                    : ContentComparer.LikelySameContent(fromFull, orphan, _ct);
            }
            if (ok)
            {
                EnsureDir(ParentOf(newFull));
                Own(orphan);
                Own(newFull);
                if (SyncNative.MoveFileEx(SyncPaths.Long(orphan), SyncPaths.Long(newFull), 0))
                {
                    Interlocked.Increment(ref _r.MovedN);
                    Ok(i);
                    long fw = from[a.From].WriteTicks, tw = to[a.To].WriteTicks;
                    UpdateRecord(a, from[a.From].Size, side == 1 ? fw : tw, side == 1 ? tw : fw);
                    _log.Info(L.T($"Verschoben: {to.RelativePath(a.To)} → {newRel}", $"Moved: {to.RelativePath(a.To)} → {newRel}"));
                    return;
                }
            }

            // Ersatz: neu kopieren und die alte Datei nach Löschregel entfernen
            _log.Info(L.T($"Verschieben nicht möglich, wird kopiert: {newRel}", $"Move not possible, copying instead: {newRel}"));
            var res = Transfer(fromFull, from.Root, newFull, null, side, newRel);
            if (res == null)
            {
                Skip(i, newRel, L.T("Ziel inzwischen vorhanden", "target appeared meanwhile"));
                return;
            }
            Interlocked.Increment(ref _r.CopiedN);
            if (CheckTarget(orphan, to[a.To], out _) == TargetState.Same)
            {
                RemoveFile(side, orphan, to.RelativePath(a.To), Handling(side, orphan));
                Interlocked.Increment(ref _r.DeletedN);
            }
            var (srcW, dstW, size) = res.Value;
            UpdateRecord(a, size, side == 1 ? srcW : dstW, side == 1 ? dstW : srcW);
            Ok(i);
        }

        // ------------------------------------------------------------ Kopieren

        private void Copies(List<int> list)
        {
            if (list.Count == 0) return;
            var small = new List<int>();
            var large = new List<int>();
            foreach (int i in list) (_plan.Actions[i].Bytes >= LargeFileThreshold ? large : small).Add(i);

            int threads = _s.Threads > 0 ? _s.Threads : AutoThreads(_plan.Source.Root, _plan.Target.Root, _c.IsRotational);
            threads = Math.Clamp(threads, 1, 64);
            int next = -1;
            var tasks = new List<Task>();
            for (int w = 0; w < Math.Min(threads, Math.Max(1, small.Count)); w++)
            {
                tasks.Add(Task.Factory.StartNew(() =>
                {
                    while (true)
                    {
                        int k = Interlocked.Increment(ref next);
                        if (k >= small.Count) break;
                        Checkpoint();
                        Guarded(small[k], CopyAction);
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            }
            if (large.Count > 0)
            {
                // große Dateien nacheinander (eine Spur neben den kleinen), damit sich die Zugriffe nicht gegenseitig ausbremsen
                tasks.Add(Task.Factory.StartNew(() =>
                {
                    foreach (int i in large)
                    {
                        Checkpoint();
                        Guarded(i, CopyAction);
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            }
            try
            {
                Task.WaitAll(tasks.ToArray());
            }
            catch (AggregateException ae)
            {
                var other = ae.Flatten().InnerExceptions.FirstOrDefault(e => e is not OperationCanceledException and not FatalException);
                if (other != null) throw other;
                throw new OperationCanceledException();
            }
        }

        private void CopyAction(int i)
        {
            var a = _plan.Actions[i];
            if (a.Kind == SyncActionKind.KeepBoth)
            {
                KeepBoth(i);
                return;
            }
            int side = ToSide(a);
            var from = Tree(FromSide(a));
            var to = Tree(side);
            string fromFull = from.FullPath(a.From);
            string rel;
            string toFull;
            ScanEntry? expected = null;
            if (a.Kind == SyncActionKind.Update)
            {
                rel = to.RelativePath(a.To);
                toFull = to.FullPath(a.To);
                expected = to[a.To];
                if ((a.Flags & SyncActionFlags.UseSourceName) != 0)
                {
                    // Schreibweise wurde vorher angeglichen: mit dem neuen Namen ersetzen, sonst machte das Ersetzen sie rückgängig
                    string name = from[a.From].Name;
                    rel = SyncPaths.Combine(SyncPaths.ParentOf(rel), name).TrimStart('\\');
                    toFull = SyncPaths.Combine(ParentOf(toFull), name);
                }
            }
            else
            {
                rel = from.RelativePath(a.From);
                toFull = SyncPaths.Combine(to.Root, rel);
            }
            Report(RunPhase.Copy, rel, force: false);
            var res = Transfer(fromFull, from.Root, toFull, expected, side, rel, (a.Flags & SyncActionFlags.KeepVersion) != 0);
            if (res == null)
            {
                Skip(i, rel, a.Kind == SyncActionKind.Update ? ChangedReason() : L.T("Ziel inzwischen vorhanden", "target appeared meanwhile"));
                return;
            }
            var (srcW, dstW, size) = res.Value;
            UpdateRecord(a, size, side == 1 ? srcW : dstW, side == 1 ? dstW : srcW);
            if (a.Kind == SyncActionKind.Update)
            {
                Interlocked.Increment(ref _r.UpdatedN);
                if ((a.Flags & SyncActionFlags.Conflict) != 0) Interlocked.Increment(ref _r.ConflictsN);
                _log.Info(L.T($"Aktualisiert: {toFull}", $"Updated: {toFull}"));
            }
            else
            {
                Interlocked.Increment(ref _r.CopiedN);
            }
            Ok(i);
        }

        private void KeepBoth(int i)
        {
            var a = _plan.Actions[i];
            var left = _plan.Source;
            var right = _plan.Target;
            string lFull = left.FullPath(a.From);
            string rFull = right.FullPath(a.To);
            string rel = right.RelativePath(a.To);
            if (CheckTarget(rFull, right[a.To], out _) != TargetState.Same)
            {
                Skip(i, rel, ChangedReason());
                return;
            }
            string conflictName = ConflictName(SyncPaths.NameOf(rFull), left, right, SyncPaths.ParentOf(rel));
            string rConf = SyncPaths.Combine(ParentOf(rFull), conflictName);
            Own(rFull);
            Own(rConf);
            if (!SyncNative.MoveFileEx(SyncPaths.Long(rFull), SyncPaths.Long(rConf), 0))
                throw Win32(SyncPaths.LastError(), L.T("Konflikt-Fassung umbenennen", "Rename conflict version"));
            string confRel = SyncPaths.Combine(SyncPaths.ParentOf(rel), conflictName).TrimStart('\\');
            _log.Warn(L.T($"Konflikt (beide geändert): {rel} – rechte Fassung heißt jetzt „{conflictName}“", $"Conflict (both changed): {rel} – right version is now named “{conflictName}”"));
            Interlocked.Increment(ref _r.ConflictsN);
            // rechte Fassung nach links, linke Fassung nach rechts (unter dem ursprünglichen Namen)
            if (Transfer(rConf, right.Root, SyncPaths.Combine(left.Root, confRel), null, 0, confRel) != null) Interlocked.Increment(ref _r.CopiedN);
            else _log.Warn(L.T($"Konflikt-Fassung nicht nach links kopiert (Name dort inzwischen belegt), folgt beim nächsten Abgleich: {confRel}",
                               $"Conflict version not copied to the left (name taken there meanwhile), follows with the next sync: {confRel}"));
            // Schreibweise wurde vorher an links angeglichen: unter dem linken Namen ablegen
            if ((a.Flags & SyncActionFlags.UseSourceName) != 0) rFull = SyncPaths.Combine(ParentOf(rFull), left[a.From].Name);
            var res = Transfer(lFull, left.Root, rFull, null, 1, rel)
                      ?? throw new IOException(L.T("Ziel inzwischen vorhanden", "Target appeared meanwhile"));
            Interlocked.Increment(ref _r.CopiedN);
            UpdateRecord(a, res.Size, res.SourceWrite, res.TargetWrite);
            Ok(i);
        }

        private string ConflictName(string name, ScanTree left, ScanTree right, string relDir)
        {
            string machine = _c.MachineName ?? Environment.MachineName;
            string ext = Path.GetExtension(name);
            string b = Path.GetFileNameWithoutExtension(name);
            if (b.Length == 0) { b = name; ext = ""; }
            string stamp = _stamp.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture);
            string word = L.T("Konflikt", "conflict");
            for (int n = 1; ; n++)
            {
                string cand = n == 1 ? $"{b} ({word} {machine} {stamp}){ext}" : $"{b} ({word} {machine} {stamp} {n}){ext}";
                string rel = relDir.Length == 0 ? cand : relDir + "\\" + cand;
                if (!SyncNative.TryStat(SyncPaths.Long(SyncPaths.Combine(left.Root, rel)), out _, out _) &&
                    !SyncNative.TryStat(SyncPaths.Long(SyncPaths.Combine(right.Root, rel)), out _, out _)) return cand;
            }
        }

        /// <summary>
        /// Eine Datei übertragen: Quelle prüfen, unter Zwischennamen kopieren, Zeiten/Attribute (und ggf. Rechte) setzen,
        /// optional prüfen, dann atomar an den Platz. expected = bisherige Zieldatei (Ersetzen) oder null (neu).
        /// null als Ergebnis: Ziel hat sich geändert bzw. ist inzwischen vorhanden (übersprungen).
        /// keepVersion: die ersetzte Fassung kommt in jedem Fall in den Versionsordner.
        /// </summary>
        private (long SourceWrite, long TargetWrite, long Size)? Transfer(string fromFull, string fromRoot, string toFull, ScanEntry? expected, int toSide, string toRel,
            bool keepVersion = false)
        {
            string srcLong = SyncPaths.Long(fromFull);
            if (!SyncNative.TryStat(srcLong, out var sd, out int err))
            {
                throw err is SyncNative.ERROR_FILE_NOT_FOUND or SyncNative.ERROR_PATH_NOT_FOUND
                    ? new IOException(L.T("Quelle nicht mehr vorhanden", "Source no longer exists"))
                    : Win32(err, L.T("Quelle lesen", "Read source"));
            }
            if ((sd.Attributes & (uint)FileAttributes.Directory) != 0) throw new IOException(L.T("Quelle ist jetzt ein Ordner", "Source is now a folder"));

            string toLong = SyncPaths.Long(toFull);
            bool exists = SyncNative.TryStat(toLong, out var td, out _);
            if (expected == null)
            {
                if (exists) return null;
            }
            else if (exists)
            {
                if ((td.Attributes & (uint)FileAttributes.Directory) != 0 || td.Size != expected.Value.Size || SyncNative.TicksFromFileTime(td.LastWrite) != expected.Value.WriteTicks)
                    return null;
            }

            string dir = ParentOf(toFull);
            EnsureDir(dir);
            Own(toFull);
            string tmpLong = SyncPaths.Long(SyncPaths.Combine(dir, SyncPaths.TempNameFor(SyncPaths.NameOf(toFull))));
            string readPath = srcLong;
            err = CopyToTemp(readPath, tmpLong, sd, out bool creationSet);
            if (err is SyncNative.ERROR_SHARING_VIOLATION or SyncNative.ERROR_LOCK_VIOLATION && _s.UseShadowCopy && _c.Snapshots != null)
            {
                string? mapped = GetSnapshot(fromRoot)?.Map(SyncPaths.Plain(fromFull));
                if (mapped != null && SyncNative.TryStat(SyncPaths.Long(mapped), out var md, out _))
                {
                    _log.Info(L.T($"Datei gesperrt, wird aus der Schattenkopie gelesen: {fromFull}", $"File locked, reading from the shadow copy: {fromFull}"));
                    readPath = SyncPaths.Long(mapped);
                    sd = md;
                    err = CopyToTemp(readPath, tmpLong, sd, out creationSet);
                }
            }
            if (err != 0)
            {
                SyncVersions.DeleteFile(tmpLong);
                if (_ct.IsCancellationRequested) throw new OperationCanceledException(_ct);
                throw Win32(err, L.T("Kopieren", "Copy"));
            }

            try
            {
                if (_s.CopyPermissions)
                {
                    int perr = FileCopier.CopyPermissions(readPath, tmpLong);
                    if (perr != 0) _log.Warn(L.T($"Berechtigungen nicht übernommen ({new Win32Exception(perr).Message}): {toFull}", $"Permissions not copied ({new Win32Exception(perr).Message}): {toFull}"));
                }
                if (_s.VerifyCopies && !ContentComparer.SameContent(readPath, tmpLong, _ct, _c.Pause))
                    throw new IOException(L.T("Prüfung nach dem Kopieren fehlgeschlagen (Inhalt verschieden)", "Verification after copy failed (content differs)"));
                if (!creationSet)
                {
                    int serr = FileCopier.SetTimesAndAttributes(tmpLong, SyncNative.TicksFromFileTime(sd.Creation), SyncNative.TicksFromFileTime(sd.LastWrite), (FileAttributes)sd.Attributes);
                    if (serr != 0) throw Win32(serr, L.T("Zeiten setzen", "Set times"));
                }
                _ct.ThrowIfCancellationRequested();
                Own(toFull); // nochmals direkt vor dem Einsetzen (große Dateien brauchen lange)
                if (exists)
                {
                    // Erneut prüfen: während einer langen Kopie kann jemand das Ziel gespeichert haben – das darf nicht
                    // überschrieben werden (und der Stand bekäme sonst die neue Zielzeit, der nächste Lauf sähe keinen Konflikt)
                    if (!SyncNative.TryStat(toLong, out var cur, out _))
                    {
                        exists = false; // inzwischen entfernt: wie ein fehlendes Ziel einsetzen (ohne Ersetzen)
                    }
                    else if ((cur.Attributes & (uint)FileAttributes.Directory) != 0 || cur.Size != expected!.Value.Size
                             || SyncNative.TicksFromFileTime(cur.LastWrite) != expected.Value.WriteTicks)
                    {
                        SyncVersions.DeleteFile(tmpLong);
                        return null;
                    }
                    else
                    {
                        td = cur;
                    }
                }
                if (!exists)
                {
                    // ohne REPLACE_EXISTING: taucht das Ziel inzwischen auf, wird es nicht überschrieben.
                    // Kein WRITE_THROUGH: Umbenennen im selben Ordner, das kostete je Datei ~20 % ohne Gewinn.
                    if (!SyncNative.MoveFileEx(tmpLong, toLong, 0))
                    {
                        int merr = SyncPaths.LastError();
                        if (merr is SyncNative.ERROR_ALREADY_EXISTS or SyncNative.ERROR_FILE_EXISTS)
                        {
                            SyncVersions.DeleteFile(tmpLong);
                            return null;
                        }
                        throw Win32(merr, L.T("An den Platz bringen", "Move into place"));
                    }
                }
                else
                {
                    Replace(tmpLong, toFull, toRel, toSide, td, keepVersion);
                }
            }
            catch
            {
                SyncVersions.DeleteFile(tmpLong);
                throw;
            }

            Interlocked.Add(ref _r.BytesN, sd.Size);
            long srcW = SyncNative.TicksFromFileTime(sd.LastWrite);
            // Zielzeit nur für den Stand nötig (FAT rundet auf 2 s); bei Einweg-Abgleich ein Dateizugriff weniger
            long dstW = _plan.Mode == SyncMode.TwoWay && SyncNative.TryStat(toLong, out var nd, out _) ? SyncNative.TicksFromFileTime(nd.LastWrite) : srcW;
            return (srcW, dstW, sd.Size);
        }

        private int CopyToTemp(string srcLong, string tmpLong, in SyncNative.FileAttributeData sd, out bool creationSet)
        {
            long size = sd.Size, create = SyncNative.TicksFromFileTime(sd.Creation);
            var ctx = new FileCopier.Context { Ct = _ct, Pause = _c.Pause, Limiter = _limiter, OnBytes = AddBytes, CreateTicks = create };
            int err = FileCopier.Copy(srcLong, tmpLong, size, ctx);
            if (err is SyncNative.ERROR_FILE_EXISTS or SyncNative.ERROR_ALREADY_EXISTS)
            {
                // Rest eines abgebrochenen Laufs unter demselben Zwischennamen
                SyncVersions.DeleteFile(tmpLong);
                Interlocked.Add(ref _bytesDone, -ctx.Reported);
                ctx = new FileCopier.Context { Ct = _ct, Pause = _c.Pause, Limiter = _limiter, OnBytes = AddBytes, CreateTicks = create };
                err = FileCopier.Copy(srcLong, tmpLong, size, ctx);
            }
            if (err != 0)
            {
                Interlocked.Add(ref _bytesDone, -ctx.Reported); // Fortschritt der fehlgeschlagenen Kopie zurücknehmen
                if (ctx.CallbackError != null) _log.Warn(ctx.CallbackError.Message);
            }
            creationSet = ctx.CreationSet;
            return err;
        }

        /// <summary>Vorhandene Zieldatei durch die fertige Zwischendatei ersetzen; die alte Fassung nach Löschregel.</summary>
        private void Replace(string tmpLong, string toFull, string toRel, int side, in SyncNative.FileAttributeData old, bool keepVersion = false)
        {
            string toLong = SyncPaths.Long(toFull);
            bool ro = (old.Attributes & (uint)FileAttributes.ReadOnly) != 0;
            if (ro) SyncNative.SetFileAttributes(toLong, old.Attributes & ~(uint)FileAttributes.ReadOnly);
            try
            {
                var handling = keepVersion ? DeletionHandling.Versioning : Handling(side, toFull);
                if (handling == DeletionHandling.RecycleBin)
                {
                    // Erst einen festen Link der alten Fassung unter einem Zwischennamen: scheitert das Einsetzen, nachdem die alte
                    // Fassung im Papierkorb liegt, kommt sie darüber zurück – das Ziel fehlt nie. Ohne feste Links (FAT) wie beim
                    // Versionsordner (dort wird bei Fehler zurückverschoben).
                    string asideLong = SyncPaths.Long(SyncPaths.Combine(ParentOf(toFull), SyncPaths.TempNameFor(SyncPaths.NameOf(toFull) + ".alt")));
                    SyncNative.DeleteFile(asideLong); // Rest eines abgebrochenen Laufs
                    if (SyncNative.CreateHardLink(asideLong, toLong, 0))
                    {
                        bool[] r;
                        try { r = _recycler.Recycle([toFull]); } catch { r = [false]; }
                        if (r[0] || !SyncNative.TryStat(toLong, out _, out _))
                        {
                            if (!SyncNative.MoveFileEx(tmpLong, toLong, 0))
                            {
                                int e = SyncPaths.LastError();
                                SyncNative.MoveFileEx(asideLong, toLong, 0); // alte Fassung zurück (liegt zusätzlich im Papierkorb)
                                throw Win32(e, L.T("Ersetzen", "Replace"));
                            }
                            SyncNative.DeleteFile(asideLong);
                            ro = false;
                            return;
                        }
                        SyncNative.DeleteFile(asideLong);
                    }
                    handling = DeletionHandling.Versioning;
                }
                if (handling == DeletionHandling.Permanent)
                {
                    if (!SyncNative.MoveFileEx(tmpLong, toLong, SyncNative.MOVEFILE_REPLACE_EXISTING))
                        throw Win32(SyncPaths.LastError(), L.T("Ersetzen", "Replace"));
                    ro = false;
                    return;
                }

                // Versionen: alte Fassung per festem Link sichern und dann in einem Schritt ersetzen – das Ziel fehlt nie.
                string root = VersionRoot(side);
                string vp;
                lock (_lock) vp = SyncVersions.UniqueVersionPath(root, toRel, _stamp);
                EnsureDir(ParentOf(vp));
                string vLong = SyncPaths.Long(vp);
                if (SyncNative.CreateHardLink(vLong, toLong, 0))
                {
                    if (!SyncNative.MoveFileEx(tmpLong, toLong, SyncNative.MOVEFILE_REPLACE_EXISTING))
                    {
                        int e = SyncPaths.LastError();
                        SyncNative.DeleteFile(vLong);
                        throw Win32(e, L.T("Ersetzen", "Replace"));
                    }
                }
                else
                {
                    // ohne feste Links (FAT, anderes Laufwerk): erst verschieben, dann einsetzen, bei Fehler zurück
                    if (!SyncNative.MoveFileEx(toLong, vLong, SyncNative.MOVEFILE_COPY_ALLOWED))
                        throw Win32(SyncPaths.LastError(), L.T("In den Versionsordner verschieben", "Move to version folder"));
                    if (!SyncNative.MoveFileEx(tmpLong, toLong, 0))
                    {
                        int e = SyncPaths.LastError();
                        SyncNative.MoveFileEx(vLong, toLong, SyncNative.MOVEFILE_COPY_ALLOWED);
                        throw Win32(e, L.T("Ersetzen", "Replace"));
                    }
                }
                ro = false;
            }
            finally
            {
                if (ro && SyncNative.TryStat(toLong, out var cur, out _)) SyncNative.SetFileAttributes(toLong, cur.Attributes | (uint)FileAttributes.ReadOnly);
            }
        }

        private ISourceSnapshot? GetSnapshot(string root)
        {
            lock (_snapshots)
            {
                if (_snapshots.TryGetValue(root, out var s)) return s;
                try
                {
                    s = _c.Snapshots!.CreateSnapshot(root, _log, _ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Warn(L.T($"Schattenkopie nicht möglich: {ex.Message}", $"Shadow copy not possible: {ex.Message}"));
                    s = null;
                }
                _snapshots[root] = s;
                return s;
            }
        }

        // ------------------------------------------------------------ Abschluss

        private void CleanupVersions()
        {
            if (_s.VersionKeepDays <= 0 && _s.VersionKeepCount <= 0) return;
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { _versionRoots[1] };
            if (_plan.Mode == SyncMode.TwoWay) roots.Add(_versionRoots[0]);
            foreach (var root in roots)
            {
                try
                {
                    var r = SyncVersions.Cleanup(root, _s.VersionKeepDays, _s.VersionKeepCount, _stamp, _log, _ct, _c.JobId);
                    _r.VersionsRemoved += r.FilesRemoved;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.Warn(L.T($"Aufräumen der Versionen nicht möglich: {ex.Message}", $"Could not clean up versions: {ex.Message}"));
                }
            }
        }

        private void SaveState()
        {
            if (_plan.Mode != SyncMode.TwoWay || _plan.StateRecords == null || _plan.StatePath == null || _plan.HasError) return;
            try
            {
                var state = SyncState.Build(_plan.StateRecords, a => _status[a] == Status.Done, _plan.LeftKey, _plan.RightKey);
                state.Save(_plan.StatePath);
            }
            catch (Exception ex)
            {
                _r.AddError(_plan.StatePath, ex.Message);
                _log.Error(L.T($"Abgleich-Stand konnte nicht gespeichert werden: {ex.Message}", $"Could not save sync state: {ex.Message}"));
            }
        }
    }
}

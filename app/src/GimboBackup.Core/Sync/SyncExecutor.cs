using System.ComponentModel;
using System.Diagnostics;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Sync;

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

    /// <summary>Vor jedem eigenen Schreiben, Umbenennen oder Löschen, damit z. B. die Echtzeit-Beobachtung eigene Änderungen nicht als Änderungen des Benutzers wertet.</summary>
    public Action<string>? OwnWrite { get; init; }

    /// <summary>Aufgabe des Laufs: steht in der Merkdatei eines frei gewählten Versionsordners, damit nur sie dort aufräumt.</summary>
    public Guid? JobId { get; init; }

    public RunJournal? Journal { get; init; }

    /// <summary>Probleme, die nicht als Fehler zählen (Ausnahmen des Nutzers).</summary>
    public ProblemKinds IgnoredProblems { get; init; }

    /// <summary>Gebündeltes Leeren für die Wurzel einer Seite öffnen (für Tests); Standard: <see cref="VolumeFlusher.TryOpen"/>.</summary>
    internal Func<string, VolumeFlusher?>? OpenFlusher { get; init; }
}

/// <summary>Reihenfolge: Schreibweise → Dateien löschen → Ordner anlegen → verschieben → leere Ordner entfernen → kopieren (parallel). Jede Kopie ersetzt das Ziel erst danach in einem Schritt; vor jedem Löschen/Ersetzen wird geprüft, dass sich die Datei seit dem Vergleich nicht geändert hat.</summary>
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

    /// <summary>Elternordner eines vollständigen Pfads (auch \\?\…); die Wurzel ist ihr eigener Elternordner.</summary>
    internal static string ParentOf(string full)
    {
        int i = full.LastIndexOf('\\');
        if (i <= 0) return full;
        // Laufwerkswurzel behält ihren Trenner: „E:“ allein ist kein Ordner und passt zu keinem Bereich
        return full[i - 1] == ':' ? full[..(i + 1)] : full[..i];
    }

    private enum Status : byte { Pending, Done, Failed, Skipped }

    private enum TargetState { Same, Missing, Changed }

    /// <summary>Letztes fehlerfreies Aufräumen je Versionsordner (UTC): Echtzeit-Läufe ohne neue Versionen durchsuchen ihn höchstens stündlich.</summary>
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> VersionsCleaned = new(StringComparer.OrdinalIgnoreCase);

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
        private readonly string?[] _versionFinals = new string?[2];
        private ThreadLocal<(string Dir, SafeFileHandle Pin)?>? _heldDirs; // nur während des Kopierens, siehe HoldDir
        private VolumeFlusher?[]? _flushers; // je Seite, nur während des Kopierens: Kopien gebündelt auf die Platte
        private readonly bool[] _fallbackLogged = new bool[2];
        private readonly object _lock = new();
        private readonly Dictionary<string, ISourceSnapshot?> _snapshots = new(StringComparer.OrdinalIgnoreCase);
        private readonly RateLimiter? _limiter;
        private readonly IRecycler _recycler;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _bytesDone, _bytesTotal, _itemsDone, _itemsTotal, _lastReport, _speedBytes, _speedTime;
        private double _speed;
        private volatile string? _fatal;
        private bool _versioningUsed;

        // Anzeige: was gerade geschieht (zuletzt begonnene Aktion) und Zählung je Art
        private volatile string? _current;
        private volatile string? _currentTarget;
        private long _currentBytes;
        private volatile int _activity;
        private long _copyDone, _copyTotal, _updateDone, _updateTotal, _moveDone, _moveTotal, _deleteDone, _deleteTotal;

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
            context.Journal?.BeginPair(plan.PairIndex, SyncPaths.Plain(plan.Source.Root), SyncPaths.Plain(plan.Target.Root), twoWay);
        }

        private RunJournal? J => _c.Journal;

        /// <summary>Eintrag ins Journal mit Paar und Richtung der Aktion.</summary>
        private void Note(int i, JournalKind kind, string path, string? other = null, long bytes = 0, OldVersion old = OldVersion.None, string? note = null)
        {
            if (J is not { } j) return;
            bool toLeft = _plan.Mode == SyncMode.TwoWay && ToSide(_plan.Actions[i]) == 0;
            j.Add(new JournalEntry(kind, path, other, bytes, old, note, _plan.PairIndex, toLeft));
        }

        /// <summary>Beginn einer Aktion für die Anzeige („kopiert gerade … nach …“).</summary>
        private void Begin(RunActivity activity, string rel, string? target, long bytes)
        {
            _activity = (int)activity;
            _current = rel;
            _currentTarget = target;
            Interlocked.Exchange(ref _currentBytes, bytes);
            Report(RunPhase.Copy, null);
        }

        private string TargetDir(int side, string rel)
        {
            string parent = SyncPaths.ParentOf(rel).TrimStart('\\');
            string root = SyncPaths.Plain(Tree(side).Root);
            return parent.Length == 0 ? root : SyncPaths.Combine(root, parent);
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
                    switch (a.Kind)
                    {
                        case SyncActionKind.Copy: _copyTotal++; break;
                        case SyncActionKind.Update or SyncActionKind.KeepBoth: _updateTotal++; break;
                        case SyncActionKind.Move or SyncActionKind.RenameCase: _moveTotal++; break;
                        case SyncActionKind.Delete: _deleteTotal++; break;
                    }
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

                // auch wenn Versionen inzwischen abgeschaltet sind: frühere sollen nach Frist und Anzahl weiter verschwinden
                if (_versioningUsed || _s.Deletion == DeletionHandling.Versioning
                    || _versionRoots.Any(r => SyncNative.TryStat(SyncPaths.Long(r), out _, out _))) CleanupVersions();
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
            NoteUnreadable();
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
            else if (_r.FailedN > 0 || _r.SkippedN > 0 || _r.ErrorCount > 0 || _plan.Totals.Skipped > 0
                     || (!Ignored(ProblemKinds.Unreadable) && (_plan.Source.UnreadableCount > 0 || _plan.Target.UnreadableCount > 0)))
            {
                _r.Outcome = RunOutcome.Warning;
            }
            else
            {
                _r.Outcome = _plan.Actions.Count == 0 ? RunOutcome.Skipped : RunOutcome.Success;
            }
            _activity = (int)RunActivity.None;
            _current = null;
            _currentTarget = null;
            Report(RunPhase.Done, null, force: true);
        }

        /// <summary>Beim Einlesen nicht lesbare Ordner ins Journal (als Ausnahme oder als übersprungen).</summary>
        private void NoteUnreadable()
        {
            bool ignored = Ignored(ProblemKinds.Unreadable);
            bool twoWay = _plan.Mode == SyncMode.TwoWay;
            foreach (var (tree, toLeft) in new[] { (_plan.Source, true), (_plan.Target, false) })
            {
                if (tree.UnreadableCount == 0) continue;
                if (ignored) Interlocked.Add(ref _r.IgnoredN, tree.UnreadableCount);
                string note = ignored ? Problems.Name(ProblemKinds.Unreadable) : L.T("Ordner nicht lesbar, dort wurde nichts gelöscht", "Folder not readable, nothing was deleted there");
                foreach (var rel in tree.UnreadablePaths)
                    J?.Add(new JournalEntry(ignored ? JournalKind.Excepted : JournalKind.Skipped, SyncPaths.Combine(SyncPaths.Plain(tree.Root), rel), null, 0, OldVersion.None,
                        note, _plan.PairIndex, twoWay && toLeft));
            }
        }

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
            catch (RedirectedException ex)
            {
                Skip(i, SafePath(i), ex.Message);
            }
            catch (Exception ex)
            {
                Fail(i, ex);
            }
            finally
            {
                Processed(i);
                Report(RunPhase.Copy, null);
            }
        }

        private void Fail(int i, Exception ex)
        {
            if (_status[i] == Status.Pending) _status[i] = Status.Failed;
            string path = SafePath(i);
            if (ex is FatalException) throw ex;
            string msg = ex.Message;
            var kind = Problems.Classify(ex);
            // ist das ganze Laufwerk oder NAS weg, anhalten statt jede restliche Datei einzeln scheitern zu lassen
            if (Problems.DeviceMayBeGone(Problems.CodeOf(ex)) && LostSide() is { } lost) throw RootLost(lost);
            if (kind != ProblemKinds.None && Ignored(kind))
            {
                Excepted(i, path, kind, msg);
                return;
            }
            Interlocked.Increment(ref _r.FailedN);
            _r.AddError(path, msg);
            Note(i, JournalKind.Failed, path, note: msg);
            _log.Error(L.T($"Fehler bei {path}: {msg}", $"Error with {path}: {msg}"));
        }

        private string SafePath(int i)
        {
            try { return _plan.PathOf(_plan.Actions[i]); }
            catch { return "?"; }
        }

        /// <summary>Vom Nutzer als Ausnahme eingestellt: kein Fehler, steht aber in Bericht und Protokoll.</summary>
        private bool Ignored(ProblemKinds kind) => (_c.IgnoredProblems & kind) != 0;

        private void Excepted(int i, string path, ProblemKinds kind, string msg)
        {
            Interlocked.Increment(ref _r.IgnoredN);
            Note(i, JournalKind.Excepted, path, note: $"{Problems.Name(kind)}: {msg}");
            _log.Info(L.T($"Ausnahme (nicht als Fehler gewertet), {Problems.Name(kind)}: {path} – {msg}",
                          $"Exception (not counted as an error), {Problems.Name(kind)}: {path} – {msg}"));
        }

        private void Skip(int i, string path, string reason)
        {
            _status[i] = Status.Skipped;
            if (Ignored(ProblemKinds.ChangedDuringRun))
            {
                Excepted(i, path, ProblemKinds.ChangedDuringRun, reason);
                return;
            }
            Interlocked.Increment(ref _r.SkippedN);
            Note(i, JournalKind.Skipped, path, note: reason);
            _log.Warn(L.T($"Übersprungen ({reason}): {path}", $"Skipped ({reason}): {path}"));
        }

        private static string ChangedReason() => L.T("seit dem Vergleich geändert", "changed since comparison");

        private void Ok(int i) => _status[i] = Status.Done;

        /// <summary>Aktion abgearbeitet (gelungen, übersprungen oder fehlgeschlagen): für Fortschritt und Zählung je Art.</summary>
        private void Processed(int i)
        {
            Interlocked.Increment(ref _itemsDone);
            switch (_plan.Actions[i].Kind)
            {
                case SyncActionKind.Copy: Interlocked.Increment(ref _copyDone); break;
                case SyncActionKind.Update or SyncActionKind.KeepBoth: Interlocked.Increment(ref _updateDone); break;
                case SyncActionKind.Move or SyncActionKind.RenameCase: Interlocked.Increment(ref _moveDone); break;
                case SyncActionKind.Delete: Interlocked.Increment(ref _deleteDone); break;
            }
        }

        private RunTally Tally() => new(Interlocked.Read(ref _copyDone), _copyTotal, Interlocked.Read(ref _updateDone), _updateTotal,
            Interlocked.Read(ref _moveDone), _moveTotal, Interlocked.Read(ref _deleteDone), _deleteTotal);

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
            return new CodedIOException(code, $"{what}: {new Win32Exception(code).Message} ({code})");
        }

        private sealed class FatalException(string message) : Exception(message);

        /// <summary>Seite, deren Wurzel beim Einlesen da war und jetzt nicht mehr (Laufwerk abgezogen, Freigabe getrennt), sonst null.</summary>
        private int? LostSide()
        {
            // fehlte sie schon beim Einlesen (erster Lauf), scheiterte eher ihr Anlegen: dessen Fehler steht beim Ordner
            for (int side = 0; side < 2; side++)
                if (Tree(side).RootState == ScanRootState.Ok && !SyncNative.TryStat(SyncPaths.Long(Tree(side).Root), out _, out _)) return side;
            return null;
        }

        private FatalException RootLost(int side)
        {
            string root = Tree(side).Root;
            _fatal ??= L.T($"{root} ist nicht mehr erreichbar. Der Abgleich wurde angehalten, bitte das Laufwerk wieder verbinden und erneut starten.",
                           $"{root} is no longer reachable. The sync was stopped, please reconnect the drive and start again.");
            _log.Error(_fatal);
            _cts.Cancel();
            return new FatalException(_fatal);
        }

        /// <summary>Wo die ersetzte Fassung geblieben ist (für das Journal).</summary>
        private sealed class ReplaceInfo
        {
            public OldVersion Old;
            public string? VersionPath;
        }

        private static TargetState CheckTarget(string fullPath, in ScanEntry expected, out SyncNative.FileAttributeData data)
        {
            // nur „nicht gefunden“ heißt weg; andere Fehler (NAS getrennt, kein Zugriff) überspringen, sonst vergäße der Stand die Datei
            if (!SyncNative.TryStat(SyncPaths.Long(fullPath), out data, out int err))
                return Gone(err) ? TargetState.Missing : TargetState.Changed;
            if ((data.Attributes & (uint)FileAttributes.Directory) != 0) return TargetState.Changed;
            if (data.Size != expected.Size || SyncNative.TicksFromFileTime(data.LastWrite) != expected.WriteTicks) return TargetState.Changed;
            return TargetState.Same;
        }

        private static bool Gone(int err) => err is SyncNative.ERROR_FILE_NOT_FOUND or SyncNative.ERROR_PATH_NOT_FOUND;

        /// <summary>Eigene Änderung melden (vor dem Schreiben).</summary>
        private void Own(string full) => _c.OwnWrite?.Invoke(SyncPaths.Plain(full));

        /// <summary>Bereich eines Pfades (Ziel, Quelle oder ein fertiger Versionsordner, der längste passende) mit seinem wirklichen Ort.</summary>
        private bool AreaOf(string full, out string rel, out string? final)
        {
            rel = "";
            final = null;
            int best = -1;
            for (int k = 0; k < 4; k++)
            {
                if (k >= 2 && !_versionRootReady[k - 2]) continue;
                string root = k switch { 0 => _plan.Target.Root, 1 => _plan.Source.Root, _ => _versionRoots[k - 2] };
                if (root.Length <= best || !SyncPaths.TryGetRelative(root, full, out string r)) continue;
                best = root.Length;
                rel = r;
                final = k switch { 0 => _plan.Target.FinalRoot, 1 => _plan.Source.FinalRoot, _ => _versionFinals[k - 2] };
            }
            return best >= 0;
        }

        /// <summary>Element (nicht sein Ziel, falls es ein Link ist) öffnen und prüfen, dass es dort liegt, wo der Plan es sah: tauscht ein Programm ohne Adminrechte einen Ordner auf dem Weg gegen einen Link oder eine Junction, träfe Gimbo sonst mit vollen Rechten Dateien woanders. Nicht zu öffnen: Fehler.</summary>
        private SafeFileHandle Pin(string full, bool holdDir = false)
        {
            var h = RedirectionGuard.Pin(SyncPaths.Long(full), At(full), holdDir, out int err);
            if (h != null) return h;
            if (err == 0) throw new RedirectedException();
            throw Win32(err, L.T("Öffnen", "Open"));
        }

        /// <summary>Wo ein Pfad laut Plan wirklich liegt (wirklicher Ort seines Bereichs plus relativer Pfad, \\?\…).</summary>
        private string? At(string full)
        {
            if (!AreaOf(full, out string rel, out string? final)) throw new RedirectedException();
            // shortcut: Wurzeln ohne ermittelbaren echten Pfad (manche Netz-Dateisysteme) bleiben ungeprüft, prüfen, falls dort Links möglich werden
            return final == null ? null : SyncPaths.Combine(final.TrimEnd('\\'), rel);
        }

        /// <summary>Wie <see cref="Pin"/>, aber null, wenn das Element schon weg ist (beim Löschen: Ziel erreicht – dann nichts mehr über den Pfad tun).</summary>
        private SafeFileHandle? PinIfThere(string full)
        {
            try { return Pin(full); }
            catch (CodedIOException e) when (Gone(e.Code)) { return null; }
        }

        /// <summary>Ordner festhalten, in dem geschrieben wird; fehlt er, Ebene für Ebene unter dem festgehaltenen Elternordner anlegen, so entsteht nie ein Ordner hinter einer Verknüpfung.</summary>
        private SafeFileHandle PinDir(string fullDir)
        {
            try
            {
                return Pin(fullDir, holdDir: true);
            }
            catch (CodedIOException e) when (Gone(e.Code) && ParentOf(fullDir) is var parent && parent != fullDir && AreaOf(parent, out _, out _))
            {
                using (PinDir(parent))
                {
                    Own(fullDir);
                    // mit \\?\: Namen mit Punkt oder Leerzeichen am Ende würden sonst still gekürzt
                    if (!SyncNative.CreateDirectory(SyncPaths.Long(fullDir), 0))
                    {
                        int err = SyncPaths.LastError();
                        if (err != SyncNative.ERROR_ALREADY_EXISTS) throw Win32(err, L.T("Ordner anlegen", "Create folder"));
                    }
                }
                return Pin(fullDir, holdDir: true);
            }
        }

        /// <summary>Beim Kopieren bleibt je Thread der letzte Ordner offen (die Dateien eines Ordners kommen meist nacheinander), dann gehört der Griff dem Zwischenspeicher (Ergebnis null).</summary>
        private SafeFileHandle? HoldDir(string dir)
        {
            if (_heldDirs is not { } held) return PinDir(dir);
            if (held.Value is { } last)
            {
                if (string.Equals(last.Dir, dir, StringComparison.OrdinalIgnoreCase)) return null;
                held.Value = null;
                last.Pin.Dispose();
            }
            held.Value = (dir, PinDir(dir));
            return null;
        }

        /// <summary>Sofort freigeben: sonst ließe sich der Ordner (bei Zwei-Wege auch einer des Benutzers) bis zum Ende aller Kopien, mit großen Dateien Stunden, nicht umbenennen oder löschen.</summary>
        private void ReleaseHeldDir()
        {
            if (_heldDirs?.Value is not { } last) return;
            _heldDirs.Value = null;
            last.Pin.Dispose();
        }

        private sealed class RedirectedException() : IOException(L.T("Pfad führt über eine Verknüpfung", "path leads through a link"));

        /// <summary>Weg zu einer Wurzel prüfen (<see cref="RedirectionGuard.CheckPath"/>): fremde Verknüpfung oder echter Fehler als Ausnahme.</summary>
        private void CheckPath(string path, string? final)
        {
            int err = RedirectionGuard.CheckPath(path, final);
            if (err == RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT) throw new IOException(SyncPaths.Plain(path) + Problems.UntrustedMountHint);
            // 5 nicht als „Zugriff verweigert“ einordnen: das ließe sich als Ausnahme abschalten, obwohl dann Wurzel oder Versionsordner fehlen
            if (err == 5) throw new IOException($"{SyncPaths.Plain(path)}: {new System.ComponentModel.Win32Exception(5).Message}");
            if (err != 0) throw Win32(err, SyncPaths.Plain(path));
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

        private readonly bool[] _keepsCase = new bool[2];
        private Dictionary<int, int>? _recordOf;

        /// <summary>Zwei-Wege auf einem NAS, das seine Schreibweise erzwingt: der Name im Stand gilt dann nicht als bestätigt, sonst benennt der nächste Lauf die andere Seite um. Sobald ein gemischter Name so ankam wie geschrieben, wird nicht mehr nachgesehen.</summary>
        private void CheckStoredCase(int i, in SyncAction a, string full)
        {
            if (StoredCaseDiffers(ToSide(a), full)) MarkNameUnconfirmed(i, a);
        }

        private bool StoredCaseDiffers(int side, string full)
        {
            if (_plan.StateRecords == null || !SyncPaths.IsNetwork(Tree(side).Root)) return false;
            string name = SyncPaths.NameOf(full);
            if (_keepsCase[side] && name.Any(char.IsLower)) return false;
            if (SyncScanner.StoredName(full) is not string stored) return false;
            if (stored != name) return stored.Equals(name, StringComparison.OrdinalIgnoreCase);
            if (name.Any(char.IsLower) && name.Any(char.IsUpper)) _keepsCase[side] = true;
            return false;
        }

        private void MarkNameUnconfirmed(int i, in SyncAction a)
        {
            if (_plan.StateRecords is not { } recs) return;
            int rec = a.StateRecord;
            if (rec < 0)
            {
                lock (_keepsCase)
                {
                    if (_recordOf == null)
                    {
                        _recordOf = [];
                        for (int r = 0; r < recs.Length; r++)
                        {
                            if (recs[r].Action >= 0) _recordOf.TryAdd(recs[r].Action, r);
                            if (recs[r].NameAction >= 0) _recordOf.TryAdd(recs[r].NameAction, r);
                        }
                    }
                    if (!_recordOf.TryGetValue(i, out rec)) return;
                }
            }
            recs[rec].NameUnconfirmed = true;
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
            p.Report(new RunProgress(phase, done, _bytesTotal, Interlocked.Read(ref _itemsDone), _itemsTotal, current ?? _current, _speed,
                (RunActivity)_activity, _currentTarget, Interlocked.Read(ref _currentBytes), Tally()));
        }

        private void AddBytes(long delta)
        {
            Interlocked.Add(ref _bytesDone, delta);
            Report(RunPhase.Copy, null);
        }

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
                if (need <= 0 || SyncPaths.FreeSpaceQuery(root) is not { } dir) return;
                if (SyncNative.GetDiskFreeSpaceEx(dir, out ulong free, out _, out _) && (ulong)need > free)
                    _log.Warn(L.T($"Auf {dir} sind nur {Fmt.Bytes((long)free)} frei, zu kopieren sind {Fmt.Bytes(need)}.",
                                  $"Only {Fmt.Bytes((long)free)} free on {dir}, {Fmt.Bytes(need)} to copy."));
            }
        }

        private void CleanStaleTemps()
        {
            foreach (var t in _plan.StaleTemps)
            {
                try
                {
                    using var pin = PinIfThere(t);
                    if (pin != null && SyncVersions.DeleteFile(t)) _log.Info(L.T($"Rest einer abgebrochenen Kopie entfernt: {t}", $"Removed leftover of an interrupted copy: {t}"));
                }
                catch (IOException ex)
                {
                    _log.Warn(L.T($"Übersprungen ({ex.Message}): {t}", $"Skipped ({ex.Message}): {t}"));
                }
            }
        }

        private void Rename(int i)
        {
            var a = _plan.Actions[i];
            var to = Tree(ToSide(a));
            string oldFull = to.FullPath(a.To);
            string newFull = SyncPaths.Combine(ParentOf(oldFull), Tree(FromSide(a))[a.From].Name);
            string oldRel = to.RelativePath(a.To);
            string newRel = SyncPaths.Combine(SyncPaths.ParentOf(oldRel), SyncPaths.NameOf(newFull)).TrimStart('\\');
            Begin(RunActivity.Rename, newRel, TargetDir(ToSide(a), oldRel), 0);
            using var pin = Pin(oldFull);
            Own(oldFull);
            Own(newFull);
            if (!SyncNative.MoveFileEx(SyncPaths.Long(oldFull), SyncPaths.Long(newFull), 0))
                throw Win32(SyncPaths.LastError(), L.T("Umbenennen", "Rename"));
            if (SyncScanner.StoredName(newFull) is string kept && kept != SyncPaths.NameOf(newFull))
            {
                // FAT/exFAT übernehmen eine reine Groß/klein-Änderung mancher Namen still nicht: über einen Zwischennamen
                // shortcut: bricht der Lauf genau zwischen den beiden Schritten ab, bleibt der Inhalt unter dem Zwischennamen liegen; erst bei Meldungen dazu beim Einlesen zurückbenennen
                string name = SyncPaths.NameOf(newFull), tag = $"{Guid.NewGuid():N}.gimbo-case";
                string via = SyncPaths.Combine(ParentOf(oldFull), name.Length + tag.Length < 255 ? $"{name}.{tag}" : tag);
                Own(via);
                if (!SyncNative.MoveFileEx(SyncPaths.Long(newFull), SyncPaths.Long(via), 0))
                    throw Win32(SyncPaths.LastError(), L.T("Umbenennen", "Rename"));
                if (!SyncNative.MoveFileEx(SyncPaths.Long(via), SyncPaths.Long(newFull), 0))
                {
                    int err = SyncPaths.LastError();
                    SyncNative.MoveFileEx(SyncPaths.Long(via), SyncPaths.Long(oldFull), 0); // alten Namen zurück, nichts bleibt unter dem Zwischennamen
                    throw Win32(err, L.T("Umbenennen", "Rename"));
                }
                if (SyncScanner.StoredName(newFull) is string still && still != name)
                {
                    // manche NAS (Samba ohne Groß/klein-Erhalt) erzwingen ihre Schreibweise: ehrlich melden statt bei jedem Lauf erneut „angeglichen“
                    _log.Warn(L.T($"Das Ziel-Dateisystem behält die Schreibweise „{still}“ statt „{name}“.", $"The target file system keeps the letter case \"{still}\" instead of \"{name}\"."));
                    MarkNameUnconfirmed(i, a);
                    Ok(i);
                    return;
                }
            }
            Interlocked.Increment(ref _r.RenamedN);
            Note(i, JournalKind.Renamed, newRel, oldRel);
            Ok(i);
            _log.Info(L.T($"Schreibweise angeglichen: {SyncPaths.NameOf(oldFull)} → {SyncPaths.NameOf(newFull)}", $"Letter case adjusted: {SyncPaths.NameOf(oldFull)} → {SyncPaths.NameOf(newFull)}"));
        }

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
                    if (LostSide() is { } lost) throw RootLost(lost); // nicht gelöscht, nur nicht erreichbar: der Stand darf die Datei nicht vergessen
                    Ok(i); // schon weg: Ziel erreicht
                    Processed(i);
                    continue;
                }
                if (st == TargetState.Changed)
                {
                    Skip(i, tree.RelativePath(a.To), ChangedReason());
                    Processed(i);
                    continue;
                }
                Own(full);
                var handling = (a.Flags & SyncActionFlags.KeepVersion) != 0 ? DeletionHandling.Versioning : Handling(side, full);
                if (handling == DeletionHandling.RecycleBin)
                {
                    recycle.Add((i, full));
                    continue;
                }
                Guarded(i, k => DeleteOne(k, full, handling));
            }

            for (int start = 0; start < recycle.Count; start += 200)
            {
                Checkpoint();
                var chunk = recycle.GetRange(start, Math.Min(200, recycle.Count - start));
                var pins = new List<SafeFileHandle>();
                try
                {
                    RecycleChunk(chunk, pins);
                }
                finally
                {
                    foreach (var p in pins) p.Dispose();
                }
            }
        }

        private void RecycleChunk(List<(int Index, string Full)> chunk, List<SafeFileHandle> pins)
        {
            for (int k = chunk.Count - 1; k >= 0; k--)
            {
                int i = chunk[k].Index;
                try
                {
                    if (PinIfThere(chunk[k].Full) is { } pin)
                    {
                        // erneut prüfen: während früherer Blöcke kann jemand die Datei gespeichert haben
                        var a = _plan.Actions[i];
                        if (CheckTarget(chunk[k].Full, Tree(ToSide(a))[a.To], out _) != TargetState.Changed)
                        {
                            pins.Add(pin);
                            continue;
                        }
                        pin.Dispose();
                        Skip(i, Victim(i).Rel, ChangedReason());
                    }
                    else
                    {
                        if (LostSide() is { } lost) throw RootLost(lost);
                        Ok(i); // schon weg: Ziel erreicht
                    }
                }
                catch (RedirectedException ex)
                {
                    Skip(i, Victim(i).Rel, ex.Message);
                }
                catch (IOException ex)
                {
                    Fail(i, ex);
                }
                Processed(i);
                chunk.RemoveAt(k);
            }
            if (chunk.Count == 0) return;
            var (firstRel, _) = Victim(chunk[0].Index);
            Begin(RunActivity.Delete, chunk.Count > 1 ? L.T($"{firstRel} und {chunk.Count - 1} weitere", $"{firstRel} and {chunk.Count - 1} more") : firstRel,
                L.T("Papierkorb", "Recycle bin"), 0);
            bool[] done;
            try { done = _recycler.Recycle(chunk.Select(c => c.Full).ToList()); }
            catch (Exception ex)
            {
                _log.Warn(L.T($"Papierkorb nicht nutzbar ({ex.Message}) – Versionsordner wird verwendet.", $"Recycle bin not usable ({ex.Message}) – using the version folder."));
                done = new bool[chunk.Count];
            }
            // Laufwerk dabei abgezogen: „weg“ heißt dann nicht gelöscht, der Stand darf nichts vergessen
            if (LostSide() is { } gone) throw RootLost(gone);
            for (int k = 0; k < chunk.Count; k++)
            {
                var (i, full) = chunk[k];
                if (done[k])
                {
                    Ok(i);
                    Interlocked.Increment(ref _r.DeletedN);
                    Processed(i);
                    var (vr, vb) = Victim(i);
                    Note(i, JournalKind.Deleted, vr, bytes: vb, old: OldVersion.RecycleBin);
                    _log.Info(L.T($"In den Papierkorb: {SyncPaths.Plain(full)}", $"Moved to recycle bin: {SyncPaths.Plain(full)}"));
                    continue;
                }
                if (!SyncNative.TryStat(SyncPaths.Long(full), out _, out _))
                {
                    if (LostSide() is { } lost) throw RootLost(lost);
                    // weg, aber nicht als „im Papierkorb“ bestätigt: melden statt still als Erfolg werten
                    _status[i] = Status.Done;
                    Interlocked.Increment(ref _r.DeletedN);
                    Processed(i);
                    var (wr, wb) = Victim(i);
                    Note(i, JournalKind.Deleted, wr, bytes: wb, old: OldVersion.RecycleBin, note: L.T("vom Papierkorb nicht bestätigt", "not confirmed by the recycle bin"));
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

        private void DeleteOne(int i, string full, DeletionHandling handling)
        {
            var a = _plan.Actions[i];
            int side = ToSide(a);
            string rel = Tree(side).RelativePath(a.To);
            Begin(RunActivity.Delete, rel, handling == DeletionHandling.Permanent ? L.T("endgültig", "permanently") : L.T("Versionsordner", "Version folder"), 0);
            var (old, vp) = RemoveFile(side, full, rel, handling);
            Ok(i);
            Interlocked.Increment(ref _r.DeletedN);
            Note(i, JournalKind.Deleted, rel, vp == null ? null : SyncPaths.Plain(vp), Tree(side)[a.To].Size, old);
            _log.Info(handling == DeletionHandling.Permanent
                ? L.T($"Gelöscht: {full}", $"Deleted: {full}")
                : L.T($"Gelöscht (in den Versionen): {full}", $"Deleted (kept in versions): {full}"));
        }

        /// <summary>Datei nach Löschregel entfernen (Papierkorb hier nicht – das macht <see cref="Deletes"/> gebündelt).</summary>
        private (OldVersion Old, string? VersionPath) RemoveFile(int side, string full, string rel, DeletionHandling handling)
        {
            using var pin = PinIfThere(full);
            if (pin == null) return (OldVersion.None, null); // schon weg
            if (handling == DeletionHandling.Permanent)
            {
                if (!SyncVersions.DeleteFile(full)) throw Win32(SyncPaths.LastError(), L.T("Löschen", "Delete"));
                return (OldVersion.Permanent, null);
            }
            if (handling == DeletionHandling.RecycleBin && _recycler.CanRecycle(full))
            {
                bool[] r;
                try { r = _recycler.Recycle([full]); } catch { r = [false]; }
                if (r[0]) return (OldVersion.RecycleBin, null);
                if (!SyncNative.TryStat(SyncPaths.Long(full), out _, out _)) return (OldVersion.RecycleBin, null);
            }
            return (OldVersion.Versions, MoveToVersions(side, full, rel));
        }

        /// <summary>Relativer Pfad und Größe der zu löschenden Datei einer Lösch-Aktion.</summary>
        private (string Rel, long Size) Victim(int i)
        {
            var a = _plan.Actions[i];
            var tree = Tree(ToSide(a));
            return (tree.RelativePath(a.To), tree[a.To].Size);
        }

        private string VersionRoot(int side)
        {
            lock (_lock)
            {
                string root = _versionRoots[side];
                if (!_versionRootReady[side])
                {
                    // ein leerer Ordner (eben im Auswahlfenster angelegt) zählt wie ein neuer
                    bool existed = Directory.Exists(SyncPaths.Long(root)) && Directory.EnumerateFileSystemEntries(SyncPaths.Long(root)).Any();
                    // im Ziel bzw. in der Quelle: nur geprüft anlegen (nie über eine Verknüpfung); ein frei gewählter Ordner
                    // außerhalb gilt wie die Wurzeln so, wie er gerade aufgelöst wird
                    bool inside = AreaOf(root, out _, out _);
                    if (!inside)
                    {
                        CheckPath(root, null);
                        Directory.CreateDirectory(SyncPaths.Long(root));
                    }
                    using (var pin = inside ? PinDir(root) : null)
                    {
                        _versionFinals[side] = pin != null ? RedirectionGuard.FinalRoot(pin) : RedirectionGuard.FinalDirectory(SyncPaths.Long(root));
                        if (pin == null) CheckPath(root, _versionFinals[side]);
                        // eigener Ordner (nicht vom Benutzer vorgegeben und schon gefüllt): markieren, damit das Aufräumen ihn kennt
                        if (!existed && !string.IsNullOrWhiteSpace(_s.VersionFolder)) SyncVersions.WriteMarker(root, _c.JobId);
                        if (string.IsNullOrWhiteSpace(_s.VersionFolder))
                        {
                            string lp = SyncPaths.Long(root);
                            if (SyncNative.TryStat(lp, out var d, out _) && (d.Attributes & (uint)FileAttributes.Hidden) == 0)
                                SyncNative.SetFileAttributes(lp, d.Attributes | (uint)FileAttributes.Hidden);
                        }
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
            using var vDir = PinDir(ParentOf(vp));
            string from = SyncPaths.Long(full), to = SyncPaths.Long(vp);
            if (MoveAway(from, to, SyncNative.MOVEFILE_COPY_ALLOWED, out int err)) return vp;
            // schreibgeschützt über Laufwerksgrenzen: Original ließ sich nach dem Kopieren nicht löschen
            if (SyncNative.TryStat(from, out var d, out _) && (d.Attributes & (uint)FileAttributes.ReadOnly) != 0)
            {
                SyncNative.SetFileAttributes(from, d.Attributes & ~(uint)FileAttributes.ReadOnly);
                if (MoveAway(from, to, SyncNative.MOVEFILE_COPY_ALLOWED | SyncNative.MOVEFILE_REPLACE_EXISTING, out err)) return vp;
                SyncNative.SetFileAttributes(from, d.Attributes);
            }
            throw Win32(err, L.T("In den Versionsordner verschieben", "Move to version folder"));
        }

        private static IOException TooLarge(long size) => new(L.T(
            $"zu groß für das Ziel ({Fmt.Bytes(size)}): FAT32 fasst höchstens 4 GB je Datei. Abhilfe: das Laufwerk mit exFAT oder NTFS formatieren.",
            $"too large for the target ({Fmt.Bytes(size)}): FAT32 holds at most 4 GB per file. To fix this, format the drive with exFAT or NTFS."));

        /// <summary>
        /// MoveFileEx meldet über Laufwerksgrenzen auch Erfolg, wenn sich das Original nicht löschen ließ, das dann beim nächsten Lauf wiederkäme: darum die Kopie zurücknehmen und wie „in Benutzung“ scheitern.
        /// Auf demselben Laufwerk nur umbenennen: legt danach ein anderes Programm „from“ neu an, ist das kein Rest des Kopierens, und die verschobene alte Fassung bleibt.
        /// </summary>
        private static bool MoveAway(string from, string to, uint flags, out int err)
        {
            err = 0;
            if (SyncNative.MoveFileEx(from, to, flags & ~SyncNative.MOVEFILE_COPY_ALLOWED)) return true;
            err = SyncPaths.LastError();
            if (err != SyncNative.ERROR_NOT_SAME_DEVICE || (flags & SyncNative.MOVEFILE_COPY_ALLOWED) == 0) return false;
            // Versionsordner auf FAT32: sonst „Laufwerk voll“, und der ganze Lauf bräche ab
            if (SyncNative.TryStat(from, out var big, out _) && big.Size > uint.MaxValue && SyncPaths.TooLargeFor(SyncPaths.FileSystemName(to), big.Size)) throw TooLarge(big.Size);
            if (!SyncNative.MoveFileEx(from, to, flags))
            {
                err = SyncPaths.LastError();
                return false;
            }
            if (!SyncNative.TryStat(from, out _, out _)) return true;
            SyncVersions.DeleteFile(to);
            err = SyncNative.ERROR_SHARING_VIOLATION;
            return false;
        }

        private void CreateDir(int i)
        {
            var a = _plan.Actions[i];
            var from = Tree(FromSide(a));
            string full = SyncPaths.Combine(Tree(ToSide(a)).Root, from.RelativePath(a.From));
            string lp = SyncPaths.Long(full);
            if (SyncNative.TryStat(lp, out var d, out _) && (d.Attributes & (uint)FileAttributes.Directory) == 0)
                throw new IOException(L.T("Es gibt dort bereits eine Datei mit diesem Namen.", "A file with this name already exists there."));
            Own(full);
            if (a.From == 0)
            {
                // Wurzel (fehlte beim Einlesen): anlegen wie vom Benutzer gewählt und ihren wirklichen Ort merken, darunter wird geprüft
                // vor und nach dem Anlegen: weder über eine fremde Verknüpfung anlegen noch darunter arbeiten
                CheckPath(full, null);
                Directory.CreateDirectory(lp);
                string? final = RedirectionGuard.FinalDirectory(lp);
                CheckPath(full, final);
                Tree(ToSide(a)).FinalRoot ??= final;
            }
            using var pin = PinDir(full);
            var attr = from[a.From].Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.NotContentIndexed);
            if (attr != 0 && a.From != 0 && SyncNative.TryStat(lp, out d, out _)) SyncNative.SetFileAttributes(lp, d.Attributes | (uint)attr);
            Interlocked.Increment(ref _r.DirsCreatedN);
            if (a.From != 0) CheckStoredCase(i, a, full);
            Ok(i);
        }

        private void DeleteDir(int i)
        {
            var a = _plan.Actions[i];
            var tree = Tree(ToSide(a));
            string full = tree.FullPath(a.To);
            string lp = SyncPaths.Long(full);
            if (!SyncNative.TryStat(lp, out var d, out int serr))
            {
                if (Gone(serr) && LostSide() is { } lost) throw RootLost(lost);
                if (Gone(serr)) Ok(i);
                else Skip(i, tree.RelativePath(a.To), ChangedReason()); // wie bei Dateien: nicht erreichbar heißt nicht weg
                return;
            }
            using var pin = PinIfThere(full);
            if (pin == null)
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
                Note(i, JournalKind.FolderRemoved, tree.RelativePath(a.To));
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
            string oldRel = to.RelativePath(a.To);
            long size = from[a.From].Size;
            Begin(RunActivity.Move, newRel, TargetDir(side, newRel), size);
            using var pin = PinIfThere(orphan);

            bool ok = pin != null && CheckTarget(orphan, to[a.To], out _) == TargetState.Same;
            if (ok)
            {
                ok = (a.Flags & SyncActionFlags.VerifyContent) != 0
                    ? ContentComparer.SameContent(fromFull, orphan, _ct, _c.Pause, At(fromFull), At(orphan))
                    : ContentComparer.LikelySameContent(fromFull, orphan, _ct, At(fromFull), At(orphan));
            }
            if (ok)
            {
                using var newDir = PinDir(ParentOf(newFull));
                Own(orphan);
                Own(newFull);
                if (SyncNative.MoveFileEx(SyncPaths.Long(orphan), SyncPaths.Long(newFull), 0))
                {
                    Interlocked.Increment(ref _r.MovedN);
                    Note(i, JournalKind.Moved, newRel, oldRel, size);
                    CheckStoredCase(i, a, newFull);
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
            var gone = OldVersion.None;
            if (CheckTarget(orphan, to[a.To], out _) == TargetState.Same)
            {
                gone = RemoveFile(side, orphan, oldRel, Handling(side, orphan)).Old;
                Interlocked.Increment(ref _r.DeletedN);
            }
            var (srcW, dstW, copied) = res.Value;
            UpdateRecord(a, copied, side == 1 ? srcW : dstW, side == 1 ? dstW : srcW);
            Note(i, JournalKind.Moved, newRel, oldRel, copied, gone, L.T("neu kopiert, alte Stelle entfernt", "copied anew, old location removed"));
            Ok(i);
        }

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
            _heldDirs = new(trackAllValues: true);
            var open = _c.OpenFlusher ?? VolumeFlusher.TryOpen;
            _flushers = [_plan.Mode == SyncMode.TwoWay ? open(_plan.Source.Root) : null, open(_plan.Target.Root)];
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
                    ReleaseHeldDir();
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
                    ReleaseHeldDir();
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
            finally
            {
                foreach (var held in _heldDirs.Values) held?.Pin.Dispose();
                _heldDirs.Dispose();
                _heldDirs = null;
                foreach (var f in _flushers) f?.Dispose();
                _flushers = null;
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
            Begin(a.Kind == SyncActionKind.Update ? RunActivity.Update : RunActivity.Copy, rel, TargetDir(side, rel), a.Bytes);
            var info = new ReplaceInfo();
            var res = Transfer(fromFull, from.Root, toFull, expected, side, rel, (a.Flags & SyncActionFlags.KeepVersion) != 0, info);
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
                bool conflict = (a.Flags & SyncActionFlags.Conflict) != 0;
                if (conflict) Interlocked.Increment(ref _r.ConflictsN);
                Note(i, JournalKind.Updated, rel, info.VersionPath == null ? null : SyncPaths.Plain(info.VersionPath), size, info.Old,
                    conflict ? L.T("auf beiden Seiten geändert, neuere Fassung übernommen", "changed on both sides, newer version taken") : null);
                _log.Info(L.T($"Aktualisiert: {toFull}", $"Updated: {toFull}"));
            }
            else
            {
                Interlocked.Increment(ref _r.CopiedN);
                Note(i, JournalKind.Copied, rel, bytes: size);
                CheckStoredCase(i, a, toFull);
            }
            Ok(i);
        }

        private readonly System.Collections.Concurrent.ConcurrentBag<StateRecord> _conflictRecords = [];

        private void KeepBoth(int i)
        {
            var a = _plan.Actions[i];
            var left = _plan.Source;
            var right = _plan.Target;
            string lFull = left.FullPath(a.From);
            string rFull = right.FullPath(a.To);
            string rel = right.RelativePath(a.To);
            Begin(RunActivity.Conflict, rel, TargetDir(1, rel), a.Bytes);
            if (CheckTarget(rFull, right[a.To], out _) != TargetState.Same)
            {
                Skip(i, rel, ChangedReason());
                return;
            }
            string conflictName = ConflictName(SyncPaths.NameOf(rFull), left, right, SyncPaths.ParentOf(rel));
            string rConf = SyncPaths.Combine(ParentOf(rFull), conflictName);
            using var pin = Pin(rFull);
            Own(rFull);
            string confRel = SyncPaths.Combine(SyncPaths.ParentOf(rel), conflictName).TrimStart('\\');
            // Schreibweise wurde vorher an links angeglichen: unter dem linken Namen ablegen
            string rNew = (a.Flags & SyncActionFlags.UseSourceName) != 0 ? SyncPaths.Combine(ParentOf(rFull), left[a.From].Name) : rFull;
            // Linke Fassung nach rechts; die rechte macht erst Platz, wenn die Kopie fertig daneben liegt: nach einem Abbruch
            // dazwischen fehlte sie unter ihrem Namen, der nächste Lauf hielte das für gelöscht und löschte auch links
            bool moved = false;
            (long SourceWrite, long TargetWrite, long Size) res;
            try
            {
                res = Transfer(lFull, left.Root, rNew, null, 1, rel, makeRoom: () =>
                {
                    Own(rConf);
                    if (!SyncNative.MoveFileEx(SyncPaths.Long(rFull), SyncPaths.Long(rConf), 0))
                        throw Win32(SyncPaths.LastError(), L.T("Konflikt-Fassung umbenennen", "Rename conflict version"));
                    moved = true;
                }) ?? throw new IOException(L.T("Ziel inzwischen vorhanden", "Target appeared meanwhile"));
            }
            catch when (moved)
            {
                // zurück an den Platz; geht das nicht, den alten Stand vergessen: der nächste Lauf vereinigt dann nur
                if (!SyncNative.MoveFileEx(SyncPaths.Long(rConf), SyncPaths.Long(rFull), 0) && _plan.StateRecords is { } recs && a.StateRecord >= 0)
                    recs[a.StateRecord].OldExists = false;
                throw;
            }
            _log.Warn(L.T($"Konflikt (beide geändert): {rel} – rechte Fassung heißt jetzt „{conflictName}“", $"Conflict (both changed): {rel} – right version is now named “{conflictName}”"));
            Interlocked.Increment(ref _r.ConflictsN);
            Interlocked.Increment(ref _r.CopiedN);
            UpdateRecord(a, res.Size, res.SourceWrite, res.TargetWrite);
            CheckStoredCase(i, a, rNew);
            if (Transfer(rConf, right.Root, SyncPaths.Combine(left.Root, confRel), null, 0, confRel) is { } conf)
            {
                Interlocked.Increment(ref _r.CopiedN);
                // auch die Konfliktdatei steht im Stand: sonst käme sie nach dem Löschen auf einer Seite von der anderen zurück
                if (_plan.StateRecords is { } records && a.StateRecord >= 0)
                    _conflictRecords.Add(new StateRecord
                    {
                        Parent = records[a.StateRecord].Parent, Name = conflictName, Action = i, NameAction = -1,
                        NewExists = true, NewSize = conf.Size, NewLeft = conf.TargetWrite, NewRight = conf.SourceWrite,
                        NameUnconfirmed = StoredCaseDiffers(1, rConf) | StoredCaseDiffers(0, SyncPaths.Combine(left.Root, confRel)),
                    });
            }
            else _log.Warn(L.T($"Konflikt-Fassung nicht nach links kopiert (Name dort inzwischen belegt), folgt beim nächsten Abgleich: {confRel}",
                               $"Conflict version not copied to the left (name taken there meanwhile), follows with the next sync: {confRel}"));
            Note(i, JournalKind.Conflict, rel, confRel, res.Size, note: L.T("auf beiden Seiten geändert, beide Fassungen behalten", "changed on both sides, both versions kept"));
            Ok(i);
        }

        private string ConflictName(string name, ScanTree left, ScanTree right, string relDir)
        {
            string machine = _c.MachineName ?? Environment.MachineName;
            string ext = Path.GetExtension(name);
            string b = Path.GetFileNameWithoutExtension(name);
            if (b.Length == 0 || ext.Length > 64) { b = name; ext = ""; }
            string stamp = _stamp.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture);
            string word = L.T("Konflikt", "conflict");
            for (int n = 1; ; n++)
            {
                string tail = n == 1 ? $" ({word} {machine} {stamp}){ext}" : $" ({word} {machine} {stamp} {n}){ext}";
                int keep = Math.Max(1, 255 - tail.Length); // längere Namen lehnt Windows ab, der Konflikt löste sich nie
                string cand = (b.Length <= keep ? b : b[..(char.IsHighSurrogate(b[keep - 1]) ? keep - 1 : keep)]) + tail;
                string rel = relDir.Length == 0 ? cand : relDir + "\\" + cand;
                if (!SyncNative.TryStat(SyncPaths.Long(SyncPaths.Combine(left.Root, rel)), out _, out _) &&
                    !SyncNative.TryStat(SyncPaths.Long(SyncPaths.Combine(right.Root, rel)), out _, out _)) return cand;
            }
        }

        /// <summary>
        /// Quelle prüfen, unter Zwischennamen kopieren, Zeiten/Attribute (ggf. Rechte) setzen, optional prüfen, dann atomar an den Platz. expected: bisherige Zieldatei (Ersetzen) oder null (neu).
        /// Ergebnis null: Ziel hat sich geändert bzw. ist inzwischen vorhanden (übersprungen). keepVersion: die ersetzte Fassung kommt in jedem Fall in den Versionsordner.
        /// makeRoom: räumt ein vorhandenes Ziel beiseite, direkt bevor die fertige Kopie an den Platz kommt.
        /// </summary>
        private (long SourceWrite, long TargetWrite, long Size)? Transfer(string fromFull, string fromRoot, string toFull, ScanEntry? expected, int toSide, string toRel,
            bool keepVersion = false, ReplaceInfo? info = null, Action? makeRoom = null)
        {
            string srcLong = SyncPaths.Long(fromFull);
            if (!SyncNative.TryStat(srcLong, out var sd, out int err))
            {
                throw err is SyncNative.ERROR_FILE_NOT_FOUND or SyncNative.ERROR_PATH_NOT_FOUND
                    ? new CodedIOException(err, L.T("Quelle nicht mehr vorhanden", "Source no longer exists"))
                    : Win32(err, L.T("Quelle lesen", "Read source"));
            }
            if ((sd.Attributes & (uint)FileAttributes.Directory) != 0) throw new IOException(L.T("Quelle ist jetzt ein Ordner", "Source is now a folder"));

            string toLong = SyncPaths.Long(toFull);
            bool exists = SyncNative.TryStat(toLong, out var td, out _);
            if (expected == null)
            {
                if (exists && makeRoom == null) return null;
                exists = false;
            }
            else if (exists)
            {
                if ((td.Attributes & (uint)FileAttributes.Directory) != 0 || td.Size != expected.Value.Size || SyncNative.TicksFromFileTime(td.LastWrite) != expected.Value.WriteTicks)
                    return null;
            }

            if (sd.Size > uint.MaxValue && SyncPaths.TooLargeFor(SyncPaths.FileSystemName(toFull), sd.Size))
                throw TooLarge(sd.Size);
            string dir = ParentOf(toFull);
            using var dirPin = HoldDir(dir); // bis nach dem Einsetzen offen: so lange lässt sich der Ordner nicht gegen eine Verknüpfung tauschen
            Own(toFull);
            string tmpLong = SyncPaths.Long(SyncPaths.Combine(dir, SyncPaths.TempNameFor(SyncPaths.NameOf(toFull))));
            string readPath = srcLong;
            // nur lesen, was wirklich am geplanten Ort liegt (geprüft am Griff des Kopierens)
            string? at = At(fromFull);
            var flusher = _flushers?[toSide];
            err = CopyToTemp(readPath, tmpLong, sd, out bool creationSet, at, flusher, out var own);
            if (err is SyncNative.ERROR_SHARING_VIOLATION or SyncNative.ERROR_LOCK_VIOLATION && _s.UseShadowCopy && _c.Snapshots != null)
            {
                // über den wirklichen Ort abbilden: eine in die Kopie geratene Verknüpfung (auch eine relative darin) fällt dann am Griff auf
                string? mapped = GetSnapshot(fromRoot)?.Map(SyncPaths.Plain(at ?? fromFull));
                if (mapped != null && SyncNative.TryStat(SyncPaths.Long(mapped), out var md, out _))
                {
                    _log.Info(L.T($"Datei gesperrt, wird aus der Schattenkopie gelesen: {fromFull}", $"File locked, reading from the shadow copy: {fromFull}"));
                    readPath = SyncPaths.Long(mapped);
                    if (at != null) at = readPath;
                    sd = md;
                    err = CopyToTemp(readPath, tmpLong, sd, out creationSet, at, flusher, out own);
                }
            }
            if (err != 0)
            {
                SyncVersions.DeleteFile(tmpLong);
                if (_ct.IsCancellationRequested) throw new OperationCanceledException(_ct);
                if (Gone(err) && !SyncNative.TryStat(readPath, out _, out _)) throw new CodedIOException(err, L.T("Quelle nicht mehr vorhanden", "Source no longer exists"));
                throw Win32(err, L.T("Kopieren", "Copy"));
            }

            long size = sd.Size;
            // Zwischendatei verwerfen: erst den eigenen Griff schließen, sonst ließe sie sich nicht löschen
            void Discard()
            {
                own?.Dispose();
                own = null;
                SyncVersions.DeleteFile(tmpLong);
            }

            try
            {
                // Rechte übernehmen und Prüfen öffnen die Zwischendatei über ihren Namen: den eigenen Griff vorher schließen
                if (_s.CopyPermissions || _s.VerifyCopies)
                {
                    own?.Dispose();
                    own = null;
                }
                if (_s.CopyPermissions)
                {
                    int perr = FileCopier.CopyPermissions(readPath, tmpLong, at);
                    if (perr != 0) _log.Warn(L.T($"Berechtigungen nicht übernommen ({new Win32Exception(perr).Message}): {toFull}", $"Permissions not copied ({new Win32Exception(perr).Message}): {toFull}"));
                }
                if (_s.VerifyCopies && !ContentComparer.SameContent(readPath, tmpLong, _ct, _c.Pause, at))
                    throw new IOException(L.T("Prüfung nach dem Kopieren fehlgeschlagen (Inhalt verschieden)", "Verification after copy failed (content differs)"));
                if (!creationSet)
                {
                    long c = SyncNative.TicksFromFileTime(sd.Creation), w = SyncNative.TicksFromFileTime(sd.LastWrite);
                    int serr = own != null ? FileCopier.SetTimesAndAttributes(own, c, w, (FileAttributes)sd.Attributes)
                                           : FileCopier.SetTimesAndAttributes(tmpLong, c, w, (FileAttributes)sd.Attributes);
                    if (serr != 0) throw Win32(serr, L.T("Zeiten setzen", "Set times"));
                }
                // für den Stand zählt die Größe der Kopie: eine wachsende Quelle (Protokolldatei) kann beim Öffnen schon größer gewesen sein, sonst gälte nächstes Mal auch das Ziel als geändert
                if (_plan.Mode == SyncMode.TwoWay && SyncNative.TryStat(tmpLong, out var copied, out _)) size = copied.Size;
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
                        Discard();
                        return null;
                    }
                    else
                    {
                        td = cur;
                    }
                }
                if (!exists)
                {
                    makeRoom?.Invoke();
                    // ohne REPLACE_EXISTING: taucht das Ziel inzwischen auf, wird es nicht überschrieben.
                    // Kein WRITE_THROUGH: Umbenennen im selben Ordner, das kostete je Datei ~20 % ohne Gewinn.
                    int merr = Place(ref own, tmpLong, toLong, replace: false);
                    if (merr != 0)
                    {
                        if (merr is SyncNative.ERROR_ALREADY_EXISTS or SyncNative.ERROR_FILE_EXISTS)
                        {
                            Discard();
                            return null;
                        }
                        throw Win32(merr, L.T("An den Platz bringen", "Move into place"));
                    }
                }
                else
                {
                    Replace(tmpLong, ref own, toFull, toRel, toSide, td, keepVersion, info);
                }
            }
            catch
            {
                Discard();
                throw;
            }
            finally
            {
                own?.Dispose();
            }

            Interlocked.Add(ref _r.BytesN, sd.Size);
            long srcW = SyncNative.TicksFromFileTime(sd.LastWrite);
            // Zielzeit nur für den Stand nötig (FAT rundet auf 2 s); bei Einweg-Abgleich ein Dateizugriff weniger
            long dstW = _plan.Mode == SyncMode.TwoWay && SyncNative.TryStat(toLong, out var nd, out _) ? SyncNative.TicksFromFileTime(nd.LastWrite) : srcW;
            return (srcW, dstW, size);
        }

        /// <summary>Zwischendatei an den Platz: über den eigenen Griff, sonst (oder darf er nicht umbenennen) über den Namen.</summary>
        private static int Place(ref SafeFileHandle? own, string tmpLong, string toLong, bool replace)
        {
            if (own != null)
            {
                int e = FileCopier.PlaceTemp(own, toLong, replace);
                if (e != SyncNative.ERROR_ACCESS_DENIED) return e;
                own.Dispose();
                own = null;
            }
            return FileCopier.PlaceTemp(tmpLong, toLong, replace);
        }

        private int CopyToTemp(string srcLong, string tmpLong, in SyncNative.FileAttributeData sd, out bool creationSet, string? at, VolumeFlusher? flusher,
            out SafeFileHandle? own)
        {
            own = null;
            long size = sd.Size, create = SyncNative.TicksFromFileTime(sd.Creation);
            var ctx = new FileCopier.Context { Ct = _ct, Pause = _c.Pause, Limiter = _limiter, OnBytes = AddBytes, CreateTicks = create, SourceAt = at, Flusher = flusher, KeepOpen = true };
            int err = FileCopier.Copy(srcLong, tmpLong, size, ctx);
            if (err is SyncNative.ERROR_FILE_EXISTS or SyncNative.ERROR_ALREADY_EXISTS)
            {
                // Rest eines abgebrochenen Laufs unter demselben Zwischennamen
                SyncVersions.DeleteFile(tmpLong);
                Interlocked.Add(ref _bytesDone, -ctx.Reported);
                ctx = new FileCopier.Context { Ct = _ct, Pause = _c.Pause, Limiter = _limiter, OnBytes = AddBytes, CreateTicks = create, SourceAt = at, Flusher = flusher, KeepOpen = true };
                err = FileCopier.Copy(srcLong, tmpLong, size, ctx);
            }
            if (err != 0)
            {
                Interlocked.Add(ref _bytesDone, -ctx.Reported); // Fortschritt der fehlgeschlagenen Kopie zurücknehmen
                if (ctx.CallbackError != null) _log.Warn(ctx.CallbackError.Message);
            }
            if (ctx.Redirected)
            {
                SyncVersions.DeleteFile(tmpLong);
                throw new RedirectedException();
            }
            creationSet = ctx.CreationSet;
            if (err == 0 && ctx.Held != 0) own = new SafeFileHandle(ctx.Held, ownsHandle: true);
            return err;
        }

        /// <summary>Vorhandene Zieldatei durch die fertige Zwischendatei ersetzen; die alte Fassung nach Löschregel.</summary>
        private void Replace(string tmpLong, ref SafeFileHandle? own, string toFull, string toRel, int side, in SyncNative.FileAttributeData old, bool keepVersion = false, ReplaceInfo? info = null)
        {
            string toLong = SyncPaths.Long(toFull);
            Pin(toFull).Dispose(); // nur prüfen: über eine Datei mit offenem Griff lässt Windows nichts ersetzen (den Ordner hält Transfer fest)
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
                    string asideLong = SyncPaths.Long(SyncPaths.Combine(ParentOf(toFull), SyncPaths.AsideNameFor(SyncPaths.NameOf(toFull))));
                    SyncNative.DeleteFile(asideLong); // Rest eines abgebrochenen Laufs
                    if (SyncNative.CreateHardLink(asideLong, toLong, 0))
                    {
                        bool[] r;
                        try { r = _recycler.Recycle([toFull]); } catch { r = [false]; }
                        if (r[0] || !SyncNative.TryStat(toLong, out _, out _))
                        {
                            int e = Place(ref own, tmpLong, toLong, replace: false);
                            if (e != 0)
                            {
                                SyncNative.MoveFileEx(asideLong, toLong, 0); // alte Fassung zurück (liegt zusätzlich im Papierkorb)
                                throw Win32(e, L.T("Ersetzen", "Replace"));
                            }
                            SyncNative.DeleteFile(asideLong);
                            if (info != null) info.Old = OldVersion.RecycleBin;
                            ro = false;
                            return;
                        }
                        SyncNative.DeleteFile(asideLong);
                    }
                    handling = DeletionHandling.Versioning;
                }
                if (handling == DeletionHandling.Permanent)
                {
                    int e = Place(ref own, tmpLong, toLong, replace: true);
                    if (e != 0) throw Win32(e, L.T("Ersetzen", "Replace"));
                    if (info != null) info.Old = OldVersion.Permanent;
                    ro = false;
                    return;
                }

                // Versionen: alte Fassung per festem Link sichern und dann in einem Schritt ersetzen – das Ziel fehlt nie.
                string root = VersionRoot(side);
                string vp;
                lock (_lock) vp = SyncVersions.UniqueVersionPath(root, toRel, _stamp);
                using var vDir = PinDir(ParentOf(vp));
                string vLong = SyncPaths.Long(vp);
                if (SyncNative.CreateHardLink(vLong, toLong, 0))
                {
                    int e = Place(ref own, tmpLong, toLong, replace: true);
                    if (e != 0)
                    {
                        SyncNative.DeleteFile(vLong);
                        throw Win32(e, L.T("Ersetzen", "Replace"));
                    }
                }
                else
                {
                    // ohne feste Links (FAT, anderes Laufwerk): erst verschieben, dann einsetzen, bei Fehler zurück
                    if (!MoveAway(toLong, vLong, SyncNative.MOVEFILE_COPY_ALLOWED, out int me))
                        throw Win32(me, L.T("In den Versionsordner verschieben", "Move to version folder"));
                    int e = Place(ref own, tmpLong, toLong, replace: false);
                    if (e != 0)
                    {
                        SyncNative.MoveFileEx(vLong, toLong, SyncNative.MOVEFILE_COPY_ALLOWED);
                        throw Win32(e, L.T("Ersetzen", "Replace"));
                    }
                }
                if (info != null)
                {
                    info.Old = OldVersion.Versions;
                    info.VersionPath = vp;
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
                    if (Ignored(ProblemKinds.ShadowCopy))
                        _log.Info(L.T($"Ausnahme (nicht als Fehler gewertet), Schattenkopie nicht möglich: {ex.Message}", $"Exception (not counted as an error), shadow copy not possible: {ex.Message}"));
                    else
                        _log.Warn(L.T($"Schattenkopie nicht möglich: {ex.Message}", $"Shadow copy not possible: {ex.Message}"));
                    s = null;
                }
                _snapshots[root] = s;
                return s;
            }
        }

        // mit Frist und Anzahl im Schlüssel: geänderte Einstellungen greifen gleich beim nächsten Lauf
        private string CleanedKey(string root) => $"{root}|{_s.VersionKeepDays}|{_s.VersionKeepCount}";

        private void CleanupVersions()
        {
            if (_s.VersionKeepDays <= 0 && _s.VersionKeepCount <= 0) return;
            bool both = _plan.Mode == SyncMode.TwoWay && !string.Equals(_versionRoots[0], _versionRoots[1], StringComparison.OrdinalIgnoreCase);
            var roots = both ? _versionRoots : [_versionRoots[1]];
            if (!_versioningUsed && roots.All(r => VersionsCleaned.TryGetValue(CleanedKey(r), out var t) && DateTime.UtcNow - t < TimeSpan.FromHours(1))) return;
            _activity = (int)RunActivity.None;
            _current = null;
            _currentTarget = null;
            Report(RunPhase.Cleanup, null, force: true);
            for (int side = 1; side >= 0; side--)
            {
                if (side == 0 && !both) continue;
                try
                {
                    var r = SyncVersions.Cleanup(_versionRoots[side], _s.VersionKeepDays, _s.VersionKeepCount, _stamp, _log, _ct, _c.JobId, Tree(side).Root);
                    _r.VersionsRemoved += r.FilesRemoved;
                    if (r.Errors == 0) VersionsCleaned[CleanedKey(_versionRoots[side])] = DateTime.UtcNow;
                    else VersionsCleaned.TryRemove(CleanedKey(_versionRoots[side]), out _);
                    // abgelehnt (Verknüpfung, fremder Ordner) oder Reste: sonst wüchse der Versionsordner unbemerkt
                    if (r.Errors > 0)
                        _r.AddError(SyncPaths.Plain(_versionRoots[side]), L.T("Versionen nicht vollständig aufgeräumt (siehe Protokoll)", "Versions not fully cleaned up (see log)"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.Warn(L.T($"Aufräumen der Versionen nicht möglich: {ex.Message}", $"Could not clean up versions: {ex.Message}"));
                    _r.AddError(SyncPaths.Plain(_versionRoots[side]), L.T($"Aufräumen der Versionen nicht möglich: {ex.Message}", $"Could not clean up versions: {ex.Message}"));
                }
            }
        }

        /// <summary>Seiten, auf denen das eben Geschriebene vielleicht nicht angekommen ist. Umbenennungen stehen erst nach einem Leeren sicher auf dem Laufwerk; ohne das stünde
        /// eine Datei nach Abziehen oder Stromausfall im Stand, fehlte drüben, und der nächste Lauf löschte das Original. Für diese Seiten bleibt der alte Stand.</summary>
        private bool[] UnsureSides()
        {
            var unsure = new bool[2];
            var written = new bool[2];
            for (int i = 0; i < _plan.Actions.Count; i++)
            {
                if (_status[i] != Status.Done) continue;
                written[ToSide(_plan.Actions[i])] = true;
                if (_plan.Actions[i].Kind == SyncActionKind.KeepBoth) written[0] = written[1] = true;
            }
            for (int side = 0; side < 2; side++)
            {
                if (!written[side]) continue;
                string root = Tree(side).Root;
                using (var flusher = (_c.OpenFlusher ?? VolumeFlusher.TryOpen)(root))
                    unsure[side] = flusher != null && !flusher.FlushAll();
                // danach nachsehen: ist das Laufwerk weg, ließ es sich gar nicht erst öffnen
                if (!SyncNative.TryStat(SyncPaths.Long(root), out _, out _)) unsure[side] = true;
                if (!unsure[side]) continue;
                string text = L.T("Nicht sicher, ob alles angekommen ist. Der nächste Abgleich prüft diese Dateien noch einmal.", "Not certain that everything arrived. The next sync checks these files again.");
                _log.Warn($"{root}: {text}");
                _r.AddError(SyncPaths.Plain(root), text); // Ergebnis „mit Hinweisen“ statt „fertig“
            }
            return unsure;
        }

        private void SaveState()
        {
            if (_plan.Mode != SyncMode.TwoWay || _plan.StateRecords == null || _plan.StatePath == null || _plan.HasError) return;
            try
            {
                var unsure = UnsureSides();
                var state = SyncState.Build([.. _plan.StateRecords, .. _conflictRecords], a => _status[a] == Status.Done && !Unsure(_plan.Actions[a]), _plan.LeftKey, _plan.RightKey);
                // Löschungen vergisst der Stand auch dann: kam sie nicht an, taucht die Datei wieder auf; behielte er sie, löschte der nächste Lauf eine inzwischen zurückgeholte noch einmal
                bool Unsure(in SyncAction a) => a.Kind is not (SyncActionKind.Delete or SyncActionKind.DeleteDir) && (unsure[ToSide(a)] || (a.Kind == SyncActionKind.KeepBoth && (unsure[0] || unsure[1])));
                state.Save(_plan.StatePath);
                if (_c.JobId is { } id) SyncState.DeleteLegacy(Path.GetDirectoryName(_plan.StatePath)!, id, _plan.LeftKey, _plan.RightKey);
            }
            catch (Exception ex)
            {
                _r.AddError(_plan.StatePath, ex.Message);
                _log.Error(L.T($"Abgleich-Stand konnte nicht gespeichert werden: {ex.Message}", $"Could not save sync state: {ex.Message}"));
            }
        }
    }
}

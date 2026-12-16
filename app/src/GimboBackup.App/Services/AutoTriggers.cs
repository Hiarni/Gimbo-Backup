using System.Collections.Concurrent;
using System.Windows.Threading;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>
/// Automatik, die das laufende Programm braucht: Leerlauf, „Ziel angeschlossen“ und Echtzeit-Abgleich. Dazu als Rückfallebene
/// die festen Termine, falls die Windows-Aufgabe nicht lief (z. B. Aufgabenplanung gesperrt): Was seit dem letzten Termin noch
/// nicht lief, startet hier. Weil beide Wege auf „lief seit dem letzten Termin schon?“ schauen, startet nie etwas doppelt.
/// </summary>
public sealed class AutoTriggers : IDisposable
{
    private readonly MainViewModel _vm;
    private readonly Func<bool> _onBattery;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Dictionary<Guid, Watch> _watches = new();
    private readonly Dictionary<Guid, bool> _targetPresent = new();
    private readonly Dictionary<Guid, (string, string?)> _targetOf = new();

    /// <summary>Netzfreigaben („\\server\freigabe“, Netzlaufwerke) und ob sie bei der letzten fertigen Prüfung erreichbar waren.</summary>
    private static readonly ConcurrentDictionary<string, bool> _shares = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>„Ziel angeschlossen“: Ziel steckt, Lauf steht noch aus (siehe <see cref="ScheduleMath.DriveConnectedStep"/>).</summary>
    private readonly HashSet<Guid> _drivePending = new();
    private readonly DateTime _started = DateTime.Now;

    /// <summary>Verlauf und Protokolle kürzt die App beim Start, danach hier einmal am Tag (Gimbo läuft oft wochenlang).</summary>
    private DateTime _pruned = DateTime.Now;

    public AutoTriggers(MainViewModel vm, Func<bool> onBattery)
    {
        _vm = vm;
        _onBattery = onBattery;
        _timer.Tick += (_, _) => Tick();
        foreach (var j in vm.Jobs) Reset(j.Job);
        _timer.Start();
    }

    /// <summary>Nach dem Anlegen oder Bearbeiten: Beobachter und Merker der Aufgabe neu aufsetzen.</summary>
    public void Reset(BackupJob job)
    {
        if (_watches.Remove(job.Id, out var old)) old.Dispose();
        // beim Start (vorher unbekannt) gilt ein steckendes Ziel als gerade angeschlossen; der Takt startet den Lauf
        var target = ScheduleMath.DriveTarget(job);
        bool wasPresent = _targetOf.TryGetValue(job.Id, out var before) && ScheduleMath.StillPresent(_targetPresent.GetValueOrDefault(job.Id), before, target);
        _targetOf[job.Id] = target;
        DriveDue(job.Id, wasPresent, TargetPresent(job), canRun: false);
        if (job.Enabled && job.Kind == JobKind.Sync && job.Schedule.Kind == TriggerKind.RealTime)
            _watches[job.Id] = new Watch(this, job);
    }

    public void Remove(Guid id)
    {
        if (_watches.Remove(id, out var w)) w.Dispose();
        _targetPresent.Remove(id);
        _targetOf.Remove(id);
        _drivePending.Remove(id);
    }

    /// <summary>Zustand des Ziels merken; true, wenn die Aufgabe jetzt wegen „Ziel angeschlossen“ starten soll.</summary>
    private bool DriveDue(Guid id, bool wasPresent, bool present, bool canRun)
    {
        _targetPresent[id] = present;
        var (pending, run) = ScheduleMath.DriveConnectedStep(_drivePending.Contains(id), wasPresent, present, canRun);
        if (pending) _drivePending.Add(id);
        else _drivePending.Remove(id);
        return run;
    }

    // während einer Wiederherstellung startet RunJobAsync nichts; der Merker muss bis danach stehen bleiben
    private bool CanDriveRun(JobViewModel j) => j.Job.Enabled && !j.IsBusy && !_vm.RestoreWriting && j.Job.Schedule.Kind == TriggerKind.DriveConnected
        && ScheduleMath.MinGapPassed(j.Job.Schedule, DateTime.Now, j.Job.LastRun);

    private async Task RunDriveAsync(JobViewModel j)
    {
        // Wiederherstellung begann, während der Lauf in der Schlange wartete: Merker wieder setzen, sonst erst beim nächsten Anstecken
        if (await _vm.RunJobAsync(j, "drive") == null && _vm.RestoreWriting && _targetOf.ContainsKey(j.Id)) _drivePending.Add(j.Id);
    }

    private JobViewModel? Find(Guid id) => _vm.Jobs.FirstOrDefault(j => j.Id == id);

    private async void Tick()
    {
        if (_vm.ShuttingDown) return;
        await RefreshSharesAsync();
        if (_vm.ShuttingDown) return;
        var now = DateTime.Now;
        if (now - _pruned > TimeSpan.FromDays(1))
        {
            _pruned = now;
            _vm.PruneHistory();
        }
        foreach (var j in _vm.Jobs.ToList())
        {
            var job = j.Job;
            if (!job.Enabled || j.IsBusy) continue;
            var s = job.Schedule;
            var last = job.LastRun > job.Created ? job.LastRun : job.Created;
            if (ScheduleMath.IsTimed(s))
            {
                // der Windows-Aufgabe nach dem Programmstart eine Minute Vorrang lassen (sie meldet sich über die Befehlszeile)
                if (now - _started < TimeSpan.FromMinutes(1)) continue;
                if (s.NotOnBattery && _onBattery()) continue;
                if (ScheduleMath.IsDue(s, now, last, neverRan: job.LastRun <= job.Created)) _ = _vm.RunJobAsync(j, "schedule");
            }
            else if (s.Kind == TriggerKind.Idle)
            {
                if (ScheduleMath.IdleDue(s, now, UserPresence.IdleTime(), job.LastRun)
                    && UserPresence.FullscreenApp() == null && !(s.NotOnBattery && _onBattery()))
                    _ = _vm.RunJobAsync(j, "idle");
            }
            else if (s.Kind == TriggerKind.RealTime && _watches.TryGetValue(job.Id, out var w))
            {
                w.TickPending();
            }
            else if (s.Kind == TriggerKind.DriveConnected)
            {
                // neu prüfen: ein BitLocker-Stick ist beim Anstecken noch gesperrt, sein Entsperren meldet Windows nicht als
                // Laufwerksänderung. Dazu nachholen, was Mindestabstand oder laufende Aufgabe beim Anschließen verhinderten
                if (DriveDue(job.Id, _targetPresent.GetValueOrDefault(job.Id), TargetPresent(job), CanDriveRun(j))) _ = RunDriveAsync(j);
            }
        }
    }

    /// <summary>Laufwerke kamen dazu oder fielen weg: Aufgaben „wenn das Ziel angeschlossen wird“ starten.</summary>
    public void DrivesChanged()
    {
        foreach (var j in _vm.Jobs.ToList())
        {
            // Echtzeit: steckt ein Laufwerk jetzt unter einem anderen Buchstaben, dort neu beobachten (dann einmal alles vergleichen)
            if (_watches.TryGetValue(j.Id, out var w)) _ = ResetIfMovedAsync(j.Job, w);
            if (DriveDue(j.Id, _targetPresent.GetValueOrDefault(j.Id), TargetPresent(j.Job), CanDriveRun(j))) _ = RunDriveAsync(j);
        }
    }

    private async Task ResetIfMovedAsync(BackupJob job, Watch w)
    {
        // inzwischen bearbeitet oder entfernt: dann gilt der neue Beobachter
        if (await w.MovedAsync(job) && _watches.TryGetValue(job.Id, out var cur) && cur == w) Reset(job);
    }

    /// <summary>Ist das Ziel der Aufgabe erreichbar? Wechseldatenträger über die Volume-Kennung (der Buchstabe kann sich ändern).
    /// unknownShare: was eine noch nie geprüfte Netzfreigabe zählt.</summary>
    public static bool TargetPresent(BackupJob job, bool unknownShare = false)
    {
        var (path, volumeId) = ScheduleMath.DriveTarget(job);
        return DrivePresent(path, volumeId, unknownShare);
    }

    /// <summary>Steckt das Laufwerk des Ordners? Netzfreigaben nach der Prüfung des letzten Takts.</summary>
    private static bool DrivePresent(string path, string? volumeId, bool unknownShare = false)
    {
        try
        {
            // noch nie geprüft (Start, gerade angelegt): als fehlend, sonst startete „Ziel angeschlossen“ beim ausgeschalteten NAS;
            // ist die erste Prüfung erreichbar, gilt die Freigabe als eben angeschlossen
            return ScheduleMath.PathReady(path, volumeId, root => IsShare(root)
                ? _shares.TryGetValue(root, out var reachable) ? reachable : unknownShare
                : Directory.Exists(root));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Netzfreigabe „\\server\freigabe“ oder verbundenes Netzlaufwerk („Z:\“, sein Ordner hinge wie die Freigabe).</summary>
    private static bool IsShare(string root) => root.StartsWith(@"\\", StringComparison.Ordinal)
        ? !root.StartsWith(@"\\?\", StringComparison.Ordinal)
        : root.Length == 3 && root[1] == ':' && new DriveInfo(root).DriveType == DriveType.Network;

    /// <summary>Laufende Prüfung je Netzfreigabe (nur im Oberflächen-Thread): ein hängendes NAS bindet so höchstens einen Thread.</summary>
    private readonly Dictionary<string, Task> _checking = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Netzfreigaben der Aufgaben mit Echtzeit oder „Ziel angeschlossen“ prüfen. Nicht im Oberflächen-Thread und höchstens 2 s
    /// warten: ein ausgeschaltetes NAS hielte die Oberfläche sonst bei jedem Takt an. Dauert es länger (WLAN, Platten laufen an),
    /// gilt bis zum Ergebnis der alte Zustand; als „weg“ zählte es sonst beim nächsten Erfolg als neu angeschlossen.
    /// </summary>
    private async Task RefreshSharesAsync()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var j in _vm.Jobs.ToList())
        {
            var job = j.Job;
            if (!job.Enabled || job.Schedule.Kind is not (TriggerKind.RealTime or TriggerKind.DriveConnected)) continue;
            IEnumerable<string> paths = job.Kind == JobKind.Image ? [job.Image.Target] : job.Sync.Pairs.SelectMany(p => new[] { p.Source, p.Target });
            foreach (var p in paths)
                try
                {
                    if (Path.GetPathRoot(RunOverlap.LocalForm(p)) is { } r && IsShare(r)) roots.Add(r);
                }
                catch (ArgumentException)
                {
                }
        }
        var checks = new List<Task>();
        foreach (var r in roots)
        {
            if (!_checking.TryGetValue(r, out var t) || t.IsCompleted) _checking[r] = t = Task.Run(() => _shares[r] = Directory.Exists(r));
            checks.Add(t);
        }
        await Task.WhenAny(Task.WhenAll(checks), Task.Delay(TimeSpan.FromSeconds(2)));
    }

    /// <summary>Gibt es den Ordner? Nicht im Oberflächen-Thread geprüft und nach 2 s als fehlend gewertet (ausgeschaltetes NAS).</summary>
    private static async Task<bool> ExistsAsync(string dir)
    {
        try { return await Task.Run(() => Directory.Exists(dir)).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (TimeoutException) { return false; }
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (var w in _watches.Values) w.Dispose();
        _watches.Clear();
    }

    /// <summary>
    /// Beobachtet die Quellordner einer Echtzeit-Aufgabe und startet nach einer Ruhepause einen Abgleich der Änderungen. Schreibt
    /// ein Programm ständig weiter, läuft der Abgleich spätestens nach einer Höchstwartezeit; fällt ein Ordner weg (USB abgezogen,
    /// Netzwerk weg), wird er beobachtet, sobald er wieder da ist, und dann einmal alles verglichen.
    /// </summary>
    private sealed class Watch : IDisposable
    {
        private readonly AutoTriggers _owner;
        private readonly Guid _id;

        /// <summary>Beobachtete Wurzeln und ihr Beobachter (null: fehlt gerade oder fiel aus).</summary>
        private readonly Dictionary<string, FileSystemWatcher?> _watchers = new(StringComparer.OrdinalIgnoreCase);

        private readonly DispatcherTimer _quiet;
        private readonly object _lock = new();
        private HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Filter der Aufgabe: Änderungen an ausgeschlossenen Dateien (Protokolle, Zwischenspeicher) lösen nichts aus.</summary>
        private readonly GimboBackup.Core.Sync.SyncFilter _filter;

        /// <summary>Was der laufende Abgleich selbst schreibt (Pfad und Ordner darüber): keine Änderung des Benutzers.</summary>
        private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Eigene Änderungen gelten während des Laufs und bis zu diesem Zeitpunkt danach (Meldungen kommen verzögert).</summary>
        private bool _ownRunning;
        private DateTime _ownUntil;

        /// <summary>Versionsordner der Aufgabe und Gimbos eigener Ordner (vollständige Pfade); Änderungen darin lösen nichts aus.</summary>
        private readonly List<string> _ignoredRoots = new();

        /// <summary>Puffer übergelaufen oder Beobachter neu: alles vergleichen statt nur der gemeldeten Pfade.</summary>
        private bool _full = true;

        /// <summary>Ab so vielen Pfaden gleich alles vergleichen (die Menge wüchse sonst ohne Grenze).</summary>
        private const int MaxChanged = 5000;

        /// <summary>Änderungen kamen, während die Aufgabe lief: danach noch einmal.</summary>
        private bool _pending;

        /// <summary>Der Abgleich beim Start steht noch aus (der nimmt alle Änderungen mit).</summary>
        private bool _startRun = true;

        /// <summary>Ruhepause nach der letzten Änderung und Höchstwartezeit ab der ersten noch offenen Änderung.</summary>
        private TimeSpan _delay;
        private TimeSpan MaxDelay => TimeSpan.FromTicks(Math.Max(_delay.Ticks * 10, TimeSpan.FromMinutes(5).Ticks));
        private DateTime? _firstPending;

        /// <summary>Nach einem Fehlschlag: nicht vor diesem Zeitpunkt erneut (neue Änderungen schieben die Wiederholung nicht auf).</summary>
        private DateTime _retryAt;

        /// <summary>Wiederholungen nach Läufen mit Warnungen (gesperrte Dateien): höchstens ein paar, sonst läuft es endlos.</summary>
        private int _warnRetries;

        private bool _disposed;

        public Watch(AutoTriggers owner, BackupJob job)
        {
            _owner = owner;
            _id = job.Id;
            _delay = TimeSpan.FromSeconds(Math.Max(2, job.Schedule.RealTimeDelaySeconds));
            _quiet = new DispatcherTimer { Interval = _delay };
            _quiet.Tick += (_, _) => Fire();
            _filter = GimboBackup.Core.Sync.SyncFilter.Create(job.Sync.Filter);
            // Protokolle, Stand, Berichte und Aufgabenliste schreibt Gimbo selbst, auch wenn sie in einer beobachteten Quelle liegen
            _ignoredRoots.Add(AppSettings.Folder.TrimEnd('\\'));
            // Quellen beobachten, bei Zwei-Wege auch die Ziele; gewechselte Laufwerksbuchstaben (USB) über die Volume-ID auflösen
            bool twoWay = job.Sync.Mode == SyncMode.TwoWay;
            for (int i = 0; i < job.Sync.Pairs.Count; i++)
            {
                var p = job.Sync.Pairs[i];
                string src = JobPaths.Resolve(p.Source, p.SourceVolumeId), dst = JobPaths.Resolve(p.Target, p.TargetVolumeId);
                // eigene Versionsordner (auch frei benannte) sind keine Änderungen des Benutzers
                try
                {
                    _ignoredRoots.Add(GimboBackup.Core.Sync.SyncVersions.RootFor(src, job.Sync.VersionFolder, i, job.Sync.Pairs.Count, twoWay, true).TrimEnd('\\'));
                    _ignoredRoots.Add(GimboBackup.Core.Sync.SyncVersions.RootFor(dst, job.Sync.VersionFolder, i, job.Sync.Pairs.Count, twoWay, false).TrimEnd('\\'));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // leerer oder ungültiger Ordner: dann gibt es dort auch keine Versionen
                }
            }
            foreach (var r in Roots(job)) _watchers.TryAdd(r, null);
            Connect(initial: true);
            // Beim Start einmal alles vergleichen (Änderungen, während Gimbo nicht lief), etwas verzögert
            _quiet.Interval = TimeSpan.FromSeconds(60);
            _quiet.Start();
        }

        /// <summary>Zu beobachtende Wurzeln, wie sie jetzt aufgelöst werden: Quellen, bei Zwei-Wege auch Ziele.</summary>
        private static IEnumerable<string> Roots(BackupJob job) => job.Sync.Pairs.SelectMany(p => job.Sync.Mode == SyncMode.TwoWay
            ? new[] { JobPaths.Resolve(p.Source, p.SourceVolumeId), JobPaths.Resolve(p.Target, p.TargetVolumeId) }
            : [JobPaths.Resolve(p.Source, p.SourceVolumeId)]).Select(r => r.TrimEnd('\\'));

        /// <summary>
        /// Bekam ein USB-Laufwerk einen anderen Buchstaben, und sind die neuen Ordner da? Nur dann neu beobachten: beim Abziehen
        /// fällt die Auflösung auf den alten Pfad zurück, der Beobachter spränge sonst hin und her und liefe gegen eine fehlende Quelle.
        /// </summary>
        public async Task<bool> MovedAsync(BackupJob job)
        {
            var roots = Roots(job).ToList();
            if (roots.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(_watchers.Keys)) return false;
            foreach (var r in roots.Where(r => !_watchers.ContainsKey(r)).ToList())
                if (!await ExistsAsync(r.Length == 2 ? r + "\\" : r)) return false;
            return true;
        }

        private bool _connecting;

        /// <summary>Fehlende oder ausgefallene Beobachter anlegen, sobald ihr Ordner (wieder) da ist.</summary>
        private async void Connect(bool initial)
        {
            if (_connecting) return; // der nächste Takt holt Übersprungenes nach
            _connecting = true;
            bool reconnected = false;
            foreach (var root in _watchers.Keys.ToList())
            {
                if (_disposed) break;
                if (!_watchers.TryGetValue(root, out var old) || old != null) continue;
                string dir = root.Length == 2 ? root + "\\" : root;
                if (!await ExistsAsync(dir) || _disposed || !_watchers.TryGetValue(root, out old) || old != null) continue;
                try
                {
                    var w = new FileSystemWatcher(dir)
                    {
                        IncludeSubdirectories = true,
                        InternalBufferSize = 64 * 1024,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    };
                    w.Changed += (_, e) => OnChange(root, e.FullPath);
                    w.Created += (_, e) => OnChange(root, e.FullPath);
                    w.Deleted += (_, e) => OnChange(root, e.FullPath);
                    w.Renamed += (_, e) =>
                    {
                        Add(root, e.OldFullPath);
                        OnChange(root, e.FullPath);
                    };
                    w.Error += (_, _) =>
                    {
                        // Puffer übergelaufen oder Ordner weg (Laufwerk abgezogen, Netzwerk getrennt): neu verbinden, alles vergleichen
                        lock (_lock) _full = true;
                        _quiet.Dispatcher.BeginInvoke(() =>
                        {
                            if (_disposed || !_watchers.TryGetValue(root, out var cur) || cur != w) return;
                            w.Dispose();
                            _watchers[root] = null;
                            Connect(initial: false);
                        });
                        Kick();
                    };
                    w.EnableRaisingEvents = true;
                    _watchers[root] = w;
                    reconnected = true;
                }
                catch
                {
                    // Ordner nicht beobachtbar (z. B. Netzwerk ohne Rechte): beim nächsten Takt erneut versuchen
                }
            }
            _connecting = false;
            if (reconnected && !initial && !_disposed)
            {
                lock (_lock) _full = true;
                Kick();
            }
        }

        private bool Ignored(string root, string path) => IsOwn(path) ||
            path.Contains(@"\.gimbo-versionen", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".gimbo-tmp", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)
            || _ignoredRoots.Any(v => path.StartsWith(v, StringComparison.OrdinalIgnoreCase) && (path.Length == v.Length || path[v.Length] == '\\'))
            || Filtered(root, path);

        /// <summary>Liegt der Pfad in einem ausgeschlossenen Ordner oder ist die Datei selbst ausgeschlossen? Im Zweifel nein.</summary>
        private bool Filtered(string root, string path)
        {
            try
            {
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
                var parts = path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return false;
                string parent = "";
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    if (_filter.ExcludedByName(parent, parts[i], true)) return true;
                    parent = parent.Length == 0 ? parts[i] : parent + "\\" + parts[i];
                }
                bool isDir = Directory.Exists(path);
                return _filter.ExcludedByName(parent, parts[^1], isDir);
            }
            catch
            {
                return false;
            }
        }

        private bool IsOwn(string path)
        {
            lock (_lock)
            {
                if (_own.Count == 0 || (!_ownRunning && DateTime.UtcNow > _ownUntil)) return false;
                return _own.Contains(path.TrimEnd('\\'));
            }
        }

        private void NoteOwnWrite(string path)
        {
            string p = path.TrimEnd('\\');
            lock (_lock)
            {
                if (_own.Count > 20000) return;
                _own.Add(p);
                int i = p.LastIndexOf('\\');
                if (i > 0) _own.Add(p[..i]);
            }
        }

        private void Add(string root, string path)
        {
            if (Ignored(root, path)) return;
            lock (_lock)
            {
                if (_changed.Count < MaxChanged) _changed.Add(path);
                else _full = true;
            }
        }

        private void OnChange(string root, string path)
        {
            if (Ignored(root, path)) return;
            lock (_lock)
            {
                if (_changed.Count < MaxChanged) _changed.Add(path);
                else _full = true;
            }
            Kick();
        }

        /// <summary>
        /// Neue Änderung: Ruhepause neu beginnen, aber höchstens bis zur Höchstwartezeit ab der ersten offenen Änderung
        /// (sonst schöbe ein Programm, das alle paar Sekunden schreibt, den Abgleich ewig auf).
        /// </summary>
        private void Kick() => _quiet.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || _startRun) return;
            var now = DateTime.UtcNow;
            if (now < _retryAt) return; // Wiederholung nach einem Fehlschlag steht schon an und nimmt alles mit
            _firstPending ??= now;
            _quiet.Stop();
            if (now - _firstPending.Value >= MaxDelay)
            {
                Fire();
                return;
            }
            _quiet.Interval = _delay;
            _quiet.Start();
        });

        /// <summary>Alle 30 Sekunden: ausgefallene Beobachter neu verbinden, nach einem Lauf liegengebliebene Änderungen abgleichen.</summary>
        public void TickPending()
        {
            if (_disposed) return;
            Connect(initial: false);
            if (_pending) Fire();
        }

        private void Fire()
        {
            _quiet.Stop();
            if (_disposed) return;
            _startRun = false;
            var job = _owner.Find(_id);
            if (job == null) return;
            _delay = TimeSpan.FromSeconds(Math.Max(2, job.Job.Schedule.RealTimeDelaySeconds));
            if (job.IsBusy)
            {
                _pending = true;
                return;
            }
            // Kein Paar hat Quelle und Ziel angeschlossen: warten statt alle fünf Minuten fehlschlagen (Verlauf, Bericht);
            // der 30-s-Takt prüft erneut und gleicht ab, sobald das Laufwerk wieder steckt
            if (!job.Job.Sync.Pairs.Any(p => DrivePresent(p.Source, p.SourceVolumeId) && DrivePresent(p.Target, p.TargetVolumeId)))
            {
                _pending = true;
                _firstPending = null;
                return;
            }
            HashSet<string> paths;
            bool full;
            lock (_lock)
            {
                paths = _changed;
                full = _full || paths.Count > MaxChanged;
                _changed = new(StringComparer.OrdinalIgnoreCase);
                _full = false;
            }
            _firstPending = null;
            _retryAt = default;
            if (!full && paths.Count == 0 && !_pending) return;
            _pending = false;
            _ = RunAsync(job, full ? null : paths);
        }

        private async Task RunAsync(JobViewModel job, IReadOnlyCollection<string>? paths)
        {
            lock (_lock)
            {
                _own.Clear();
                _ownRunning = true;
            }
            RunResult? result;
            try
            {
                result = await _owner._vm.RunJobAsync(job, "realtime", paths, NoteOwnWrite);
            }
            finally
            {
                lock (_lock)
                {
                    _ownRunning = false;
                    _ownUntil = DateTime.UtcNow.AddSeconds(3);
                }
            }
            if (_disposed) return; // Aufgabe inzwischen geändert oder entfernt: der neue Beobachter übernimmt
            if (result == null || !result.Outcome.IsOk())
            {
                // Lauf nicht gelungen oder gar nicht gestartet: die gemeldeten Änderungen wären sonst verloren. Beim nächsten
                // Mal alles vergleichen, nach einem Fehler (z. B. Ziel nicht angeschlossen) frühestens in fünf Minuten
                lock (_lock) _full = true;
                if (result is { Outcome: RunOutcome.Failed }) RetryLater();
                else if (result == null) _pending = true;
                return;
            }
            if (result.Outcome == RunOutcome.Warning && _warnRetries < 3)
            {
                // Einzelne Dateien gingen nicht (z. B. gerade gesperrt): später noch einmal alles vergleichen, sonst bliebe deren
                // letzte Fassung liegen, bis zufällig wieder etwas geändert wird
                _warnRetries++;
                lock (_lock) _full = true;
                RetryLater();
                return;
            }
            if (result.Outcome != RunOutcome.Warning) _warnRetries = 0;
            // während des Laufs eingegangene Änderungen gleich hinterher
            bool more;
            lock (_lock) more = _changed.Count > 0 || _full;
            if (more) Kick();
        }

        private void RetryLater()
        {
            if (_disposed) return;
            _quiet.Stop();
            _retryAt = DateTime.UtcNow.AddMinutes(5);
            _quiet.Interval = TimeSpan.FromMinutes(5);
            _quiet.Start();
        }

        public void Dispose()
        {
            _disposed = true;
            _quiet.Stop();
            foreach (var w in _watchers.Values) w?.Dispose();
            _watchers.Clear();
        }
    }
}

using System.Collections.Concurrent;
using System.Windows.Threading;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Leerlauf, „Ziel angeschlossen“, Echtzeit und als Rückfallebene feste Termine, falls die Windows-Aufgabe nicht lief; beide Wege prüfen „lief seit dem letzten Termin?“, nie doppelt.</summary>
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

    // während einer Wiederherstellung oder dem Löschen eines Stands startet RunJobAsync nichts; der Merker muss bis danach stehen bleiben
    private bool CanDriveRun(JobViewModel j) => j.Job.Enabled && !j.IsBusy && !_vm.RestoreWriting && !_vm.IsDeletingSnapshot(j) && j.Job.Schedule.Kind == TriggerKind.DriveConnected
        && ScheduleMath.DriveGapPassed(j.Job, DateTime.Now);

    private async Task RunDriveAsync(JobViewModel j)
    {
        // Wiederherstellung oder Löschen eines Stands begann, während der Lauf in der Schlange wartete: Merker wieder setzen, sonst erst beim nächsten Anstecken
        if (await _vm.RunJobAsync(j, "drive") == null && (_vm.RestoreWriting || _vm.IsDeletingSnapshot(j)) && _targetOf.ContainsKey(j.Id)) _drivePending.Add(j.Id);
    }

    private JobViewModel? Find(Guid id) => _vm.Jobs.FirstOrDefault(j => j.Id == id);

    private async void Tick()
    {
        if (_vm.ShuttingDown) return;
        await RefreshSharesAsync();
        if (_vm.ShuttingDown) return;
        // .NET merkt sich die Zeitzone: nach einer Reise liefe sonst alles nach der alten Ortszeit
        TimeZoneInfo.ClearCachedData();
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
            if (ScheduleMath.IsTimed(s))
            {
                // der Windows-Aufgabe nach dem Programmstart eine Minute Vorrang lassen (sie meldet sich über die Befehlszeile)
                if (now - _started < TimeSpan.FromMinutes(1)) continue;
                if (s.NotOnBattery && _onBattery()) continue;
                if (ScheduleMath.IsDue(job, now)) _ = _vm.RunJobAsync(j, "schedule");
            }
            else if (s.Kind == TriggerKind.Idle)
            {
                if (ScheduleMath.IdleDue(s, now, UserPresence.IdleTime(), job.LastRun)
                    && UserPresence.FullscreenApp() == null && !(s.NotOnBattery && _onBattery()))
                    _ = _vm.RunJobAsync(j, "idle");
            }
            else if (s.Kind == TriggerKind.RealTime && _watches.TryGetValue(job.Id, out var w))
            {
                w.TickPending(Overdue.Is(job, now));
            }
            else if (s.Kind == TriggerKind.DriveConnected)
            {
                // neu prüfen: ein BitLocker-Stick ist beim Anstecken noch gesperrt, sein Entsperren meldet Windows nicht; dazu nachholen, was Mindestabstand oder laufende Aufgabe verhinderten
                if (DriveDue(job.Id, _targetPresent.GetValueOrDefault(job.Id), TargetPresent(job), CanDriveRun(j))) _ = RunDriveAsync(j);
            }
        }
        // erst nach den Auslösern: was gerade nachgeholt wird, ist nicht überfällig
        if (now - _started >= TimeSpan.FromMinutes(2)) _vm.RemindStale(now);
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

    /// <summary>Ist das Ziel erreichbar? Wechseldatenträger über die Volume-Kennung.</summary>
    public static bool TargetPresent(BackupJob job)
    {
        var (path, volumeId) = ScheduleMath.DriveTarget(job);
        return DrivePresent(path, volumeId);
    }

    /// <summary>Steckt das Laufwerk des Ordners? Netzfreigaben nach der Prüfung des letzten Takts.</summary>
    private static bool DrivePresent(string path, string? volumeId)
    {
        try
        {
            // nie geprüft: als fehlend, sonst startete „Ziel angeschlossen“ beim ausgeschalteten NAS; die erste erfolgreiche Prüfung gilt als Anschließen
            return ScheduleMath.PathReady(path, volumeId, root => IsShare(root)
                ? _shares.GetValueOrDefault(root)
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

    /// <summary>Netzfreigaben nicht im Oberflächen-Thread und höchstens 2 s prüfen (ausgeschaltetes NAS); dauert es länger, gilt der alte Zustand, sonst zählte der nächste Erfolg als neu angeschlossen.</summary>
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

    /// <summary>Echtzeit: nach einer Ruhepause, spätestens nach der Höchstwartezeit abgleichen; ein weggefallener Ordner wird beobachtet, sobald er wieder da ist, dann alles vergleichen.</summary>
    private sealed class Watch : IDisposable
    {
        private readonly AutoTriggers _owner;
        private readonly Guid _id;

        /// <summary>Beobachtete Wurzeln und ihr Beobachter (null: fehlt gerade oder fiel aus).</summary>
        private readonly Dictionary<string, FileSystemWatcher?> _watchers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Lässt den Beobachter los, sobald Windows das Laufwerk auswerfen will.</summary>
        private readonly Dictionary<string, GimboBackup.Core.Disks.RemovalNotice> _notices = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Zum Auswerfen losgelassen: erst nach diesem Zeitpunkt wieder beobachten, sonst hielte der Beobachter das Laufwerk gleich wieder fest.</summary>
        private readonly Dictionary<string, DateTime> _releasedUntil = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Zwei-Wege: linke und rechte Wurzel je Paar.</summary>
        private readonly List<(string Left, string Right)> _pairs = new();

        private readonly DispatcherTimer _quiet;
        private readonly object _lock = new();

        /// <summary>Filter der Aufgabe: Änderungen an ausgeschlossenen Dateien (Protokolle, Zwischenspeicher) lösen nichts aus.</summary>
        private readonly GimboBackup.Core.Sync.SyncFilter _filter;

        /// <summary>Was der laufende Abgleich selbst schreibt (Pfad und Ordner darüber): keine Änderung des Benutzers.</summary>
        private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Meldungen zu eigenen Pfaden während des Laufs.</summary>
        private readonly HashSet<string> _ownHits = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Eigene Änderungen gelten während des Laufs und bis zu diesem Zeitpunkt danach (Meldungen kommen verzögert).</summary>
        private bool _ownRunning;
        private DateTime _ownUntil;

        /// <summary>Versionsordner der Aufgabe und Gimbos eigener Ordner (vollständige Pfade); Änderungen darin lösen nichts aus.</summary>
        private readonly List<string> _ignoredRoots = new();

        /// <summary>Etwas hat sich geändert (oder Beobachter neu, Puffer übergelaufen): der Abgleich vergleicht ohnehin immer alles.</summary>
        private bool _dirty = true;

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

        /// <summary>Wann zuletzt nur wegen der Überfälligkeit verglichen wurde (höchstens einmal am Tag, sonst startete ein abgebrochener Lauf gleich wieder).</summary>
        private DateTime _overdueCheck;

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
            var skipped = owner._vm.Settings.ExcludedFoldersNow(JobPaths.Resolve);
            for (int i = 0; i < job.Sync.Pairs.Count; i++)
            {
                var p = job.Sync.Pairs[i];
                string src = JobPaths.Resolve(p.Source, p.SourceVolumeId), dst = JobPaths.Resolve(p.Target, p.TargetVolumeId);
                if (twoWay) _pairs.Add((src, dst));
                // ausgelassene Ordner: was sich dort ändert, gleicht kein Lauf ab
                foreach (var rel in GimboBackup.Core.Sync.FolderExclusions.ForPair(job.Sync.Filter.ExcludeFolders, skipped, twoWay, p, src, dst))
                {
                    _ignoredRoots.Add(Path.Combine(src, rel));
                    if (twoWay) _ignoredRoots.Add(Path.Combine(dst, rel));
                }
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

        /// <summary>Nur neu beobachten, wenn ein USB-Laufwerk einen anderen Buchstaben bekam und die neuen Ordner da sind; sonst spränge der Beobachter beim Abziehen hin und her.</summary>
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
                if (_releasedUntil.TryGetValue(root, out var until) && DateTime.UtcNow < until) continue;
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
                        lock (_lock) _dirty = true;
                        _quiet.Dispatcher.BeginInvoke(() =>
                        {
                            if (_disposed || !_watchers.TryGetValue(root, out var cur) || cur != w) return;
                            w.Dispose();
                            Forget(root);
                            Connect(initial: false);
                        });
                        Kick();
                    };
                    w.EnableRaisingEvents = true;
                    _watchers[root] = w;
                    // nur lokale Laufwerke melden ein Auswerfen; ein Netzpfad könnte hier hängen
                    if (!IsShare(Path.GetPathRoot(dir) ?? dir) && GimboBackup.Core.Disks.RemovalNotice.Register(dir, () => Release(root, w)) is { } notice) _notices[root] = notice;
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
                lock (_lock) _dirty = true;
                Kick();
            }
        }

        /// <summary>Auf einem Thread von Windows: Beobachter sofort schließen. Bleibt das Laufwerk doch da, verbindet ihn der 30-s-Takt neu.</summary>
        private void Release(string root, FileSystemWatcher w)
        {
            w.Dispose();
            lock (_lock) _dirty = true;
            _quiet.Dispatcher.BeginInvoke(() =>
            {
                if (_disposed || !_watchers.TryGetValue(root, out var cur) || cur != w) return;
                _releasedUntil[root] = DateTime.UtcNow.AddSeconds(20);
                Forget(root);
            });
        }

        private void Forget(string root)
        {
            _watchers[root] = null;
            if (_notices.Remove(root, out var n)) n.Dispose();
        }

        private bool Ignored(string root, string path) =>
            path.Contains(@"\.gimbo-versionen", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".gimbo-tmp", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)
            || _ignoredRoots.Any(v => path.StartsWith(v, StringComparison.OrdinalIgnoreCase) && (path.Length == v.Length || path[v.Length] == '\\'))
            || IsOwn(path) // erst hier: Versionsordner gibt es nur auf einer Seite, sie dürfen nicht als eigene Treffer zählen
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
                if (!_own.Contains(path.TrimEnd('\\'))) return false;
                // nach dem Lauf prüfen: hat der Benutzer dieselbe Datei inzwischen selbst geändert?
                if (_ownHits.Count < 20000) _ownHits.Add(path.TrimEnd('\\'));
                return true;
            }
        }

        /// <summary>Hat jemand anderes eine eben selbst geschriebene Datei geändert oder gelöscht? Die Seiten nur nach einem ganz gelungenen Lauf vergleichen: ausgelassene Dateien fehlen sonst immer auf einer.</summary>
        private bool ChangedByUser(string[] hits, DateTime startUtc, bool complete) => GimboBackup.Core.Sync.OwnWriteCheck.ChangedSince(hits, startUtc)
            || (complete && GimboBackup.Core.Sync.OwnWriteCheck.MissingOnOneSide(hits, _pairs));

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
            lock (_lock) _dirty = true;
        }

        private void OnChange(string root, string path)
        {
            if (Ignored(root, path)) return;
            lock (_lock) _dirty = true;
            Kick();
        }

        /// <summary>Ruhepause neu beginnen, höchstens bis zur Höchstwartezeit ab der ersten offenen Änderung (sonst schöbe ein ständig schreibendes Programm ewig auf).</summary>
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
        public void TickPending(bool overdue)
        {
            if (_disposed) return;
            Connect(initial: false);
            // lange nichts geändert, also auch lange kein Lauf: einmal alles vergleichen, statt grundlos als überfällig zu gelten
            if (overdue && !_startRun && DateTime.UtcNow - _overdueCheck >= Overdue.RemindEvery)
            {
                _overdueCheck = DateTime.UtcNow;
                _pending = true;
            }
            if (_pending && DateTime.UtcNow >= _retryAt) Fire(); // nach einem Fehlschlag die fünf Minuten abwarten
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
            // kein Paar mit Quelle und Ziel angeschlossen: warten statt alle fünf Minuten fehlschlagen; der 30-s-Takt gleicht ab, sobald das Laufwerk steckt
            if (!job.Job.Sync.Pairs.Any(p => DrivePresent(p.Source, p.SourceVolumeId) && DrivePresent(p.Target, p.TargetVolumeId)))
            {
                _pending = true;
                _firstPending = null;
                return;
            }
            bool dirty;
            lock (_lock)
            {
                dirty = _dirty;
                _dirty = false;
            }
            _firstPending = null;
            _retryAt = default;
            if (!dirty && !_pending) return;
            _pending = false;
            _ = RunAsync(job);
        }

        private async Task RunAsync(JobViewModel job)
        {
            lock (_lock)
            {
                _own.Clear();
                _ownHits.Clear();
                _ownRunning = true;
            }
            DateTime started = DateTime.UtcNow;
            RunResult? result;
            try
            {
                result = await _owner._vm.RunJobAsync(job, "realtime", NoteOwnWrite);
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
            string[] hits;
            lock (_lock)
            {
                hits = [.. _ownHits];
                _ownHits.Clear();
            }
            bool complete = result?.Outcome == RunOutcome.Success;
            if (hits.Length > 0 && await Task.Run(() => ChangedByUser(hits, started, complete))) lock (_lock) _dirty = true;
            _ = CheckLateHitsAsync(started, complete);
            if (_disposed) return;
            if (result == null || !result.Outcome.IsOk())
            {
                // nicht gelungen: beim nächsten Mal alles vergleichen, sonst gingen die Änderungen verloren; nach einem Fehler frühestens in fünf Minuten
                lock (_lock) _dirty = true;
                if (result is { Outcome: RunOutcome.Failed }) RetryLater();
                else if (result == null) _pending = true;
                return;
            }
            if (result.Outcome == RunOutcome.Warning && _warnRetries < 3)
            {
                // einzelne Dateien gesperrt: später noch einmal alles vergleichen, sonst bliebe deren letzte Fassung liegen
                _warnRetries++;
                lock (_lock) _dirty = true;
                RetryLater();
                return;
            }
            if (result.Outcome != RunOutcome.Warning) _warnRetries = 0;
            // während des Laufs eingegangene Änderungen gleich hinterher
            bool more;
            lock (_lock) more = _dirty;
            if (more) Kick();
        }

        /// <summary>Meldungen zu eigenen Dateien kommen bis drei Sekunden nach dem Lauf nach und werden so lange übergangen: danach nachsehen, ob eine davon doch vom Benutzer stammt.</summary>
        private async Task CheckLateHitsAsync(DateTime started, bool complete)
        {
            await Task.Delay(TimeSpan.FromSeconds(3.5));
            string[] hits;
            lock (_lock)
            {
                if (_disposed || _ownRunning) return; // der nächste Lauf nimmt ohnehin alles mit
                hits = [.. _ownHits];
                _ownHits.Clear();
            }
            if (hits.Length == 0 || !await Task.Run(() => ChangedByUser(hits, started, complete))) return;
            lock (_lock) _dirty = true;
            Kick();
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
            foreach (var n in _notices.Values) n.Dispose();
            _notices.Clear();
        }
    }
}

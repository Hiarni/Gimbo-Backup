using System.Windows.Threading;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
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
    private readonly DateTime _started = DateTime.Now;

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
        Remove(job.Id);
        _targetPresent[job.Id] = TargetPresent(job);
        if (job.Enabled && job.Kind == JobKind.Sync && job.Schedule.Kind == TriggerKind.RealTime)
            _watches[job.Id] = new Watch(this, job);
    }

    public void Remove(Guid id)
    {
        if (_watches.Remove(id, out var w)) w.Dispose();
        _targetPresent.Remove(id);
    }

    private JobViewModel? Find(Guid id) => _vm.Jobs.FirstOrDefault(j => j.Id == id);

    private void Tick()
    {
        if (_vm.ShuttingDown) return;
        var now = DateTime.Now;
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
                if (ScheduleMath.IsDue(s, now, last)) _ = _vm.RunJobAsync(j, "schedule");
            }
            else if (s.Kind == TriggerKind.Idle)
            {
                if (UserPresence.IdleTime() >= TimeSpan.FromMinutes(s.IdleMinutes) && ScheduleMath.MinGapPassed(s, now, job.LastRun)
                    && UserPresence.FullscreenApp(null) == null && !(s.NotOnBattery && _onBattery()))
                    _ = _vm.RunJobAsync(j, "idle");
            }
            else if (s.Kind == TriggerKind.RealTime && _watches.TryGetValue(job.Id, out var w))
            {
                w.TickPending();
            }
        }
    }

    /// <summary>Laufwerke kamen dazu oder fielen weg: Aufgaben „wenn das Ziel angeschlossen wird“ starten.</summary>
    public void DrivesChanged()
    {
        foreach (var j in _vm.Jobs.ToList())
        {
            bool now = TargetPresent(j.Job);
            bool before = _targetPresent.TryGetValue(j.Id, out var b) && b;
            _targetPresent[j.Id] = now;
            if (!now || before || !j.Job.Enabled || j.IsBusy || j.Job.Schedule.Kind != TriggerKind.DriveConnected) continue;
            if (!ScheduleMath.MinGapPassed(j.Job.Schedule, DateTime.Now, j.Job.LastRun)) continue;
            _ = _vm.RunJobAsync(j, "drive");
        }
    }

    /// <summary>Ist das Ziel der Aufgabe erreichbar? Wechseldatenträger über die Volume-Kennung (der Buchstabe kann sich ändern).</summary>
    public static bool TargetPresent(BackupJob job)
    {
        try
        {
            string? volumeId = job.Kind == JobKind.Image ? job.Image.TargetVolumeId : job.Sync.Pairs.FirstOrDefault()?.TargetVolumeId;
            if (!string.IsNullOrEmpty(volumeId)) return Directory.Exists(volumeId);
            string target = job.Kind == JobKind.Image ? job.Image.Target : job.Sync.Pairs.FirstOrDefault()?.Target ?? "";
            if (target.StartsWith(@"\\", StringComparison.Ordinal)) return true; // Netzwerk: nicht über Laufwerke erkennbar
            string? root = Path.GetPathRoot(target);
            return !string.IsNullOrEmpty(root) && Directory.Exists(root);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (var w in _watches.Values) w.Dispose();
        _watches.Clear();
    }

    /// <summary>Beobachtet die Quellordner einer Echtzeit-Aufgabe und startet nach einer Ruhepause einen Abgleich der Änderungen.</summary>
    private sealed class Watch : IDisposable
    {
        private readonly AutoTriggers _owner;
        private readonly Guid _id;
        private readonly List<FileSystemWatcher> _watchers = new();
        private readonly DispatcherTimer _quiet;
        private readonly object _lock = new();
        private HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Was der laufende Abgleich selbst schreibt (Pfad und Ordner darüber): keine Änderung des Benutzers.</summary>
        private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Eigene Änderungen gelten während des Laufs und bis zu diesem Zeitpunkt danach (Meldungen kommen verzögert).</summary>
        private bool _ownRunning;
        private DateTime _ownUntil;

        /// <summary>Versionsordner der Aufgabe (vollständige Pfade); Änderungen darin lösen nichts aus.</summary>
        private readonly List<string> _versionRoots = new();

        /// <summary>Puffer übergelaufen oder Beobachter neu: alles vergleichen statt nur der gemeldeten Pfade.</summary>
        private bool _full = true;

        /// <summary>Änderungen kamen, während die Aufgabe lief: danach noch einmal.</summary>
        private bool _pending;

        /// <summary>Der Abgleich beim Start steht noch aus (der nimmt alle Änderungen mit).</summary>
        private bool _startRun = true;

        public Watch(AutoTriggers owner, BackupJob job)
        {
            _owner = owner;
            _id = job.Id;
            _quiet = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(2, job.Schedule.RealTimeDelaySeconds)) };
            _quiet.Tick += (_, _) => Fire();
            // Quellen beobachten, bei Zwei-Wege auch die Ziele; gewechselte Laufwerksbuchstaben (USB) über die Volume-ID auflösen
            var roots = new List<string>();
            bool twoWay = job.Sync.Mode == SyncMode.TwoWay;
            for (int i = 0; i < job.Sync.Pairs.Count; i++)
            {
                var p = job.Sync.Pairs[i];
                string src = JobPaths.Resolve(p.Source, p.SourceVolumeId), dst = JobPaths.Resolve(p.Target, p.TargetVolumeId);
                roots.Add(src);
                if (twoWay) roots.Add(dst);
                // eigene Versionsordner (auch frei benannte) sind keine Änderungen des Benutzers
                try
                {
                    _versionRoots.Add(GimboBackup.Core.Sync.SyncVersions.RootFor(src, job.Sync.VersionFolder, i, job.Sync.Pairs.Count, twoWay, true).TrimEnd('\\'));
                    _versionRoots.Add(GimboBackup.Core.Sync.SyncVersions.RootFor(dst, job.Sync.VersionFolder, i, job.Sync.Pairs.Count, twoWay, false).TrimEnd('\\'));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // leerer oder ungültiger Ordner: dann gibt es dort auch keine Versionen
                }
            }
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    var w = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        InternalBufferSize = 64 * 1024,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    };
                    w.Changed += OnChange;
                    w.Created += OnChange;
                    w.Deleted += OnChange;
                    w.Renamed += (s, e) =>
                    {
                        Add(e.OldFullPath);
                        OnChange(s, e);
                    };
                    w.Error += (_, _) =>
                    {
                        lock (_lock) _full = true;
                        Kick();
                    };
                    w.EnableRaisingEvents = true;
                    _watchers.Add(w);
                }
                catch
                {
                    // Ordner nicht beobachtbar (z. B. Netzwerk ohne Rechte): dann bleibt der Abgleich beim nächsten Start
                }
            }
            // Beim Start einmal alles vergleichen (Änderungen, während Gimbo nicht lief), etwas verzögert
            _quiet.Interval = TimeSpan.FromSeconds(60);
            _quiet.Start();
        }

        private bool Ignored(string path) => IsOwn(path) ||
            path.Contains(@"\.gimbo-versionen", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".gimbo-tmp", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)
            || _versionRoots.Any(v => path.StartsWith(v, StringComparison.OrdinalIgnoreCase) && (path.Length == v.Length || path[v.Length] == '\\'));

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

        private void Add(string path)
        {
            if (Ignored(path)) return;
            lock (_lock) _changed.Add(path);
        }

        private void OnChange(object sender, FileSystemEventArgs e)
        {
            if (Ignored(e.FullPath)) return;
            Add(e.FullPath);
            Kick();
        }

        private void Kick() => _quiet.Dispatcher.BeginInvoke(() =>
        {
            if (_startRun) return;
            _quiet.Stop();
            _quiet.Start();
        });

        public void TickPending()
        {
            if (_pending) Fire();
        }

        private void Fire()
        {
            _quiet.Stop();
            _startRun = false;
            var job = _owner.Find(_id);
            if (job == null) return;
            var delay = TimeSpan.FromSeconds(Math.Max(2, job.Job.Schedule.RealTimeDelaySeconds));
            if (_quiet.Interval != delay) _quiet.Interval = delay;
            if (job.IsBusy)
            {
                _pending = true;
                return;
            }
            HashSet<string> paths;
            bool full;
            lock (_lock)
            {
                paths = _changed;
                full = _full || paths.Count > 5000;
                _changed = new(StringComparer.OrdinalIgnoreCase);
                _full = false;
            }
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
            if (result is not { Outcome: RunOutcome.Success or RunOutcome.Warning })
            {
                // Lauf nicht gelungen oder gar nicht gestartet: die gemeldeten Änderungen wären sonst verloren. Beim nächsten
                // Mal alles vergleichen, nach einem Fehler (z. B. Ziel nicht angeschlossen) frühestens in fünf Minuten
                lock (_lock) _full = true;
                if (result is { Outcome: RunOutcome.Failed })
                {
                    _quiet.Stop();
                    _quiet.Interval = TimeSpan.FromMinutes(5);
                    _quiet.Start();
                }
                else if (result == null) _pending = true;
                return;
            }
            // während des Laufs eingegangene Änderungen gleich hinterher
            bool more;
            lock (_lock) more = _changed.Count > 0 || _full;
            if (more) Kick();
        }

        public void Dispose()
        {
            _quiet.Stop();
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
        }
    }
}

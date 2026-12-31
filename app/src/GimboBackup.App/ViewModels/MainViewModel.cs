using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.ViewModels;

/// <summary>Ende eines Laufs (für Danach-Aktion, Beenden nach Zeitplan-Start und die Befehlszeile); Started ist leer, wenn er die Warteschlange verließ, ohne zu laufen.</summary>
public sealed record RunFinished(JobViewModel Job, RunResult Result, string Trigger, DateTime Started, bool QueueEmpty);

/// <summary>Aufgaben, Läufe (Warteschlange, Pause, Abbruch), Übersicht und Navigation; der Rest steht in den Teildateien.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly DispatcherTimer _clock;

    public MainViewModel(AppSettings settings, bool demo, IJobExecutor executor, IBackupCatalog catalog, IMachine machine)
    {
        Settings = settings;
        Demo = demo;
        Executor = executor;
        Catalog = catalog;
        Machine = machine;
        foreach (var j in demo ? Services.Demo.Jobs() : JobStore.Load())
            Jobs.Add(new JobViewModel(this, j));
        SelectedJob = Jobs.FirstOrDefault(j => j.Id == settings.LastJob) ?? Jobs.FirstOrDefault();
        RunHistory.Changed += () => App.Current?.Dispatcher.BeginInvoke(OnHistoryChanged);
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        LoadHistory();
        RefreshOverview();
        _ = LoadStatsAsync();
    }

    public AppSettings Settings { get; }

    /// <summary>Beispieldaten, es wird nichts gesichert oder geändert.</summary>
    public bool Demo { get; }

    public IJobExecutor Executor { get; }

    public IBackupCatalog Catalog { get; }

    public IMachine Machine { get; }

    public string ExePath { get; init; } = "";

    /// <summary>Das Programm wird beendet: keine neuen Läufe mehr.</summary>
    public bool ShuttingDown { get; set; }

    public ObservableCollection<JobViewModel> Jobs { get; } = new();

    [ObservableProperty] private JobViewModel? _selectedJob;

    partial void OnSelectedJobChanged(JobViewModel? value)
    {
        if (value != null) Settings.LastJob = value.Id;
    }

    public bool HasJobs => Jobs.Count > 0;

    /// <summary>Angezeigte Seite des Hauptfensters (overview, jobs, history, reports …); setzt MainWindow.ShowPage.</summary>
    public string Page { get; set; } = "overview";

    public event Action<string>? NavigateRequested;

    public event Action<Notice>? Notify;

    public event Action<RunFinished>? RunCompleted;

    /// <summary>Öffnet den Editor. Argument null: neue Aufgabe (optional mit Vorauswahl). Rückgabe: gespeicherte Fassung oder null.</summary>
    public Func<BackupJob?, string?, BackupJob?>? EditDialog { get; set; }

    public Action? ApplyTheme { get; set; }

    public Action? ApplySidebar { get; set; }

    public Action? ApplyStartOptions { get; set; }

    public Func<bool, Task>? CheckUpdate { get; set; }

    public Func<Task>? InstallUpdate { get; set; }

    public Action? RestartApp { get; set; }

    internal void Raise(Notice n) => Notify?.Invoke(n);

    [RelayCommand]
    private void Navigate(string page) => NavigateRequested?.Invoke(page);

    [RelayCommand]
    private void NewJob(string? preset)
    {
        var job = EditDialog?.Invoke(null, preset);
        if (job == null) return;
        var vm = new JobViewModel(this, job);
        Jobs.Add(vm);
        SaveJobs();
        ApplyWindowsTask(job);
        // Auslöser der App (Echtzeit, Laufwerk, Leerlauf) gleich einrichten, nicht erst beim nächsten Start
        Triggers?.Reset(job);
        OnPropertyChanged(nameof(HasJobs));
        ShowJob(vm);
        RefreshOverview();
        _ = LoadStatsAsync();
    }

    /// <summary>Editor öffnen und Änderungen übernehmen; false, wenn abgebrochen.</summary>
    public bool EditJob(JobViewModel j)
    {
        var job = EditDialog?.Invoke(JobStore.Clone(j.Job), null);
        if (job == null) return false;
        // Laufzeitwerte (letzter Lauf) bleiben aus der aktuellen Fassung, der Editor ändert nur die Einstellungen
        job.LastRun = j.Job.LastRun;
        job.LastSuccess = j.Job.LastSuccess;
        job.LastOutcome = j.Job.LastOutcome;
        job.LastSummary = j.Job.LastSummary;
        job.OverdueNotified = j.Job.OverdueNotified;
        // anderes Ziel: die Zahlen des alten gelten nicht mehr, auch wenn das neue gerade nicht lesbar ist
        if (!job.Image.Target.Equals(j.Job.Image.Target, StringComparison.OrdinalIgnoreCase) || job.Image.TargetVolumeId != j.Job.Image.TargetVolumeId)
            (j.SnapshotCount, j.StoredBytes, j.StatsProblem) = (0, 0, null);
        j.Update(job);
        SaveJobs();
        _ = Task.Run(() => GimboBackup.Core.Sync.SyncState.DeleteOrphans(GimboBackup.Core.Sync.SyncState.DefaultFolder, job, JobPaths.Resolve));
        ApplyWindowsTask(job);
        Triggers?.Reset(job);
        RefreshOverview();
        _ = LoadStatsAsync();
        return true;
    }

    public void DuplicateJob(JobViewModel j)
    {
        var copy = JobStore.Clone(j.Job);
        copy.Id = Guid.NewGuid();
        string name = L.T($"{j.Name} (Kopie)", $"{j.Name} (copy)");
        copy.Name = name;
        for (int n = 2; Jobs.Any(x => x.Name.Equals(copy.Name, StringComparison.CurrentCultureIgnoreCase)); n++) copy.Name = $"{name} {n}";
        copy.Enabled = false;
        copy.Created = DateTime.Now;
        copy.LastRun = default;
        copy.LastSuccess = default;
        copy.LastOutcome = null;
        copy.LastSummary = "";
        copy.OverdueNotified = default;
        var vm = new JobViewModel(this, copy);
        Jobs.Insert(Jobs.IndexOf(j) + 1, vm);
        SaveJobs();
        SelectedJob = vm;
        RefreshOverview();
        // gleiche Ordner wie das Original: gleich zum Anpassen öffnen (der Editor meldet die Überschneidung)
        if (EditJob(vm)) return;
        // abgebrochen: die Kopie mit denselben Ordnern bliebe sonst stehen und sperrte das Speichern des Originals
        Jobs.Remove(vm);
        SaveJobs();
        SelectedJob = j;
        RefreshOverview();
    }

    public void DeleteJob(JobViewModel j)
    {
        if (j.IsBusy)
        {
            Dialog.Info(L.T("Die Aufgabe läuft gerade. Bitte erst anhalten.", "The task is running. Please stop it first."));
            return;
        }
        string extra = j.IsImage
            ? L.T("\n\nDie Sicherungsstände auf dem Ziel bleiben erhalten und lassen sich weiter wiederherstellen.", "\n\nThe backups on the target are kept and can still be restored.")
            : L.T("\n\nDie Dateien im Ziel bleiben erhalten.", "\n\nThe files in the target are kept.");
        if (!Dialog.Ask(L.T($"Aufgabe „{j.Name}“ löschen?", $"Delete task “{j.Name}”?") + extra, DialogKind.Question, defaultNo: true)) return;
        // während der Rückfrage kann sie gestartet sein (Zeitplan, Echtzeit, Laufwerk)
        if (j.IsBusy || !Jobs.Contains(j))
        {
            if (j.IsBusy) Dialog.Info(L.T("Die Aufgabe läuft gerade. Bitte erst anhalten.", "The task is running. Please stop it first."));
            return;
        }
        int i = Jobs.IndexOf(j);
        Jobs.Remove(j);
        SaveJobs();
        Triggers?.Remove(j.Id);
        if (!Demo)
        {
            RunOnTasks(() => WindowsTasks.RemoveJob(j.Id));
            DeleteJobFiles(j.Id);
        }
        if (SelectedJob == j) SelectedJob = Jobs.Count == 0 ? null : Jobs[Math.Clamp(i, 0, Jobs.Count - 1)];
        OnPropertyChanged(nameof(HasJobs));
        _ = LoadFreeAsync(); // frischt auch die Übersicht auf
    }

    /// <summary>Zwei-Wege-Stände („id-….state“ samt .bak) und Protokollordner der gelöschten Aufgabe entfernen (blieben sonst für immer).</summary>
    private void DeleteJobFiles(Guid id)
    {
        string logs = Path.Combine(RunLogFile.Folder, id.ToString("N")[..8]);
        // der Protokollordner heißt nur nach den ersten 8 Zeichen: teilt eine andere Aufgabe sie, bleibt er
        bool shared = Jobs.Any(o => o.Id.ToString("N")[..8] == id.ToString("N")[..8]);
        _ = Task.Run(() =>
        {
            try
            {
                if (Directory.Exists(GimboBackup.Core.Sync.SyncState.DefaultFolder))
                    foreach (var f in Directory.EnumerateFiles(GimboBackup.Core.Sync.SyncState.DefaultFolder, $"{id:N}-*.state*")) File.Delete(f);
                if (!shared && Directory.Exists(logs)) Directory.Delete(logs, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex); }
        });
    }

    public void ShowJob(JobViewModel j)
    {
        SelectedJob = j;
        NavigateRequested?.Invoke("jobs");
    }

    public void SaveJobs()
    {
        if (Demo) return;
        try { JobStore.Save(Jobs.Select(j => j.Job)); }
        catch (Exception ex) { Raise(new Notice(NoticeKind.Error, L.T("Aufgaben nicht gespeichert", "Tasks not saved"), ex.Message)); }
    }

    /// <summary>schtasks-Aufrufe nacheinander im Hintergrund (können Sekunden dauern, Reihenfolge muss bleiben).</summary>
    private Task _taskChain = Task.CompletedTask;

    public Task WindowsTasksPending => _taskChain;

    private void RunOnTasks(Func<string?> action)
    {
        _taskChain = _taskChain.ContinueWith(_ =>
        {
            string? err;
            try { err = action(); }
            catch (Exception ex) { err = ex.Message; }
            if (err != null)
                App.Current?.Dispatcher.BeginInvoke(() => Raise(new Notice(NoticeKind.Warning, L.T("Aufgabenplanung", "Task Scheduler"), err)));
        }, TaskScheduler.Default);
    }

    public void ApplyWindowsTask(BackupJob job, bool force = false)
    {
        if (Demo || ExePath.Length == 0) return;
        var copy = JobStore.Clone(job);
        string exe = ExePath;
        RunOnTasks(() => WindowsTasks.SetJob(copy, exe, force));
    }

    /// <summary>Beim Start: alle Einträge mit den Aufgaben abgleichen und verwaiste entfernen.</summary>
    public void SyncWindowsTasks()
    {
        if (Demo || ExePath.Length == 0 || JobStore.LoadDamaged) return;
        var jobs = Jobs.Select(j => JobStore.Clone(j.Job)).ToList();
        string exe = ExePath;
        RunOnTasks(() =>
        {
            var errors = jobs.Select(j => WindowsTasks.SetJob(j, exe)).Where(e => e != null).ToList();
            WindowsTasks.RemoveOrphans(jobs.Select(j => j.Id));
            return errors.FirstOrDefault();
        });
    }

    /// <summary>Wird bei jedem Ende eines Laufs ausgelöst, damit wartende Läufe prüfen, ob sie dran sind.</summary>
    private TaskCompletionSource _slotChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>In der App ausgelöste Automatik (Leerlauf, Laufwerk, Echtzeit, Termine als Rückfallebene).</summary>
    public AutoTriggers? Triggers { get; set; }

    public bool AnyRunning => Jobs.Any(j => j.IsBusy);

    /// <summary>Platte wird zurückgeschrieben oder Rettungsstick/Starteintrag eingerichtet: weder Update noch Beenden dürfen das abbrechen (Prüfen, Einbinden, VHDX-Ausgabe schon).</summary>
    public bool ExclusiveWork => RestoreWriting || RescueBusy;

    /// <summary>Text für den Hinweis, warum gerade nicht beendet oder aktualisiert wird.</summary>
    public string ExclusiveWorkText => RestoreWriting
        ? L.T("Eine Wiederherstellung läuft gerade. Bitte warten, bis sie fertig ist, oder sie auf der Seite „Zurückholen“ abbrechen.",
              "A restore is running. Please wait until it has finished or cancel it on the “Restore” page.")
        : L.T("Der Rettungsstick bzw. Starteintrag wird gerade eingerichtet. Bitte warten, bis das fertig ist.",
              "The rescue stick or boot entry is being set up. Please wait until it has finished.");

    public IEnumerable<JobViewModel> ActiveJobs => Jobs.Where(j => j.IsBusy);

    /// <summary>Ohne „parallel“ nie gleichzeitig; sonst nie zwei Abbilder, nicht dasselbe Ziellaufwerk und nicht, wenn einer Ordner schreibt, die der andere nutzt.</summary>
    private bool Conflicts(JobViewModel a, JobViewModel b)
    {
        if (!Settings.ParallelJobs) return true;
        if (a.IsImage && b.IsImage) return true;
        var fa = Folders(a.Job);
        var fb = Folders(b.Job);
        return fa.Targets.Select(Root).Intersect(fb.Targets.Select(Root), StringComparer.OrdinalIgnoreCase).Any()
            || RunOverlap.Touches(fa.Written, fb.All) || RunOverlap.Touches(fb.Written, fa.All);
    }

    /// <summary>Ziele, beschriebene und alle Ordner, aufgelöst wie beim Lauf (der Buchstabe eines USB-Laufwerks kann wechseln).</summary>
    private static (List<string> Targets, List<string> Written, List<string> All) Folders(BackupJob j)
    {
        if (j.Kind == JobKind.Image)
        {
            string t = JobPaths.Resolve(j.Image.Target, j.Image.TargetVolumeId);
            return ([t], [t], [t]);
        }
        var targets = j.Sync.Pairs.Select(p => JobPaths.Resolve(p.Target, p.TargetVolumeId)).ToList();
        var sources = j.Sync.Pairs.Select(p => JobPaths.Resolve(p.Source, p.SourceVolumeId)).ToList();
        // ein relativer Versionsordner liegt im Ziel und ist damit schon erfasst
        string versions = Path.IsPathFullyQualified(j.Sync.VersionFolder) ? j.Sync.VersionFolder : "";
        List<string> written = [.. targets, versions, .. j.Sync.Mode == SyncMode.TwoWay ? sources : []];
        return (targets, written, [.. written, .. sources]);
    }

    private static string Root(string p)
    {
        try { return Path.GetPathRoot(p) ?? p; } catch { return p; }
    }

    /// <summary>Startet eine Aufgabe (oder reiht sie ein). Gibt das Ergebnis zurück, null wenn nicht gestartet.</summary>
    public async Task<RunResult?> RunJobAsync(JobViewModel j, string trigger, Action<string>? ownWrite = null)
    {
        if (ShuttingDown || j.IsBusy) return null;
        bool automatic = trigger is not ("manual" or "tray" or "cli");
        if (automatic && !j.Enabled) return null;
        // Wiederherstellung schreibt (Zielplatte offline und halb beschrieben) oder ein Stand wird gelöscht (Sperre auf dem Speicher): ein Lauf scheiterte daran.
        // Automatisch: nicht starten, der Termin bleibt fällig; von Hand: sagen, warum nicht
        RunResult? Refuse(out bool refused)
        {
            string? why = RestoreWriting
                ? RestoringText
                : _snapshotDeletes.Contains(j)
                ? L.T("Gerade wird ein Sicherungsstand dieser Aufgabe gelöscht. Bitte warten, bis das fertig ist.", "A backup of this task is being deleted. Please wait until it is done.")
                : null;
            refused = why != null;
            if (why == null || automatic) return null;
            if (trigger == "cli") return RunResult.Failed(why);
            Dialog.Info(why);
            return null;
        }
        if (Refuse(out bool refused) is var early && refused) return early;
        j.Trigger = trigger;
        j.Cts = new CancellationTokenSource();
        var ct = j.Cts.Token;
        j.State = JobState.Queued;
        j.Progress = 0;
        j.PhaseText = L.T("Wartet …", "Waiting …");
        j.ClearRun();
        RunsChanged();
        try
        {
            while (Jobs.Any(o => o != j && o.IsRunning && Conflicts(j, o)))
            {
                // von Hand gestartet: nicht hinter einem automatisch angehaltenen Lauf warten, bis der PC frei ist
                if (!automatic)
                    foreach (var o in Jobs.Where(o => o != j && o.IsRunning && o.AutoPaused && Conflicts(j, o)).ToList())
                    {
                        o.SetPausedByUser(false, true);
                        RunsChanged();
                    }
                var wait = _slotChanged.Task;
                await Task.WhenAny(wait, Task.Delay(Timeout.Infinite, ct));
                if (ct.IsCancellationRequested) break;
            }
            // Während des Wartens kann eine Wiederherstellung oder das Löschen eines Stands begonnen haben: dann wie oben nicht starten
            if (!ct.IsCancellationRequested && Refuse(out bool refusedLater) is var late && refusedLater)
            {
                LeftQueue();
                return late;
            }
            // inzwischen ausgeschaltet
            if (!ct.IsCancellationRequested && automatic && !j.Enabled)
            {
                LeftQueue();
                return null;
            }
            if (ct.IsCancellationRequested)
            {
                // wartender automatischer Lauf abgebrochen: als Lauf vermerken, sonst reiht ihn der Zeitplan nach einer halben Minute wieder ein
                // (beim Beenden und Herunterfahren nicht: dann holt ihn der nächste Start nach)
                if (automatic && !ShuttingDown)
                {
                    var cur = j.Job;
                    cur.LastRun = DateTime.Now;
                    cur.LastOutcome = RunOutcome.Cancelled;
                    cur.LastSummary = L.T("Abgebrochen, bevor der Lauf begann", "Cancelled before the run began");
                    SaveJobs();
                }
                LeftQueue();
                return RunResult.Cancelled();
            }
            return await ExecuteAsync(j, trigger, automatic, ownWrite, ct);

            // auch ohne Lauf melden: „Danach“ wartet, bis nichts mehr läuft oder ansteht
            void LeftQueue()
            {
                j.State = JobState.Idle;
                j.Refresh();
                RunsChanged();
                RunCompleted?.Invoke(new RunFinished(j, RunResult.Cancelled(), trigger, default, !Jobs.Any(o => o != j && o.IsBusy)));
            }
        }
        finally
        {
            j.Cts?.Dispose();
            j.Cts = null;
            var old = _slotChanged;
            _slotChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
            old.TrySetResult();
            RunsChanged();
        }
    }

    private async Task<RunResult> ExecuteAsync(JobViewModel j, string trigger, bool automatic, Action<string>? ownWrite, CancellationToken ct)
    {
        var job = j.Job;
        var start = DateTime.Now;
        j.RunStart = start;
        j.State = JobState.Running;
        j.AutoPaused = false;
        j.KeepRunning = false;
        j.Pause.Resume();
        j.PhaseText = L.T("Startet …", "Starting …");
        j.ClearRun();
        RunsChanged();

        using var log = Demo ? null : new RunLogFile(job, start);
        IRunLog runLog = log != null ? log : new MemoryRunLog();
        bool showFile = Settings.ShowCurrentFile;
        RunProgress? last = null;
        var progress = new Progress<RunProgress>(p =>
        {
            last = p;
            ApplyProgress(j, p);
            j.ApplyLive(p, showFile);
        });
        // Tempo im eigenen Takt: steht die Platte, meldet der Lauf nichts, und die Anzeige soll genau das zeigen
        var speed = Demo ? Services.Demo.SampleSpeed(j.IsImage) : new SpeedStats();
        var since = System.Diagnostics.Stopwatch.StartNew();
        var speedTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        speedTick.Tick += (_, _) =>
        {
            if (last == null) return;
            if (!Demo) speed.Sample(since.Elapsed, last, j.Pause.IsPaused);
            j.ApplySpeed(speed, last, Demo ? since.Elapsed + TimeSpan.FromSeconds(84) : since.Elapsed);
        };
        speedTick.Start();
        // Bericht danach: das Journal schreibt jede Änderung mit (nur wenn Berichte eingeschaltet sind)
        var journal = Settings.ReportAfterRun ? new RunJournal() : null;
        var context = new RunContext
        {
            Progress = progress,
            Pause = j.Pause,
            Log = runLog,
            Token = ct,
            Trigger = trigger,
            Background = automatic ? Settings.BackgroundPriority : Settings.BackgroundPriorityManual,
            OwnWrite = ownWrite,
            Journal = journal,
            IgnoredProblems = Settings.IgnoredProblems,
            ExcludedFolders = Settings.ExcludedFoldersNow(Services.JobPaths.Resolve),
        };

        RunResult result;
        bool beforeRan = false;
        try
        {
            // automatisch beide Befehle vorab prüfen: sonst hielte der davor etwa einen Dienst an, und erst der danach, der ihn startet, würde abgelehnt
            string? before = automatic ? await RefusedHooksAsync(job, runLog) : null;
            before ??= await RunHookAsync(job.BeforeCommand, runLog, automatic, ct);
            if (before != null)
                result = RunResult.Failed(before);
            else
            {
                beforeRan = true;
                result = await Task.Run(() => Executor.RunAsync(job, context), CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
            result = RunResult.Cancelled();
        }
        catch (Exception ex)
        {
            runLog.Error(ex.ToString());
            result = RunResult.Failed(GimboBackup.Core.Runs.Problems.Explain(ex));
        }
        speedTick.Stop();
        // der Befehl danach läuft auch nach Fehler oder Abbruch, sobald der davor gelang (startet etwa einen angehaltenen Dienst wieder)
        if (beforeRan && !string.IsNullOrWhiteSpace(job.AfterCommand))
        {
            string? after;
            try { after = await RunHookAsync(job.AfterCommand, runLog, automatic, CancellationToken.None); }
            catch (Exception ex) { after = ex.Message; }
            if (after != null && result.Outcome is RunOutcome.Success or RunOutcome.Skipped)
                result = result with { Outcome = RunOutcome.Warning, Summary = result.Summary + " · " + after };
        }
        if (log is { Errors: > 0 } && result.Outcome == RunOutcome.Success)
            result = result with { Outcome = RunOutcome.Warning };

        // während des Laufs bearbeitet: der Lauf hat den Stand des alten Ordnerpaars, den der Editor eben gelöscht hatte, neu geschrieben
        if (!Demo && job.Kind == JobKind.Sync && job.Sync.Mode == GimboBackup.Core.Jobs.SyncMode.TwoWay)
        {
            var edited = j.Job;
            await Task.Run(() => GimboBackup.Core.Sync.SyncState.DeleteOrphans(GimboBackup.Core.Sync.SyncState.DefaultFolder, edited, JobPaths.Resolve));
        }

        // in die aktuelle Fassung: wurde die Aufgabe während des Laufs bearbeitet, ersetzt der Editor j.Job
        var current = j.Job;
        current.LastRun = start;
        current.LastOutcome = result.Outcome;
        current.LastSummary = result.Summary;
        if (result.Outcome.IsOk()) current.LastSuccess = start;
        SaveJobs();
        var problems = log?.Problems.Take(10).ToList() ?? new List<string>();
        // Echtzeit-Lauf ohne Änderung: weder Protokoll noch Verlauf, sonst täglich tausende Einträge, die die Abbild-Sicherungen verdrängen
        bool quiet = trigger == "realtime" && result.Outcome == RunOutcome.Skipped && problems.Count == 0;
        if (quiet && log?.Path is { } quietLog)
        {
            log.Dispose();
            try { File.Delete(quietLog); } catch { }
        }
        string? reportFile = null;
        if (!quiet)
        {
            var record = new RunRecord
            {
                JobId = job.Id, JobName = job.Name, Kind = job.Kind, Start = start, Duration = since.Elapsed, Outcome = result.Outcome,
                Trigger = trigger, BytesTotal = result.BytesTotal, BytesWritten = result.BytesWritten, Files = result.Files,
                Summary = result.Summary, Problems = problems, LogFile = log?.Path, SnapshotId = result.SnapshotId,
            };
            if (journal != null && WantsReport(trigger, result.Outcome, journal, problems))
            {
                string? file = await SaveRunReportAsync(current, record, journal);
                if (file != null)
                {
                    reportFile = file;
                    record = record with { ReportFile = file };
                    if (Settings.ReportOpenManual && trigger is "manual" or "tray" && !Demo) ShowReport(file);
                }
            }
            try
            {
                await AddHistoryAsync(record);
            }
            catch
            {
                // Verlauf ist nicht kritisch
            }
        }
        j.State = JobState.Idle;
        j.Progress = 0;
        j.Refresh();
        Report(j, result, since.Elapsed, problems, reportFile);
        RunCompleted?.Invoke(new RunFinished(j, result, trigger, start, !Jobs.Any(o => o != j && o.IsBusy)));
        _ = j.IsImage ? LoadStatsAsync(j) : LoadFreeAsync();
        return result;
    }

    /// <summary>Abhilfe für eine Datei, die HookCommand.Unsafe meldet (AutoRun von cmd, Profil von powershell oder eine Datei).</summary>
    internal static string FixHint(string file, bool german)
    {
        if (file.EndsWith("AutoRun", StringComparison.OrdinalIgnoreCase))
            return german ? "Abhilfe: cmd mit /d aufrufen (cmd /d /c …) oder den AutoRun-Eintrag entfernen."
                          : "To fix this, call cmd with /d (cmd /d /c …) or remove the AutoRun entry.";
        if (Path.GetFileName(file) is { } fn && (fn.Equals("profile.ps1", StringComparison.OrdinalIgnoreCase)
                                                 || fn.Equals("Microsoft.PowerShell_profile.ps1", StringComparison.OrdinalIgnoreCase))
            && Path.GetFileName(Path.GetDirectoryName(file)) is { } d
            && (d.Equals("WindowsPowerShell", StringComparison.OrdinalIgnoreCase) || d.Equals("PowerShell", StringComparison.OrdinalIgnoreCase)))
            return german ? "Abhilfe: powershell mit -NoProfile aufrufen."
                          : "To fix this, call powershell with -NoProfile.";
        // nicht gefunden oder nicht prüfbar (if, for, cd, verschlüsselt …): kein Pfad, keine Datei oder eine geschützte Datei
        if (!Path.IsPathFullyQualified(file) || !File.Exists(file) || !WritableByUsers(file))
            return german ? "Abhilfe: Befehl vereinfachen oder als Skript in einen geschützten Ordner wie „C:\\Program Files“ legen und dieses aufrufen."
                          : "To fix this, simplify the command, or put it as a script in a protected folder such as “C:\\Program Files” and call that.";
        return german ? "Abhilfe: Datei in einen geschützten Ordner wie „C:\\Program Files“ legen."
                      : "To fix this, put the file in a protected folder such as “C:\\Program Files”.";
    }

    private static bool WritableByUsers(string file)
    {
        try { return GimboBackup.Core.Rescue.SecureFolder.UserWritable(file); }
        catch (Exception) { return false; }
    }

    /// <summary>Vor automatischem Lauf: startet ein Befehl davor/danach eine ungeschützte oder nicht prüfbare Datei, gar nicht beginnen; Fehlertext oder null.</summary>
    private static async Task<string?> RefusedHooksAsync(BackupJob job, IRunLog log)
    {
        // den Befehl danach nur vorab prüfen, wenn es einen davor gibt: ohne ihn läuft die Sicherung, nur der Befehl danach entfällt
        bool hasBefore = !string.IsNullOrWhiteSpace(job.BeforeCommand);
        foreach (var (command, isBefore) in new[] { (job.BeforeCommand, true), (job.AfterCommand, false) })
        {
            if (string.IsNullOrWhiteSpace(command) || !isBefore && !hasBefore) continue;
            if (await Task.Run(() => HookCommand.Unsafe(command, AppContext.BaseDirectory), CancellationToken.None) is not { } unsafeFile) continue;
            string refused = isBefore
                ? L.T($"Lauf nicht gestartet: Der Befehl davor startet {unsafeFile}, und das liegt dort, wo auch Konten ohne Administratorrechte Dateien ändern können (oder ließ sich nicht prüfen). Automatische Läufe führen solche Befehle nicht aus. {MainViewModel.FixHint(unsafeFile, true)}",
                      $"Run not started: the command before starts {unsafeFile}, which is located where accounts without administrator rights can change files (or could not be checked). Automatic runs do not run such commands. {MainViewModel.FixHint(unsafeFile, false)}")
                : L.T($"Lauf nicht gestartet: Der Befehl danach startet {unsafeFile}, und das liegt dort, wo auch Konten ohne Administratorrechte Dateien ändern können (oder ließ sich nicht prüfen). Automatische Läufe führen solche Befehle nicht aus, und ohne ihn liefe auch der Befehl davor nicht: sonst bliebe z. B. ein dort angehaltener Dienst angehalten. {MainViewModel.FixHint(unsafeFile, true)}",
                      $"Run not started: the command after starts {unsafeFile}, which is located where accounts without administrator rights can change files (or could not be checked). Automatic runs do not run such commands, and without it the command before does not run either: otherwise, for example, a service stopped there would stay stopped. {MainViewModel.FixHint(unsafeFile, false)}");
            log.Error(refused);
            return refused;
        }
        return null;
    }

    /// <summary>Befehl vor oder nach dem Lauf (z. B. Datenbank anhalten). Rückgabe: Fehlertext oder null.</summary>
    private static async Task<string?> RunHookAsync(string command, IRunLog log, bool automatic, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        // Nur das Programm ins Protokoll: Argumente können Kennwörter enthalten (net use /user:…)
        string cmd = command.Trim();
        string exe = cmd.StartsWith('"') ? cmd.Split('"', 3)[1] : cmd.Split(' ', 2)[0];
        log.Info(L.T("Befehl: ", "Command: ") + exe + (cmd.Length > exe.Length + (cmd.StartsWith('"') ? 2 : 0) ? " …" : ""));
        // läuft mit vollen Rechten: ein ungeschütztes Programm oder Skript könnte ein Konto ohne Adminrechte austauschen; automatisch nicht ausführen, von Hand nur warnen
        if (await Task.Run(() => HookCommand.Unsafe(command, AppContext.BaseDirectory), CancellationToken.None) is { } unsafeFile)
        {
            if (automatic)
            {
                string refused = L.T($"Befehl nicht ausgeführt: {unsafeFile} liegt dort, wo auch Konten ohne Administratorrechte Dateien ändern können (oder ließ sich nicht prüfen). Automatische Läufe führen ihn darum nicht aus. {MainViewModel.FixHint(unsafeFile, true)}",
                                     $"Command not run: {unsafeFile} is located where accounts without administrator rights can change files (or could not be checked). Automatic runs therefore do not run it. {MainViewModel.FixHint(unsafeFile, false)}");
                log.Error(refused);
                return refused;
            }
            log.Warn(L.T($"{unsafeFile} liegt dort, wo auch Konten ohne Administratorrechte Dateien ändern können (oder ließ sich nicht prüfen). Von Hand gestartet läuft der Befehl trotzdem, automatische Läufe dieser Aufgabe starten gar nicht.",
                         $"{unsafeFile} is located where accounts without administrator rights can change files (or could not be checked). Started by hand, the command runs anyway; automatic runs of this task do not start at all."));
        }
        // Abbrechen beendet auch einen hängenden Befehl (samt Unterprozessen), statt bis zu 30 Minuten zu warten
        var (code, output) = await Task.Run(() => ConsoleTool.Run("cmd.exe", "/d /s /c \"" + command + "\"", 30 * 60 * 1000, ct, AppContext.BaseDirectory), CancellationToken.None);
        output = output.Trim();
        if (output.Length > 2000) output = output[..2000] + " …";
        if (output.Length > 0) log.Info(output);
        if (code == 0) return null;
        string err = L.T($"Befehl endete mit Code {code}", $"Command ended with code {code}");
        log.Error(err);
        return err;
    }

    private static void ApplyProgress(JobViewModel j, RunProgress p)
    {
        j.PhaseText = PhaseName(p.Phase);
        j.Indeterminate = p.Total <= 0;
        if (p.Total > 0) j.Progress = p.Fraction;
        j.CurrentItem = p.Current ?? "";
        j.AmountText = p.Total > 0
            ? p.ItemsTotal > 0
                ? L.T($"{Fmt.Number(p.Items)} von {Fmt.Number(p.ItemsTotal)} Dateien · {Fmt.Bytes(p.Done)} von {Fmt.Bytes(p.Total)}", $"{Fmt.Number(p.Items)} of {Fmt.Number(p.ItemsTotal)} files · {Fmt.Bytes(p.Done)} of {Fmt.Bytes(p.Total)}")
                : L.T($"{Fmt.Bytes(p.Done)} von {Fmt.Bytes(p.Total)}", $"{Fmt.Bytes(p.Done)} of {Fmt.Bytes(p.Total)}")
            : p.Items > 0 ? L.T($"{Fmt.Number(p.Items)} Dateien", $"{Fmt.Number(p.Items)} files") : "";
    }

    public static string PhaseName(string phase) => phase switch
    {
        RunPhase.Prepare => L.T("Vorbereiten", "Preparing"),
        RunPhase.Snapshot => L.T("Schattenkopie erstellen", "Creating shadow copy"),
        RunPhase.Scan => L.T("Einlesen", "Scanning"),
        RunPhase.Compare => L.T("Vergleichen", "Comparing"),
        RunPhase.Copy => L.T("Kopieren", "Copying"),
        RunPhase.Backup => L.T("Sichern", "Backing up"),
        RunPhase.Commit => L.T("Abschließen", "Finishing"),
        RunPhase.Verify => L.T("Prüfen", "Verifying"),
        RunPhase.Cleanup => L.T("Aufräumen", "Cleaning up"),
        RunPhase.Restore => L.T("Wiederherstellen", "Restoring"),
        RunPhase.Done => L.T("Fertig", "Done"),
        _ => phase,
    };

    private readonly Dictionary<Guid, string> _realtimeNoticed = [];

    private void Report(JobViewModel j, RunResult r, TimeSpan duration, List<string> problems, string? reportFile = null)
    {
        if (r.Outcome == RunOutcome.Cancelled && j.Trigger is "manual" or "tray") return;
        var kind = r.Outcome switch
        {
            RunOutcome.Success => NoticeKind.Done,
            RunOutcome.Warning => NoticeKind.Warning,
            RunOutcome.Failed => NoticeKind.Error,
            _ => NoticeKind.Info,
        };
        bool problem = kind is NoticeKind.Warning or NoticeKind.Error;
        // Echtzeit-Abgleich läuft oft: nur Probleme melden, die aber immer (sonst bliebe ein Spiegel tagelang unbemerkt stehen)
        bool realtime = j.Trigger == "realtime";
        bool quiet = !problem && (realtime || Settings.NotifyOnlyProblems);
        // Echtzeit läuft bei jedem Speichern und wiederholt Fehlschläge: dasselbe Problem nur einmal melden, bis es sich ändert oder ein Lauf gelingt
        bool repeat = false;
        if (!problem) _realtimeNoticed.Remove(j.Id);
        else if (realtime)
        {
            string key = kind + "|" + (problems.Count > 0 ? problems[0] : "");
            repeat = _realtimeNoticed.TryGetValue(j.Id, out var last) && last == key;
            _realtimeNoticed[j.Id] = key;
        }
        string title = r.Outcome switch
        {
            RunOutcome.Success => L.T($"{j.Name}: fertig", $"{j.Name}: done"),
            RunOutcome.Warning => L.T($"{j.Name}: fertig mit Hinweisen", $"{j.Name}: done with warnings"),
            RunOutcome.Failed => L.T($"{j.Name}: fehlgeschlagen", $"{j.Name}: failed"),
            RunOutcome.Skipped => L.T($"{j.Name}: alles aktuell", $"{j.Name}: up to date"),
            _ => L.T($"{j.Name}: abgebrochen", $"{j.Name}: cancelled"),
        };
        string summary = $"{r.Summary} · {Fmt.Duration(duration)}";
        string text = summary + (problems.Count > 0 ? "\n" + problems[0] : "");
        // ein Wiederholungsversuch alle fünf Minuten ersetzt die Meldung, statt sie zu stapeln
        if (!quiet && !repeat) Raise(new Notice(kind, title, text) { Folder = j.IsSync ? j.Job.Sync.Pairs.FirstOrDefault()?.Target ?? "" : j.Job.Image.Target, Report = reportFile ?? "",
                                                          ReplaceKey = realtime ? "rt" + j.Job.Id.ToString("N") : "" });
        // ans Handy nur die Kurzfassung: die erste Meldung enthält meist einen vollständigen Pfad
        if (!Demo && Settings.PushUrl.Length > 0 && !repeat && (problem || (!Settings.NotifyOnlyProblems && !realtime)))
            _ = Push.SendAsync(Settings.PushUrl, title, summary, problem);
    }

    private static string StaleTitle(int count) => count == 1 ? L.T("Eine Sicherung ist überfällig", "A backup is overdue")
        : L.T($"{count} Sicherungen sind überfällig", $"{count} backups are overdue");

    /// <summary>An überfällige Sicherungen erinnern, wenn es wieder an der Zeit ist (Takt der Auslöser).</summary>
    public void RemindStale(DateTime now)
    {
        if (!Settings.WarnStale) return;
        var due = Overdue.ToRemind(Jobs.Where(j => !j.IsBusy).Select(j => j.Job), now);
        if (due.Count == 0) return;
        foreach (var job in due) job.OverdueNotified = now;
        SaveJobs();
        var stale = Jobs.Where(j => due.Contains(j.Job)).ToList();
        string title = StaleTitle(stale.Count);
        string text = string.Join("\n", stale.Take(3).Select(j => j.StaleLine));
        if (stale.Count > 3) text += "\n" + L.T($"und {stale.Count - 3} weitere", $"and {stale.Count - 3} more");
        Raise(new Notice(NoticeKind.Warning, title, text) { ReplaceKey = "stale" });
        if (!Demo && Settings.PushUrl.Length > 0) _ = Push.SendAsync(Settings.PushUrl, title, text, true);
        RefreshOverview();
    }

    public void StopJob(JobViewModel j)
    {
        j.Cts?.Cancel();
        j.Pause.Resume();
    }

    [RelayCommand]
    public void StopAll()
    {
        foreach (var j in Jobs) StopJob(j);
    }

    /// <summary>Alle laufenden Läufe anhalten bzw. (wenn alle angehalten sind) fortsetzen.</summary>
    [RelayCommand]
    public void PauseAll()
    {
        var running = Jobs.Where(j => j.IsRunning).ToList();
        bool resume = running.Count > 0 && running.All(j => j.Pause.IsPaused);
        foreach (var j in running) j.SetPausedByUser(!resume, AutoPauseReason.Length > 0);
        RunsChanged();
    }

    public bool AllPaused => Jobs.Any(j => j.IsRunning) && Jobs.Where(j => j.IsRunning).All(j => j.Pause.IsPaused);

    private static string RestoringText => L.T("Gerade wird eine Sicherung wiederhergestellt. Bitte warten, bis das fertig ist.", "A backup is being restored. Please wait until it is done.");

    /// <summary>Alle aktiven Aufgaben starten (Befehlszeile --run-all, Infobereich).</summary>
    [RelayCommand]
    public async Task RunAllAsync(string? trigger)
    {
        // von Hand während einer Wiederherstellung: eine Meldung, nicht eine je Aufgabe
        if (RestoreWriting && trigger is null or "manual" or "tray")
        {
            Dialog.Info(RestoringText);
            return;
        }
        var tasks = Jobs.Where(j => j.Enabled && !j.IsBusy).Select(j => RunJobAsync(j, trigger ?? "manual")).ToList();
        await Task.WhenAll(tasks);
    }

    /// <summary>Hält den PC wach, solange eine Sicherung, Wiederherstellung oder der Rettungsstick läuft oder eine Sicherung wartet.</summary>
    private bool _keepingAwake;

    internal void RunsChanged()
    {
        // automatisch (Akku, Benutzung) pausierte Läufe halten den PC nicht wach, und die hinter ihnen wartenden auch nicht
        bool autoPaused = Jobs.Any(j => j.IsRunning && j.AutoPaused);
        bool awake = !Demo && (Jobs.Any(j => j.IsRunning && !j.AutoPaused) || (!autoPaused && Jobs.Any(j => j.State == JobState.Queued))
                               || RestoreBusy || RescueBusy);
        if (awake != _keepingAwake)
        {
            _keepingAwake = awake;
            Services.Power.KeepAwake(awake);
        }
        OnPropertyChanged(nameof(ActiveJobs));
        OnPropertyChanged(nameof(AnyRunning));
        OnPropertyChanged(nameof(AllPaused));
        OnPropertyChanged(nameof(PauseAllSymbol));
        OnPropertyChanged(nameof(PauseAllText));
        RefreshOverview();
    }

    public SymbolRegular PauseAllSymbol => AllPaused ? SymbolRegular.Play24 : SymbolRegular.Pause24;

    public string PauseAllText => AllPaused ? L.T("Alle fortsetzen", "Resume all") : L.T("Alle pausieren", "Pause all");

    /// <summary>Grund, warum automatische Läufe gerade angehalten sind (leer: keiner).</summary>
    [ObservableProperty] private string _autoPauseReason = "";

    /// <summary>Alle zwei Sekunden von der App: pausiert automatische Läufe, wenn der PC benutzt wird, und setzt sie danach fort.</summary>
    public void CheckAutoPause(bool onBattery)
    {
        string? reason = null;
        if (Settings.PauseOnBattery && onBattery) reason = L.T("Akkubetrieb", "On battery");
        else reason = UserPresence.BusyReason(Settings.PauseOnFullscreen, Settings.PauseWhenUserActive, 1);
        AutoPauseReason = reason ?? "";
        bool changed = false;
        // Von Hand gestartete Läufe und solche, die der Nutzer trotz Pause fortgesetzt hat, hält die Automatik nicht an
        foreach (var j in Jobs.Where(j => j.IsRunning && !j.KeepRunning && j.Trigger is not ("manual" or "tray" or "cli")))
        {
            if (reason != null && !j.Pause.IsPaused)
            {
                j.AutoPaused = true;
                j.Pause.Pause();
                changed = true;
            }
            else if (reason == null && j.AutoPaused)
            {
                j.AutoPaused = false;
                j.Pause.Resume();
                changed = true;
            }
        }
        if (changed) RunsChanged();
    }

    [ObservableProperty] private UiTone _protectionTone = UiTone.Neutral;
    [ObservableProperty] private string _protectionCaption = "";
    [ObservableProperty] private string _protectionTitle = "";
    [ObservableProperty] private string _protectionText = "";
    [ObservableProperty] private string _lastBackupText = "";
    [ObservableProperty] private string _lastBackupDetail = "";
    [ObservableProperty] private string _nextRunText = "";
    [ObservableProperty] private string _nextRunDetail = "";
    [ObservableProperty] private string _storedText = "";
    [ObservableProperty] private string _storedDetail = "";
    [ObservableProperty] private string _jobsText = "";
    [ObservableProperty] private string _jobsDetail = "";

    /// <summary>Anteil der Aufgaben, deren letzter Lauf in Ordnung und nicht zu alt ist (Ring der Übersicht).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HealthPercent))]
    private double _healthShare;

    [ObservableProperty] private string _healthText = "";

    public string HealthPercent => Math.Floor(HealthShare).ToString("0", L.Culture) + "\u00A0%";

    /// <summary>Freier Platz auf dem vollsten Ziellaufwerk („1,4 TB“), leer: unbekannt.</summary>
    [ObservableProperty] private string _freeText = "";
    [ObservableProperty] private string _freeTip = "";
    [ObservableProperty] private bool _freeLow;

    /// <summary>Belegter Anteil dieses Laufwerks in Prozent, NaN: unbekannt.</summary>
    [ObservableProperty] private double _storedShare = double.NaN;

    /// <summary>Statuszeile für Infobereich und Kopf.</summary>
    public string StatusLine => ProtectionTitle;

    public void RefreshOverview()
    {
        var active = Jobs.Where(j => j.Enabled).ToList();
        var failed = active.Where(j => j.Job.LastOutcome == RunOutcome.Failed).ToList();
        var stale = active.Where(j => j.IsStale && j.Job.LastOutcome != RunOutcome.Failed).ToList();
        var warn = active.Where(j => j.Job.LastOutcome == RunOutcome.Warning && !j.IsStale).ToList();
        var running = Jobs.Where(j => j.IsBusy).ToList();
        int good = active.Count(j => j.Job.LastOutcome is RunOutcome.Success or RunOutcome.Skipped && !j.IsStale); // Skipped: nichts zu tun, alles aktuell
        var open = active.Where(j => j.Job.LastSuccess == default || j.Job.LastOutcome == RunOutcome.Cancelled).ToList();
        HealthShare = active.Count == 0 ? 0 : good * 100.0 / active.Count;
        HealthText = active.Count == 1 ? L.T($"{good} von 1 Aufgabe", $"{good} of 1 task") : L.T($"{good} von {active.Count} Aufgaben", $"{good} of {active.Count} tasks");

        if (Jobs.Count == 0)
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Neutral, L.T("Willkommen", "Welcome"));
            ProtectionTitle = L.T("Noch keine Sicherung eingerichtet", "No backup set up yet");
            ProtectionText = L.T("Lege eine erste Aufgabe an: am besten das System-Abbild und deine wichtigsten Ordner.", "Create a first task: ideally the system image and your most important folders.");
        }
        else if (failed.Count > 0)
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Error, L.T("Bitte ansehen", "Needs attention"));
            ProtectionTitle = L.T("Eine Sicherung ist fehlgeschlagen", "A backup has failed");
            if (failed.Count > 1) ProtectionTitle = L.T($"{failed.Count} Sicherungen sind fehlgeschlagen", $"{failed.Count} backups have failed");
            ProtectionText = string.Join("\n", failed.Select(j => $"{j.Name}: {j.Job.LastSummary}"));
        }
        else if (stale.Count > 0 && Settings.WarnStale)
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Warn, L.T("Überfällig", "Overdue"));
            ProtectionTitle = StaleTitle(stale.Count);
            ProtectionText = string.Join("\n", stale.Select(j => j.StaleLine));
        }
        else if (running.Count > 0)
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Ok, L.T("Sicherung läuft", "Backup running"));
            ProtectionTitle = running.Count == 1 ? L.T($"{running[0].Name} läuft", $"{running[0].Name} is running") : L.T($"{running.Count} Aufgaben laufen", $"{running.Count} tasks are running");
            ProtectionText = L.T("Du kannst normal weiterarbeiten. Geöffnete Dateien werden über eine Schattenkopie gesichert.", "You can keep working normally. Open files are backed up via a shadow copy.");
        }
        else if (warn.Count > 0)
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Warn, L.T("Mit Hinweisen", "With warnings"));
            ProtectionTitle = L.T("Gesichert, mit Hinweisen", "Backed up, with warnings");
            ProtectionText = string.Join("\n", warn.Select(j => $"{j.Name}: {j.Job.LastSummary}"));
        }
        else if (active.Count == 0)
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Neutral, L.T("Ausgeschaltet", "Turned off"));
            ProtectionTitle = L.T("Alle Aufgaben sind ausgeschaltet", "All tasks are turned off");
            ProtectionText = L.T("Es wird nichts automatisch gesichert. Schalte eine Aufgabe ein oder starte sie von Hand.", "Nothing is backed up automatically. Turn on a task or start it manually.");
        }
        else if (open.Count > 0)
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Neutral, L.T("Noch offen", "Still open"));
            ProtectionTitle = L.T("Noch nicht alles gesichert", "Not everything is backed up yet");
            ProtectionText = string.Join("\n", open.Select(j => j.Job.LastOutcome == RunOutcome.Cancelled
                ? L.T($"{j.Name}: zuletzt abgebrochen, erfolgreich {j.LastSuccessText}", $"{j.Name}: last run cancelled, last success {j.LastSuccessText}")
                : L.T($"{j.Name}: noch nie gelaufen", $"{j.Name}: never run yet")));
        }
        else
        {
            (ProtectionTone, ProtectionCaption) = (UiTone.Ok, L.T("Alles in Ordnung", "All good"));
            ProtectionTitle = L.T("Alles gesichert", "Everything is backed up");
            ProtectionText = L.T("Alle Aufgaben sind zuletzt erfolgreich gelaufen. Gimbo Backup kümmert sich weiter darum.", "All tasks ran successfully last time. Gimbo Backup keeps looking after it.");
        }

        var last = Jobs.Where(j => j.Job.LastSuccess != default).OrderByDescending(j => j.Job.LastSuccess).FirstOrDefault();
        LastBackupText = last == null ? "—" : JobViewModel.Relative(last.Job.LastSuccess);
        LastBackupDetail = last?.Name ?? L.T("Noch keine", "None yet");
        var next = active.Select(j => (Job: j, At: j.NextRun)).Where(x => x.At != null).OrderBy(x => x.At).FirstOrDefault();
        NextRunText = next.Job == null ? "—" : JobViewModel.Relative(next.At!.Value);
        NextRunDetail = next.Job?.Name ?? (active.Any(j => ScheduleMath.NeedsRunningApp(j.Job.Schedule)) ? L.T("Automatisch bei Bedarf", "Automatically when needed") : L.T("Kein Termin geplant", "Nothing scheduled"));
        long stored = Jobs.Sum(j => j.StoredBytes);
        int snaps = Jobs.Sum(j => j.SnapshotCount);
        StoredText = stored > 0 ? Fmt.Bytes(stored) : "—";
        StoredDetail = snaps > 0 ? L.T($"{snaps} Sicherungsstände", $"{snaps} restore points")
            : Jobs.FirstOrDefault(j => j.StatsProblem != null)?.StatsProblem
              ?? L.T("Noch keine Abbilder", "No images yet");
        if (FreeText.Length > 0) StoredDetail += L.T($" · {FreeText} frei", $" · {FreeText} free");
        JobsText = $"{active.Count}";
        int auto = active.Count(j => j.Job.Schedule.Kind != TriggerKind.Manual);
        JobsDetail = L.T($"{auto} davon automatisch", $"{auto} of them automatic");
        OnPropertyChanged(nameof(StatusLine));
    }

    private int _freeTurn;

    /// <summary>Freien Platz der Ziellaufwerke im Hintergrund lesen; Netzpfade ohne Laufwerksbuchstaben zählen nicht mit.</summary>
    public async Task LoadFreeAsync()
    {
        int turn = ++_freeTurn;
        List<(string Path, string? VolumeId)> targets = [.. Jobs.Where(j => j.Enabled).SelectMany(j => j.IsImage ? [(j.Job.Image.Target, j.Job.Image.TargetVolumeId)] : j.Job.Sync.Pairs.Select(p => (p.Target, p.TargetVolumeId)))];
        var found = Demo ? ("E:\\", 1_540_000_000_000L, 4_000_000_000_000L) : await Task.Run(() => DriveSpace.Tightest(targets, JobPaths.Resolve, JobPaths.OnExpectedVolume));
        if (turn != _freeTurn) return; // eine schlafende Platte antwortet spät: nur der neueste Aufruf zählt
        if (found is var (root, free, total) && total > 0)
        {
            FreeText = Fmt.Bytes(free);
            FreeTip = L.T($"Laufwerk {root.TrimEnd('\\')}: {Fmt.Bytes(free)} von {Fmt.Bytes(total)} frei", $"Drive {root.TrimEnd('\\')}: {Fmt.Bytes(free)} of {Fmt.Bytes(total)} free");
            FreeLow = free < total / 10;
            StoredShare = 100.0 * (total - free) / total;
        }
        else
        {
            (FreeText, FreeTip, FreeLow, StoredShare) = ("", "", false, double.NaN);
        }
        RefreshOverview();
    }

    /// <summary>Bestand der Sicherungsspeicher (Stände, Größe) im Hintergrund lesen.</summary>
    public async Task LoadStatsAsync(JobViewModel? only = null)
    {
        _ = LoadFreeAsync();
        foreach (var j in only != null ? [only] : Jobs.Where(j => j.IsImage).ToList())
        {
            try
            {
                var job = j.Job;
                var s = await Catalog.StatsAsync(job);
                // inzwischen bearbeitet: die Zahlen gehören zum alten Ziel
                if (j.Job != job) continue;
                if (s.Problem == null)
                {
                    j.SnapshotCount = s.Snapshots;
                    j.StoredBytes = s.StoredBytes;
                    j.StatsProblem = null;
                }
                // nicht lesbar (Platte abgezogen): bisher Bekanntes bleibt stehen, sonst der Grund statt „0 Stände“
                else if (j.SnapshotCount == 0) j.StatsProblem = s.Problem;
            }
            catch
            {
                // Ziel gerade nicht erreichbar: Werte bleiben leer
            }
        }
        RefreshOverview();
    }

    /// <summary>Alle 30 Sekunden: relative Zeiten auffrischen.</summary>
    private void Tick()
    {
        foreach (var j in Jobs.Where(j => !j.IsBusy)) j.Refresh();
        if (_historyDay != DateTime.Today) ShowHistory(_allRuns, full: Page == "history"); // „heute“ und „gestern“ stimmen sonst nicht mehr
        RefreshOverview();
    }

    /// <summary>Eine Einstellung wurde geändert (Seite Einstellungen): abhängige Anzeigen neu berechnen.</summary>
    public void SettingsChanged() => RefreshOverview();

    /// <summary>Nach einem Sprachwechsel ohne Neustart (Screenshots) alle Texte neu melden.</summary>
    public void RefreshTexts()
    {
        foreach (var j in Jobs) j.Refresh();
        RefreshOverview();
        LoadHistory();
        OnPropertyChanged(string.Empty);
    }
}

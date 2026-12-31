using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.ViewModels;

public enum JobState
{
    Idle,
    Queued,
    Running,
    Paused,
    Done,
    Warning,
    Failed,
}

public sealed partial class JobViewModel : ObservableObject
{
    private readonly MainViewModel _owner;

    public JobViewModel(MainViewModel owner, BackupJob job)
    {
        _owner = owner;
        Job = job;
        Pause.Changed += paused => App.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (State is JobState.Running or JobState.Paused) State = paused ? JobState.Paused : JobState.Running;
        });
    }

    public BackupJob Job { get; private set; }

    public Guid Id => Job.Id;

    /// <summary>Pause für den laufenden Lauf (bleibt über Läufe hinweg dasselbe Objekt).</summary>
    public PauseGate Pause { get; } = new();

    internal CancellationTokenSource? Cts { get; set; }

    /// <summary>Wer den laufenden oder wartenden Lauf ausgelöst hat.</summary>
    internal string Trigger { get; set; } = "manual";

    internal DateTime RunStart { get; set; }

    /// <summary>Von der Automatik angehalten (Benutzung, Vollbild, Akku), nicht vom Nutzer.</summary>
    internal bool AutoPaused { get; set; }

    /// <summary>Trotz automatischer Pause von Hand fortgesetzt: bis zum Laufende nicht wieder anhalten, sonst pausierte die Automatik zwei Sekunden später erneut.</summary>
    internal bool KeepRunning { get; set; }

    /// <summary>Pausieren oder Fortsetzen von Hand (Knopf der Aufgabe, „Alle pausieren“, Infobereich).</summary>
    internal void SetPausedByUser(bool pause, bool autoReasonActive)
    {
        bool wasAuto = AutoPaused;
        AutoPaused = false;
        if (pause)
        {
            KeepRunning = false;
            Pause.Pause();
        }
        else
        {
            if (wasAuto || autoReasonActive) KeepRunning = true;
            Pause.Resume();
        }
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(HealthLabel));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsRunning), nameof(StateText), nameof(StateTone), nameof(HealthLabel), nameof(PauseSymbol), nameof(PauseText), nameof(StatusLine))]
    private JobState _state = JobState.Idle;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private string _phaseText = "";
    [ObservableProperty] private string _currentItem = "";
    [ObservableProperty] private string _speedText = "";
    [ObservableProperty] private string _remainingText = "";

    /// <summary>Geschätzte Restzeit in Sekunden (0: unbekannt), für den Infobereich.</summary>
    public double RemainingSeconds { get; set; }
    [ObservableProperty] private string _amountText = "";

    public bool IsBusy => State is JobState.Running or JobState.Paused or JobState.Queued;

    public bool IsRunning => State is JobState.Running or JobState.Paused;

    public string StateText => State == JobState.Idle && Job.LastOutcome is { } o ? OutcomeText(o)
        : State == JobState.Paused && AutoPaused ? L.T("Pausiert (automatisch)", "Paused (automatically)")
        : UiConverters.TextOf(State);

    public UiTone StateTone => State == JobState.Idle ? LastTone : UiConverters.ToneOf(State);

    /// <summary>Wie <see cref="StateText"/>, aber „überfällig“, wenn die letzte erfolgreiche Sicherung zu alt ist.</summary>
    public string HealthLabel => State == JobState.Idle && Job.LastOutcome == RunOutcome.Success && IsStale ? L.T("überfällig", "overdue") : StateText;

    public SymbolRegular PauseSymbol => State == JobState.Paused ? SymbolRegular.Play24 : SymbolRegular.Pause24;

    public string PauseText => State == JobState.Paused ? L.T("Fortsetzen", "Resume") : L.T("Pause", "Pause");

    /// <summary>Kurzzeile unter dem Namen: was gerade passiert oder wie es zuletzt ausging.</summary>
    public string StatusLine => State switch
    {
        JobState.Queued => L.T("Wartet, bis ein anderer Lauf fertig ist", "Waiting for another run to finish"),
        JobState.Running or JobState.Paused => PhaseText,
        _ => Job.LastRun == default ? L.T("Noch nie gelaufen", "Never run yet") : $"{LastRunText} · {Job.LastSummary}",
    };

    public string Name => Job.Name;

    public bool Enabled => Job.Enabled;

    public bool IsImage => Job.Kind == JobKind.Image;

    public bool IsSync => Job.Kind == JobKind.Sync;

    public string KindText => KindOf(Job);

    public static string KindOf(BackupJob job) => job.Kind == JobKind.Image
        ? job.Image.Sources.Any(s => s.Kind == ImageSourceKind.System) ? L.T("System-Abbild", "System image") : L.T("Laufwerks-Abbild", "Drive image")
        : job.Sync.Mode switch
        {
            SyncMode.Mirror => L.T("Spiegeln", "Mirror"),
            SyncMode.Update => L.T("Ergänzen", "Update"),
            _ => L.T("In beide Richtungen", "Two-way"),
        };

    public SymbolRegular KindSymbol => Job.Kind == JobKind.Image
        ? Job.Image.Sources.Any(s => s.Kind == ImageSourceKind.System) ? SymbolRegular.ShieldCheckmark24 : SymbolRegular.Storage24
        : Job.Sync.Mode == SyncMode.TwoWay ? SymbolRegular.ArrowSync24 : SymbolRegular.FolderSync24;

    public string SourceText => Job.Kind == JobKind.Image
        ? string.Join(", ", Job.Image.Sources.Select(s => s.Kind == ImageSourceKind.System ? L.T("Windows (alles zum Starten)", "Windows (everything to boot)") : s.Label))
        : string.Join("\n", Job.Sync.Pairs.Select(p => p.Source));

    public string TargetText => Job.Kind == JobKind.Image ? Job.Image.Target : string.Join("\n", Job.Sync.Pairs.Select(p => p.Target));

    /// <summary>„C:\Users\… → E:\Sicherung“ in einer Zeile (erste Quelle, bei mehreren mit Zahl).</summary>
    public string RouteText
    {
        get
        {
            if (Job.Kind == JobKind.Image) return $"{SourceText}  →  {Job.Image.Target}";
            var p = Job.Sync.Pairs.FirstOrDefault();
            if (p == null) return L.T("Keine Ordner gewählt", "No folders chosen");
            string more = Job.Sync.Pairs.Count > 1 ? L.T($"  (+{Job.Sync.Pairs.Count - 1} weitere)", $"  (+{Job.Sync.Pairs.Count - 1} more)") : "";
            return $"{p.Source}  {(Job.Sync.Mode == SyncMode.TwoWay ? "⇄" : "→")}  {p.Target}{more}";
        }
    }

    public string ScheduleText => Job.Enabled ? ScheduleMath.Describe(Job.Schedule) : L.T("Ausgeschaltet", "Turned off");

    public DateTime? NextRun => Job.Enabled ? ScheduleMath.Next(Job.Schedule, DateTime.Now) : null;

    public string NextRunText => NextRun is { } n ? Relative(n) : Job.Enabled && ScheduleMath.NeedsRunningApp(Job.Schedule) ? ScheduleText : "—";

    /// <summary>Unter dem Termin; bei Echtzeit und Leerlauf steht der Auslöser schon darüber.</summary>
    public string NextRunDetail => NextRunText == ScheduleText ? L.T("startet von selbst", "starts by itself") : ScheduleText;

    public string LastRunText => LastRunOf(Job);

    public static string LastRunOf(BackupJob job) => job.LastRun == default ? L.T("noch nie", "never") : Relative(job.LastRun);

    /// <summary>Eine Zeile für <c>--list</c>: Kennung, an/aus, Name, Art, letzter Lauf.</summary>
    public static string ListLine(BackupJob job) =>
        $"{job.Id.ToString("N")[..12]}  {(job.Enabled ? " " : "-")} {job.Name,-32} {KindOf(job),-16} {LastRunOf(job)}";

    public string LastSuccessText => Job.LastSuccess == default ? L.T("noch nie", "never") : Relative(Job.LastSuccess);

    /// <summary>Nur wenn der letzte Lauf der erfolgreiche war: sonst stünde hier die Meldung eines späteren Fehlschlags.</summary>
    public string LastSuccessDetail => Job.LastSuccess != default && Job.LastSuccess == Job.LastRun ? Job.LastSummary ?? "" : "";

    /// <summary>Ist die letzte erfolgreiche Sicherung zu alt (Warnschwelle der Aufgabe)?</summary>
    public bool IsStale => Overdue.Is(Job, DateTime.Now);

    /// <summary>Zeile für Übersicht und Hinweis.</summary>
    public string StaleLine => Job.LastSuccess == default ? L.T($"{Name}: noch nie gesichert", $"{Name}: never backed up") : L.T($"{Name}: zuletzt {LastSuccessText}", $"{Name}: last {LastSuccessText}");

    private UiTone LastTone => Job.LastOutcome switch
    {
        RunOutcome.Success => IsStale ? UiTone.Warn : UiTone.Ok,
        RunOutcome.Warning => UiTone.Warn,
        RunOutcome.Failed => UiTone.Error,
        RunOutcome.Cancelled or RunOutcome.Skipped => UiTone.Neutral,
        _ => UiTone.Neutral,
    };

    public static string OutcomeText(RunOutcome o) => o switch
    {
        RunOutcome.Success => L.T("erfolgreich", "succeeded"),
        RunOutcome.Warning => L.T("mit Hinweisen", "with warnings"),
        RunOutcome.Failed => L.T("fehlgeschlagen", "failed"),
        RunOutcome.Cancelled => L.T("abgebrochen", "cancelled"),
        _ => L.T("ausgelassen", "skipped"),
    };

    /// <summary>Optionen der Aufgabe in kurzen Stichworten (Detailansicht).</summary>
    public IReadOnlyList<string> Highlights
    {
        get
        {
            var list = new List<string>();
            if (Job.Kind == JobKind.Image)
            {
                var i = Job.Image;
                list.Add(L.T("Nur belegter Platz, Schattenkopie", "Used space only, shadow copy"));
                list.Add(i.Compression switch { 0 => L.T("Ohne Komprimierung", "No compression"), 2 => L.T("Starke Komprimierung", "Strong compression"), _ => L.T("Schnelle Komprimierung", "Fast compression") });
                if (i.Encrypt) list.Add(L.T("Verschlüsselt (AES-256)", "Encrypted (AES-256)"));
                list.Add(RetentionText(i.Retention));
                if (i.SkipFolders.Count is > 0 and var skipped)
                    list.Add(skipped == 1 ? L.T("1 Ordner ausgelassen", "1 folder skipped") : L.T($"{skipped} Ordner ausgelassen", $"{skipped} folders skipped"));
                if (i.VerifyAfterBackup) list.Add(L.T("Nach jeder Sicherung prüfen", "Verify after every backup"));
            }
            else
            {
                var s = Job.Sync;
                list.Add(s.Compare == CompareMethod.Content ? L.T("Vergleich nach Inhalt", "Compare by content") : L.T("Vergleich nach Zeit und Größe", "Compare by time and size"));
                list.Add(s.Deletion switch
                {
                    DeletionHandling.Versioning when s.VersionKeepDays <= 0 => s.VersionKeepCount > 0
                        ? L.T($"Je Datei die letzten {s.VersionKeepCount} Fassungen aufheben", $"Keep the last {s.VersionKeepCount} versions of each file")
                        : L.T("Alte Fassungen unbegrenzt aufheben", "Keep old versions forever"),
                    DeletionHandling.Versioning => L.T($"Alte Fassungen {s.VersionKeepDays} Tage aufheben", $"Keep old versions for {s.VersionKeepDays} days"),
                    DeletionHandling.RecycleBin => L.T("Gelöschtes in den Papierkorb", "Deleted items to the recycle bin"),
                    _ => L.T("Endgültig löschen", "Delete permanently"),
                });
                if (s.DetectMoves) list.Add(L.T("Erkennt verschobene Dateien", "Detects moved files"));
                if (s.UseShadowCopy) list.Add(L.T("Auch geöffnete Dateien (Schattenkopie)", "Open files too (shadow copy)"));
                if (s.Filter.ExcludeFolders.Count is > 0 and var n)
                    list.Add(n == 1 ? L.T("1 Ordner ausgelassen", "1 folder skipped") : L.T($"{n} Ordner ausgelassen", $"{n} folders skipped"));
                if (s.MaxDeletePercent > 0) list.Add(L.T($"Löschbremse ab {s.MaxDeletePercent} %", $"Deletion brake from {s.MaxDeletePercent} %"));
            }
            return list;
        }
    }

    public static string RetentionText(Core.Repo.RetentionPolicy r)
    {
        if (r.KeepLast + r.KeepDaily + r.KeepWeekly + r.KeepMonthly + r.KeepYearly == 0) return L.T("Alle Stände behalten", "Keep all backups");
        var parts = new List<string>();
        if (r.KeepLast > 0) parts.Add(L.T($"letzte {r.KeepLast}", $"last {r.KeepLast}"));
        if (r.KeepDaily > 0) parts.Add(L.T($"{r.KeepDaily} Tage", $"{r.KeepDaily} days"));
        if (r.KeepWeekly > 0) parts.Add(L.T($"{r.KeepWeekly} Wochen", $"{r.KeepWeekly} weeks"));
        if (r.KeepMonthly > 0) parts.Add(L.T($"{r.KeepMonthly} Monate", $"{r.KeepMonthly} months"));
        if (r.KeepYearly > 0) parts.Add(L.T($"{r.KeepYearly} Jahre", $"{r.KeepYearly} years"));
        return L.T("Aufbewahren: ", "Keep: ") + string.Join(" · ", parts);
    }

    /// <summary>„in 2 Std.“, „heute 20:00“, „vor 3 Tagen“ …</summary>
    public static string Relative(DateTime t)
    {
        var now = DateTime.Now;
        var d = t - now;
        string hm = t.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (d.TotalSeconds > 0)
        {
            if (d.TotalMinutes < 60) return L.T($"in {Math.Max(1, (int)Math.Ceiling(d.TotalMinutes))} min", $"in {Math.Max(1, (int)Math.Ceiling(d.TotalMinutes))} min");
            if (t.Date == now.Date) return L.T($"heute {hm}", $"today {hm}");
            if (t.Date == now.Date.AddDays(1)) return L.T($"morgen {hm}", $"tomorrow {hm}");
            if (d.TotalDays < 7) return t.ToString(L.German ? "dddd HH:mm" : "dddd HH:mm", L.Culture);
            return t.ToString(L.German ? "d. MMM HH:mm" : "MMM d HH:mm", L.Culture);
        }
        d = -d;
        if (d.TotalMinutes < 1) return L.T("gerade eben", "just now");
        if (d.TotalMinutes < 60) return L.T($"vor {(int)d.TotalMinutes} min", $"{(int)d.TotalMinutes} min ago");
        if (t.Date == now.Date) return L.T($"heute {hm}", $"today {hm}");
        if (t.Date == now.Date.AddDays(-1)) return L.T($"gestern {hm}", $"yesterday {hm}");
        if (d.TotalDays < 30) return L.T($"vor {(int)d.TotalDays} Tagen", $"{(int)d.TotalDays} days ago");
        return t.ToString(L.German ? "d. MMM yyyy" : "MMM d, yyyy", L.Culture);
    }

    [ObservableProperty] private int _snapshotCount;
    [ObservableProperty] private long _storedBytes;

    /// <summary>Bestand noch nie gelesen und warum (Ziel nicht erreichbar, Kennwort fehlt): dann „—“ statt 0.</summary>
    [ObservableProperty] private string? _statsProblem;

    public string SnapshotText => StatsProblem != null ? "—" : SnapshotCount.ToString(L.Culture);

    public string StoredText => StatsProblem ?? (StoredBytes > 0 ? Fmt.Bytes(StoredBytes) : "—");

    partial void OnStoredBytesChanged(long value) => OnPropertyChanged(nameof(StoredText));

    partial void OnSnapshotCountChanged(int value) => OnPropertyChanged(nameof(SnapshotText));

    partial void OnStatsProblemChanged(string? value)
    {
        OnPropertyChanged(nameof(SnapshotText));
        OnPropertyChanged(nameof(StoredText));
    }

    [RelayCommand]
    private void Run() => _ = _owner.RunJobAsync(this, "manual");

    [RelayCommand]
    private void TogglePause()
    {
        SetPausedByUser(!Pause.IsPaused, _owner.AutoPauseReason.Length > 0);
        // von Hand fortgesetzt (auch im Akkubetrieb): wieder wach halten
        _owner.RunsChanged();
    }

    [RelayCommand]
    private void Stop() => _owner.StopJob(this);

    [RelayCommand]
    private void Edit() => _owner.EditJob(this);

    [RelayCommand]
    private void Delete() => _owner.DeleteJob(this);

    [RelayCommand]
    private void Duplicate() => _owner.DuplicateJob(this);

    [RelayCommand]
    private void Select() => _owner.ShowJob(this);

    /// <summary>Neue Fassung der Aufgabe übernehmen (nach dem Bearbeiten oder nach einem Lauf).</summary>
    public void Update(BackupJob job)
    {
        Job = job;
        Refresh();
    }

    /// <summary>Alle abgeleiteten Texte neu melden (Zeiten laufen weiter, Sprache, Ergebnis).</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
}

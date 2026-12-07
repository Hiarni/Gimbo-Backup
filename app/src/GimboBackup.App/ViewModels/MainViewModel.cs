using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Engine;
using GimboBackup.Core.Health;
using GimboBackup.Core.Model;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;
using GimboBackup.Core.Volumes;

namespace GimboBackup.App.ViewModels;

/// <summary>Kennzahl-Kachel; <paramref name="Alert"/>: Wert rot hervorheben (hier ist etwas zu tun).</summary>
public sealed record StatRow(string Label, string Value, string? Hint = null, bool Alert = false);

public sealed record LegendItem(ClusterKind Kind, string Name, string Percent, string Description)
{
    public Brush Brush => Palette.BrushOf(Kind);

    /// <summary>Gruppe in der Legende: 0 Dateien, 1 System, 2 Platz.</summary>
    public int Group => Kind switch
    {
        ClusterKind.File or ClusterKind.Fragmented or ClusterKind.Large or ClusterKind.Optimized or ClusterKind.Boot => 0,
        ClusterKind.Free => 2,
        _ => 1,
    };
}

public sealed record FragmentedRow(string Name, string Folder, int Fragments, string Size)
{
    public string FragmentsText => L.T($"{Fragments} Teile", $"{Fragments} pieces");
}

public sealed record HealthRow(string Label, string Value, UiTone Tone = UiTone.Neutral, string Tip = "");

/// <summary>
/// Ergebnis eines Durchgangs: automatisch gestartet (Zeitplan/Leerlauf) und wie viele Läufe wirklich fertig wurden.
/// Completed ist 0, wenn keine Danach-Aktion folgen darf (nichts erledigt, vom Nutzer gestoppt oder nur Leerlauf-Automatik).
/// Stopped: vom Nutzer gestoppt; IdleOnly: nur Läufe der Leerlauf-Automatik; LightOnly: nur einzelne Dateien, Prüfen oder TRIM;
/// Started: Beginn des Durchgangs; AfterThisRun: nur für diesen Durchgang gewählte Danach-Aktion.
/// </summary>
public sealed record BatchOutcome(bool Automatic, int Completed, bool Stopped = false, bool IdleOnly = false, bool LightOnly = false,
    DateTime Started = default, AfterRunAction? AfterThisRun = null);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly DispatcherTimer _tick;
    private readonly Dictionary<int, SemaphoreSlim> _diskGates = new();
    private int _cells = 4000;
    // Durchgang: offene Läufe werden gezählt; erst bei 0 ist er fertig (auch wenn ein Laufwerk zwischendurch neu einliest)
    private int _outstanding;
    private int _preparing;
    private bool _batchAutomatic;
    private bool _batchActive => _outstanding > 0;
    private int _batchTotal, _batchDone;
    // Art des Durchgangs (für die Danach-Aktion): nur Leerlauf-Automatik bzw. nur leichte Aufträge, Beginn, vom Nutzer gestoppt
    private bool _batchIdleOnly, _batchLightOnly, _userStopped;
    // nur fortgesetzte Läufe (nach Neustart oder später, z. B. beim Wiedereinstecken): keine Danach-Aktion zu beliebiger Zeit
    private bool _batchResumedOnly;
    private DateTime _batchStarted;
    private readonly List<(DriveViewModel Drive, JobKind Job, RunReport? Report)> _batchResults = new();
    /// <summary>Vorbereitungen (Analyse vor der Pflege, Start-Layout, Rückfragen), die „Stoppen“ abbrechen kann; Drive = null gilt für alle.</summary>
    private readonly List<(CancellationTokenSource Cts, DriveViewModel? Drive)> _preps = new();
    /// <summary>Wird bei jedem „Alle stoppen“ erhöht.</summary>
    private int _stopGeneration;
    /// <summary>Laufwerk fehlte beim Abgleich, wurde aber übersprungen, weil es arbeitete: danach erneut abgleichen.</summary>
    private bool _resyncPending;
    private readonly HashSet<string> _vanished = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Laufwerke, die gerade automatisch (Zeitplan/Leerlauf) gepflegt werden.</summary>
    private readonly HashSet<DriveViewModel> _autoJobs = new();
    /// <summary>Von der Automatik pausiert (PC in Benutzung bzw. Akku); nur diese werden wieder fortgesetzt.</summary>
    private readonly HashSet<DriveViewModel> _autoPausedDrives = new(), _batteryPausedDrives = new();
    /// <summary>Während der Akku-Pause schon behandelt (pausiert oder vom Nutzer fortgesetzt): nicht erneut pausieren.</summary>
    private readonly HashSet<DriveViewModel> _batterySeen = new();
    private bool _autoPaused;

    public MainViewModel(AppSettings settings, bool demo)
    {
        Settings = settings;
        Demo = demo;
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => Tick();
        _tick.Start();
        // jede Änderung der Laufwerksliste (neu einlesen, eingesteckt, abgezogen): Anzahl und Auswahl neu melden
        Drives.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(DrivesCountText));
            RaiseChecked();
            RaiseSummary();
        };
        Legend.CollectionChanged += (_, _) => SyncLegendGroups();
        // Schwelle der Automatik geändert: Linie im Diagramm und Prognose nachziehen
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AutoMinFragmentation)) return;
            OnPropertyChanged(nameof(FragThreshold));
            UpdateForecast();
        };
        LoadDrives();
        LoadHistory();
    }

    public AppSettings Settings { get; }

    public bool Demo { get; }

    public bool IsAdmin { get; } = IsElevated();

    public bool CanWork => IsAdmin || Demo;

    public ObservableCollection<DriveViewModel> Drives { get; } = new();

    public ObservableCollection<StatRow> StatRows { get; } = new();

    public ObservableCollection<LegendItem> Legend { get; } = new();

    /// <summary>Legende in Gruppen (Dateien, System, Platz), folgt <see cref="Legend"/>.</summary>
    public ObservableCollection<LegendItem> LegendFiles { get; } = new();

    public ObservableCollection<LegendItem> LegendSystem { get; } = new();

    public ObservableCollection<LegendItem> LegendSpace { get; } = new();

    /// <summary>In der Legende festgehaltene Kategorie: die Karte hebt sie hervor (null = keine).</summary>
    [ObservableProperty] private ClusterKind? _legendPin;

    private void SyncLegendGroups()
    {
        static void Sync(ObservableCollection<LegendItem> target, List<LegendItem> items)
        {
            if (target.Count == items.Count && target.Select(i => i.Kind).SequenceEqual(items.Select(i => i.Kind)))
            {
                for (int i = 0; i < items.Count; i++)
                    if (target[i] != items[i]) target[i] = items[i];
                return;
            }
            target.Clear();
            foreach (var i in items) target.Add(i);
        }
        Sync(LegendFiles, Legend.Where(i => i.Group == 0).ToList());
        Sync(LegendSystem, Legend.Where(i => i.Group == 1).ToList());
        Sync(LegendSpace, Legend.Where(i => i.Group == 2).ToList());
    }

    public ObservableCollection<FragmentedRow> TopFragmented { get; } = new();

    public ObservableCollection<HealthRow> HealthRows { get; } = new();

    /// <summary>Die Karte des gewählten Laufwerks hat sich geändert.</summary>
    public event Action<ClusterMap?>? MapChanged;

    /// <summary>Hinweis an den Nutzer (Benachrichtigung).</summary>
    public event Action<Notice>? Notify;

    /// <summary>Wunsch, eine Seite zu zeigen ("drives", "schedule", "history", "settings").</summary>
    public event Action<string>? NavigateRequested;

    /// <summary>Alle Läufe eines Durchgangs sind fertig (für "danach" und Beenden nach Automatik).</summary>
    public event Action<BatchOutcome>? BatchFinished;

    [ObservableProperty] private DriveViewModel? _selected;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FragmentationPercent))]
    private double _fragmentation;
    [ObservableProperty] private string _fragmentationText = "–";
    [ObservableProperty] private string _fragmentationVerdict = "";
    [ObservableProperty] private UiTone _verdictTone = UiTone.Neutral;
    [ObservableProperty] private string _recommendation = "";
    [ObservableProperty] private string _mapInfo = "";
    [ObservableProperty] private bool _hasModel;

    /// <summary>Gewähltes Laufwerk ist noch nicht eingelesen und kann es werden: Karte zeigt den Knopf „Analysieren“.</summary>
    [ObservableProperty] private bool _analyzePrompt;
    [ObservableProperty] private string _statusLine = "";
    [ObservableProperty] private string _healthSummary = "";
    [ObservableProperty] private UiTone _healthTone = UiTone.Neutral;
    [ObservableProperty] private string _healthNote = "";
    [ObservableProperty] private bool _automaticRun;
    [ObservableProperty] private string _mapNote = "";
    [ObservableProperty] private bool _hasSmartDetails;

    /// <summary>Laufwerksliste: 0 kompakt, 1 normal, 2 ausführlich.</summary>
    public int DriveListMode
    {
        get => Math.Clamp(Settings.DriveListMode, 0, 2);
        set
        {
            if (Settings.DriveListMode == value) return;
            Settings.DriveListMode = Math.Clamp(value, 0, 2);
            Settings.Save();
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void ShowSmart()
    {
        if (Selected == null) return;
        var w = new Views.SmartWindow(Selected) { Owner = Application.Current.MainWindow };
        w.ShowDialog();
    }

    public bool SelectedAnalyzing => Selected?.State == DriveState.Analyzing;

    public int CheckedCount => Drives.Count(d => d.IsChecked);

    public string DrivesCountText => L.T($"{Drives.Count} {(Drives.Count == 1 ? "Laufwerk" : "Laufwerke")}", $"{Drives.Count} {(Drives.Count == 1 ? "drive" : "drives")}");

    public bool HasChecked => CheckedCount > 0;

    public double FragmentationPercent => Fragmentation * 100;

    public int RunningCount => Drives.Count(d => d.IsWorking && d.State != DriveState.Analyzing);

    /// <summary>Ein Durchgang läuft oder wird vorbereitet (auch während ein Laufwerk dafür neu eingelesen wird).</summary>
    public bool AnyRunning => _outstanding > 0 || _preparing > 0 || Drives.Any(d => d.IsRunning || d.State == DriveState.Queued);

    public bool AnyPaused => Drives.Any(d => d.State == DriveState.Paused);

    public string CheckedText => CheckedCount == 0
        ? L.T("Laufwerke ankreuzen, um mehrere auf einmal zu pflegen", "Tick drives to maintain several at once")
        : L.T($"{CheckedCount} ausgewählt", $"{CheckedCount} selected");

    /// <summary>Alles melden, was an den angekreuzten Laufwerken hängt (Zähler, „Pflegen“, Kopf-Kästchen).</summary>
    private void RaiseChecked()
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(CheckedText));
        OnPropertyChanged(nameof(AllChecked));
        OnPropertyChanged(nameof(MaintainCheckedLabel));
        OnPropertyChanged(nameof(AnalyzeCheckedLabel));
    }

    /// <summary>„Ausgewählte (2) pflegen“ unter der Liste (nur sichtbar, wenn etwas angekreuzt ist).</summary>
    public string MaintainCheckedLabel => L.T($"Ausgewählte ({CheckedCount}) pflegen", $"Maintain selected ({CheckedCount})");

    /// <summary>Ohne Auswahl „Alle analysieren“, sonst „Ausgewählte analysieren“.</summary>
    public string AnalyzeCheckedLabel => HasChecked ? L.T("Ausgewählte analysieren", "Analyse selected") : L.T("Alle analysieren", "Analyse all");

    // ---------------- Kurzübersicht im Seitenkopf ----------------

    /// <summary>Laufwerke mit auffälligen oder kritischen Gesundheitswerten.</summary>
    public int FlaggedCount => Drives.Count(d => d.HealthStateValue is HealthState.Warning or HealthState.Bad);

    public bool HasFlagged => FlaggedCount > 0;

    public string FlaggedText => Drives.Any(d => d.HealthStateValue == HealthState.Bad)
        ? L.T($"{FlaggedCount} mit Gesundheitsproblem", $"{FlaggedCount} with a health problem")
        : L.T($"{FlaggedCount} auffällig", $"{FlaggedCount} with warnings");

    public UiTone FlaggedTone => Drives.Any(d => d.HealthStateValue == HealthState.Bad) ? UiTone.Error : UiTone.Warn;

    /// <summary>„Nächster Lauf: Mo 07.12. 03:00“ bzw. „Zeitplan aus“.</summary>
    public string NextRunText
    {
        get
        {
            if (!Settings.ScheduleEnabled) return L.T("Zeitplan aus", "Schedule off");
            var next = ScheduleCheck.NextOccurrence(Settings, DateTime.Now);
            return L.T($"Nächster Lauf: {next.ToString("ddd dd.MM. HH:mm", L.Culture)}", $"Next run: {next.ToString("ddd MMM d, HH:mm", L.Culture)}");
        }
    }

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(FlaggedCount));
        OnPropertyChanged(nameof(HasFlagged));
        OnPropertyChanged(nameof(FlaggedText));
        OnPropertyChanged(nameof(FlaggedTone));
        OnPropertyChanged(nameof(NextRunText));
    }

    /// <summary>Klick auf „n auffällig“: das erste betroffene Laufwerk zeigen (bei mehreren reihum).</summary>
    [RelayCommand]
    private void ShowFlagged()
    {
        var flagged = Drives.Where(d => d.HealthStateValue is HealthState.Warning or HealthState.Bad).ToList();
        if (flagged.Count == 0) return;
        int i = Selected != null ? flagged.IndexOf(Selected) : -1;
        Selected = flagged[(i + 1) % flagged.Count];
    }

    public string RunningText
    {
        get
        {
            int n = RunningCount;
            if (n == 0) return L.T("Bereit", "Ready");
            return AnyPaused && Drives.Where(d => d.IsRunning).All(d => d.State == DriveState.Paused)
                ? L.T("Pausiert", "Paused")
                : L.T($"{n} {(n == 1 ? "Laufwerk" : "Laufwerke")} in Arbeit", $"{n} {(n == 1 ? "drive" : "drives")} working");
        }
    }

    public bool? AllChecked
    {
        get
        {
            var ok = Drives.Where(d => d.Supported).ToList();
            if (ok.Count == 0 || ok.All(d => !d.IsChecked)) return false;
            return ok.All(d => d.IsChecked) ? true : null;
        }
        set
        {
            bool on = value != false;
            foreach (var d in Drives.Where(d => d.Supported)) d.IsChecked = on;
        }
    }

    /// <summary>Kantenlänge der Kästchen (Klein 7, Mittel 10, Groß 15).</summary>
    public int BlockSize
    {
        get => Settings.BlockSize;
        set
        {
            if (Settings.BlockSize == value) return;
            Settings.BlockSize = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Aussehen der Kästchen.</summary>
    public MapStyle MapStyleValue
    {
        get => (MapStyle)Math.Clamp(Settings.MapStyle, 0, 4);
        set
        {
            if (Settings.MapStyle == (int)value) return;
            Settings.MapStyle = (int)value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    public int MapStyleIndex
    {
        get => (int)MapStyleValue;
        set => MapStyleValue = (MapStyle)Math.Clamp(value, 0, 4);
    }

    /// <summary>Kartenfarben: 0 Standard, 1 farbenblind-freundlich.</summary>
    public int MapColorsIndex
    {
        get => Settings.ColorBlindMap ? 1 : 0;
        set
        {
            bool on = value == 1;
            if (Settings.ColorBlindMap == on) return;
            Settings.ColorBlindMap = on;
            Palette.ColorBlind = on;
            Settings.Save();
            OnPropertyChanged();
            ThemeChanged();
            PaletteChanged?.Invoke();
        }
    }

    /// <summary>Die Kartenfarben wurden umgestellt: Karte neu zeichnen.</summary>
    public event Action? PaletteChanged;

    public bool PrimaryIsTrim => Selected?.CanTrim == true;

    public bool CanStartSelected => Selected is { Supported: true, IsWorking: false } && CanWork;

    public bool SelectedRunning => Selected?.IsRunning == true;

    public string SelectedTitle => Selected == null ? "" : $"{Selected.Letter}  {Selected.Title}";

    private static bool IsElevated()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private SemaphoreSlim GateFor(DriveViewModel d)
    {
        // Unbekannte Platte: je Laufwerk eigenes Tor (lieber parallel als gar nicht)
        int key = d.Info.DiskNumber >= 0 ? d.Info.DiskNumber : 1000 + d.Letter[0];
        lock (_diskGates)
        {
            if (!_diskGates.TryGetValue(key, out var g)) _diskGates[key] = g = new SemaphoreSlim(1, 1);
            return g;
        }
    }

    // ================= Laufwerke =================

    private void LoadDrives()
    {
        foreach (var d in Drives) d.PropertyChanged -= OnDriveChanged;
        Drives.Clear();
        if (Demo)
        {
            foreach (var d in DemoDrives()) Drives.Add(d);
        }
        else
        {
            foreach (var info in DriveProbe.ListDrives())
            {
                var i = info;
                Drives.Add(new DriveViewModel(i, () => new WindowsVolume(i), false));
            }
        }
        foreach (var d in Drives)
        {
            d.PropertyChanged += OnDriveChanged;
            _ = d.LoadHealthAsync();
        }
        Selected = Drives.FirstOrDefault(d => d.Letter.Equals(Settings.LastDrive, StringComparison.OrdinalIgnoreCase))
            ?? Drives.FirstOrDefault(d => d.IsHdd && d.Supported)
            ?? Drives.FirstOrDefault(d => d.Supported)
            ?? Drives.FirstOrDefault();
        ApplyKnown();
        // Analyse nur auf Wunsch beim Start (Einstellung), sonst erst auf Knopfdruck: schont schlafende Platten und den Windows-Start
        if (CanWork && Settings.AnalyzeOnStart) _ = AnalyzeMissingAsync();
    }

    /// <summary>Letzten bekannten Stand aus den Einstellungen an die Laufwerke hängen (nur wenn die Größe noch passt).</summary>
    public void ApplyKnown()
    {
        foreach (var d in Drives)
            d.Known = Settings.Known.TryGetValue(d.Letter, out var k) && k.TotalBytes == d.Info.TotalBytes ? k : null;
        if (Selected is { Model: null }) RefreshStats(full: true);
    }

    /// <summary>Stand nach einer Analyse oder einem Lauf merken (nicht im Demomodus, sonst landen Demo-Laufwerke in den echten Einstellungen).</summary>
    private void RememberStats(DriveViewModel d)
    {
        if (Demo || d.Stats is not { } s || !d.Supported || d.IsWorking) return;
        // Fragmentierung unbekannt (gesperrt, Windows lieferte keinen Wert): nicht als 0 % merken
        if (d.FragUnknown) return;
        var old = Settings.Known.GetValueOrDefault(d.Letter);
        if (old != null && Math.Abs(old.Fragmentation - s.Fragmentation) < 0.0005 && old.TotalBytes == d.Info.TotalBytes
            && DateTime.Now - old.Time < TimeSpan.FromHours(1)) return;
        var k = new KnownDrive(s.Fragmentation, DateTime.Now, d.Info.TotalBytes);
        Settings.Known[d.Letter] = k;
        d.Known = k;
        Settings.Save();
        // den Stand direkt nach einem Lauf schreibt StartBatchAsync als Lauf-Punkt, nicht doppelt als Analyse-Punkt
        if (!d.FinishingRun) FragHistory.Add(FragHistory.KeyOf(d.Letter, d.Info.TotalBytes), new FragPoint(k.Time, s.Fragmentation));
        if (d == Selected) RefreshFragChart();
    }

    // ================= Verlauf der Fragmentierung =================

    [ObservableProperty] private IReadOnlyList<FragPoint> _fragPoints = [];
    [ObservableProperty] private string _forecastText = "";
    [ObservableProperty] private bool _hasFragHistory;

    /// <summary>Schwelle der Automatik in Prozent (Linie im Diagramm).</summary>
    public double FragThreshold => Settings.AutoMinFragmentation;

    public void RefreshFragChart()
    {
        var d = Selected;
        if (d == null || !d.Supported) { FragPoints = []; ForecastText = ""; HasFragHistory = false; return; }
        var pts = Demo ? DemoFragPoints(d) : FragHistory.Load(FragHistory.KeyOf(d.Letter, d.Info.TotalBytes));
        FragPoints = pts;
        HasFragHistory = pts.Count > 0;
        UpdateForecast();
    }

    /// <summary>Prognose aus den vorhandenen Messpunkten mit der aktuellen Schwelle (ohne den Verlauf neu zu laden).</summary>
    private void UpdateForecast()
    {
        if (Selected is not { Supported: true }) { ForecastText = ""; return; }
        var pts = FragPoints as List<FragPoint> ?? FragPoints.ToList();
        var f = FragHistory.Forecast(pts, Settings.AutoMinFragmentation);
        ForecastText = pts.Count == 0
            ? L.T("Entsteht mit jeder Analyse und jedem Lauf.", "Builds up with every analysis and run.")
            : f?.Text ?? L.T("Noch zu wenige Messpunkte für eine Vorhersage (mindestens zwei Tage).", "Too few samples for a forecast yet (at least two days).");
    }

    private static List<FragPoint> DemoFragPoints(DriveViewModel d)
    {
        if (d.IsSsd) return [];
        var rnd = new Random(d.Letter[0]);
        var list = new List<FragPoint>();
        double f = 0.004;
        var start = DateTime.Today.AddDays(-62);
        double rate = d.Letter == "D:" ? 0.0042 : 0.0016;
        for (int day = 0; day <= 62; day += 3 + rnd.Next(3))
        {
            f += rate * 3 * (0.6 + rnd.NextDouble() * 0.8);
            list.Add(new FragPoint(start.AddDays(day).AddHours(9), f));
            if (day is >= 28 and <= 32 && list.Count(p => p.AfterRun) == 0)
            {
                f = 0.003;
                list.Add(new FragPoint(start.AddDays(day).AddHours(11), f, true));
            }
        }
        // Ende auf den Wert der Analyse bringen, damit Diagramm und Anzeige zusammenpassen
        if (d.Stats is { } st && list.Count > 0 && list[^1].Fragmentation > 0)
        {
            int run = list.FindLastIndex(p => p.AfterRun);
            double k = st.Fragmentation / list[^1].Fragmentation;
            for (int i = run + 1; i < list.Count; i++) list[i] = list[i] with { Fragmentation = 0.003 + (list[i].Fragmentation - 0.003) * k };
        }
        return list;
    }

    private async Task AnalyzeMissingAsync()
    {
        int gen = _stopGeneration;
        foreach (var d in Drives.OrderByDescending(d => d == Selected).ToList())
        {
            // „Alle stoppen“ oder Beenden: nicht mit dem nächsten Laufwerk weitermachen
            if (gen != _stopGeneration || ShuttingDown) break;
            if (d.Model == null && d.Supported && !d.IsWorking) await d.AnalyzeAsync(Settings);
        }
    }

    private static IEnumerable<DriveViewModel> DemoDrives()
    {
        var specs = new[]
        {
            // 64-KB-Cluster: mit überschaubar vielen Clustern realistische Größen
            new SimDemo.Options { Root = @"C:\", Label = L.T("System", "System"), Media = MediaKind.Ssd, Model = "Demo NVMe SSD", Bus = "NVMe", ClusterSize = 65536, TotalClusters = 1_900_000, Files = 9000, Fill = 0.55, Churn = 0.15, Seed = 4 },
            new SimDemo.Options { Root = @"D:\", Label = L.T("Daten", "Data"), Media = MediaKind.Hdd, Model = "Demo HDD 7200", Bus = "SATA", ClusterSize = 65536, TotalClusters = 3_800_000, Files = 14000, Fill = 0.64, Churn = 0.28, Seed = 7, LargeShare = 0.012 },
            new SimDemo.Options { Root = @"E:\", Label = L.T("Archiv", "Archive"), Media = MediaKind.Hdd, Model = "Demo HDD 5400 Portable USB 3.0", Bus = "USB", ClusterSize = 65536, TotalClusters = 2_400_000, Files = 6000, Fill = 0.78, Churn = 0.12, Seed = 21, LargeShare = 0.01 },
            new SimDemo.Options { Root = @"F:\", Label = L.T("Spiele", "Games"), Media = MediaKind.Hdd, Model = "Demo HDD 7200", Bus = "SATA", ClusterSize = 65536, TotalClusters = 1_600_000, Files = 7000, Fill = 0.5, Churn = 0.2, Seed = 33 },
        };
        int disk = 0;
        foreach (var o in specs)
        {
            var vol = SimDemo.Create(o);
            vol.BytesPerSecond = 900L * 1024 * 1024;
            var info = vol.Info with { IsSystem = o.Root == @"C:\", DiskNumber = disk++ };
            yield return new DriveViewModel(info, () => vol, true);
        }
    }

    private void OnDriveChanged(object? sender, PropertyChangedEventArgs e)
    {
        var d = (DriveViewModel)sender!;
        switch (e.PropertyName)
        {
            case nameof(DriveViewModel.IsChecked):
                RaiseChecked();
                break;
            case nameof(DriveViewModel.State):
                OnPropertyChanged(nameof(RunningCount));
                OnPropertyChanged(nameof(RunningText));
                OnPropertyChanged(nameof(AnyRunning));
                OnPropertyChanged(nameof(AnyPaused));
                RaisePauseAll();
                if (d == Selected)
                {
                    OnPropertyChanged(nameof(CanStartSelected));
                    OnPropertyChanged(nameof(SelectedRunning));
                    OnPropertyChanged(nameof(SelectedAnalyzing));
                    if (d.Model == null) RefreshStats(full: true);
                }
                RememberStats(d);
                // ein Laufwerk fehlte beim letzten Abgleich, wurde aber wegen der Arbeit übersprungen: jetzt nachholen
                if (_resyncPending && !d.IsWorking)
                {
                    _resyncPending = false;
                    Later(SyncDrives);
                }
                break;
            case nameof(DriveViewModel.CanPause):
                RaisePauseAll();
                break;
            case nameof(DriveViewModel.Stats):
                RememberStats(d);
                if (d == Selected && d.Blocked) RefreshSelected();
                break;
            case nameof(DriveViewModel.Model) when d == Selected:
                RefreshSelected();
                UpdateShadowNote();
                break;
            case nameof(DriveViewModel.Health):
                RaiseSummary();
                OnHealthLoaded(d);
                if (d == Selected) RefreshHealth();
                break;
            case nameof(DriveViewModel.Trend) when d == Selected:
                RefreshHealth();
                break;
            case nameof(DriveViewModel.Shadows) when d == Selected:
                UpdateShadowNote();
                break;
        }
    }

    /// <summary>Hinweis unter der Bewertung: Wiederherstellungspunkte und was Gimbo deshalb auslässt.</summary>
    [ObservableProperty] private string _shadowNote = "";

    public static string ShadowWhy => ShadowInfo.Why;

    /// <summary>Einstellungen wurden geändert (Schalter, Regeln je Laufwerk): Hinweise, die davon abhängen, neu berechnen.</summary>
    public void SettingsChanged()
    {
        UpdateShadowNote();
        OnPropertyChanged(nameof(NextRunText));
        // Empfehlung hängt an Schonmodus und Lücken schließen
        if (Selected is { Model: not null, Blocked: false, Stats: { } s } d) SetVerdict(d, s);
    }

    /// <summary>
    /// Wie stark die Wiederherstellungspunkte durch einen Lauf etwa wachsen, mit Lesart (etwa, mindestens, bis zu);
    /// null: keine Punkte, keine Analyse oder kein Verschieben.
    /// </summary>
    private (long Bytes, GrowthBound Bound)? Growth(DriveViewModel d, JobKind job)
    {
        if (d.Shadows is not { Any: true } || d.Model is not { } m || d.Blocked) return null;
        if (job is not (JobKind.Defragment or JobKind.Optimize or JobKind.BootOptimize or JobKind.Consolidate)) return null;
        return ShadowCopies.Estimate(m, Settings.ForDrive(d.Letter, d.Gentle(Settings, job)), job);
    }

    /// <summary>„etwa“, „mindestens“ bzw. „bis zu“ vor einer Größe.</summary>
    private static string BoundText(GrowthBound b) => b switch
    {
        GrowthBound.AtLeast => L.T("mindestens", "at least"),
        GrowthBound.AtMost => L.T("bis zu", "up to"),
        _ => L.T("etwa", "about"),
    };

    /// <summary>Kurzfassung für die Zeile in der rechten Spalte (die ganze Erklärung steht in <see cref="ShadowTip"/>).</summary>
    [ObservableProperty] private string _shadowShort = "";

    /// <summary>Info; Warnung, wenn ein Lauf ältere Wiederherstellungspunkte verdrängen würde.</summary>
    [ObservableProperty] private UiTone _shadowTone = UiTone.Info;

    [ObservableProperty] private string _shadowTip = "";

    /// <summary>„etwa“ → „~“, „mindestens“ → „≥ “, „bis zu“ → „≤ “ für die Kurzfassung.</summary>
    private static string BoundSign(GrowthBound b) => b switch
    {
        GrowthBound.AtLeast => "≥ ",
        GrowthBound.AtMost => "≤ ",
        _ => "~",
    };

    private void UpdateShadowNote()
    {
        static string Nb(long v) => Fmt.Bytes(v).Replace(' ', ' '); // Zahl und Einheit nicht trennen
        var d = Selected;
        if (d is not { Shadows: { Any: true } sh })
        {
            ShadowNote = "";
            ShadowShort = "";
            ShadowTip = "";
            ShadowTone = UiTone.Info;
            return;
        }
        string head = sh.Text.Replace(Fmt.Bytes(sh.UsedBytes), Nb(sh.UsedBytes));
        var parts = new List<string> { head };
        var brief = new List<string> { head };
        var tone = UiTone.Info;
        if (d.IsSsd)
        {
            parts.Add(L.T("TRIM lässt sie unberührt", "TRIM leaves them alone"));
            if (Growth(d, JobKind.Defragment) is { Bytes: > 0 } g)
            {
                parts.Add(L.T($"Defragmentieren lässt sie um {BoundText(g.Bound)} {Nb(g.Bytes)} wachsen", $"defragmenting grows them by {BoundText(g.Bound)} {Nb(g.Bytes)}"));
                brief.Add(L.T($"Defragmentieren +{BoundSign(g.Bound)}{Nb(g.Bytes)}", $"defragmenting +{BoundSign(g.Bound)}{Nb(g.Bytes)}"));
            }
        }
        else
        {
            bool gentle = d.Gentle(Settings, JobKind.Optimize);
            if (gentle)
            {
                parts.Add(L.T("Optimieren fügt nur zersplitterte Dateien zusammen und sortiert nichts um", "optimizing only joins fragmented files and rearranges nothing"));
                brief.Add(L.T("schonend", "gentle"));
            }
            if (Growth(d, JobKind.Optimize) is { } g)
            {
                parts.Add(L.T($"sie wachsen dabei um {BoundText(g.Bound)} {Nb(g.Bytes)}", $"they grow by {BoundText(g.Bound)} {Nb(g.Bytes)}"));
                brief.Add(L.T($"wachsen um {BoundSign(g.Bound)}{Nb(g.Bytes)}", $"grow by {BoundSign(g.Bound)}{Nb(g.Bytes)}"));
                if (sh.Room is { } room && g.Bytes > room)
                {
                    parts.Add(L.T($"nur noch {Nb(room)} Platz, ältere Punkte gehen verloren", $"only {Nb(room)} room left, older points will be lost"));
                    brief.Add(L.T("ältere gehen verloren", "older ones get lost"));
                    tone = UiTone.Warn;
                }
            }
            else if (!gentle)
            {
                parts.Add(L.T("Optimieren kann ältere davon verdrängen", "optimizing may push out older ones"));
                brief.Add(L.T("können verdrängt werden", "may be pushed out"));
            }
        }
        ShadowNote = string.Join(" · ", parts);
        ShadowShort = string.Join(" · ", brief);
        ShadowTone = tone;
        ShadowTip = ShadowNote + "\n\n" + ShadowWhy;
    }

    /// <summary>SMART gelesen: Messpunkt speichern, Verlauf zeigen und bei Verschlechterung warnen.</summary>
    private void OnHealthLoaded(DriveViewModel d)
    {
        if (d.Health is not { } h) return;
        if (Demo)
        {
            d.Trend = d.Letter == "E:"
                ? new HealthTrend(DateTime.Today.AddDays(-41), 12, [new HealthChange(L.T("Neu zugewiesene Sektoren", "Reallocated sectors"), 0, 8, false, true), new HealthChange(L.T("Schwebende Sektoren", "Pending sectors"), 0, 3, false, true)])
                : new HealthTrend(DateTime.Today.AddDays(-41), 12, d.Letter == "C:" ? [new HealthChange(L.T("Über Warntemperatur", "Above warning temperature"), 6, 14, true, false)] : []);
            return;
        }
        if (h.State == HealthState.Unknown && !h.HasDetails) return;
        string key = HealthHistory.KeyOf(h, d.Info.Model, d.Info.DiskNumber);
        var changes = HealthHistory.Record(key, h);
        var trend = HealthHistory.Trend(HealthHistory.Load(key));
        // alle Laufwerke derselben Platte zeigen denselben Verlauf
        foreach (var other in Drives.Where(o => o.Info.DiskNumber == d.Info.DiskNumber && d.Info.DiskNumber >= 0)) other.Trend = trend;
        d.Trend = trend;
        // ohne Seriennummer ist die Zuordnung zur Platte unsicher (baugleiche Platten): nur den Verlauf zeigen, nicht warnen
        if (HealthHistory.IsFallbackKey(key)) return;
        if (changes.Count == 0 || !Settings.HealthTrendWarnings) return;
        bool heatOnly = changes.All(c => c.Heat);
        bool critical = changes.Any(c => c.Critical);
        string title = heatOnly
            ? L.T($"{d.Name}: Die SSD war zu warm", $"{d.Name}: the SSD ran too hot")
            : L.T($"{d.Name}: SMART-Werte verschlechtert", $"{d.Name}: SMART values got worse");
        string text = string.Join("\n", changes.Select(c => c.Text))
            + (heatOnly
                ? L.T("\nBesser kühlen (Kühlkörper, Luftstrom), sonst drosselt die SSD und altert schneller.", "\nImprove cooling (heatsink, airflow), otherwise the SSD throttles and ages faster.")
                : L.T("\nBitte wichtige Daten sichern. Gimbo fragt vor dem Optimieren nach.", "\nPlease back up important data. Gimbo asks before optimizing."));
        Notify?.Invoke(new Notice(critical ? NoticeKind.Warning : NoticeKind.Info, title, text));
    }

    partial void OnSelectedChanged(DriveViewModel? value)
    {
        if (value != null) Settings.LastDrive = value.Letter;
        LegendPin = null;
        OnPropertyChanged(nameof(PrimaryIsTrim));
        OnPropertyChanged(nameof(CanStartSelected));
        OnPropertyChanged(nameof(SelectedRunning));
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedAnalyzing));
        RefreshSelected();
        UpdateShadowNote();
        RefreshFragChart();
    }

    public ClusterMap? RequestMap(int cells)
    {
        _cells = Math.Max(1, cells);
        var m = Selected?.Model;
        if (m == null) return null;
        var map = m.BuildMap(_cells);
        UpdateMapInfo(map);
        return map;
    }

    private void UpdateMapInfo(ClusterMap? map)
    {
        if (map == null || Selected == null) { MapInfo = ""; return; }
        long bytes = map.PerCell * Selected.Info.ClusterSize;
        MapInfo = L.T($"  ·  {Fmt.Number(map.Cells)} Kästchen · je {Fmt.Bytes(bytes)}", $"  ·  {Fmt.Number(map.Cells)} blocks · {Fmt.Bytes(bytes)} each");
    }

    /// <summary>Karte und Kennzahlen des gewählten Laufwerks neu aufbauen.</summary>
    public void RefreshSelected()
    {
        var model = Selected?.Model;
        HasModel = model != null;
        MapNote = model?.Note ?? "";
        ClusterMap? map = model?.BuildMap(_cells);
        UpdateMapInfo(map);
        MapChanged?.Invoke(map);
        RefreshStats(full: true);
        RefreshHealth();
    }

    private void RefreshStats(bool full)
    {
        var d = Selected;
        var model = d?.Model;
        AnalyzePrompt = d is { Model: null, Supported: true, IsWorking: false, Blocked: false } && d.State != DriveState.Failed && CanWork;
        if (d is { Blocked: true, Stats: { } bs })
        {
            StatRows.Clear();
            Legend.Clear();
            TopFragmented.Clear();
            SetVerdict(d, bs);
            StatRows.Add(new StatRow(L.T("Frei", "Free"), Fmt.Bytes(d.Info.FreeBytes), Fmt.Percent((double)d.Info.FreeBytes / Math.Max(1, d.Info.TotalBytes), 0)));
            StatRows.Add(new StatRow(L.T("Belegt", "Used"), Fmt.Bytes(d.Info.UsedBytes)));
            StatRows.Add(new StatRow(L.T("Analyse", "Analysis"), "Windows", L.T("Laufwerk gesperrt", "drive locked")));
            FragmentationVerdict = d.BlockedText;
            VerdictTone = UiTone.Info;
            return;
        }
        if (d == null || model == null)
        {
            StatRows.Clear();
            Legend.Clear();
            TopFragmented.Clear();
            Fragmentation = 0;
            FragmentationText = "–";
            VerdictTone = UiTone.Neutral;
            FragmentationVerdict = d == null ? "" : !d.Supported
                ? L.T($"{d.Info.FileSystem} wird nicht unterstützt", $"{d.Info.FileSystem} is not supported")
                : !CanWork ? L.T("Administratorrechte nötig", "Administrator rights needed")
                : d.State == DriveState.Failed ? L.T("Analyse nicht möglich", "Analysis not possible")
                : d.State == DriveState.Analyzing ? L.T("Wird analysiert …", "Analysing …")
                : L.T("Noch nicht analysiert", "Not analysed yet");
            Recommendation = d?.Known is { } k && d.State != DriveState.Analyzing
                ? L.T($"Zuletzt {Fmt.Percent(k.Fragmentation)} fragmentiert ({DriveViewModel.KnownDate(k)})",
                      $"Last {Fmt.Percent(k.Fragmentation)} fragmented ({DriveViewModel.KnownDate(k)})")
                : "";
            return;
        }
        var s = model.ComputeStats();
        d.Stats = s;
        SetVerdict(d, s);

        var rows = new List<StatRow>
        {
            new(L.T("Dateien", "Files"), Fmt.Number(s.Files), L.T($"{Fmt.Number(s.Folders)} Ordner", $"{Fmt.Number(s.Folders)} folders")),
            new(L.T("Fragmentiert", "Fragmented"), Fmt.Number(s.FragmentedFiles), Fmt.Bytes(s.Bytes(s.FragmentedClusters)), VerdictTone == UiTone.Error),
            new(L.T("Überzählig", "Extra pieces"), Fmt.Number(s.ExcessFragments), L.T("Teile", "pieces")),
            new(L.T("Frei", "Free"), Fmt.Bytes(s.Bytes(s.FreeClusters)), Fmt.Percent((double)s.FreeClusters / Math.Max(1, model.TotalClusters), 0)),
            new(L.T("Freie Lücken", "Free gaps"), Fmt.Number(s.FreeGaps), L.T($"größte {Fmt.Bytes(s.Bytes(s.LargestGap))}", $"largest {Fmt.Bytes(s.Bytes(s.LargestGap))}")),
            new("MFT", Fmt.Bytes(s.Bytes(s.MftClusters)), MftHint(model)),
        };
        if (StatRows.Count == rows.Count)
        {
            for (int i = 0; i < rows.Count; i++) if (StatRows[i] != rows[i]) StatRows[i] = rows[i];
        }
        else
        {
            StatRows.Clear();
            foreach (var r in rows) StatRows.Add(r);
        }
        UpdateLegend(model);
        if (!full) return;
        TopFragmented.Clear();
        foreach (var f in model.MostFragmented(60))
        {
            string path = model.PathOf(f);
            TopFragmented.Add(new FragmentedRow(f.Name, Path.GetDirectoryName(path) ?? "", f.Fragments, Fmt.Bytes(f.Size > 0 ? f.Size : f.Clusters * s.ClusterSize)));
        }
    }

    private void SetVerdict(DriveViewModel d, VolumeStats s)
    {
        if (d.FragUnknown)
        {
            // gesperrt und ohne Wert von Windows: nicht „0 %, alles in Ordnung“ melden
            Fragmentation = 0;
            FragmentationText = "–";
            FragmentationVerdict = L.T("Fragmentierung unbekannt", "Fragmentation unknown");
            VerdictTone = UiTone.Neutral;
            Recommendation = "";
            return;
        }
        Fragmentation = s.Fragmentation;
        FragmentationText = Fmt.Percent(s.Fragmentation);
        // Urteil und Empfehlung nach dem Anteil, den ein Lauf auch verbessern kann (ohne Ausgeschlossenes, Gesperrtes, Komprimiertes)
        double act = s.ActionableFragmentation;
        double fixedShare = Math.Max(0, s.Fragmentation - act);
        string fixedNote = fixedShare >= 0.001
            ? " " + L.T($"(davon {Fmt.Percent(fixedShare)} ausgeschlossen, gesperrt oder komprimiert)", $"(of which {Fmt.Percent(fixedShare)} excluded, locked or compressed)")
            : "";
        if (d.IsSsd)
        {
            (FragmentationVerdict, VerdictTone) = act < 0.02
                ? (L.T("Bestens in Ordnung", "In great shape"), UiTone.Ok)
                : (L.T("Für eine SSD unkritisch", "No issue for an SSD"), UiTone.Info);
            Recommendation = L.T("TRIM hält die SSD schnell. Defragmentiert werden nur sehr zersplitterte Dateien.", "TRIM keeps the SSD fast. Only heavily split files get defragmented.");
            return;
        }
        (FragmentationVerdict, VerdictTone) = act switch
        {
            < 0.02 => (L.T("Bestens in Ordnung", "In great shape"), UiTone.Ok),
            < 0.08 => (L.T("Leicht fragmentiert", "Slightly fragmented"), UiTone.Warn),
            _ => (L.T("Stark fragmentiert", "Heavily fragmented"), UiTone.Error),
        };
        Recommendation = (ChooseJob(d, s) == JobKind.Optimize || act >= 0.02
            ? L.T("Empfohlen: Optimieren", "Recommended: optimize")
            : L.T("Keine Optimierung nötig", "No optimization needed")) + fixedNote;
    }

    /// <summary>
    /// Was Automatik und „Pflegen“ hier tun: mit Laufwerksregel und Schonmodus, und nur nach dem Anteil der Fragmentierung,
    /// den ein Lauf auch verbessern kann (sonst startet jeder Termin einen Lauf, der an ausgeschlossenen Dateien nichts ändert).
    /// </summary>
    private JobKind? ChooseJob(DriveViewModel d, VolumeStats? s)
    {
        var act = s is { MovableFragmentedClusters: { } movable } ? s with { FragmentedClusters = movable } : s;
        return AutoPlan.Choose(d.Info, act, Settings, Settings.ForDrive(d.Letter, d.Gentle(Settings, JobKind.Optimize)));
    }

    private void UpdateLegend(VolumeModel model)
    {
        var totals = model.Map?.Totals() ?? new long[ClusterKinds.Count];
        var items = new List<LegendItem>();
        foreach (var k in Palette.Legend)
        {
            long c = totals[(int)k];
            if (c == 0 && k is ClusterKind.Optimized or ClusterKind.Boot or ClusterKind.MftZone or ClusterKind.Large) continue;
            items.Add(new LegendItem(k, ClusterKinds.Name(k), Fmt.Percent((double)c / Math.Max(1, model.TotalClusters)), ClusterKinds.Description(k)));
        }
        // festgehaltene Kategorie gibt es auf diesem Laufwerk nicht (mehr): loslassen
        if (LegendPin is { } pin && items.All(i => i.Kind != pin)) LegendPin = null;
        if (items.Count == Legend.Count && items.Select(i => i.Kind).SequenceEqual(Legend.Select(i => i.Kind)))
        {
            for (int i = 0; i < items.Count; i++)
                if (Legend[i] != items[i]) Legend[i] = items[i];
            return;
        }
        Legend.Clear();
        foreach (var i in items) Legend.Add(i);
    }

    /// <summary>Nach einem Designwechsel: Legenden-Pinsel neu.</summary>
    public void ThemeChanged()
    {
        var items = Legend.ToList();
        Legend.Clear();
        foreach (var i in items) Legend.Add(i);
    }

    private void RefreshHealth()
    {
        HealthRows.Clear();
        HasSmartDetails = false; // erst wieder an, wenn dieses Laufwerk Details liefert (nicht vom vorigen stehen lassen)
        var h = Selected?.Health;
        if (h == null)
        {
            HealthSummary = L.T("Wird gelesen …", "Reading …");
            HealthTone = UiTone.Neutral;
            HealthNote = "";
            return;
        }
        HealthSummary = h.Summary;
        HealthTone = h.State switch { HealthState.Good => UiTone.Ok, HealthState.Warning => UiTone.Warn, HealthState.Bad => UiTone.Error, _ => UiTone.Neutral };
        HealthNote = string.Join(" ", h.Notes);
        if (h.Temperature is { } t) HealthRows.Add(new(L.T("Temperatur", "Temperature"), $"{t} °C", t >= 55 ? UiTone.Warn : UiTone.Neutral, SmartExplain.Ata(194)));
        if (h.PowerOnHours is { } hrs) HealthRows.Add(new(L.T("Betriebsstunden", "Power-on hours"), Fmt.Number(hrs) + " h", UiTone.Neutral, SmartExplain.Ata(9)));
        if (h.PowerCycles is { } pc) HealthRows.Add(new(L.T("Einschaltvorgänge", "Power cycles"), Fmt.Number(pc), UiTone.Neutral, SmartExplain.Ata(12)));
        if (h.Wear is { } w) HealthRows.Add(new(L.T("Lebensdauer verbraucht", "Life used"), $"{w} %", w >= 90 ? UiTone.Error : w >= 70 ? UiTone.Warn : UiTone.Ok, SmartExplain.Nvme("used")));
        if (h.BytesWritten is { } bw && bw > 0) HealthRows.Add(new(L.T("Geschrieben", "Written"), Fmt.Bytes(bw), UiTone.Neutral, SmartExplain.Nvme("written")));
        if (h.Reallocated is { } ra) HealthRows.Add(new(L.T("Neu zugewiesen", "Reallocated"), Fmt.Number(ra), ra > 0 ? UiTone.Warn : UiTone.Ok, SmartExplain.Ata(5)));
        if (h.Pending is { } pe) HealthRows.Add(new(L.T("Schwebend", "Pending"), Fmt.Number(pe), pe > 0 ? UiTone.Warn : UiTone.Ok, SmartExplain.Ata(197)));
        if (h.ReadErrorsUncorrected is { } re) HealthRows.Add(new(L.T("Lesefehler", "Read errors"), Fmt.Number(re), re > 0 ? UiTone.Error : UiTone.Ok, SmartExplain.Ata(187)));
        if (h.UnsafeShutdowns is { } us) HealthRows.Add(new(L.T("Unsicher aus", "Unsafe shutdowns"), Fmt.Number(us), UiTone.Neutral, SmartExplain.Nvme("unsafe")));
        if (h.StartStopCycles is { } c && h.PowerCycles == null) HealthRows.Add(new(L.T("Starts", "Start/stops"), Fmt.Number(c), UiTone.Neutral, SmartExplain.Ata(4)));
        if (h.SpindleRpm is { } rpm) HealthRows.Add(new(L.T("Drehzahl", "Spindle"), L.T($"{Fmt.Number(rpm)} U/min", $"{Fmt.Number(rpm)} rpm"), UiTone.Neutral, L.T("Umdrehungen pro Minute der Platte: 5400 leise und sparsam, 7200 schneller.", "Revolutions per minute: 5400 quiet and frugal, 7200 faster.")));
        if (h.WarnTempMinutes is { } wm && h.CritTempMinutes is { } cm)
            HealthRows.Add(new(L.T("Zu warm", "Too hot"), cm > 0 ? L.T($"{Fmt.Number(cm)} min kritisch", $"{Fmt.Number(cm)} min critical") : $"{Fmt.Number(wm)} min",
                cm > 0 ? UiTone.Error : wm > 0 ? UiTone.Warn : UiTone.Ok,
                L.T($"So lange war die SSD bisher insgesamt über ihrer Warntemperatur ({Fmt.Number(wm)} min) bzw. über der kritischen Temperatur ({Fmt.Number(cm)} min). Steigt der Wert, bremst sie sich selbst und altert schneller: für bessere Kühlung sorgen. Gimbo warnt, wenn neue Minuten dazukommen.",
                    $"How long the SSD has been above its warning temperature ({Fmt.Number(wm)} min) or critical temperature ({Fmt.Number(cm)} min) so far. If this grows, it throttles itself and ages faster: improve cooling. Gimbo warns when new minutes are added.")));
        if (Selected?.Trend is { } tr)
        {
            string since = tr.Since.ToString(L.German ? "dd.MM.yyyy" : "d MMM yyyy", L.Culture);
            bool worse = tr.Changes.Any(c => !c.Heat);
            HealthRows.Add(new(L.T("Verlauf", "History"), worse ? L.T("verschlechtert", "got worse") : tr.Samples < 2 ? L.T("beginnt", "starting") : L.T("unverändert", "unchanged"),
                worse ? UiTone.Warn : UiTone.Ok,
                L.T($"Gimbo merkt sich die Werte bei jedem Einlesen (seit {since}, {tr.Samples} Messpunkte) und warnt, wenn defekte Sektoren, Fehler oder Hitzeminuten dazukommen.",
                    $"Gimbo records the values every time they are read (since {since}, {tr.Samples} samples) and warns when bad sectors, errors or heat minutes are added.")
                + (tr.Changes.Count > 0 ? "\n\n" + string.Join("\n", tr.Changes.Select(c => c.Text)) : "")));
        }
        HasSmartDetails = h.HasDetails;
    }

    // ================= Takt =================

    /// <summary>Hauptfenster sichtbar; versteckt wird weniger oft neu gerechnet.</summary>
    public bool WindowVisible
    {
        get => _windowVisible;
        set
        {
            if (_windowVisible == value) return;
            _windowVisible = value;
            _hiddenSince = value ? -1 : _clock.ElapsedMilliseconds;
            _trimmed = false;
            _modelsReleased = false;
            if (value) RestoreReleased();
        }
    }

    private bool _windowVisible = true;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _lastSecond, _lastStats, _lastOtherStats, _lastIdleCheck, _hiddenSince = -1;
    private bool _trimmed, _modelsReleased, _keepAwake;
    private int _summaryTicks;
    /// <summary>Laufwerke, deren Karte im Infobereich freigegeben wurde (beim Öffnen des Fensters wieder einlesen).</summary>
    private readonly HashSet<string> _released = new(StringComparer.OrdinalIgnoreCase);

    private void Tick()
    {
        long now = _clock.ElapsedMilliseconds;
        bool busy = false;
        foreach (var d in Drives)
        {
            if (d.IsRunning) d.Poll();
            busy |= d.IsWorking;
        }
        if (now - _lastSecond >= 950)
        {
            _lastSecond = now;
            // nächster Zeitplan-Termin im Seitenkopf: nach dem Termin auf den folgenden springen
            if (++_summaryTicks % 30 == 0) OnPropertyChanged(nameof(NextRunText));
            // Fenster versteckt (Infobereich): Statistik nur alle 10 s statt jede Sekunde neu rechnen
            if (WindowVisible || now - _lastStats >= 10_000)
            {
                _lastStats = now;
                if (Selected?.IsRunning == true) RefreshStats(full: false);
            }
            // andere Laufwerke brauchen in der Liste nur Fragmentierung und Belegung: seltener rechnen (hält die Sperre des Modells
            // kürzer, an der auch der Lauf hängt); pausierte ändern sich nicht
            if (now - _lastOtherStats >= (WindowVisible ? 5_000 : 10_000))
            {
                _lastOtherStats = now;
                foreach (var d in Drives) if (d.State == DriveState.Running && d != Selected) d.RefreshStats();
            }
            OnPropertyChanged(nameof(RunningText));
            OnPropertyChanged(nameof(OverallProgress));
            CheckBattery();
            CheckUserPresence();
            // Windows nur wach halten, solange wirklich gearbeitet wird (nicht während einer Pause, z. B. im Akkubetrieb)
            bool awake = Drives.Any(d => d.State is DriveState.Running or DriveState.Analyzing);
            if (awake != _keepAwake)
            {
                _keepAwake = awake;
                Power.KeepAwake(awake);
            }
        }
        if (now - _lastIdleCheck >= 30_000)
        {
            _lastIdleCheck = now;
            ResumeLeftovers();
            CheckIdleAutomation();
        }
        // nur im Infobereich und nichts zu tun: einmal Speicher an Windows zurückgeben (nach jedem Lauf im Hintergrund erneut)
        if (busy && _hiddenSince >= 0)
        {
            _hiddenSince = now;
            _trimmed = false;
            _modelsReleased = false;
        }
        else if (_hiddenSince >= 0)
        {
            // länger im Infobereich: auch die eingelesenen Karten freigeben, sonst bleiben sie dauerhaft im Speicher
            if (!_modelsReleased && now - _hiddenSince >= 5 * 60_000 && ReleaseModels())
            {
                _modelsReleased = true;
                _trimmed = false;
            }
            if (!_trimmed && now - _hiddenSince >= 5_000)
            {
                _trimmed = true;
                MemoryTrim.Now();
            }
        }
        // Takt: während eines Laufs viermal pro Sekunde, sonst einmal (spart Rechenzeit im Leerlauf)
        var want = TimeSpan.FromMilliseconds(busy ? 250 : 1000);
        if (_tick.Interval != want) _tick.Interval = want;
    }

    /// <summary>
    /// Im Infobereich und nichts zu tun: eingelesene Modelle freigeben (der letzte Stand bleibt für die Liste erhalten).
    /// Rückgabe false, wenn es gerade nicht geht (Fenster nur minimiert, Durchgang offen); dann später erneut.
    /// </summary>
    private bool ReleaseModels()
    {
        if (Demo || _batchActive || _preparing > 0 || Application.Current?.MainWindow is { IsVisible: true }) return false;
        foreach (var d in Drives)
        {
            if (d.Model == null || d.IsWorking) continue;
            RememberStats(d);
            _released.Add(d.Letter);
            d.Model = null;
        }
        return true;
    }

    /// <summary>Fenster wieder offen: die Karte des gewählten Laufwerks neu einlesen, wenn sie im Infobereich freigegeben wurde.</summary>
    private void RestoreReleased()
    {
        if (_released.Count == 0) return;
        var d = Selected;
        bool again = d != null && _released.Contains(d.Letter);
        _released.Clear();
        if (again && d is { Model: null, Supported: true, IsWorking: false, Blocked: false } && CanWork) _ = d.AnalyzeAsync(Settings);
    }

    /// <summary>Fortschritt über alle laufenden Laufwerke (0…1).</summary>
    public double OverallProgress
    {
        get
        {
            var run = Drives.Where(d => d.IsRunning || d.State == DriveState.Queued).ToList();
            if (_batchActive && _batchTotal > 0)
                return Math.Clamp((_batchDone + run.Sum(d => d.Progress)) / _batchTotal, 0, 1);
            return run.Count == 0 ? 0 : run.Average(d => d.Progress);
        }
    }

    // ================= Aktionen =================

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AnalyzeAsync()
    {
        if (Selected is { } d) await d.AnalyzeAsync(Settings);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AnalyzeCheckedAsync()
    {
        // nichts angekreuzt: alle Laufwerke neu einlesen, die gerade nicht arbeiten (der Knopf heißt dann „Alle analysieren“)
        var list = Drives.Where(d => d.IsChecked && d.Supported).ToList();
        if (list.Count == 0) list = Drives.Where(d => d.Supported && !d.IsWorking).ToList();
        await Task.WhenAll(list.Select(d => d.AnalyzeAsync(Settings)));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OptimizeAsync()
    {
        if (Selected is not { } d) return;
        // SSD (ohne TRIM zeigt die Karte „Optimieren“): nichts umsortieren wie bei einer HDD, sondern wie Defragmentieren
        // behandeln, mit derselben Rückfrage
        if (d.IsSsd)
        {
            await DefragmentAsync();
            return;
        }
        await StartBatchAsync([(d, JobKind.Optimize)], false);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task DefragmentAsync()
    {
        if (Selected is not { } d) return;
        if (d.IsSsd && !Dialog.Ask(L.T("Eine SSD defragmentieren?\n\nSSDs werden durch Zusammenfügen kaum schneller. Gimbo fasst nur Dateien mit mindestens "
                                           + Settings.SsdMinFragments + " Teilen an, um Schreiblast zu sparen. Für SSDs ist TRIM die eigentliche Pflege.",
                                       "Defragment an SSD?\n\nSSDs barely get faster from joining files. Gimbo only touches files with at least "
                                           + Settings.SsdMinFragments + " pieces to save writes. For SSDs, TRIM is the real maintenance."), DialogKind.Question, defaultNo: true))
            return;
        await StartBatchAsync([(d, JobKind.Defragment)], false);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task TrimAsync() => StartBatchAsync(Selected is { } d ? [(d, JobKind.Retrim)] : [], false);

    /// <summary>Nur freien Platz zusammenfassen.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConsolidateAsync() => StartBatchAsync(Selected is { } d ? [(d, JobKind.Consolidate)] : [], false);

    /// <summary>Boot-Optimierung: Start-Layout von Windows erneuern und Startdateien in Ladereihenfolge nach vorn.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task BootOptimizeAsync() => Selected is { } d ? BootOptimizeDriveAsync(d) : Task.CompletedTask;

    /// <summary>Dateisystem des gewählten Laufwerks prüfen (chkdsk /scan).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task CheckDriveAsync() => StartBatchAsync(Selected is { } d ? [(d, JobKind.Check)] : [], false);

    /// <summary>Eigene Regeln für das gewählte Laufwerk.</summary>
    [RelayCommand]
    private void ShowRules()
    {
        if (Selected is not { } d) return;
        var before = string.Join("|", Settings.DriveRules.GetValueOrDefault(d.Letter)?.Exclusions ?? []);
        var w = new Views.DriveRulesWindow(Settings, d) { Owner = Application.Current.MainWindow };
        if (w.ShowDialog() != true) return;
        Settings.Save();
        UpdateShadowNote();
        var after = string.Join("|", Settings.DriveRules.GetValueOrDefault(d.Letter)?.Exclusions ?? []);
        // Ausschlüsse geändert: vor dem nächsten Lauf im Speicher neu einordnen, auch wenn das Laufwerk gerade wartet oder
        // arbeitet (ein wartender Lauf ordnet vor dem Start neu ein); kein neues Einlesen
        if (before != after) d.NeedsReclassify = true;
    }

    /// <summary>
    /// Bestimmte Dateien und Ordner zusammenfügen (Explorer, Drag-and-drop, Karte, Befehlszeile). Je Laufwerk ein Lauf.
    /// Rückgabe: false, wenn nichts gestartet werden konnte.
    /// </summary>
    public async Task<bool> DefragFilesAsync(IEnumerable<string> paths)
    {
        var groups = paths.Where(p => !string.IsNullOrWhiteSpace(p))
            .GroupBy(p => CommandLine.DriveOf(p.Trim().Trim('"').Length >= 2 ? p.Trim().Trim('"')[..2] : p) ?? "?", StringComparer.OrdinalIgnoreCase).ToList();
        var jobs = new List<(DriveViewModel, JobKind)>();
        var map = new Dictionary<DriveViewModel, List<string>>();
        var problems = new List<string>();
        foreach (var g in groups)
        {
            if (g.Key == "?")
            {
                // ohne Laufwerksbuchstaben (z. B. Netzwerkpfad \\server\…): klar sagen, welcher Pfad gemeint ist
                problems.AddRange(g.Select(p => L.T($"Pfad ohne Laufwerk: {p.Trim().Trim('"')}", $"Path without a drive: {p.Trim().Trim('"')}")));
                continue;
            }
            var d = Drives.FirstOrDefault(x => x.Letter.Equals(g.Key, StringComparison.OrdinalIgnoreCase));
            if (d == null) { problems.Add(L.T($"{g.Key} ist kein lokales Laufwerk", $"{g.Key} is not a local drive")); continue; }
            if (!d.Supported) { problems.Add(L.T($"{d.Name}: {d.Info.FileSystem} wird nicht unterstützt", $"{d.Name}: {d.Info.FileSystem} is not supported")); continue; }
            if (d.IsWorking) { problems.Add(L.T($"{d.Name} ist gerade beschäftigt", $"{d.Name} is busy right now")); continue; }
            if (d.Blocked) { problems.Add(L.T($"{d.Name}: Windows sperrt hier den Zugriff auf einzelne Dateien", $"{d.Name}: Windows blocks access to single files here")); continue; }
            jobs.Add((d, JobKind.Files));
            map[d] = g.ToList();
        }
        if (problems.Count > 0) StatusLine = string.Join(" · ", problems);
        if (jobs.Count == 0)
        {
            if (problems.Count > 0) Notify?.Invoke(new Notice(NoticeKind.Warning, L.T("Nicht möglich", "Not possible"), string.Join("\n", problems)));
            return false;
        }
        Selected = jobs[0].Item1;
        NavigateRequested?.Invoke("drives");
        return await StartBatchAsync(jobs, false, map);
    }

    /// <summary>Auftrag von der Befehlszeile oder aus dem Explorer ausführen. Rückgabe: Ergebniszeilen für die Konsole.</summary>
    public async Task<string> ExecuteAsync(CliCommand cmd)
    {
        if (!CanWork) return L.T("Administratorrechte nötig.", "Administrator rights needed.");
        List<DriveViewModel> Pick()
        {
            if (cmd.AllDrives) return Drives.Where(d => d.Supported && !d.Info.Removable).ToList();
            return cmd.Drives.Select(l => Drives.FirstOrDefault(d => d.Letter.Equals(l, StringComparison.OrdinalIgnoreCase))).OfType<DriveViewModel>().Where(d => d.Supported).ToList();
        }
        var list = Pick();
        var missing = cmd.Drives.Where(l => list.All(d => !d.Letter.Equals(l, StringComparison.OrdinalIgnoreCase))).ToList();
        switch (cmd.Action)
        {
            case CliAction.Analyze:
                await Task.WhenAll(list.Select(d => d.AnalyzeAsync(Settings)));
                break;
            case CliAction.Maintain:
                if (cmd.Drives.Count == 0 && !cmd.AllDrives) list = Drives.Where(d => d.Supported && AutoPlan.Includes(Settings, d.Letter) && AutoRemovableOk(d)).ToList();
                await MaintainAsync(list.Where(d => !d.IsWorking).ToList(), automatic: false, force: false);
                break;
            case CliAction.Run when cmd.Job == JobKind.Files:
                await DefragFilesAsync(cmd.Paths);
                list = Drives.Where(d => cmd.Drives.Contains(d.Letter, StringComparer.OrdinalIgnoreCase)).ToList();
                break;
            case CliAction.Run when cmd.Job == JobKind.BootOptimize:
                if (list.Count == 0 && Drives.FirstOrDefault(d => d.Info.IsSystem) is { } sys) list = [sys];
                foreach (var d in list)
                {
                    int gen = _stopGeneration;
                    await BootOptimizeDriveAsync(d);
                    if (gen != _stopGeneration) break; // „Alle stoppen“: keine weiteren Laufwerke
                }
                break;
            case CliAction.Run:
                if (list.Count > 0) Selected = list[0];
                await StartBatchAsync(list.Select(d => (d, cmd.Job)).ToList(), false);
                break;
        }
        var lines = list.Select(d => $"{d.Name}: " + (cmd.Action == CliAction.Analyze ? d.FragText : d.ResultText.Length > 0 ? d.ResultText : L.T("nichts gestartet", "nothing started"))).ToList();
        lines.AddRange(missing.Select(l => L.T($"{l}: nicht gefunden oder nicht unterstützt", $"{l}: not found or not supported")));
        return string.Join(Environment.NewLine, lines);
    }

    private async Task BootOptimizeDriveAsync(DriveViewModel d)
    {
        if (!d.Info.IsSystem)
        {
            Dialog.Info(L.T("Die Boot-Optimierung gilt nur für das Windows-Laufwerk.", "Boot optimization only applies to the Windows drive."));
            return;
        }
        if (d.IsWorking) return;
        if (Settings.RefreshBootLayout && !Demo)
        {
            StatusLine = L.T("Windows erstellt das Start-Layout neu …", "Windows is rebuilding the boot layout …");
            // solange als „wartet“ markieren, damit kein anderer Lauf auf C: dazwischen startet; „Stoppen“ bricht ab
            var prep = BeginPrep(d);
            d.State = DriveState.Queued;
            d.Phase = StatusLine;
            bool stopped;
            try
            {
                try { await SystemTools.RefreshBootLayoutAsync(prep.Token); }
                catch (OperationCanceledException) { }
            }
            finally
            {
                stopped = prep.IsCancellationRequested;
                d.State = DriveState.Idle;
                d.Phase = "";
                EndPrep(prep);
            }
            if (stopped)
            {
                d.ResultTone = UiTone.Warn;
                d.ResultText = L.T("Abgebrochen", "Cancelled");
                StatusLine = L.T("Gestoppt", "Stopped");
                return;
            }
            if (ShuttingDown) return; // Programm endet gerade: keinen Lauf mehr starten
            d.Model = null; // neu einlesen, damit die Startdateien stimmen
        }
        await StartBatchAsync([(d, JobKind.BootOptimize)], false);
    }

    /// <summary>MFT zusammenfügen.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MftOptimizeAsync() => StartBatchAsync(Selected is { } d ? [(d, JobKind.MftOptimize)] : [], false);

    private static string MftHint(VolumeModel model)
    {
        var mft = model.Files.FirstOrDefault(f => (f.Flags & FileFlags.Mft) != 0);
        if (mft == null) return model.ScanMethod;
        return mft.Fragments <= 1 ? L.T("1 Stück", "1 piece") : L.T($"{mft.Fragments} Teile", $"{mft.Fragments} pieces");
    }

    /// <summary>Ausgewählte Laufwerke pflegen: HDDs optimieren, SSDs TRIM, jeweils was nötig ist.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task MaintainCheckedAsync()
    {
        var list = Drives.Where(d => d.IsChecked && d.Supported && !d.IsWorking).ToList();
        if (list.Count == 0) return;
        await MaintainAsync(list, automatic: false, force: true);
    }

    /// <summary>
    /// Pflege laut Einstellungen, nur wo nötig. reason "schedule"/"idle" läuft unbeaufsichtigt (pausiert bei Benutzung,
    /// keine Rückfragen); "manual"/"tray" hat der Nutzer selbst angestoßen und läuft wie ein normaler Lauf.
    /// </summary>
    public async Task RunAutomaticAsync(string reason)
    {
        bool unattended = reason is "schedule" or "idle";
        if (AnyRunning) return;
        if (!CanWork)
        {
            if (unattended) FinishEmpty(new BatchOutcome(true, 0));
            return;
        }
        // vorheriger Zeitplan-Termin: fällt der Lauf ganz wegen Hitze aus, gilt der Termin als nicht erledigt
        DateTime? prevScheduled = null;
        // bei unlesbaren Einstellungen gelten Standardwerte (Zeitplan aus): die vom Nutzer eingerichtete Aufgabe trotzdem pflegen
        if (reason == "schedule" && !Demo && !Settings.LoadFailed)
        {
            // Schutz vor einer veralteten Windows-Aufgabe (z. B. noch täglich, obwohl „monatlich“ eingestellt ist): nur
            // pflegen, wenn laut Einstellungen ein Termin fällig ist, sonst überspringen und die Aufgabe richtigstellen
            var now = DateTime.Now;
            if (!ScheduleCheck.IsDue(Settings, now, Settings.LastScheduledRun))
            {
                StatusLine = L.T("Zeitplan: heute kein Termin, Aufgabe wird geprüft", "Schedule: no run due today, checking the task");
                await VerifyScheduleAsync();
                FinishEmpty(new BatchOutcome(true, 0));
                return;
            }
            prevScheduled = Settings.LastScheduledRun;
            Settings.LastScheduledRun = now;
        }
        _hotPostponed = false;
        AutomaticRun = unattended;
        Settings.LastAutoRun = DateTime.Now;
        Settings.Save();
        // auch geplante und Leerlauf-Läufe frischen die Seite Zeitplan auf
        OnPropertyChanged(nameof(LastAutoRunText));
        try
        {
            var list = Drives.Where(d => d.Supported && AutoPlan.Includes(Settings, d.Letter) && !d.IsWorking && AutoRemovableOk(d)).ToList();
            bool started = await MaintainAsync(list, automatic: unattended, force: false, idle: reason == "idle");
            if (!started && _hotPostponed && prevScheduled is { } prev && !ShuttingDown)
            {
                // nur verschoben (zu warm): der Termin ist nicht erledigt, ein späterer Start der Aufgabe holt ihn nach
                Settings.LastScheduledRun = prev;
                Settings.Save();
            }
        }
        finally
        {
            AutomaticRun = false;
        }
    }

    /// <summary>Wechseldatenträger pflegt die Automatik nur, wenn sie in der Auswahl ausdrücklich angehakt sind (nicht bei „alle“).</summary>
    private bool AutoRemovableOk(DriveViewModel d) => !d.Info.Removable || Settings.AutoDrives.Count > 0;

    private async Task<bool> MaintainAsync(List<DriveViewModel> list, bool automatic, bool force, bool idle = false)
    {
        if (list.Count == 0)
        {
            // keine stille Erfolgsmeldung, wenn gar nichts gepflegt werden konnte
            Notify?.Invoke(new Notice(NoticeKind.Info, L.T("Keine Pflege möglich", "No maintenance possible"),
                L.T("Keines der gewählten Laufwerke ist verfügbar (nicht angeschlossen oder beschäftigt).",
                    "None of the selected drives is available (not connected or busy).")));
            FinishEmpty(new BatchOutcome(automatic, 0, IdleOnly: idle));
            return false;
        }
        // Analyse vorab; „Stoppen“ wirkt hier spätestens nach dem laufenden Laufwerk, danach startet nichts mehr
        var prep = BeginPrep(null);
        bool stopped;
        try
        {
            // SSDs brauchen keine Analyse: die Automatik entscheidet dort ohne Kennzahlen (TRIM oder nichts)
            foreach (var d in list.Where(d => d.Model == null && !d.Blocked && !d.IsSsd))
            {
                if (prep.IsCancellationRequested || ShuttingDown) break;
                await d.AnalyzeAsync(Settings, prep.Token);
            }
            // HDDs: Wiederherstellungspunkte kennen, bevor entschieden wird (Schonmodus ändert, ob Lücken zählen)
            foreach (var d in list.Where(d => !d.IsSsd && !d.Blocked && d.Model != null && d.Shadows == null && !d.Demo))
            {
                if (prep.IsCancellationRequested || ShuttingDown) break;
                try { await d.LoadShadowsAsync(); }
                catch (Exception ex) { Debug.WriteLine(ex); } // ohne Antwort bleibt es schonend
            }
        }
        finally
        {
            stopped = prep.IsCancellationRequested;
            EndPrep(prep);
        }
        if (ShuttingDown) return false; // Programm endet gerade: nichts mehr starten, keine Meldung
        if (stopped)
        {
            StatusLine = L.T("Gestoppt", "Stopped");
            FinishEmpty(new BatchOutcome(automatic, 0, Stopped: true, IdleOnly: idle));
            return false;
        }
        var jobs = new List<(DriveViewModel, JobKind)>();
        var unread = new List<DriveViewModel>();
        foreach (var d in list)
        {
            // Analyse fehlgeschlagen oder abgebrochen: nicht blind loslegen (der Grund steht schon am Laufwerk)
            if (d.Model == null && !d.Blocked && !d.IsSsd) { unread.Add(d); continue; }
            var job = ChooseJob(d, d.Stats);
            if (job == null && force) job = d.CanTrim ? JobKind.Retrim : d.IsSsd ? null : JobKind.Optimize;
            if (job is { } j) jobs.Add((d, j));
            else d.ResultText = L.T("Nichts zu tun: alles in Ordnung", "Nothing to do: all fine");
        }
        if (jobs.Count == 0)
        {
            Notify?.Invoke(unread.Count > 0
                ? new Notice(NoticeKind.Warning, L.T("Pflege nicht möglich", "Maintenance not possible"),
                    string.Join("\n", unread.Select(d => $"{d.Name}: {(d.ResultText.Length > 0 ? d.ResultText : L.T("nicht eingelesen", "not read"))}")))
                : new Notice(NoticeKind.Done, L.T("Alles in Ordnung", "All fine"),
                    L.T($"{list.Count} {(list.Count == 1 ? "Laufwerk" : "Laufwerke")} geprüft, keine Pflege nötig.", $"{list.Count} {(list.Count == 1 ? "drive" : "drives")} checked, no maintenance needed.")));
            FinishEmpty(new BatchOutcome(automatic, 0, IdleOnly: idle));
            return false;
        }
        if (await StartBatchAsync(jobs, automatic, idle: idle)) return true;
        FinishEmpty(new BatchOutcome(automatic, 0, IdleOnly: idle));
        return false;
    }

    /// <summary>
    /// Startet Läufe; verschiedene Platten gleichzeitig, dieselbe Platte nacheinander. resumed: Fortsetzen nach Neustart,
    /// die Rückfragen hat der Nutzer schon beim ursprünglichen Start beantwortet (kein Dialog, niemand sitzt evtl. davor).
    /// idle: von der Leerlauf-Automatik gestartet.
    /// </summary>
    private async Task<bool> StartBatchAsync(List<(DriveViewModel Drive, JobKind Job)> jobs, bool automatic, Dictionary<DriveViewModel, List<string>>? paths = null,
        bool resumed = false, bool idle = false)
    {
        // SSD: „Optimieren“ (Befehlszeile, Fortsetzen, SSD ohne TRIM) ordnet nichts um wie bei einer HDD, sondern
        // defragmentiert nur sehr zersplitterte Dateien; so stimmen auch Bericht und Verlauf
        jobs = jobs.Select(j => j.Job == JobKind.Optimize && j.Drive.IsSsd ? (j.Drive, Job: JobKind.Defragment) : j)
            .Where(j => j.Drive.Supported && !j.Drive.IsWorking).ToList();
        if (jobs.Count == 0 || !CanWork || ShuttingDown) return false;

        // Gesundheit frisch lesen und Rückfragen: solange gilt der Durchgang als „in Vorbereitung“, damit weder Leerlauf noch
        // Zeitplan dazwischen auf denselben Laufwerken starten; „Alle stoppen“ (Infobereich) verwirft ihn
        var prep = BeginPrep(null);
        try
        {
            // SMART kann sich seit dem Start geändert haben (die Automatik läuft evtl. Tage später): vor dem Schreiben neu lesen
            try { await Task.WhenAll(jobs.Where(j => j.Job is not (JobKind.Retrim or JobKind.Check)).Select(j => j.Drive).Distinct().Select(d => d.LoadHealthAsync())); }
            catch (Exception ex) { Debug.WriteLine(ex); } // dann gilt der zuletzt gelesene Stand
            if (!prep.IsCancellationRequested) AskBeforeStart(jobs, automatic, resumed);
        }
        finally
        {
            if (prep.IsCancellationRequested)
            {
                // Fortsetzen vom Nutzer gestoppt (nicht beim Beenden): nicht beim nächsten Start erneut aufnehmen
                if (resumed && !ShuttingDown && jobs.Sum(j => Settings.Pending.RemoveAll(x => x.Drive == j.Drive.Letter)) > 0) Settings.Save();
                jobs.Clear();
            }
            EndPrep(prep);
        }
        // während der Rückfragen kann ein Laufwerk anders in Arbeit gegangen sein (Analyse, Fortsetzen, zweiter Klick)
        jobs.RemoveAll(j => !j.Drive.Supported || j.Drive.IsWorking);
        // ein Dialog kann lange offen stehen: endet das Programm inzwischen, nichts mehr starten
        if (jobs.Count == 0 || ShuttingDown) return false;

        if (_outstanding == 0)
        {
            _batchTotal = 0;
            _batchDone = 0;
            lock (_batchResults) _batchResults.Clear();
            _batchAutomatic = automatic;
            _batchIdleOnly = idle;
            _batchResumedOnly = resumed;
            _batchLightOnly = true;
            _batchStarted = DateTime.Now;
            _userStopped = false;
            _keepAwake = true;
            Power.KeepAwake(true); // Windows soll während der Läufe nicht einschlafen
        }
        else
        {
            _batchAutomatic &= automatic;
            _batchIdleOnly &= idle;
            _batchResumedOnly &= resumed;
        }
        _batchLightOnly &= jobs.All(j => j.Job is JobKind.Files or JobKind.Check or JobKind.Retrim);
        // die Leiste „Danach:“ zeigt für diesen Durchgang, was wirklich passiert
        OnPropertyChanged(nameof(AfterThisRunIndex));
        _outstanding += jobs.Count;
        _batchTotal += jobs.Count;
        if (automatic) foreach (var (d, _) in jobs) _autoJobs.Add(d);
        var pending = new Dictionary<DriveViewModel, PendingRun>();
        foreach (var (d, job) in jobs)
        {
            if (job is JobKind.Check or JobKind.Analyze || Demo) continue;
            var p = new PendingRun { Drive = d.Letter, Job = job, Automatic = automatic, Started = DateTime.Now, Paths = paths?.GetValueOrDefault(d), TotalBytes = d.Info.TotalBytes };
            Settings.Pending.RemoveAll(x => x.Drive == d.Letter);
            Settings.Pending.Add(p);
            pending[d] = p;
        }
        if (pending.Count > 0)
        {
            Settings.Save();
            SetResumeTask(true);
        }
        var tasks = jobs.Select(async j =>
        {
            RunReport? report = null;
            try
            {
                // vor der ersten Optimierung einmal das Dateisystem prüfen (wenn eingestellt)
                bool check = Settings.CheckBeforeFirstOptimize && !Demo && j.Job is JobKind.Optimize or JobKind.Consolidate or JobKind.Defragment
                             && !j.Drive.Blocked && !Settings.CheckedDrives.ContainsKey(j.Drive.Letter);
                if (check)
                {
                    await j.Drive.RunAsync(JobKind.Check, Settings, GateFor(j.Drive), automatic);
                    if (j.Drive.LastCheck is not { Ok: true })
                    {
                        if (j.Drive.LastCheck is { Problems: true }) j.Drive.State = DriveState.Failed;
                        return;
                    }
                }
                report = await j.Drive.RunAsync(j.Job, Settings, GateFor(j.Drive), automatic, default, paths?.GetValueOrDefault(j.Drive));
                if (report is { Cancelled: false, DryRun: false } && j.Job is not (JobKind.Retrim or JobKind.Check) && !Demo
                    && !j.Drive.FragUnknown && !j.Drive.LastRunUnmeasured && j.Drive.Stats is { } st)
                {
                    FragHistory.Add(FragHistory.KeyOf(j.Drive.Letter, j.Drive.Info.TotalBytes), new FragPoint(DateTime.Now, st.Fragmentation, true));
                    if (j.Drive == Selected) RefreshFragChart();
                }
            }
            finally
            {
                // endet das Programm mittendrin (Herunterfahren, Beenden), bleibt der Lauf zum Fortsetzen stehen;
                // was trotzdem noch regulär fertig wurde oder scheiterte, nicht
                // ebenso, wenn das Laufwerk mittendrin verschwand (USB abgezogen): weiter, sobald es wieder da ist
                bool interrupted = (ShuttingDown && (report is null || report.Cancelled) && j.Drive.State != DriveState.Failed) || j.Drive.Vanished;
                if (pending.TryGetValue(j.Drive, out var p))
                {
                    if (!interrupted)
                    {
                        Settings.Pending.Remove(p);
                        Settings.Save();
                    }
                    else if (j.Drive.Vanished && !ShuttingDown && !_leftovers.Contains(p)) _leftovers.Add(p);
                }
                _batchDone++;
                lock (_batchResults) _batchResults.Add((j.Drive, j.Job, report));
                _autoJobs.Remove(j.Drive);
                if (j.Drive == Selected) RefreshSelected();
                if (--_outstanding == 0) FinishBatch();
                RaiseRunState();
            }
        }).ToList();
        RaiseRunState();
        await Task.WhenAll(tasks);
        return true;
    }

    /// <summary>Nach dem aktuellen Ereignis auf dem Oberflächen-Thread ausführen (nicht verschachtelt).</summary>
    private static void Later(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    /// <summary>Die Automatik hat zuletzt ein Laufwerk wegen Hitze verschoben (siehe <see cref="RunAutomaticAsync"/>).</summary>
    private bool _hotPostponed;

    /// <summary>Rückfragen vor dem Start (Wiederherstellungspunkte, SMART); nimmt abgelehnte Laufwerke aus der Liste.</summary>
    private void AskBeforeStart(List<(DriveViewModel Drive, JobKind Job)> jobs, bool automatic, bool resumed)
    {
        // Wiederherstellungspunkte: Lücken schließen verschiebt viel und kann ältere Punkte verdrängen
        if (!automatic && !resumed)
        {
            foreach (var (d, job) in jobs.ToList())
            {
                if (d.Shadows is not { Any: true } sh) continue;
                var g = Growth(d, job);
                string grow = g is { Bytes: > 0 } e
                    ? L.T($"Der Lauf lässt sie um {BoundText(e.Bound)} {Fmt.Bytes(e.Bytes)} wachsen", $"This run grows them by {BoundText(e.Bound)} {Fmt.Bytes(e.Bytes)}")
                    : "";
                if (job != JobKind.Consolidate || !Settings.ShadowCopyGentle)
                {
                    // mehr, als der Speicher der Wiederherstellungspunkte noch fassen kann: Windows löscht dann ältere
                    if (g is { } est && sh.Room is { } room && est.Bytes > room
                        && !Dialog.Ask(L.T($"{d.Name} hat {sh.Text}. {grow}, es ist aber nur noch {Fmt.Bytes(room)} Platz dafür frei.\n\nWindows löscht dann ältere Wiederherstellungspunkte. Trotzdem starten?",
                                           $"{d.Name} has {sh.Text}. {grow}, but only {Fmt.Bytes(room)} room is left for them.\n\nWindows will then delete older restore points. Start anyway?"), DialogKind.Warning, defaultNo: true))
                        jobs.RemoveAll(j => j.Drive == d);
                    continue;
                }
                string extra = grow.Length > 0 ? "\n\n" + grow + "." : "";
                if (!Dialog.Ask(L.T($"{d.Name} hat {sh.Text}.\n\n{ShadowInfo.Why}{extra}\n\nTrotzdem Lücken schließen?", $"{d.Name} has {sh.Text}.\n\n{ShadowInfo.Why}{extra}\n\nClose gaps anyway?"), DialogKind.Question, defaultNo: true))
                    jobs.RemoveAll(j => j.Drive == d);
            }
        }

        // SMART-Schutz: viel Schreiben auf einem angeschlagenen Laufwerk ist riskant
        if (Settings.CheckHealthFirst && !automatic && !resumed)
        {
            foreach (var (d, job) in jobs.ToList())
            {
                if (job is JobKind.Retrim or JobKind.Check || d.Health is not { WarnBeforeWriting: true } h) continue;
                string text = L.T($"{d.Name}: Die Gesundheitswerte sind auffällig ({h.Summary}).\n\n{string.Join(" ", h.Notes)}\nOptimieren schreibt viele Daten um. Bitte vorher wichtige Daten sichern. Trotzdem fortfahren?",
                                  $"{d.Name}: the health values look bad ({h.Summary}).\n\n{string.Join(" ", h.Notes)}\nOptimizing rewrites a lot of data. Please back up important data first. Continue anyway?");
                if (!Dialog.Ask(text, DialogKind.Warning, defaultNo: true)) jobs.RemoveAll(j => j.Drive == d);
            }
        }
        else if (automatic || (resumed && Settings.CheckHealthFirst))
        {
            // Automatik und Fortsetzen nach Neustart schreiben nie ungefragt auf Laufwerke mit Warnung (kein Dialog: evtl. sitzt niemand davor)
            // Option: die Automatik pflegt auch auffällige Laufwerke; kritische bleiben immer ausgenommen
            bool allowWarning = automatic && Settings.AutoDespiteHealthWarning;
            var skipped = new List<string>();
            foreach (var (d, job) in jobs.ToList())
                if (job is not (JobKind.Retrim or JobKind.Check) && d.Health is { WarnBeforeWriting: true } h
                    && !(allowWarning && h.State == HealthState.Warning))
                {
                    jobs.RemoveAll(j => j.Drive == d);
                    // Fortsetzen übersprungen: der Eintrag ist erledigt (sonst käme er bei jedem Start wieder)
                    if (resumed && Settings.Pending.RemoveAll(x => x.Drive == d.Letter) > 0) Settings.Save();
                    bool bad = h.State == HealthState.Bad;
                    d.ResultText = !automatic
                        ? L.T("Fortsetzen übersprungen: Gesundheitswerte auffällig", "Resume skipped: health values look bad")
                        : bad
                            ? L.T("Automatik übersprungen: Gesundheitswerte kritisch", "Automatic run skipped: health values critical")
                            : L.T("Automatik übersprungen: Gesundheitswerte auffällig (unter Zeitplan erlaubbar)", "Automatic run skipped: health values look bad (can be allowed under Schedule)");
                    skipped.Add(d.Name);
                }
            // reine Hitze sperrt nicht (kein Defekt), aber die Automatik schreibt nicht auf ein gerade zu warmes Laufwerk
            if (automatic)
                foreach (var (d, job) in jobs.ToList())
                    if (job is not (JobKind.Retrim or JobKind.Check) && d.Health is { Hot: true })
                    {
                        jobs.RemoveAll(j => j.Drive == d);
                        _hotPostponed = true;
                        d.ResultText = L.T("Laufwerk zu warm, Pflege verschoben", "Drive too warm, maintenance postponed");
                    }
            if (resumed && !automatic && skipped.Count > 0)
                Notify?.Invoke(new Notice(NoticeKind.Warning, L.T("Fortsetzen übersprungen", "Resume skipped"),
                    L.T($"{string.Join(", ", skipped)}: Die Gesundheitswerte sind auffällig. Bitte wichtige Daten sichern und den Lauf bei Bedarf selbst neu starten.",
                        $"{string.Join(", ", skipped)}: the health values look bad. Please back up important data and restart the run yourself if needed.")));
        }
    }

    // ================= Fortsetzen nach Neustart =================

    /// <summary>Das Programm endet gerade (Herunterfahren, Beenden, Neustart): angehaltene Läufe bleiben zum Fortsetzen stehen.</summary>
    public bool ShuttingDown { get; set; }

    private bool _resumeTask;

    /// <summary>Aufrufe der Aufgabenplanung der Reihe nach (sonst kann das Löschen vor dem Anlegen fertig sein).</summary>
    private Task _resumeChain = Task.CompletedTask;

    /// <summary>Noch laufendes Anlegen oder Löschen der Aufgabe „Fortsetzen“ (vor dem Beenden abwarten).</summary>
    public Task ResumeTaskPending => _resumeChain;

    /// <summary>Aufgabe „Fortsetzen“ nur, solange ein Lauf aktiv ist und Gimbo nicht ohnehin mit Windows startet.</summary>
    private void SetResumeTask(bool on)
    {
        if (Demo || ExePath.Length == 0) return;
        on &= Settings.ResumeAfterRestart && !Settings.StartWithWindows;
        if (on == _resumeTask) return;
        _resumeTask = on;
        QueueResumeTask(on);
    }

    private void QueueResumeTask(bool on)
    {
        string exe = ExePath;
        _resumeChain = _resumeChain.ContinueWith(_ => WindowsTasks.SetResume(on, exe), TaskScheduler.Default);
    }

    private void RemoveResumeTask()
    {
        if (Demo || ExePath.Length == 0) return;
        _resumeTask = false;
        QueueResumeTask(false);
    }

    /// <summary>Unterbrochene Läufe, deren Laufwerk beim Start fehlte oder beschäftigt war: werden später erneut versucht.</summary>
    private readonly List<PendingRun> _leftovers = new();

    /// <summary>Laufwerk des Eintrags; ein anderes Laufwerk unter demselben Buchstaben (andere Größe) zählt nicht, der Eintrag wartet dann bis zum Ablauf.</summary>
    private DriveViewModel? DriveOf(PendingRun p) =>
        Drives.FirstOrDefault(d => d.Letter.Equals(p.Drive, StringComparison.OrdinalIgnoreCase) && p.SameDisk(d.Info.TotalBytes));

    /// <summary>
    /// Neustart gescheitert: die beim Anhalten zum Fortsetzen gemerkten Läufe in dieser Sitzung fortsetzen (im Takt, sobald
    /// ihr Laufwerk frei ist), statt sie bis zum nächsten Programmstart als „gestoppt“ stehen zu lassen.
    /// </summary>
    public void RequeueInterrupted()
    {
        if (Demo || !Settings.ResumeAfterRestart) return;
        foreach (var p in Settings.Pending)
            if (!_leftovers.Contains(p) && DriveOf(p) is not { IsWorking: true }) _leftovers.Add(p);
    }

    /// <summary>Beim Start: Läufe fortsetzen, die beim letzten Mal mittendrin endeten (höchstens drei Tage alt).</summary>
    public async Task<bool> ResumePendingAsync()
    {
        _leftovers.Clear();
        if (!Settings.ResumeAfterRestart || !CanWork)
        {
            if (Settings.Pending.Count > 0)
            {
                Settings.Pending.Clear();
                Settings.Save();
            }
            RemoveResumeTask();
            return false;
        }
        // abgelaufene Einträge und Laufwerke, die nicht mehr unterstützt werden, verwerfen; beschäftigte oder (noch)
        // fehlende Laufwerke bleiben stehen und werden später erneut versucht (z. B. nach der Analyse beim Start)
        int before = Settings.Pending.Count;
        Settings.Pending.RemoveAll(p => DateTime.Now - p.Started >= TimeSpan.FromDays(3) || DriveOf(p) is { Supported: false });
        if (Settings.Pending.Count != before) Settings.Save();
        var jobs = Settings.Pending.Select(p => (Run: p, Drive: DriveOf(p))).Where(x => x.Drive is { IsWorking: false }).ToList();
        _leftovers.AddRange(Settings.Pending.Where(p => jobs.All(j => !ReferenceEquals(j.Run, p))));
        if (jobs.Count == 0)
        {
            // nichts fortzusetzen: eine übrig gebliebene Aufgabe „Fortsetzen“ entfernen, aber nur, wenn auch nichts mehr wartet
            if (Settings.Pending.Count == 0) RemoveResumeTask();
            else _resumeTask = true;
            return false;
        }
        _resumeTask = true; // die Aufgabe gibt es noch; sie wird nach getaner Arbeit entfernt
        await StartResumedAsync(jobs.Select(j => (j.Run, j.Drive!)).ToList());
        return true;
    }

    /// <summary>Im Takt: übrig gebliebene unterbrochene Läufe starten, sobald ihr Laufwerk da und frei ist.</summary>
    private void ResumeLeftovers()
    {
        if (_leftovers.Count == 0 || ShuttingDown || Demo) return;
        // abgelaufen, nicht mehr unterstützt oder inzwischen anders erledigt (neuer Lauf auf dem Laufwerk): vergessen
        var expired = _leftovers.Where(p => DateTime.Now - p.Started >= TimeSpan.FromDays(3) || DriveOf(p) is { Supported: false }).ToList();
        if (expired.Count > 0)
        {
            Settings.Pending.RemoveAll(p => expired.Any(e => ReferenceEquals(e, p)));
            Settings.Save();
        }
        _leftovers.RemoveAll(p => expired.Any(e => ReferenceEquals(e, p)) || !Settings.Pending.Any(x => ReferenceEquals(x, p)));
        if (_leftovers.Count == 0)
        {
            if (!AnyRunning && Settings.Pending.Count == 0) SetResumeTask(false);
            return;
        }
        if (!Settings.ResumeAfterRestart || !CanWork || AnyRunning) return;
        // ein mitten im Lauf verschwundenes Laufwerk erst, wenn es wirklich wieder eingesteckt ist
        var ready = _leftovers.Select(p => (Run: p, Drive: DriveOf(p)))
            .Where(x => x.Drive is { Supported: true, IsWorking: false } && !_vanished.Contains(x.Drive.Letter) && (!x.Drive.Vanished || Directory.Exists(x.Drive.Letter.TrimEnd('\\') + "\\")))
            .ToList();
        if (ready.Count == 0) return;
        _ = StartResumedAsync(ready.Select(x => (x.Run, x.Drive!)).ToList());
    }

    /// <summary>Unterbrochene Läufe starten; StartBatchAsync legt für sie neue Einträge an.</summary>
    private async Task StartResumedAsync(List<(PendingRun Run, DriveViewModel Drive)> jobs)
    {
        // nur aus der Warteliste nehmen: den gespeicherten Eintrag ersetzt StartBatchAsync für jedes gestartete Laufwerk; startet
        // es nicht (Beenden, zu warm), bleibt er für den nächsten Start stehen
        foreach (var (run, _) in jobs) _leftovers.Remove(run);
        Notify?.Invoke(new Notice(NoticeKind.Info, L.T("Unterbrochene Läufe gehen weiter", "Interrupted runs continue"),
            string.Join("\n", jobs.Select(j => $"{j.Drive.Name}: {new HistoryRow(new HistoryEntry { Job = j.Run.Job }).Job}"))
            + L.T("\nSchon Erledigtes bleibt erledigt, nur der Rest wird gemacht.", "\nWhat is done stays done, only the rest is handled.")));
        // die Rückfragen hat der Nutzer beim ursprünglichen Start schon beantwortet (evtl. sitzt jetzt niemand davor)
        var tasks = jobs.GroupBy(j => j.Run.Automatic).Select(g => StartBatchAsync(
            g.Select(j => (j.Drive, j.Run.Job)).ToList(), g.Key,
            g.Where(j => j.Run.Paths != null).ToDictionary(j => j.Drive, j => j.Run.Paths!), resumed: true));
        await Task.WhenAll(tasks);
        if (!AnyRunning && Settings.Pending.Count == 0) SetResumeTask(false);
    }

    /// <summary>
    /// Danach-Aktion nur für den laufenden Durchgang (Leiste „Danach:“ bzw. Infobereich); null: keine eigene Wahl.
    /// Wird mit dem Ende des Durchgangs vergessen.
    /// </summary>
    public AfterRunAction? AfterThisRun
    {
        get => _afterThisRun;
        set
        {
            // ohne laufenden Durchgang gibt es nichts, wofür die Wahl gelten könnte: dann ist es die Einstellung (sonst bliebe
            // sie hängen und griffe Tage später bei einem ganz anderen Durchgang)
            if (value is { } v && !AnyRunning)
            {
                _afterThisRun = null;
                AfterRunIndex = (int)v;
                return;
            }
            if (_afterThisRun == value) return;
            _afterThisRun = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AfterThisRunIndex));
        }
    }

    private AfterRunAction? _afterThisRun;

    /// <summary>Ohne eigene Wahl: was nach diesem Durchgang wirklich passiert (Prüfen/TRIM, Leerlauf, Fortsetzen: nichts).</summary>
    private AfterRunAction AfterDefault =>
        _outstanding > 0 && (_batchLightOnly || _batchIdleOnly || _batchResumedOnly) ? AfterRunAction.Nothing : Settings.After;

    /// <summary>Ein Durchgang endet, ohne dass etwas startete: Ergebnis melden und eine Wahl für ihn vergessen.</summary>
    private void FinishEmpty(BatchOutcome outcome)
    {
        if (_outstanding == 0 && _preparing == 0) AfterThisRun = null;
        BatchFinished?.Invoke(outcome);
    }

    private void FinishBatch()
    {
        bool automatic = _batchAutomatic;
        _keepAwake = false;
        Power.KeepAwake(false);
        if (!ShuttingDown && Settings.Pending.Count == 0) SetResumeTask(false);
        ClearAutoPause();
        List<(DriveViewModel Drive, JobKind Job, RunReport? Report)> results;
        lock (_batchResults) results = _batchResults.ToList();
        var done = results.Where(r => r.Report is { Cancelled: false } && r.Drive.State != DriveState.Failed).ToList();
        int failed = results.Count(r => r.Drive.State == DriveState.Failed);
        // einzelne Dateien oder ein Probelauf auf einem Laufwerk, auf dem Windows das nicht erlaubt (erst im Lauf erkannt): nicht „gestoppt“
        static bool NotPossible((DriveViewModel Drive, JobKind Job, RunReport? Report) r) =>
            r.Report is null && r.Drive.LastRunNotPossible && r.Drive.State != DriveState.Failed;
        int notPossible = results.Count(NotPossible);
        // ohne Bericht und nicht fehlgeschlagen: in der Warteschlange gestoppt
        int cancelled = results.Count(r => r.Drive.State != DriveState.Failed && r.Report is null or { Cancelled: true } && !NotPossible(r));
        int fine = done.Count(r => r.Report!.Job != JobKind.Retrim && r.Report.FilesMoved == 0);
        // TRIM und Prüfen ändern die Fragmentierung nicht (Prüfberichte haben keine Werte): sonst stünde dort „0 % → 0 %“
        string frag = done.Where(r => r.Report!.Job is not (JobKind.Retrim or JobKind.Check) && r.Report.FragMeasured).Select(r => $"{r.Drive.Letter} {Fmt.Percent(r.Report!.FragmentationBefore, 0)} → {Fmt.Percent(r.Report.FragmentationAfter, 0)}").FirstOrDefault() ?? "";
        var kind = failed + notPossible > 0 ? NoticeKind.Warning : NoticeKind.Done;
        string title = notPossible > 0 && done.Count == 0 && cancelled == 0 && failed == 0 ? L.T("Nicht möglich", "Not possible")
            : cancelled > 0 && done.Count == 0 ? L.T("Gestoppt", "Stopped")
            : failed + notPossible > 0 ? L.T("Fertig mit Problemen", "Done with problems")
            : L.T("Pflege fertig", "Maintenance done");
        string text = string.Join("\n", results.Select(r => $"{r.Drive.Name}: {r.Drive.ResultText}"));
        Notify?.Invoke(new Notice(kind, title, text)
        {
            Counts = new RunCounts(done.Count - fine, fine, cancelled, failed + notPossible, frag),
        });
        StatusLine = title;
        LoadHistory();
        AutoSaveReports(done.Select(r => r.Drive).Distinct());
        // keine Danach-Aktion (Herunterfahren usw.), wenn der Nutzer gestoppt hat oder etwas abgebrochen wurde, wenn nur die
        // Leerlauf-Automatik lief (der Nutzer sitzt evtl. noch davor), nur einzelne Dateien (Explorer, Ziehen) dran waren
        // oder nur fortgesetzte Läufe (sie können zu beliebiger Zeit weitergehen, etwa beim Wiedereinstecken einer Platte).
        // Prüfen, TRIM, Leerlauf und Fortsetzen: nur, wenn die Danach-Aktion ausdrücklich für diesen Durchgang gewählt wurde
        // (dann sitzt jemand davor und will es so).
        var after = AfterThisRun;
        bool stopped = _userStopped || cancelled > 0;
        bool filesOnly = results.Count > 0 && results.All(r => r.Job == JobKind.Files);
        bool noAfter = stopped || filesOnly || ((_batchIdleOnly || _batchResumedOnly || _batchLightOnly) && after == null);
        int completed = noAfter ? 0 : done.Count;
        AfterThisRun = null;
        OnPropertyChanged(nameof(AfterThisRunIndex));
        _userStopped = false;
        BatchFinished?.Invoke(new BatchOutcome(automatic, completed, stopped, _batchIdleOnly, _batchLightOnly, _batchStarted, after));
    }

    /// <summary>Pausen der Automatik vergessen (Durchgang zu Ende oder vom Nutzer gestoppt).</summary>
    private void ClearAutoPause()
    {
        _autoPaused = false;
        _batteryPaused = false;
        _autoPausedDrives.Clear();
        _batteryPausedDrives.Clear();
        _batterySeen.Clear();
    }

    /// <summary>Alles melden, was davon abhängt, ob ein Durchgang läuft oder vorbereitet wird (Leiste, „Alle pausieren“).</summary>
    private void RaiseRunState()
    {
        OnPropertyChanged(nameof(AnyRunning));
        OnPropertyChanged(nameof(RunningText));
        RaisePauseAll();
    }

    /// <summary>Vorbereitung beginnen (Analyse vor der Pflege, Start-Layout, Rückfragen): zählt als „läuft“, „Stoppen“ bricht sie ab.</summary>
    private CancellationTokenSource BeginPrep(DriveViewModel? d)
    {
        var cts = new CancellationTokenSource();
        _preps.Add((cts, d));
        _preparing++;
        RaiseRunState();
        return cts;
    }

    private void EndPrep(CancellationTokenSource cts)
    {
        _preps.RemoveAll(p => p.Cts == cts);
        cts.Dispose();
        _preparing--;
        RaiseRunState();
    }

    [RelayCommand]
    private void PauseSelected() => Selected?.PauseResume();

    [RelayCommand]
    private void StopSelected()
    {
        if (Selected is not { } d) return;
        // gehört das Laufwerk zum laufenden Durchgang, folgt keine Danach-Aktion (Herunterfahren usw.)
        if (_outstanding > 0 && d.IsWorking) _userStopped = true;
        foreach (var (cts, drive) in _preps.ToList())
            if (drive == d) cts.Cancel();
        d.Stop();
    }

    /// <summary>Läuft noch etwas, das sich anhalten lässt? Dann pausiert der Knopf, sonst setzt er fort.</summary>
    private bool AnyPausableRunning => Drives.Any(d => d.State == DriveState.Running && d.CanPause);

    public string PauseAllLabel => AnyPausableRunning || !AnyPaused ? L.T("Alle pausieren", "Pause all") : L.T("Alle fortsetzen", "Resume all");

    public Wpf.Ui.Controls.SymbolRegular PauseAllSymbol => AnyPausableRunning || !AnyPaused ? Wpf.Ui.Controls.SymbolRegular.Pause24 : Wpf.Ui.Controls.SymbolRegular.Play24;

    public bool CanPauseAll => AnyPausableRunning || AnyPaused;

    private void RaisePauseAll()
    {
        OnPropertyChanged(nameof(PauseAllLabel));
        OnPropertyChanged(nameof(PauseAllSymbol));
        OnPropertyChanged(nameof(CanPauseAll));
    }

    /// <summary>Läufe des aktuellen Durchgangs insgesamt (0 ohne Durchgang) und davon fertig (für den Infobereich).</summary>
    public int BatchTotal => _outstanding > 0 ? _batchTotal : 0;

    public int BatchDone => _batchDone;

    /// <summary>Von der Automatik pausiert, weil der PC benutzt wird.</summary>
    public bool AutoPaused => _autoPaused;

    /// <summary>Wegen Akkubetrieb pausiert.</summary>
    public bool BatteryPaused => _batteryPaused;

    [RelayCommand]
    public void PauseAll()
    {
        bool anyActive = AnyPausableRunning;
        var running = Drives.Where(d => d.IsRunning).ToList();
        foreach (var d in running)
        {
            if (anyActive) d.Pause(); else d.Resume();
        }
        if (anyActive)
        {
            ClearAutoPause();
            StatusLine = L.T("Vom Nutzer pausiert", "Paused by user");
        }
        else
        {
            // Fortsetzen: der Nutzer übernimmt. Diese Läufe gelten bis zum Ende wie selbst gestartet (die Pause bei
            // PC-Nutzung greift dort nicht mehr). _autoPaused/_batteryPaused bleiben gesetzt, sonst pausiert die Automatik
            // im nächsten Takt gleich wieder; sie fallen zurück, sobald der PC frei bzw. wieder am Netz ist
            _autoJobs.ExceptWith(running);
            _autoPausedDrives.Clear();
            _batteryPausedDrives.Clear();
        }
    }

    [RelayCommand]
    public void StopAll()
    {
        _stopGeneration++;
        if (_outstanding > 0 || _preparing > 0) _userStopped = true;
        // Vorbereitungen abbrechen: nach der laufenden Analyse bzw. dem Start-Layout startet nichts mehr
        foreach (var (cts, _) in _preps.ToList()) cts.Cancel();
        foreach (var d in Drives.Where(d => d.IsWorking)) d.Stop();
        ClearAutoPause();
    }

    /// <summary>
    /// Neue Laufwerke aufnehmen und verschwundene entfernen, ohne laufende Läufe zu stören (USB-Platte eingesteckt, Knopf
    /// „neu einlesen“ während eines Laufs). Ein Laufwerk, das gerade arbeitet, bleibt in jedem Fall stehen.
    /// </summary>
    public void SyncDrives()
    {
        if (Demo) return;
        List<VolumeInfo> now;
        try { now = DriveProbe.ListDrives(); }
        catch { return; }
        bool changed = false;
        foreach (var d in Drives.ToList())
        {
            var info = now.FirstOrDefault(i => i.Letter.Equals(d.Letter, StringComparison.OrdinalIgnoreCase));
            // derselbe Datenträger: gleiche Größe, gleiches Dateisystem und (wenn bekannt) dieselbe Platte
            bool same = info != null && info.TotalBytes == d.Info.TotalBytes && info.FileSystem == d.Info.FileSystem
                        && (info.DiskNumber == d.Info.DiskNumber || info.DiskNumber < 0 || d.Info.DiskNumber < 0);
            if (d.IsWorking)
            {
                // arbeitet: bleibt stehen, aber nach dem Lauf erneut abgleichen (sonst bleibt es als Geist in der Liste)
                if (!same)
                {
                    _resyncPending = true;
                    if (info == null) _vanished.Add(d.Letter);
                }
                continue;
            }
            if (same)
            {
                if (_vanished.Remove(d.Letter))
                {
                    // fehlte während eines Laufs und ist wieder da: alte Karte und Fehlerzustand nicht weiterverwenden
                    d.Model = null;
                    if (d.State == DriveState.Failed) d.State = DriveState.Idle;
                }
                if (info != d.Info) d.RefreshInfo(info!);
                continue;
            }
            _vanished.Remove(d.Letter);
            d.PropertyChanged -= OnDriveChanged;
            Drives.Remove(d);
            changed = true;
        }
        foreach (var info in now)
        {
            if (Drives.Any(d => d.Letter.Equals(info.Letter, StringComparison.OrdinalIgnoreCase))) continue;
            var i = info;
            var vm = new DriveViewModel(i, () => new WindowsVolume(i), false);
            int at = 0;
            while (at < Drives.Count && string.Compare(Drives[at].Letter, vm.Letter, StringComparison.OrdinalIgnoreCase) < 0) at++;
            Drives.Insert(at, vm);
            vm.PropertyChanged += OnDriveChanged;
            _ = vm.LoadHealthAsync();
            changed = true;
        }
        if (!changed) return;
        if (Selected == null || !Drives.Contains(Selected))
            Selected = Drives.FirstOrDefault(d => d.IsHdd && d.Supported) ?? Drives.FirstOrDefault(d => d.Supported) ?? Drives.FirstOrDefault();
        ApplyKnown();
    }

    [RelayCommand]
    private void RefreshDrives()
    {
        // während eines Laufs oder seiner Vorbereitung (Rückfragen, Start-Layout): nur neue Laufwerke aufnehmen und
        // verschwundene entfernen, laufende bleiben unberührt
        if (AnyRunning || Drives.Any(d => d.IsWorking))
        {
            SyncDrives();
            return;
        }
        var keep = Selected?.Letter;
        // was schon eingelesen war, wird wieder eingelesen (der Knopf ist ausdrücklich „neu laden“)
        var analysed = Drives.Where(d => d.Model != null || d.Blocked).Select(d => d.Letter).ToHashSet();
        LoadDrives();
        Selected = Drives.FirstOrDefault(d => d.Letter == keep) ?? Selected;
        if (CanWork && !Settings.AnalyzeOnStart) _ = AnalyzeLettersAsync(analysed);
    }

    private async Task AnalyzeLettersAsync(HashSet<string> letters)
    {
        int gen = _stopGeneration;
        foreach (var d in Drives.Where(d => letters.Contains(d.Letter)).OrderByDescending(d => d == Selected).ToList())
        {
            if (gen != _stopGeneration || ShuttingDown) break; // gestoppt: keine weiteren Laufwerke
            if (d.Model == null && d.Supported && !d.IsWorking) await d.AnalyzeAsync(Settings);
        }
    }

    [RelayCommand]
    private void Navigate(string page) => NavigateRequested?.Invoke(page);

    // ================= Akku, PC-Nutzung, Leerlauf =================

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    private static bool OnBattery() => GetSystemPowerStatus(out var ps) && ps.ACLineStatus == 0;

    private bool _batteryPaused;

    private void CheckBattery()
    {
        if (Demo) return;
        if (!Settings.PauseOnBattery)
        {
            // Pause bei Akku inzwischen ausgeschaltet: was der Akku angehalten hat, geht gleich weiter
            if (_batteryPaused)
            {
                foreach (var d in _batteryPausedDrives.Where(d => d.State == DriveState.Paused && !_autoPausedDrives.Contains(d))) d.Resume();
                _batteryPausedDrives.Clear();
                _batterySeen.Clear();
                _batteryPaused = false;
                StatusLine = L.T("Pause bei Akku aus: geht weiter", "Pause on battery off: resumed");
            }
            return;
        }
        bool battery = OnBattery();
        // ein beendeter Lauf zählt nicht mehr als behandelt: startet das Laufwerk neu, wird es wieder pausiert
        _batterySeen.RemoveWhere(d => !d.IsWorking);
        if (battery)
        {
            // nur, was sich wirklich anhalten lässt (in der Vorbereitung gibt es noch nichts zu pausieren); was erst später
            // losläuft, wird im nächsten Takt pausiert
            var fresh = Drives.Where(d => d.State == DriveState.Running && d.CanPause && !_batterySeen.Contains(d)).ToList();
            if (fresh.Count == 0) return;
            foreach (var d in fresh)
            {
                d.Pause();
                _batteryPausedDrives.Add(d);
                _batterySeen.Add(d);
            }
            _batteryPaused = true;
            StatusLine = L.T("Akkubetrieb: pausiert", "On battery: paused");
        }
        else if (_batteryPaused)
        {
            // nur fortsetzen, was der Akku pausiert hat (nicht, was der Nutzer selbst angehalten hat)
            foreach (var d in _batteryPausedDrives.Where(d => d.State == DriveState.Paused && !_autoPausedDrives.Contains(d))) d.Resume();
            _batteryPausedDrives.Clear();
            _batterySeen.Clear();
            _batteryPaused = false;
            StatusLine = L.T("Netzbetrieb: geht weiter", "On mains power: resumed");
        }
    }

    /// <summary>Automatische Läufe pausieren, solange jemand am PC arbeitet oder ein Vollbild läuft.</summary>
    private void CheckUserPresence()
    {
        if (Demo) return;
        if (!Settings.PauseWhenUserActive && _autoPaused)
        {
            // Pause bei PC-Nutzung inzwischen ausgeschaltet: was sie angehalten hat, geht gleich weiter
            foreach (var d in _autoPausedDrives.Where(d => d.State == DriveState.Paused && !_batteryPausedDrives.Contains(d))) d.Resume();
            _autoPausedDrives.Clear();
            _autoPaused = false;
            StatusLine = L.T("Pause bei PC-Nutzung aus: geht weiter", "Pause on PC use off: resumed");
            return;
        }
        // nur Läufe von Zeitplan und Leerlauf; was der Nutzer selbst startet, läuft weiter
        if ((_autoJobs.Count == 0 && !_autoPaused) || !Settings.PauseWhenUserActive) return;
        string? busy = UserPresence.BusyReason(Settings.PauseOnFullscreen, true, 2);
        if (busy != null)
        {
            // nur, was sich wirklich anhalten lässt (in der Vorbereitung gibt es noch nichts zu pausieren); was erst später
            // losläuft, wird im nächsten Takt pausiert. Vom Nutzer fortgesetzte Läufe sind nicht mehr in _autoJobs
            var fresh = _autoJobs.Where(d => d.State == DriveState.Running && d.CanPause && !_autoPausedDrives.Contains(d)).ToList();
            if (fresh.Count == 0) return;
            foreach (var d in fresh)
            {
                d.Pause();
                _autoPausedDrives.Add(d);
            }
            if (!_autoPaused) StatusLine = L.T("Pausiert: PC wird benutzt", "Paused: PC in use");
            _autoPaused = true;
        }
        else if (busy == null && _autoPaused)
        {
            foreach (var d in _autoPausedDrives.Where(d => d.State == DriveState.Paused && !_batteryPausedDrives.Contains(d))) d.Resume();
            _autoPausedDrives.Clear();
            _autoPaused = false;
            StatusLine = L.T("PC frei: geht weiter", "PC free: resumed");
        }
    }

    /// <summary>Im Leerlauf höchstens einmal am Tag automatisch pflegen.</summary>
    private void CheckIdleAutomation()
    {
        if (!Settings.IdleAutomation || Demo || !CanWork || AnyRunning) return;
        if (Settings.LastAutoRun.Date == DateTime.Today) return;
        if (OnBattery()) return;
        if (UserPresence.IdleTime() < TimeSpan.FromMinutes(Math.Max(1, Settings.IdleMinutes))) return;
        if (Settings.PauseOnFullscreen && UserPresence.FullscreenApp(null) != null) return;
        _ = RunAutomaticAsync("idle");
    }
}

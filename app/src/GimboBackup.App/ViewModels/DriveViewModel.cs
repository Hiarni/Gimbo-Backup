using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Engine;
using GimboBackup.Core.Health;
using GimboBackup.Core.Model;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;
using GimboBackup.Core.Volumes;

namespace GimboBackup.App.ViewModels;

public enum DriveState
{
    Idle,
    Analyzing,
    Queued,
    Running,
    Paused,
    Done,
    Failed,
}

/// <summary>Ein Laufwerk mit eigenem Lauf: Analyse, Optimieren, TRIM, Fortschritt, Gesundheit.</summary>
public sealed partial class DriveViewModel : ObservableObject
{
    private DefragEngine? _engine;
    private CancellationTokenSource? _cts;
    private IVolume? _openVolume;

    public DriveViewModel(VolumeInfo info, Func<IVolume> open, bool demo)
    {
        Info = info;
        Open = open;
        Demo = demo;
    }

    public VolumeInfo Info { get; private set; }

    public Func<IVolume> Open { get; }

    public bool Demo { get; }

    [ObservableProperty] private VolumeModel? _model;
    [ObservableProperty] private VolumeStats? _stats;
    [ObservableProperty] private DriveHealth? _health;
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private DriveState _state;
    [ObservableProperty] private string _phase = "";
    [ObservableProperty] private string _currentFile = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _speedText = "";
    [ObservableProperty] private string _elapsedText = "";
    [ObservableProperty] private string _remainingText = "";
    [ObservableProperty] private double _remainingSeconds;
    [ObservableProperty] private string _resultText = "";
    [ObservableProperty] private GimboBackup.App.Controls.UiTone _resultTone = GimboBackup.App.Controls.UiTone.Ok;
    [ObservableProperty] private RunReport? _lastReport;

    /// <summary>Ergebnis für das Banner in Kurzform: Titel fett, Zahlen als Chips. Leer: das Banner zeigt <see cref="ResultText"/>.</summary>
    [ObservableProperty] private string _resultTitle = "";
    [ObservableProperty] private IReadOnlyList<string> _resultParts = [];

    // jeder neue Ergebnistext ersetzt die Kurzform; der Lauf setzt sie danach wieder, wenn er eine hat
    partial void OnResultTextChanged(string value)
    {
        ResultTitle = "";
        ResultParts = [];
    }

    /// <summary>Banner schließen.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ClearResult() => ResultText = "";

    /// <summary>Letzter bekannter Stand aus einer früheren Analyse (wird gezeigt, solange das Laufwerk nicht neu eingelesen ist).</summary>
    [ObservableProperty] private KnownDrive? _known;

    /// <summary>Wiederherstellungspunkte (Schattenkopien) auf dem Laufwerk, null = unbekannt.</summary>
    [ObservableProperty] private ShadowInfo? _shadows;

    /// <summary>SMART-Verlauf dieser Platte (erster gegen letzten Messpunkt).</summary>
    [ObservableProperty] private HealthTrend? _trend;

    /// <summary>
    /// Arbeitet gerade schonend wegen Wiederherstellungspunkten. Abgeschaltet wird nur, wenn sicher keine Punkte da sind
    /// bzw. das Laufwerk sicher eine SSD ist: Ließen sich die Punkte nicht abfragen (null) oder ist die Art unbekannt
    /// (RAID, Speicherpools), bleibt es schonend; Zusammenfügen läuft dann trotzdem.
    /// </summary>
    public bool Gentle(AppSettings s, JobKind job) => s.ShadowCopyGentle && Shadows is not { Any: false } && !IsSsd && job == JobKind.Optimize;

    /// <summary>Windows sperrt den Zugriff (z. B. Xbox-Spielefilter): Analyse und Optimierung über die Windows-Laufwerksoptimierung.</summary>
    [ObservableProperty] private bool _blocked;

    [ObservableProperty] private string _blockedText = "";

    public string Letter => Info.Letter;

    public string Title => string.IsNullOrWhiteSpace(Info.Label) ? L.T("Lokaler Datenträger", "Local disk") : Info.Label;

    public string Name => $"{Letter} {Title}";

    public bool IsHdd => Info.Media == MediaKind.Hdd;

    public bool IsSsd => Info.Media == MediaKind.Ssd;

    public bool Supported => Info.Supported;

    public bool IsWorking => State is DriveState.Analyzing or DriveState.Queued or DriveState.Running or DriveState.Paused;

    public bool IsRunning => State is DriveState.Running or DriveState.Paused;

    public bool CanTrim => IsSsd && Info.Trim;

    public string Detail
    {
        get
        {
            var parts = new List<string> { Info.MediaText };
            if (!string.IsNullOrEmpty(Info.Bus)) parts.Add(Info.Bus);
            parts.Add(Fmt.Bytes(Info.TotalBytes));
            if (Info.IsSystem) parts.Add(L.T("System", "System"));
            return JoinKeep(parts);
        }
    }

    public string LongDetail
    {
        get
        {
            var parts = new List<string> { Info.MediaText };
            if (!string.IsNullOrEmpty(Info.Model)) parts.Add(Info.Model);
            if (!string.IsNullOrEmpty(Info.Bus)) parts.Add(Info.Bus);
            parts.Add(Info.FileSystem);
            parts.Add(L.T($"Cluster {Fmt.Bytes(Info.ClusterSize)}", $"cluster {Fmt.Bytes(Info.ClusterSize)}"));
            if (Info.Media == MediaKind.Ssd) parts.Add(Info.Trim ? "TRIM" : L.T("ohne TRIM", "no TRIM"));
            return string.Join(" · ", parts);
        }
    }

    public double UsedFraction => Info.TotalBytes > 0 ? (double)Info.UsedBytes / Info.TotalBytes : 0;

    public string SpaceText => L.T($"{Fmt.Bytes(Info.FreeBytes)} frei von {Fmt.Bytes(Info.TotalBytes)}", $"{Fmt.Bytes(Info.FreeBytes)} free of {Fmt.Bytes(Info.TotalBytes)}");

    public double Fragmentation => Stats?.Fragmentation ?? 0;

    /// <summary>Gesperrtes Laufwerk, für das auch Windows keinen Wert geliefert hat: Fragmentierung unbekannt, nicht 0 %.</summary>
    public bool FragUnknown => Blocked && Stats is { FileClusters: 0 };

    /// <summary>
    /// Ausschlüsse oder schnelle Ordner haben sich geändert, seit das Modell eingeordnet wurde. Wird vor dem nächsten Lauf
    /// im Speicher neu eingeordnet (kein neues Einlesen), ein laufender Lauf bleibt beim alten Stand.
    /// </summary>
    public bool NeedsReclassify { get; set; }

    public string FragText => !Supported
        ? L.T($"{Info.FileSystem} nicht unterstützt", $"{Info.FileSystem} not supported")
        : FragUnknown ? L.T("Fragmentierung unbekannt", "fragmentation unknown")
        : Stats != null ? Fmt.Percent(Stats.Fragmentation) + " " + L.T("fragmentiert", "fragmented")
        : Known is { } k ? L.T($"{Fmt.Percent(k.Fragmentation)} fragmentiert · {KnownDate(k)}", $"{Fmt.Percent(k.Fragmentation)} fragmented · {KnownDate(k)}")
        : L.T("Noch nicht analysiert", "Not analysed yet");

    /// <summary>"Stand heute", "Stand gestern", "Stand 02.12."</summary>
    public static string KnownDate(KnownDrive k)
    {
        var days = (DateTime.Today - k.Time.Date).Days;
        return days <= 0 ? L.T("Stand heute", "as of today")
            : days == 1 ? L.T("Stand gestern", "as of yesterday")
            : L.T($"Stand {k.Time:dd.MM.}", $"as of {k.Time.ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"))}");
    }

    partial void OnKnownChanged(KnownDrive? value) => OnPropertyChanged(nameof(FragText));

    public string ProgressText => Fmt.Percent(Progress, 0);

    /// <summary>
    /// Angaben mit " · " verbinden; innerhalb einer Angabe geschützte Leerzeichen, damit ein Umbruch nur zwischen den Angaben
    /// liegt („6 120 h“, „Verschleiß 3 %“ bleiben zusammen). Lange Modellnamen dürfen in sich umbrechen.
    /// </summary>
    private static string JoinKeep(IEnumerable<string> parts) => string.Join(" · ", parts.Select(p => p.Replace(' ', ' ')));

    /// <summary>"Demo HDD 7200 · 96 GB frei"</summary>
    public string ModelLine
    {
        get
        {
            string free = L.T($"{Fmt.Bytes(Info.FreeBytes)} frei", $"{Fmt.Bytes(Info.FreeBytes)} free").Replace(' ', ' ');
            return string.IsNullOrWhiteSpace(Info.Model) ? free : Info.Model.Trim() + " · " + free;
        }
    }

    public HealthState HealthStateValue => Health?.State ?? HealthState.Unknown;

    public string HealthText => Health?.Summary ?? L.T("SMART …", "SMART …");

    /// <summary>"38 °C · 14 302 h · 7 % verbraucht"</summary>
    public string HealthLine
    {
        get
        {
            var h = Health;
            if (h == null) return SpaceText;
            var parts = new List<string>();
            if (h.Temperature is { } t) parts.Add($"{t} °C");
            if (h.PowerOnHours is { } hrs) parts.Add(Fmt.Number(hrs) + " h");
            if (h.Wear is { } w) parts.Add(L.T($"Verschleiß {w} %", $"wear {w} %"));
            return parts.Count > 0 ? JoinKeep(parts) : L.T("keine Werte", "no values");
        }
    }

    /// <summary>Werte hinter dem farbigen Gesundheitswort in der ausführlichen Liste.</summary>
    public string HealthLineSep => " · " + HealthLine;

    /// <summary>Punkt am Laufwerkssymbol nur, wenn die Gesundheit bekannt ist.</summary>
    public bool HasHealthDot => HealthStateValue != HealthState.Unknown;

    /// <summary>Tooltip am Laufwerkssymbol: Zustand, Werte und Auffälliges.</summary>
    public string HealthTip
    {
        get
        {
            var h = Health;
            if (h == null) return "";
            string tip = $"{HealthText} · {HealthLine}";
            return h.Notes.Count > 0 ? tip + Environment.NewLine + string.Join(" ", h.Notes) : tip;
        }
    }

    /// <summary>Beschriftung des Balkens: „58 % belegt“.</summary>
    public string UsedText => L.T($"{Fmt.Percent(UsedFraction, 0)} belegt", $"{Fmt.Percent(UsedFraction, 0)} used");

    partial void OnHealthChanged(DriveHealth? value)
    {
        OnPropertyChanged(nameof(HealthStateValue));
        OnPropertyChanged(nameof(HealthText));
        OnPropertyChanged(nameof(HealthLine));
        OnPropertyChanged(nameof(HealthLineSep));
        OnPropertyChanged(nameof(HasHealthDot));
        OnPropertyChanged(nameof(HealthTip));
    }

    /// <summary>Für die Automatik wirksame Einstellungen dieses Laufwerks: Laufwerksregel und schonender Modus beim Optimieren.</summary>
    public AppSettings Effective(AppSettings s) => s.ForDrive(Letter, Gentle(s, JobKind.Optimize));

    partial void OnStatsChanged(VolumeStats? value)
    {
        if (value != null) Info = Info with { FreeBytes = value.FreeClusters * Info.ClusterSize };
        OnPropertyChanged(nameof(FragText));
        OnPropertyChanged(nameof(FragUnknown));
        OnPropertyChanged(nameof(SpaceText));
        OnPropertyChanged(nameof(UsedFraction));
        OnPropertyChanged(nameof(UsedText));
        OnPropertyChanged(nameof(Fragmentation));
        OnPropertyChanged(nameof(ModelLine));
    }

    partial void OnStateChanged(DriveState value)
    {
        OnPropertyChanged(nameof(IsWorking));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(PauseLabel));
        OnPropertyChanged(nameof(PauseSymbol));
    }

    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(ProgressText));

    // ================= Analyse =================

    // Abbruch einer laufenden Analyse (Stop, „Alle stoppen“, Beenden)
    private CancellationTokenSource? _analyzeCts;

    // Abfrage der Wiederherstellungspunkte aus der letzten Analyse; ein Lauf wartet darauf, statt neu zu fragen
    private Task? _shadowTask;

    // Hinweis einer abgebrochenen oder gescheiterten Analyse; verschwindet mit der nächsten gelungenen
    private string? _analysisNote;

    public async Task AnalyzeAsync(AppSettings settings, CancellationToken outer = default)
    {
        if (!Supported || IsWorking) return;
        await AnalyzeCoreAsync(settings, outer, keepBusy: false);
    }

    /// <summary>
    /// Laufwerk einlesen. keepBusy: Teil eines Laufs, der Zustand fällt danach nicht auf „untätig“, sondern bleibt
    /// „wartet“ (Queued), damit in der Zwischenzeit kein zweiter Lauf, keine zweite Analyse und kein Neuladen durchrutscht.
    /// </summary>
    private async Task AnalyzeCoreAsync(AppSettings settings, CancellationToken outer, bool keepBusy)
    {
        State = DriveState.Analyzing;
        Phase = L.T("Analysiere …", "Analysing …");
        ResetRunDisplay();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        _analyzeCts = cts;
        var ct = cts.Token;
        // offene Neueinordnung: gilt erst als erledigt, wenn wirklich ein neues Modell da ist (Abbruch, Sperre oder Fehler
        // lassen das alte Modell mit den alten Kennzeichen stehen, dann muss der nächste Lauf trotzdem neu einordnen)
        bool reclassifyPending = NeedsReclassify;
        bool fresh = false;
        try
        {
            var progress = new Progress<ScanProgress>(p => Progress = p.Total > 0 ? (double)p.Done / p.Total : 0);
            var eff = settings.ForDrive(Letter);
            NeedsReclassify = false; // das neue Modell wird mit den jetzigen Ausschlüssen eingeordnet
            var model = await Task.Run(() =>
            {
                var vol = Volume();
                try { return Analyzer.Analyze(vol, eff, progress, ct); }
                finally { Release(vol); }
            });
            fresh = true;
            var statsBefore = Stats;
            Model = model;
            _shadowTask = LoadShadowsAsync();
            // ist das Laufwerk gewählt, hat die Hauptansicht beim Wechsel des Modells die Kennzahlen schon berechnet: nicht doppelt
            if (ReferenceEquals(Stats, statsBefore)) Stats = model.ComputeStats();
            Finish(keepBusy);
            if (Health == null) _ = LoadHealthAsync();
        }
        catch (OperationCanceledException)
        {
            AnalysisCancelled();
        }
        catch (VolumeBlockedException bx)
        {
            Blocked = true;
            BlockedText = bx.Message;
            Phase = L.T("Analyse durch Windows …", "Analysis by Windows …");
            double? frag = null;
            bool cancelled = false;
            try { frag = Demo ? 0.12 : await Retrim.AnalyzeAsync(Letter, ct); }
            catch (OperationCanceledException) { cancelled = true; }
            catch (Exception rx)
            {
                // defrag.exe nicht startbar: ohne Wert weiter, das Laufwerk darf nicht ewig „analysiert“ bleiben
                System.Diagnostics.Debug.WriteLine(rx);
            }
            if (cancelled || ct.IsCancellationRequested)
            {
                AnalysisCancelled();
                return;
            }
            // ohne Wert von Windows: FileClusters = 0 heißt „unbekannt“ (nicht 0 %), so kommt kein falscher Wert in den Verlauf
            Stats = new VolumeStats
            {
                FileClusters = frag == null ? 0 : 1000,
                FragmentedClusters = frag is { } f ? (long)Math.Round(f * 1000) : 0,
                FreeClusters = Info.FreeBytes / Math.Max(1, Info.ClusterSize),
                UsedClusters = Info.UsedBytes / Math.Max(1, Info.ClusterSize),
                ClusterSize = Info.ClusterSize,
            };
            Finish(keepBusy);
            if (Health == null) _ = LoadHealthAsync();
        }
        catch (Exception ex)
        {
            // Laufwerk verschwunden: ein altes Modell nicht weiter zeigen oder für den nächsten Lauf verwenden
            if (ex is VolumeLostException or VolumeGoneException) Model = null;
            State = DriveState.Failed;
            ResultTone = GimboBackup.App.Controls.UiTone.Error;
            ResultText = L.T($"Analyse fehlgeschlagen: {ex.Message}", $"Analysis failed: {ex.Message}");
            _analysisNote = ResultText;
        }
        finally
        {
            if (!fresh && reclassifyPending) NeedsReclassify = true;
            if (_analyzeCts == cts) _analyzeCts = null;
            Phase = "";
            Progress = 0;
        }

        void Finish(bool busy)
        {
            // gelungen: ein Hinweis der vorigen Analyse gilt nicht mehr (ein anderes Ergebnis bleibt stehen)
            if (_analysisNote != null && ResultText == _analysisNote)
            {
                ResultText = "";
                ResultTone = GimboBackup.App.Controls.UiTone.Ok;
            }
            _analysisNote = null;
            State = DriveState.Idle;
            // Teil eines Laufs: gleich wieder „wartet“. Beides geschieht ohne await dazwischen, also sieht niemand den
            // Zwischenstand; der kurze Wechsel auf Idle lässt den Stand der Analyse wie bisher in Verlauf und „Stand“ eingehen.
            if (busy) State = DriveState.Queued;
        }

        void AnalysisCancelled()
        {
            State = DriveState.Idle;
            ResultTone = GimboBackup.App.Controls.UiTone.Warn;
            ResultText = L.T("Analyse abgebrochen", "Analysis cancelled");
            _analysisNote = ResultText;
        }
    }

    /// <summary>Ordnet das Modell mit den aktuellen Ausschlüssen und schnellen Ordnern neu ein (im Speicher, ohne neues Einlesen).</summary>
    private static void Reclassify(VolumeModel model, AppSettings eff)
    {
        lock (model.Sync)
        {
            foreach (var f in model.Files) f.Flags &= ~(FileFlags.Excluded | FileFlags.Fast);
            Classifier.Apply(model, eff); // ohne Startdateien: Boot- und Large-Kennzeichen bleiben erhalten
        }
    }

    /// <summary>Fortschritt, Tempo und Restzeit vom vorigen Lauf löschen.</summary>
    private void ResetRunDisplay()
    {
        Progress = 0;
        SpeedText = ElapsedText = RemainingText = CurrentFile = "";
        RemainingSeconds = 0;
        _etaFromOverall = -1;
        _etaFromSeconds = 0;
    }

    // Bezugspunkt der Restzeit: Fortschritt und Laufzeit beim ersten Fortschritt des Laufs (-1 = noch keiner)
    private double _etaFromOverall = -1, _etaFromSeconds;

    /// <summary>Wiederherstellungspunkte abfragen (WMI, im Hintergrund).</summary>
    public async Task LoadShadowsAsync()
    {
        if (Demo)
        {
            Shadows = Letter == "D:" ? new ShadowInfo(3, 4_300_000_000, 64_000_000_000, DateTime.Today.AddDays(-2)) : new ShadowInfo(0, 0, 0, null);
            return;
        }
        string root = Info.Root;
        Shadows = await Task.Run(() => ShadowCopies.Query(root));
    }

    public async Task LoadHealthAsync()
    {
        if (Demo)
        {
            Health = DemoHealth();
            return;
        }
        int disk = Info.DiskNumber;
        Health = await Task.Run(() => HealthProbe.Query(disk));
    }

    private DriveHealth DemoHealth()
    {
        if (Info.Media == MediaKind.Ssd)
        {
            var log = new byte[512];
            log[1] = 314 & 0xFF;
            log[2] = 314 >> 8; // 41 °C
            log[3] = 100;
            log[4] = 10;
            log[5] = 7;
            BitConverter.GetBytes(52_000_000UL).CopyTo(log, 32);
            BitConverter.GetBytes(38_500_000UL).CopyTo(log, 48);
            BitConverter.GetBytes(1_842UL).CopyTo(log, 112);
            BitConverter.GetBytes(6_120UL).CopyTo(log, 128);
            BitConverter.GetBytes(37UL).CopyTo(log, 144);
            BitConverter.GetBytes(12UL).CopyTo(log, 176);
            BitConverter.GetBytes(14U).CopyTo(log, 192); // 14 min über der Warntemperatur
            var values = SmartReader.ParseNvme(log, out var t, out var hrs, out var used, out _);
            var (media, warnMin, critMin) = SmartReader.NvmeCounters(log);
            return new DriveHealth
            {
                State = HealthState.Good, Temperature = t, PowerOnHours = hrs, Wear = used, NvmeValues = values, BytesWritten = SmartReader.NvmeWritten(log),
                PowerCycles = 1842, UnsafeShutdowns = 37, Serial = "DEMO-" + Letter[0], MediaErrors = media, WarnTempMinutes = warnMin, CritTempMinutes = critMin,
            };
        }
        bool bad = Letter == "E:";
        var a = new List<SmartAttribute>
        {
            DemoAttr(1, 200, 200, 51, 0), DemoAttr(3, 178, 175, 21, 6075), DemoAttr(4, 98, 98, 0, 2210), DemoAttr(5, 200, 200, 140, bad ? 8 : 0),
            DemoAttr(7, 100, 253, 0, 0), DemoAttr(9, 81, 81, 0, bad ? 38211 : 14302), DemoAttr(10, 100, 100, 0, 0), DemoAttr(12, 98, 98, 0, 2187),
            DemoAttr(192, 200, 200, 0, 133), DemoAttr(193, 196, 196, 0, 13452), DemoAttr(194, 112, 98, 0, bad ? 46 : 38),
            DemoAttr(196, 200, 200, 0, bad ? 8 : 0), DemoAttr(197, 200, 200, 0, bad ? 3 : 0), DemoAttr(198, 100, 253, 0, 0), DemoAttr(199, 200, 200, 0, 0), DemoAttr(200, 100, 253, 0, 0),
        };
        var notes = new List<string>();
        if (bad) notes.Add(L.T("Auffällig: Neu zugewiesene Sektoren 8, Schwebende Sektoren 3", "Attention: reallocated sectors 8, pending sectors 3"));
        return new DriveHealth
        {
            State = bad ? HealthState.Warning : HealthState.Good,
            Temperature = bad ? 46 : 38,
            PowerOnHours = bad ? 38211 : 14302,
            PowerCycles = 2187,
            Reallocated = bad ? 8 : 0,
            Pending = bad ? 3 : 0,
            Uncorrectable = 0,
            Serial = "DEMO-" + Letter[0],
            SpindleRpm = bad ? 5400 : 7200,
            Attributes = a,
            Notes = notes,
        };
    }

    private static SmartAttribute DemoAttr(int id, int cur, int worst, int thr, long raw)
    {
        // gleiche Bewertung wie bei echten Platten
        bool crit = id is 5 or 10 or 184 or 187 or 196 or 197 or 198;
        var st = crit && raw > 0 ? SmartStatus.Warn : SmartStatus.Ok;
        string rawText = id == 194 ? $"{raw} °C" : id == 9 ? Fmt.Number(raw) + " h" : Fmt.Number(raw);
        return new SmartAttribute(id, SmartReader.NameOf(id), cur, worst, thr, raw, rawText, st, st == SmartStatus.Warn ? L.T("Sollte 0 sein", "Should be 0") : "");
    }

    // ================= Läufe =================

    /// <summary>
    /// Der letzte Lauf endete, weil das Laufwerk verschwand (abgezogen, ausgehängt). Der Lauf soll nach dem Wiedereinstecken
    /// fortgesetzt werden, sein Eintrag zum Fortsetzen bleibt also stehen.
    /// </summary>
    public bool Vanished { get; private set; }

    /// <summary>
    /// Ein Schreiblauf endet gerade: gilt nur während des Wechsels auf „fertig“ bzw. „untätig“. Der Stand danach ist kein
    /// gewöhnlicher Messpunkt für den Fragmentierungsverlauf (den Punkt „nach Lauf“ schreibt der Durchgang selbst).
    /// </summary>
    public bool FinishingRun { get; private set; }

    /// <summary>Letzter Lauf über die Windows-Optimierung ist gelungen, die Fragmentierung danach aber unbekannt (Nachanalyse gestoppt oder gescheitert).</summary>
    public bool LastRunUnmeasured { get; private set; }

    /// <summary>Letzter Lauf war hier nicht möglich (Windows sperrt das Laufwerk für diesen Auftrag), nichts wurde verändert.</summary>
    public bool LastRunNotPossible { get; private set; }

    /// <summary>Endzustand eines Laufs setzen; wrote: der Lauf hat (vielleicht) etwas verschoben.</summary>
    private void EndRun(DriveState state, bool wrote)
    {
        FinishingRun = wrote;
        try { State = state; }
        finally { FinishingRun = false; }
    }

    /// <summary>Optimieren oder Defragmentieren. Wartet vorher auf die Platte (dieselbe physische Platte nie doppelt).</summary>
    public async Task<RunReport?> RunAsync(JobKind job, AppSettings settings, SemaphoreSlim diskGate, bool automatic, CancellationToken outer = default,
        IReadOnlyList<string>? paths = null)
    {
        if (!Supported || IsWorking) return null;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        _cts = cts;
        var ct = cts.Token;
        ResetRunDisplay();
        Vanished = false;
        LastRunUnmeasured = false;
        LastRunNotPossible = false;
        State = DriveState.Queued;
        Phase = L.T("Wartet auf die Platte …", "Waiting for the disk …");
        ResultText = "";
        try
        {
            await diskGate.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            State = DriveState.Idle;
            Phase = "";
            if (_cts == cts) _cts = null;
            return null;
        }
        try
        {
            if (job == JobKind.Check) return await CheckAsync(settings, automatic, ct);
            // TRIM braucht keine Analyse: nicht erst das ganze Laufwerk einlesen
            if (job == JobKind.Retrim) return await TrimAsync(settings, automatic, ct);
            if (Model == null && !Blocked)
            {
                // eingebaute Analyse: der Zustand bleibt die ganze Zeit „arbeitet“
                await AnalyzeCoreAsync(settings, ct, keepBusy: true);
                if (State != DriveState.Queued || ct.IsCancellationRequested || (Model == null && !Blocked))
                {
                    if (State == DriveState.Queued) State = DriveState.Idle;
                    return null;
                }
            }
            if (Blocked && job == JobKind.Files)
            {
                LastRunNotPossible = true;
                State = DriveState.Idle;
                ResultTone = GimboBackup.App.Controls.UiTone.Warn;
                ResultText = L.T("Windows sperrt hier den Zugriff auf einzelne Dateien; nur die Windows-Optimierung des ganzen Laufwerks ist möglich.",
                                 "Windows blocks access to single files here; only the Windows optimization of the whole drive is possible.");
                return null;
            }
            if (Blocked && settings.DryRun)
            {
                // die Windows-Optimierung kennt keinen Probelauf: sie würde wirklich verschieben
                LastRunNotPossible = true;
                State = DriveState.Idle;
                ResultTone = GimboBackup.App.Controls.UiTone.Warn;
                ResultText = L.T("Probelauf ist über die Windows-Optimierung nicht möglich, nichts wurde verändert.",
                                 "A dry run is not possible via the Windows optimizer, nothing was changed.");
                return null;
            }
            if (Blocked) return await WindowsOptimizeAsync(job, automatic, ct);
            var model = Model;
            if (model == null) { State = DriveState.Idle; return null; }

            // ab hier gehört das Modell diesem Lauf; „läuft“ vor jedem weiteren await
            State = DriveState.Running;
            Phase = L.T("Lauf wird vorbereitet …", "Preparing the run …");
            // Wiederherstellungspunkte: auf die Abfrage der Analyse warten statt doppelt zu fragen
            if (Shadows == null && !Demo) await (_shadowTask is { IsCompleted: false } pending ? pending : LoadShadowsAsync());
            if (NeedsReclassify)
            {
                // Ausschlüsse oder schnelle Ordner seit der Analyse geändert: vor dem Verschieben neu einordnen
                NeedsReclassify = false;
                var now = settings.ForDrive(Letter);
                await Task.Run(() => Reclassify(model, now));
            }
            // echter Stand vor dem Lauf; ein Probelauf ändert das Modell nur zur Planung
            var statsBefore = Stats ?? model.ComputeStats();
            if (model.Map == null) model.BuildMap(4000);
            bool gentle = Gentle(settings, job);
            var eff = settings.ForDrive(Letter, gentle);
            var plain = settings.ForDrive(Letter);
            var bootOrder = job == JobKind.BootOptimize ? Classifier.ReadBootLayout(Info.Root) : null;
            var only = job == JobKind.Files && paths != null ? Classifier.Matcher(model, paths) : null;
            // Stand der Wiederherstellungspunkte vor dem Lauf, um danach das Wachstum zu zeigen
            ShadowInfo? shadowsBefore = Shadows is { Any: true } && !Demo ? await Task.Run(() => ShadowCopies.Query(Info.Root)) ?? Shadows : Shadows;
            RemainingText = "";
            var sw = Stopwatch.StartNew();
            RunReport report;
            // Laufwerk erst jetzt öffnen und in jedem Fall wieder freigeben, auch wenn der Aufbau des Laufs scheitert
            var vol = Volume();
            try
            {
                var engine = new DefragEngine(vol, model, eff)
                {
                    LowIoPriority = automatic ? settings.BackgroundPriority : settings.BackgroundPriorityManual,
                    BootOrder = bootOrder,
                    Only = only,
                };
                _engine = engine;
                if (gentle && (plain.HddConsolidate || plain.HddLargeToEnd || plain.HddBootFilesFront || plain.FastFolders.Count > 0))
                    engine.Remark(Shadows is { Any: true } sh
                        ? L.T($"Schonend wegen {sh.Text}: nur zersplitterte Dateien zusammengefügt, nichts umsortiert",
                              $"Gentle because of {sh.Text}: only fragmented files joined, nothing rearranged")
                        : L.T("Schonend, weil sich die Wiederherstellungspunkte nicht abfragen ließen: nur zersplitterte Dateien zusammengefügt, nichts umsortiert",
                              "Gentle because restore points could not be queried: only fragmented files joined, nothing rearranged"));
                OnPropertyChanged(nameof(CanPause));
                OnPropertyChanged(nameof(PauseTip));
                report = await Task.Run(() => engine.Run(job, ct));
            }
            finally
            {
                Release(vol);
            }
            Poll();
            LastReport = report;
            // Probelauf: der geplante Wert ist kein echter Stand (sonst landet er in Anzeige, „Stand“ und Verlauf)
            Stats = report.DryRun ? statsBefore : model.ComputeStats();
            ResultText = report.Summary;
            if (shadowsBefore is { Any: true } && !report.DryRun && report.BytesMoved > 0)
            {
                var after = Demo
                    ? shadowsBefore with { UsedBytes = shadowsBefore.UsedBytes + report.BytesMoved * 4 / 5 }
                    : await Task.Run(() => ShadowCopies.Query(Info.Root));
                if (after != null)
                {
                    Shadows = after;
                    if (after.GrowthSince(shadowsBefore) is { } grown)
                    {
                        report.Notes.Add(grown);
                        ResultText += " · " + grown;
                    }
                }
            }
            ResultTone = report.Cancelled ? GimboBackup.App.Controls.UiTone.Warn : GimboBackup.App.Controls.UiTone.Ok;
            var chips = report.SummaryParts;
            if (report.Notes.LastOrDefault() is { } lastNote && ResultText.EndsWith(" · " + lastNote, StringComparison.Ordinal)) chips.Add(lastNote);
            ResultTitle = report.SummaryTitle;
            ResultParts = chips;
            EndRun(report.Cancelled ? DriveState.Idle : DriveState.Done, wrote: !report.DryRun);
            RunHistory.Add(new HistoryEntry
            {
                Time = DateTime.Now,
                Drive = Letter,
                Label = Title,
                Job = job,
                Automatic = automatic,
                Cancelled = report.Cancelled,
                DryRun = report.DryRun,
                FragmentationBefore = report.FragmentationBefore,
                FragmentationAfter = report.FragmentationAfter,
                FilesMoved = report.FilesMoved,
                BytesMoved = report.BytesMoved,
                Duration = report.Duration,
                Text = string.Join(" · ", report.Notes),
            });
            if (report.DryRun) Model = null; // Probelauf: Modell zeigt nur die Planung
            return report;
        }
        catch (Exception ex)
        {
            if (ex is VolumeLostException or VolumeGoneException)
            {
                // Laufwerk mitten im Lauf verschwunden: Reservierungen und Lage im Modell stimmen nicht mehr, Kennzahlen
                // stammen aus einem halben Lauf. Nichts davon weiterverwenden; der Lauf bleibt zum Fortsetzen vorgemerkt
                Vanished = true;
                Model = null;
                Stats = null;
            }
            State = DriveState.Failed;
            ResultTone = GimboBackup.App.Controls.UiTone.Error;
            ResultText = L.T($"Fehler: {ex.Message}", $"Error: {ex.Message}");
            RunHistory.Add(new HistoryEntry { Time = DateTime.Now, Drive = Letter, Label = Title, Job = job, Automatic = automatic, Failed = true, Text = ex.Message });
            return null;
        }
        finally
        {
            _engine = null;
            OnPropertyChanged(nameof(CanPause));
            OnPropertyChanged(nameof(PauseTip));
            Phase = "";
            // kein Fortschritt (100 % vom letzten Poll) und keine Restzeit stehen lassen, sonst zählen sie beim nächsten Warten mit
            ResetRunDisplay();
            if (_cts == cts) _cts = null;
            diskGate.Release();
        }
    }

    private async Task<RunReport?> TrimAsync(AppSettings settings, bool automatic, CancellationToken ct)
    {
        State = DriveState.Running;
        Phase = L.T("TRIM wird ausgeführt …", "Running TRIM …");
        var sw = Stopwatch.StartNew();
        bool ok;
        string output;
        if (Demo)
        {
            for (int i = 1; i <= 20 && !ct.IsCancellationRequested; i++)
            {
                await Task.Delay(120, CancellationToken.None);
                Progress = i / 20.0;
            }
            ok = !ct.IsCancellationRequested;
            output = "";
        }
        else
        {
            try
            {
                (ok, output) = await Retrim.RunAsync(Letter, new Progress<double>(p => Progress = p), ct);
            }
            catch (OperationCanceledException)
            {
                ok = false;
                output = L.T("abgebrochen", "cancelled");
            }
        }
        var report = new RunReport { Job = JobKind.Retrim, Cancelled = ct.IsCancellationRequested, Duration = sw.Elapsed };
        ResultText = ok
            ? L.T($"TRIM fertig in {Fmt.Duration(sw.Elapsed)}: die SSD kennt jetzt alle freien Bereiche", $"TRIM done in {Fmt.Duration(sw.Elapsed)}: the SSD now knows all free areas")
            : report.Cancelled ? L.T("TRIM abgebrochen", "TRIM cancelled")
            : L.T("TRIM nicht möglich: ", "TRIM not possible: ") + LastLine(output);
        State = ok ? DriveState.Done : report.Cancelled ? DriveState.Idle : DriveState.Failed;
        ResultTone = ok ? GimboBackup.App.Controls.UiTone.Ok : report.Cancelled ? GimboBackup.App.Controls.UiTone.Warn : GimboBackup.App.Controls.UiTone.Error;
        LastReport = report;
        // TRIM ändert die Fragmentierung nicht und braucht keine Analyse: keine Werte dafür im Verlauf
        RunHistory.Add(new HistoryEntry
        {
            Time = DateTime.Now, Drive = Letter, Label = Title, Job = JobKind.Retrim, Automatic = automatic,
            Cancelled = report.Cancelled, Failed = !ok && !report.Cancelled, Duration = sw.Elapsed, Text = ok || report.Cancelled ? "" : LastLine(output),
        });
        Progress = 0;
        return report;
    }

    /// <summary>Letzte Prüfung mit Befund (für die Anzeige).</summary>
    public CheckResult? LastCheck { get; private set; }

    /// <summary>Dateisystem prüfen (chkdsk /scan), nichts wird verändert.</summary>
    private async Task<RunReport?> CheckAsync(AppSettings settings, bool automatic, CancellationToken ct)
    {
        State = DriveState.Running;
        Phase = L.T("Dateisystem wird geprüft …", "Checking the file system …");
        Progress = 0;
        var sw = Stopwatch.StartNew();
        CheckResult result;
        if (Demo)
        {
            for (int i = 1; i <= 25 && !ct.IsCancellationRequested; i++) { await Task.Delay(100, CancellationToken.None); Progress = i / 25.0; }
            result = ct.IsCancellationRequested
                ? new CheckResult(false, false, -1, L.T("abgebrochen", "cancelled"), "")
                : DiskCheck.Interpret(0, "Windows hat das Dateisystem überprüft und keine Probleme festgestellt.");
        }
        else
        {
            // chkdsk meldet Prozente nur grob und auf langsamen Laufwerken lange gar nicht: Laufzeit und Schritt zeigen, dass es arbeitet
            string phase = Phase;
            using var tick = new CancellationTokenSource();
            _toolClock.Restart();
            async Task TickAsync()
            {
                while (!tick.IsCancellationRequested)
                {
                    var t = _toolClock.Elapsed;
                    ElapsedText = Fmt.Duration(t);
                    RemainingText = _toolPaused
                        ? L.T("pausiert", "paused")
                        : L.T($"läuft seit {Fmt.Duration(t)} · kann auf großen Festplatten länger dauern",
                              $"running for {Fmt.Duration(t)} · may take a while on large hard disks");
                    try { await Task.Delay(1000, tick.Token); } catch (OperationCanceledException) { }
                }
            }
            var ticking = TickAsync();
            try
            {
                result = await DiskCheck.RunAsync(Letter, Info.IsNtfs, new Progress<double>(p => Progress = p), ct,
                    new Progress<int>(s => Phase = $"{phase}  ({L.T("Schritt", "step")} {s})"),
                    started: p =>
                    {
                        // kommt noch vor dem ersten await, also auf dem Oberflächen-Thread
                        _tool = p;
                        OnPropertyChanged(nameof(CanPause));
                        OnPropertyChanged(nameof(PauseTip));
                    });
            }
            catch (OperationCanceledException)
            {
                result = new CheckResult(false, false, -1, L.T("abgebrochen", "cancelled"), "");
            }
            catch (Exception ex)
            {
                result = new CheckResult(false, false, -1, L.T("Prüfung nicht möglich: ", "Check not possible: ") + ex.Message, "");
            }
            finally
            {
                tick.Cancel();
                await ticking;
                RemainingText = "";
                _tool = null;
                _toolPaused = false;
                _toolClock.Stop();
                OnPropertyChanged(nameof(CanPause));
                OnPropertyChanged(nameof(PauseTip));
            }
        }
        LastCheck = result;
        bool cancelled = ct.IsCancellationRequested;
        if (result.Ok && !Demo) { settings.CheckedDrives[Letter] = DateTime.Now; settings.Save(); }
        ResultText = cancelled ? L.T("Prüfung abgebrochen", "Check cancelled")
            : result.Problems ? result.Summary + ". " + DiskCheck.RepairHint(Letter, Info.IsSystem)
            : result.Summary;
        ResultTone = result.Ok ? GimboBackup.App.Controls.UiTone.Ok : cancelled ? GimboBackup.App.Controls.UiTone.Warn : GimboBackup.App.Controls.UiTone.Error;
        State = result.Ok ? DriveState.Done : cancelled ? DriveState.Idle : DriveState.Failed;
        // Prüfen ändert die Fragmentierung nicht (und läuft oft vor der Analyse): keine Werte dafür in Bericht und Verlauf
        var report = new RunReport { Job = JobKind.Check, Cancelled = cancelled, Duration = sw.Elapsed };
        LastReport = report;
        Progress = 0;
        RunHistory.Add(new HistoryEntry
        {
            Time = DateTime.Now, Drive = Letter, Label = Title, Job = JobKind.Check, Automatic = automatic, Cancelled = cancelled,
            Failed = !result.Ok && !cancelled, Duration = sw.Elapsed,
            // „keine Probleme“ und „abgebrochen“ erzeugt der Verlauf selbst in der jeweils eingestellten Sprache
            Text = cancelled || (result.Ok && !result.Problems) ? "" : result.Summary,
        });
        return report;
    }

    /// <summary>Gesperrtes Laufwerk: Windows optimiert selbst (defrag.exe /O).</summary>
    private async Task<RunReport?> WindowsOptimizeAsync(JobKind job, bool automatic, CancellationToken ct)
    {
        State = DriveState.Running;
        Phase = L.T("Windows-Laufwerksoptimierung …", "Windows drive optimizer …");
        var sw = Stopwatch.StartNew();
        bool knownBefore = Stats != null && !FragUnknown;
        double before = Fragmentation;
        bool ok;
        string output = "";
        try
        {
            if (Demo)
            {
                for (int i = 1; i <= 20 && !ct.IsCancellationRequested; i++) { await Task.Delay(120, CancellationToken.None); Progress = i / 20.0; }
                ok = !ct.IsCancellationRequested;
            }
            else
            {
                (ok, output) = await Retrim.OptimizeAsync(Letter, new Progress<double>(p => Progress = p), ct);
            }
        }
        catch (OperationCanceledException)
        {
            ok = false;
        }
        double? after = null;
        if (ok && Demo) after = 0;
        else if (ok)
        {
            // Nachanalyse ist nur Zusatz: abbrechbar, und scheitert sie, bleibt der Lauf trotzdem gelungen
            Progress = 1; // die Optimierung selbst ist fertig, nur das Ergebnis wird noch gemessen
            Phase = L.T("Windows analysiert das Laufwerk …", "Windows is analysing the drive …");
            try { after = await Retrim.AnalyzeAsync(Letter, ct); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }
        // MovableFragmentedClusters gehört zu einer alten Analyse: zurücksetzen, sonst zählt dieser Wert statt des neuen
        if (after is { } a && Stats != null) Stats = Stats with { FileClusters = 1000, FragmentedClusters = (long)Math.Round(a * 1000), MovableFragmentedClusters = null };
        // optimiert, aber nicht nachgemessen: der alte Wert stimmt nicht mehr, also „unbekannt“ (sonst wird er als Stand gemerkt)
        else if (ok && Stats != null) Stats = Stats with { FileClusters = 0, FragmentedClusters = 0, MovableFragmentedClusters = null };
        // eine gelungene Optimierung gilt nicht als abgebrochen, auch wenn danach die Nachanalyse gestoppt wurde
        bool cancelled = !ok && ct.IsCancellationRequested;
        // vorher oder nachher unbekannt: kein Vorher/Nachher in Bericht und Verlauf (sonst „0 % → 4 %“ oder „x → x“ für
        // einen gelungenen Lauf); beide Werte gleich, Auswertungen zählen Läufe ohne Vorher-Wert nicht
        bool measured = knownBefore && after != null;
        LastRunUnmeasured = ok && after == null;
        double fragBefore = measured ? before : after ?? 0, fragAfter = measured ? after!.Value : after ?? 0;
        var report = new RunReport { Job = job, Cancelled = cancelled, Duration = sw.Elapsed, FragmentationBefore = fragBefore, FragmentationAfter = fragAfter, FragMeasured = measured };
        string change = after is { } av
            ? knownBefore ? $": {Fmt.Percent(before, 0)} → {Fmt.Percent(av, 0)}" : L.T($": jetzt {Fmt.Percent(av, 0)} fragmentiert", $": now {Fmt.Percent(av, 0)} fragmented")
            : "";
        ResultText = ok
            ? L.T($"Windows hat das Laufwerk optimiert ({Fmt.Duration(sw.Elapsed)})", $"Windows optimized the drive ({Fmt.Duration(sw.Elapsed)})") + change
            : cancelled ? L.T("Abgebrochen", "Cancelled") : L.T("Windows-Optimierung nicht möglich: ", "Windows optimization not possible: ") + LastLine(output);
        ResultTone = ok ? GimboBackup.App.Controls.UiTone.Ok : cancelled ? GimboBackup.App.Controls.UiTone.Warn : GimboBackup.App.Controls.UiTone.Error;
        EndRun(ok ? DriveState.Done : cancelled ? DriveState.Idle : DriveState.Failed, wrote: ok || cancelled);
        LastReport = report;
        Progress = 0;
        RunHistory.Add(new HistoryEntry
        {
            Time = DateTime.Now, Drive = Letter, Label = Title, Job = job, Automatic = automatic, Cancelled = cancelled,
            Failed = !ok && !cancelled, Duration = sw.Elapsed, FragmentationBefore = report.FragmentationBefore, FragmentationAfter = report.FragmentationAfter,
            FragMeasured = measured,
            // bei einem Fehlschlag den Grund mitspeichern
            Text = L.T("über die Windows-Laufwerksoptimierung", "via the Windows drive optimizer")
                 + (!ok && !cancelled && LastLine(output) is { Length: > 0 } why ? " · " + why : ""),
        });
        return report;
    }

    private static string LastLine(string s) => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    // Hilfsprogramm eines Laufs, das sich anhalten lässt (chkdsk); TRIM und die Windows-Optimierung laufen im
    // Windows-Dienst „Laufwerke optimieren“ und lassen sich nur stoppen.
    private System.Diagnostics.Process? _tool;
    private bool _toolPaused;
    private readonly Stopwatch _toolClock = new();

    public bool IsPaused => _engine?.IsPaused == true || _toolPaused;

    /// <summary>Lässt sich der laufende Schritt anhalten?</summary>
    public bool CanPause => _engine != null || _tool != null;

    public string PauseLabel => State == DriveState.Paused ? L.T("Fortsetzen", "Resume") : L.T("Pause", "Pause");

    public Wpf.Ui.Controls.SymbolRegular PauseSymbol => State == DriveState.Paused ? Wpf.Ui.Controls.SymbolRegular.Play24 : Wpf.Ui.Controls.SymbolRegular.Pause24;

    public string PauseTip => CanPause
        ? L.T("Anhalten oder fortsetzen; angehalten wird nach dem laufenden Schritt", "Pause or resume; pausing happens after the current step")
        : L.T("Dieser Schritt läuft im Windows-Dienst „Laufwerke optimieren“ und lässt sich nur stoppen", "This step runs in the Windows “Optimize drives” service and can only be stopped");

    public void PauseResume()
    {
        if (IsPaused) Resume(); else Pause();
    }

    public void Pause()
    {
        if (_engine != null) { _engine.Pause(); Poll(); return; }
        if (_tool != null && !_toolPaused && ProcessPause.Suspend(_tool))
        {
            _toolPaused = true;
            _toolClock.Stop();
            State = DriveState.Paused;
            RemainingText = L.T("pausiert", "paused");
        }
    }

    public void Resume()
    {
        if (_engine != null) { _engine.Resume(); Poll(); return; }
        if (_tool != null && _toolPaused)
        {
            ProcessPause.Resume(_tool);
            _toolPaused = false;
            _toolClock.Start();
            State = DriveState.Running;
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _analyzeCts?.Cancel(); // auch eine eigenständige Analyse
        _engine?.Resume();
    }

    /// <summary>Fortschritt vom laufenden Lauf übernehmen (vom Takt der Oberfläche gerufen).</summary>
    public void Poll()
    {
        var e = _engine;
        if (e == null) return;
        var s = e.Status;
        Phase = s.PhaseCount > 1 ? $"{s.Phase}  ({Math.Min(s.PhaseIndex + 1, s.PhaseCount)}/{s.PhaseCount})" : s.Phase;
        CurrentFile = s.CurrentFile;
        Progress = s.Overall;
        SpeedText = s.Speed > 0 ? Fmt.Speed(s.Speed) : "";
        ElapsedText = Fmt.Duration(s.Elapsed);
        // Restzeit aus dem Tempo seit dem ersten Fortschritt: die Vorbereitung davor (Planen, Startdateien lesen) zählt nicht mit.
        // Erst schätzen, wenn sich der Fortschritt einige Sekunden lang bewegt hat, sonst springt sie wild
        double overall = s.Overall, secs = s.Elapsed.TotalSeconds;
        if (_etaFromOverall < 0 && overall > 0)
        {
            _etaFromOverall = overall;
            _etaFromSeconds = secs;
        }
        double moved = _etaFromOverall >= 0 ? overall - _etaFromOverall : 0, span = secs - _etaFromSeconds;
        if (moved > 0.02 && span > 5 && !s.Paused)
        {
            double rest = span * (1 - overall) / moved;
            RemainingSeconds = rest;
            var now = DateTime.Now;
            string at = Fmt.EndAt(now, now.AddSeconds(Math.Min(rest, 99 * 86400)));
            RemainingText = L.T($"noch ca. {Fmt.Duration(TimeSpan.FromSeconds(rest))} · fertig gegen {at}",
                                $"about {Fmt.Duration(TimeSpan.FromSeconds(rest))} left · done around {at}");
        }
        else if (s.Paused)
        {
            RemainingText = L.T("pausiert", "paused");
        }
        else
        {
            RemainingText = L.T("Restzeit wird geschätzt …", "estimating time left …");
        }
        if (s.Running) State = s.Paused ? DriveState.Paused : DriveState.Running;
    }

    /// <summary>Kennzahlen während des Laufs neu berechnen.</summary>
    public void RefreshStats()
    {
        if (Model != null) Stats = Model.ComputeStats();
    }

    // Demo-Laufwerke bleiben offen (sie halten die "Wirklichkeit"), echte werden je Lauf geöffnet.
    private IVolume Volume() => Demo ? (_openVolume ??= Open()) : Open();

    private void Release(IVolume v)
    {
        if (!Demo) v.Dispose();
    }

    public void RefreshInfo(VolumeInfo info)
    {
        Info = info;
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(LongDetail));
        OnPropertyChanged(nameof(SpaceText));
        OnPropertyChanged(nameof(UsedFraction));
        OnPropertyChanged(nameof(UsedText));
    }
}

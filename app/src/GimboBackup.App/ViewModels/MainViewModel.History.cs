using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.ViewModels;

/// <summary>Eine Zeile im Verlauf.</summary>
public sealed class HistoryRow(RunRecord r)
{
    public RunRecord Record { get; } = r;

    public string Time => Record.Start.Date == DateTime.Today
        ? L.T("heute ", "today ") + Record.Start.ToString("HH:mm", L.Culture)
        : Record.Start.Date == DateTime.Today.AddDays(-1)
            ? L.T("gestern ", "yesterday ") + Record.Start.ToString("HH:mm", L.Culture)
            : Record.Start.ToString(L.German ? "dd.MM. HH:mm" : "MM/dd HH:mm", L.Culture);

    public string Outcome => JobViewModel.OutcomeText(Record.Outcome);

    public UiTone Tone => Record.Outcome switch
    {
        RunOutcome.Success => UiTone.Ok,
        RunOutcome.Warning => UiTone.Warn,
        RunOutcome.Failed => UiTone.Error,
        _ => UiTone.Neutral,
    };

    public string Job => Record.JobName;

    public SymbolRegular KindSymbol => Record.Kind == JobKind.Image ? SymbolRegular.Storage24 : SymbolRegular.FolderSync24;

    public string TriggerText => Record.Trigger switch
    {
        "schedule" => L.T("Zeitplan", "Schedule"),
        "logon" => L.T("Anmelden", "Sign-in"),
        "idle" => L.T("Leerlauf", "Idle"),
        "drive" => L.T("Ziel angeschlossen", "Target connected"),
        "realtime" => L.T("Echtzeit", "Real time"),
        "tray" => L.T("Infobereich", "Tray"),
        "cli" => L.T("Befehlszeile", "Command line"),
        _ => L.T("Von Hand", "Manual"),
    };

    public string Amount => Record.Kind == JobKind.Image
        ? Record.BytesWritten > 0 ? L.T($"{Fmt.Bytes(Record.BytesWritten)} neu", $"{Fmt.Bytes(Record.BytesWritten)} new") : "—"
        : Record.Files > 0 ? L.T($"{Fmt.Number(Record.Files)} Dateien · {Fmt.Bytes(Record.BytesWritten)}", $"{Fmt.Number(Record.Files)} files · {Fmt.Bytes(Record.BytesWritten)}") : "—";

    public string DurationText => Fmt.Duration(Record.Duration);

    public string Note => Record.Problems.FirstOrDefault() ?? Record.Summary;

    public string Detail => string.Join("\n", new[] { Record.Summary }.Concat(Record.Problems.Take(8)));

    // ohne Blick auf die Platte: je sichtbarer Zeile ein File.Exists ließe die Liste bei einem Berichtsordner auf dem NAS
    // stocken. Fehlt die Datei inzwischen, sagt das Öffnen es (OpenRunReport)
    public bool HasReport => !string.IsNullOrEmpty(Record.ReportFile);
}

/// <summary>Verlauf aller Läufe mit Filtern.</summary>
public sealed partial class MainViewModel
{
    private List<RunRecord> _allRuns = new();

    public ObservableCollection<HistoryRow> History { get; } = new();

    /// <summary>Die letzten Läufe für die Übersicht.</summary>
    public ObservableCollection<HistoryRow> RecentRuns { get; } = new();

    [ObservableProperty] private int _historyKindIndex;
    [ObservableProperty] private int _historyJobIndex;
    [ObservableProperty] private int _historyRangeIndex;
    [ObservableProperty] private HistoryRow? _selectedRun;

    public List<string> HistoryJobOptions =>
        [L.T("Alle Aufgaben", "All tasks"), .. _allRuns.Select(r => r.JobName).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];

    partial void OnHistoryKindIndexChanged(int value) => FilterHistory();

    partial void OnHistoryJobIndexChanged(int value) => FilterHistory();

    partial void OnHistoryRangeIndexChanged(int value) => FilterHistory();

    public string HistoryEmptyText => _allRuns.Count == 0
        ? L.T("Noch keine Läufe", "No runs yet")
        : L.T("Keine Läufe für diese Auswahl", "No runs for this selection");

    /// <summary>Kurzfassung über der Liste: Läufe, Erfolgsquote, übertragene Daten im gewählten Zeitraum.</summary>
    [ObservableProperty] private string _historySummary = "";

    private int _historyLoads;

    /// <summary>
    /// Nach jedem Lauf: Verlauf im Hintergrund lesen. Die ganze Liste nur bei offener Seite neu aufbauen (sonst beim Öffnen über
    /// MainWindow.ShowPage), die letzten Läufe für Übersicht und Infobereich immer.
    /// </summary>
    private async void OnHistoryChanged()
    {
        if (Demo)
        {
            LoadHistory();
            return;
        }
        int n = ++_historyLoads;
        var runs = await Task.Run(RunHistory.Load);
        if (n == _historyLoads) ShowHistory(runs, full: Page == "history"); // ein späterer Aufruf hat neuere Daten
    }

    public void LoadHistory() => ShowHistory(Demo ? _demoHistory ??= Services.Demo.History() : RunHistory.Load(), full: true);

    private void ShowHistory(List<RunRecord> runs, bool full)
    {
        _allRuns = runs;
        RecentRuns.Clear();
        foreach (var r in _allRuns.Take(6)) RecentRuns.Add(new HistoryRow(r));
        if (!full) return;
        OnPropertyChanged(nameof(HistoryJobOptions));
        FilterHistory();
    }

    /// <summary>Demo: Verlauf nur im Speicher (die echte Verlaufsdatei bleibt unberührt).</summary>
    private List<RunRecord>? _demoHistory;

    /// <summary>Screenshots: zu einigen Beispiel-Läufen einen Bericht schreiben und im Verlauf verknüpfen.</summary>
    internal void AttachDemoReports(int count, Func<RunRecord, string?> write)
    {
        _demoHistory ??= Services.Demo.History();
        for (int i = 0, done = 0; i < _demoHistory.Count && done < count; i++)
        {
            var r = _demoHistory[i];
            if (r.Trigger == "realtime" || write(r) is not { } file) continue;
            _demoHistory[i] = r with { ReportFile = file };
            done++;
        }
        LoadHistory();
    }

    /// <summary>Im Hintergrund eintragen (die Datei hat bis zu 2000 Einträge); der Lauf gilt erst danach als beendet.</summary>
    private async Task AddHistoryAsync(RunRecord r)
    {
        if (!Demo)
        {
            await Task.Run(() => RunHistory.Add(r));
            return;
        }
        (_demoHistory ??= Services.Demo.History()).Insert(0, r);
        LoadHistory();
    }

    private void FilterHistory()
    {
        var since = HistoryRangeIndex switch
        {
            1 => DateTime.Now.AddDays(-7),
            2 => DateTime.Now.AddDays(-30),
            3 => DateTime.Now.AddDays(-90),
            _ => DateTime.MinValue,
        };
        string? job = HistoryJobIndex > 0 && HistoryJobIndex < HistoryJobOptions.Count ? HistoryJobOptions[HistoryJobIndex] : null;
        var rows = _allRuns.Where(r => r.Start >= since
                                       && (job == null || r.JobName == job)
                                       && HistoryKindIndex switch
                                       {
                                           1 => r.Automatic,
                                           2 => r.Outcome is RunOutcome.Failed or RunOutcome.Warning or RunOutcome.Cancelled,
                                           _ => true,
                                       }).ToList();
        History.Clear();
        foreach (var r in rows) History.Add(new HistoryRow(r));
        int ok = rows.Count(r => r.Outcome is RunOutcome.Success);
        long written = rows.Sum(r => r.BytesWritten);
        HistorySummary = rows.Count == 0 ? "" : L.T(
            $"{Fmt.Number(rows.Count)} Läufe · {ok * 100 / rows.Count} % erfolgreich · {Fmt.Bytes(written)} übertragen",
            $"{Fmt.Number(rows.Count)} runs · {ok * 100 / rows.Count} % successful · {Fmt.Bytes(written)} transferred");
        OnPropertyChanged(nameof(HistoryEmptyText));
    }

    [RelayCommand]
    private void OpenRunLog(HistoryRow? row)
    {
        row ??= SelectedRun;
        if (row?.Record.LogFile is not { } f || !File.Exists(f))
        {
            Dialog.Info(L.T("Zu diesem Lauf gibt es kein Protokoll mehr.", "There is no log for this run anymore."));
            return;
        }
        try { Services.Explorer.Open(f); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }

    [RelayCommand]
    private void ClearHistory()
    {
        if (!Dialog.Ask(L.T("Den ganzen Verlauf löschen? Die Protokolldateien bleiben.", "Delete the whole history? The log files are kept."), DialogKind.Question, defaultNo: true)) return;
        if (Demo) _demoHistory = new();
        else RunHistory.Clear();
        LoadHistory();
    }
}

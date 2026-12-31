using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.ViewModels;

public sealed record ReportRow(ReportFile File)
{
    public string Title => File.Subject;

    public string KindText => File.Kind switch
    {
        ReportKind.Sync => L.T("Abgleich", "Sync"),
        ReportKind.Image => L.T("Abbild", "Image"),
        _ => "HTML",
    };

    public SymbolRegular Symbol => File.Kind switch
    {
        ReportKind.Sync => SymbolRegular.FolderSync24,
        ReportKind.Image => SymbolRegular.Storage24,
        _ => SymbolRegular.Document24,
    };

    public string OutcomeText => File.Outcome switch
    {
        "success" => JobViewModel.OutcomeText(RunOutcome.Success),
        "warning" => JobViewModel.OutcomeText(RunOutcome.Warning),
        "failed" => JobViewModel.OutcomeText(RunOutcome.Failed),
        "cancelled" => JobViewModel.OutcomeText(RunOutcome.Cancelled),
        "skipped" => JobViewModel.OutcomeText(RunOutcome.Skipped),
        _ => "",
    };

    public UiTone OutcomeTone => File.Outcome switch
    {
        "success" => UiTone.Ok,
        "warning" => UiTone.Warn,
        "failed" => UiTone.Error,
        _ => UiTone.Neutral,
    };

    public string Time => File.Created.Date == DateTime.Today
        ? L.T("heute ", "today ") + File.Created.ToString("HH:mm", L.Culture)
        : File.Created.Date == DateTime.Today.AddDays(-1)
            ? L.T("gestern ", "yesterday ") + File.Created.ToString("HH:mm", L.Culture)
            : File.Created.ToString(L.German ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm", L.Culture);

    public string Detail => File.Summary.Length > 0 ? File.Summary : File.FileName;

    public string Meta => $"{Time} · {Fmt.Bytes(File.Size)}";
}

public sealed partial class MainViewModel
{
    public ObservableCollection<ReportRow> Reports { get; } = new();

    /// <summary>Filter der Berichte-Seite: 0 alle, 1 Abgleich, 2 Abbild, 3 mit Problemen.</summary>
    [ObservableProperty] private int _reportFilterIndex;

    partial void OnReportFilterIndexChanged(int value) => LoadReports();

    public string ReportFolder => ReportWriter.FolderFor(Settings);

    public string ReportFolderDisplay => ReportWriter.Friendly(ReportWriter.ConfiguredFolder(Settings));

    public bool ReportFolderIsDefault => string.IsNullOrWhiteSpace(Settings.ReportFolder);

    public bool ReportAfterRun
    {
        get => Settings.ReportAfterRun;
        set { Settings.ReportAfterRun = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool ReportOnlyChanges
    {
        get => Settings.ReportOnlyChanges;
        set { Settings.ReportOnlyChanges = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool ReportOpenManual
    {
        get => Settings.ReportOpenManual;
        set { Settings.ReportOpenManual = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool ReportInApp
    {
        get => Settings.ReportInApp;
        set { Settings.ReportInApp = value; Settings.Save(); OnPropertyChanged(); }
    }

    private void ShowReport(string path) => Views.ReportWindow.Show(path, Settings.ReportInApp);

    public bool IgnoreInUse
    {
        get => Settings.IgnoreInUse;
        set { Settings.IgnoreInUse = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool IgnoreAccessDenied
    {
        get => Settings.IgnoreAccessDenied;
        set { Settings.IgnoreAccessDenied = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool IgnoreChangedDuringRun
    {
        get => Settings.IgnoreChangedDuringRun;
        set { Settings.IgnoreChangedDuringRun = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool IgnoreUnreadable
    {
        get => Settings.IgnoreUnreadable;
        set { Settings.IgnoreUnreadable = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool IgnoreShadowCopy
    {
        get => Settings.IgnoreShadowCopy;
        set { Settings.IgnoreShadowCopy = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool ShowCurrentFile
    {
        get => Settings.ShowCurrentFile;
        set { Settings.ShowCurrentFile = value; Settings.Save(); OnPropertyChanged(); }
    }

    public int ReportKeepIndex
    {
        get => Math.Max(0, Array.IndexOf(KeepDays, Settings.ReportKeepDays) is var i && i >= 0 ? i : 2);
        set
        {
            Settings.ReportKeepDays = KeepDays[Math.Clamp(value, 0, KeepDays.Length - 1)];
            Settings.Save();
            OnPropertyChanged();
            PruneReports(force: true);
        }
    }

    public string ReportSummary
    {
        get
        {
            if (_allReports.Count == 0) return "";
            long size = _allReports.Sum(r => r.File.Size);
            return L.T($"{Fmt.Number(_allReports.Count)} Berichte · {Fmt.Bytes(size)}", $"{Fmt.Number(_allReports.Count)} reports · {Fmt.Bytes(size)}");
        }
    }

    public string ReportEmptyText => _allReports.Count == 0
        ? L.T("Noch keine Berichte", "No reports yet")
        : L.T("Keine Berichte für diese Auswahl", "No reports for this selection");

    private List<ReportRow> _allReports = new();

    private bool _reportsLoading, _reportsAgain;

    /// <summary>Berichtsordner im Hintergrund lesen, Liste im UI-Thread füllen; ein Aufruf währenddessen liest danach noch einmal, nie gleichzeitig.</summary>
    public async void LoadReports()
    {
        if (_reportsLoading)
        {
            _reportsAgain = true;
            return;
        }
        _reportsLoading = true;
        try
        {
            do
            {
                _reportsAgain = false;
                string folder = ReportFolder;
                var files = await Task.Run(() =>
                {
                    try { return ReportFiles.List(folder); }
                    catch (Exception ex)
                    {
                        Debug.WriteLine(ex);
                        return new List<ReportFile>();
                    }
                });
                if (_reportsAgain) continue; // inzwischen neu verlangt (anderer Ordner, Filter): gleich noch einmal lesen
                _allReports = files.Select(f => new ReportRow(f)).ToList();
                Reports.Clear();
                foreach (var r in _allReports.Where(r => ReportFilterIndex switch
                         {
                             1 => r.File.Kind == ReportKind.Sync,
                             2 => r.File.Kind == ReportKind.Image,
                             3 => r.File.Outcome is "warning" or "failed" or "cancelled",
                             _ => true,
                         }))
                    Reports.Add(r);
                OnPropertyChanged(nameof(ReportSummary));
                OnPropertyChanged(nameof(ReportEmptyText));
            }
            while (_reportsAgain);
        }
        finally
        {
            _reportsLoading = false;
        }
    }

    /// <summary>Echtzeit-Läufe nur bei Problemen (laufen oft, ändern wenig); sonst je nach Einstellung immer oder nur bei Änderungen oder Problemen.</summary>
    private bool WantsReport(string trigger, RunOutcome outcome, RunJournal journal, List<string> problems)
    {
        bool trouble = outcome is RunOutcome.Failed or RunOutcome.Warning;
        if (trigger == "realtime") return trouble;
        if (!Settings.ReportOnlyChanges) return true;
        return trouble || journal.HasChanges || journal.Image != null;
    }

    /// <summary>Im Hintergrund schreiben; bei Fehler (Ordner auf abgezogenem Laufwerk) protokollieren und null. Die Liste lädt nur auf offener Seite neu, sonst beim Öffnen.</summary>
    private async Task<string?> SaveRunReportAsync(BackupJob job, RunRecord record, RunJournal journal)
    {
        try
        {
            _ = ReportWriter.IconBase64(); // WPF-Bild nur im Oberflächen-Thread erzeugen, danach gemerkt
            var settings = Settings;
            string file = await Task.Run(() => ReportWriter.Write(job, record, journal, settings));
            PruneReports(force: false);
            if (Page == "reports") LoadReports();
            return file;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            Raise(new Notice(NoticeKind.Warning, L.T("Bericht nicht gespeichert", "Report not saved"),
                L.T($"Der Bericht konnte nicht in {ReportFolderDisplay} gespeichert werden: {Problems.Explain(ex)}", $"The report could not be saved to {ReportFolderDisplay}: {Problems.Explain(ex)}")));
            return null;
        }
    }

    private DateTime _reportsPruned;
    private bool _reportPruneWarned;

    /// <summary>Alte Berichte löschen (höchstens einmal am Tag, außer beim Ändern der Einstellung).</summary>
    private void PruneReports(bool force)
    {
        if (Demo || (!force && DateTime.Now - _reportsPruned < TimeSpan.FromDays(1))) return;
        _reportsPruned = DateTime.Now;
        int days = Settings.ReportKeepDays;
        string folder = ReportFolder;
        _ = Task.Run(() =>
        {
            try
            {
                int n = ReportFiles.Prune(folder, days, DateTime.Now);
                if (n > 0) App.Current?.Dispatcher.BeginInvoke(LoadReports);
                // einmal je Sitzung melden, sonst wüchse der Ordner unbemerkt
                else if (n < 0 && !_reportPruneWarned)
                {
                    _reportPruneWarned = true;
                    App.Current?.Dispatcher.BeginInvoke(() => Raise(new Notice(NoticeKind.Warning, L.T("Alte Berichte bleiben", "Old reports are kept"),
                        L.T($"Der wirkliche Ort von {folder} ließ sich nicht bestimmen (manche NAS), darum löscht Gimbo Backup dort keine alten Berichte. Bitte bei Bedarf selbst aufräumen oder einen anderen Berichtsordner wählen.",
                            $"The real location of {folder} could not be determined (some NAS), so Gimbo Backup does not delete old reports there. Please clean up yourself if needed or choose another report folder."))));
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        });
    }

    [RelayCommand]
    private void OpenReport(ReportRow? row)
    {
        if (row != null) ShowReport(row.File.Path);
    }

    [RelayCommand]
    private void ShowReportInFolder(ReportRow? row)
    {
        if (row == null || !File.Exists(row.File.Path)) return;
        try { Services.Explorer.Select(row.File.Path); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }

    [RelayCommand]
    private void DeleteReport(ReportRow? row)
    {
        if (row == null) return;
        // ohne Papierkorb (NAS) löschte Windows sonst ohne ein Wort endgültig
        bool off = GimboBackup.Core.Sync.ShellRecycler.IsTurnedOff(row.File.Path);
        bool bin = !off && new GimboBackup.Core.Sync.ShellRecycler().CanRecycle(row.File.Path);
        if (!bin && !Dialog.Ask(L.T("Diesen Bericht endgültig löschen? ", "Permanently delete this report? ") + NoBinText(off),
                                DialogKind.Warning, defaultNo: true, action: L.T("Löschen", "Delete"))) return;
        try
        {
            if (File.Exists(row.File.Path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(row.File.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    bin ? Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin : Microsoft.VisualBasic.FileIO.RecycleOption.DeletePermanently);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Dialog.Info(L.T("Bericht konnte nicht gelöscht werden: ", "Could not delete the report: ") + ex.Message, DialogKind.Warning);
        }
        LoadReports();
    }

    internal static string NoBinText(bool turnedOff) => turnedOff
        ? L.T("Der Papierkorb ist für dieses Laufwerk in Windows abgeschaltet.", "The recycle bin is turned off for this drive in Windows.")
        : L.T("Am Speicherort der Berichte gibt es keinen Papierkorb.", "There is no recycle bin where the reports are stored.");

    /// <summary>Alle Berichte löschen, die der Filter gerade zeigt; fremde HTML-Dateien im selben Ordner bleiben.</summary>
    [RelayCommand]
    private async Task DeleteAllReportsAsync()
    {
        string folder = ReportFolder;
        var files = Reports.Where(r => r.File.Kind != ReportKind.Unknown).Select(r => r.File.Path).ToList();
        int foreign = Reports.Count - files.Count;
        if (files.Count == 0)
        {
            if (foreign > 0) Dialog.Info(L.T("Hier liegen nur HTML-Dateien, die nicht von Gimbo Backup stammen. Sie bleiben.", "There are only HTML files here that are not from Gimbo Backup. They are kept."));
            return;
        }
        var recycler = new GimboBackup.Core.Sync.ShellRecycler();
        bool off = await Task.Run(() => GimboBackup.Core.Sync.ShellRecycler.IsTurnedOff(files[0]));
        bool bin = !off && await Task.Run(() => files.TrueForAll(recycler.CanRecycle));
        string count = files.Count == 1 ? L.T("1 Bericht", "1 report") : L.T($"{Fmt.Number(files.Count)} Berichte", $"{Fmt.Number(files.Count)} reports");
        string text = bin
            ? L.T($"{count} in den Papierkorb legen?", $"Move {count} to the recycle bin?")
            : L.T($"{count} endgültig löschen? ", $"Permanently delete {count}? ") + NoBinText(off);
        text += "\n\n" + (ReportFilterIndex == 0
            ? L.T("Sicherungen, Verlauf und Protokolle bleiben.", "Backups, history and logs are kept.")
            : L.T("Betrifft nur die angezeigten Berichte. Sicherungen, Verlauf und Protokolle bleiben.", "Only affects the reports shown. Backups, history and logs are kept."));
        if (foreign > 0) text += "\n" + L.T("HTML-Dateien, die nicht von Gimbo Backup stammen, bleiben ebenfalls.", "HTML files that are not from Gimbo Backup are kept as well.");
        if (!Dialog.Ask(text, DialogKind.Warning, defaultNo: true, action: ReportFilterIndex == 0 ? L.T("Alle löschen", "Delete all") : L.T("Angezeigte löschen", "Delete shown"))) return;
        try
        {
            int left = await Task.Run(() => ReportFiles.Delete(folder, files, bin ? recycler : null));
            // Windows nahm sie nicht in den Papierkorb (zu groß, doch abgeschaltet): nicht einfach liegen lassen, sondern fragen
            if (bin && left > 0 && Dialog.Ask(L.T($"{Fmt.Number(left)} von {count} passen nicht in den Papierkorb oder sind gerade geöffnet. Endgültig löschen?",
                                                  $"{Fmt.Number(left)} of {count} do not fit into the recycle bin or are open. Delete permanently?"),
                                              DialogKind.Warning, defaultNo: true, action: L.T("Endgültig löschen", "Delete permanently")))
                left = await Task.Run(() => ReportFiles.Delete(folder, files, null));
            else if (bin && left > 0) left = 0; // so entschieden
            if (left < 0)
                Dialog.Info(L.T($"Der wirkliche Ort von {folder} ließ sich nicht bestimmen (manche NAS), darum löscht Gimbo Backup dort nichts. Bitte die Berichte bei Bedarf selbst löschen.",
                                $"The real location of {folder} could not be determined (some NAS devices), so Gimbo Backup deletes nothing there. Please delete the reports yourself if needed."), DialogKind.Warning);
            else if (left > 0)
                Dialog.Info(L.T($"{Fmt.Number(left)} von {count} ließen sich nicht löschen (gerade geöffnet oder gesperrt).",
                                $"{Fmt.Number(left)} of {count} could not be deleted (open or locked)."), DialogKind.Warning);
        }
        catch (Exception ex)
        {
            Dialog.Info(L.T("Berichte konnten nicht gelöscht werden: ", "Could not delete the reports: ") + ex.Message, DialogKind.Warning);
        }
        LoadReports();
    }

    [RelayCommand]
    private void OpenReportFolder()
    {
        try
        {
            Directory.CreateDirectory(ReportFolder);
            OpenPath(ReportFolder);
        }
        catch (Exception ex)
        {
            Dialog.Info(ex.Message, DialogKind.Warning);
        }
    }

    [RelayCommand]
    private async Task ChooseReportFolderAsync()
    {
        string current = ReportWriter.ConfiguredFolder(Settings);
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L.T("Ordner für Berichte wählen", "Choose a folder for reports"),
            InitialDirectory = await Services.Explorer.ReachableAsync(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog() != true) return;
        Settings.ReportFolder = dlg.FolderName;
        Settings.Save();
        ReportFolderChanged();
    }

    [RelayCommand]
    private void ResetReportFolder()
    {
        Settings.ReportFolder = null;
        Settings.Save();
        ReportFolderChanged();
    }

    private void ReportFolderChanged()
    {
        OnPropertyChanged(nameof(ReportFolder));
        OnPropertyChanged(nameof(ReportFolderDisplay));
        OnPropertyChanged(nameof(ReportFolderIsDefault));
        LoadReports();
    }

    /// <summary>Jüngster der letzten Läufe mit gespeichertem Bericht.</summary>
    public HistoryRow? LastReport => RecentRuns.FirstOrDefault(r => r.Record.ReportFile is { Length: > 0 });

    [RelayCommand]
    private void OpenRunReport(HistoryRow? row)
    {
        row ??= SelectedRun;
        if (ReportWriter.Locate(row?.Record.ReportFile) is not { } f)
        {
            Dialog.Info(row?.Record.ReportFile == null
                ? L.T("Zu diesem Lauf wurde kein Bericht gespeichert.", "No report was saved for this run.")
                : L.T("Der Bericht zu diesem Lauf ist nicht mehr da (gelöscht oder verschoben).", "The report for this run is gone (deleted or moved)."));
            return;
        }
        // das App-Fenster läuft mit Adminrechten: darin nur Berichte aus dem Berichtsordner; andere (umlenkbar) öffnet der Explorer im Browser ohne Adminrechte
        if (ReportFiles.IsInFolder(ReportFolder, f)) ShowReport(f);
        else if (f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && File.Exists(f)) OpenPath(f);
        else Dialog.Info(L.T("Der Bericht zu diesem Lauf ist nicht mehr da (gelöscht oder verschoben).", "The report for this run is gone (deleted or moved)."));
    }

    private static void OpenPath(string path)
    {
        try { Services.Explorer.Open(path); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }
}

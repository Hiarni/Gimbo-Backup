using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Engine;
using GimboBackup.Core.Util;

namespace GimboBackup.App.ViewModels;

/// <summary>Ein gespeicherter Bericht in der Liste der Berichte-Seite.</summary>
public sealed record ReportRow(ReportFile File)
{
    public string Title => File.Subject;

    public string KindText => File.Kind switch
    {
        ReportKind.Drive => L.T("Laufwerk", "Drive"),
        ReportKind.Overall => L.T("Gesamt", "Overall"),
        ReportKind.Runs => L.T("Läufe", "Runs"),
        _ => "HTML",
    };

    public UiTone Tone => File.Kind switch
    {
        ReportKind.Drive => UiTone.Accent,
        ReportKind.Overall => UiTone.Purple,
        ReportKind.Runs => UiTone.Info,
        _ => UiTone.Neutral,
    };

    public Wpf.Ui.Controls.SymbolRegular Symbol => File.Kind switch
    {
        ReportKind.Drive => Wpf.Ui.Controls.SymbolRegular.HardDrive20,
        ReportKind.Overall => Wpf.Ui.Controls.SymbolRegular.DataPie24,
        ReportKind.Runs => Wpf.Ui.Controls.SymbolRegular.History24,
        _ => Wpf.Ui.Controls.SymbolRegular.Document24,
    };

    public string Time => File.Created.ToString(L.German ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm", L.Culture);

    public string Detail => $"{Time} · {Fmt.Bytes(File.Size)} · {File.FileName}";
}

/// <summary>Zeitraum für den Laufbericht.</summary>
public sealed record RunRange(int Days, string Text)
{
    public override string ToString() => Text;
}

public sealed partial class MainViewModel
{
    public ObservableCollection<ReportRow> Reports { get; } = new();

    public IReadOnlyList<RunRange> RunRanges { get; } =
    [
        new(1, L.T("Heute", "Today")),
        new(7, L.T("Letzte 7 Tage", "Last 7 days")),
        new(30, L.T("Letzte 30 Tage", "Last 30 days")),
        new(90, L.T("Letzte 90 Tage", "Last 90 days")),
        new(0, L.T("Alle Läufe", "All runs")),
    ];

    public RunRange SelectedRunRange
    {
        get => RunRanges.FirstOrDefault(r => r.Days == Settings.ReportRunDays) ?? RunRanges[2];
        set
        {
            if (value == null) return;
            Settings.ReportRunDays = value.Days;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Laufwerk für den Laufwerksbericht (Standard: das gewählte).</summary>
    [ObservableProperty] private DriveViewModel? _reportDrive;

    public string ReportFolder => ReportWriter.FolderFor(Settings);

    public string ReportFolderDisplay => ReportWriter.Friendly(ReportWriter.ConfiguredFolder(Settings));

    public bool ReportFolderIsDefault => string.IsNullOrWhiteSpace(Settings.ReportFolder);

    public bool ReportAutoSave
    {
        get => Settings.ReportAutoSave;
        set { Settings.ReportAutoSave = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool ReportOpenAfter
    {
        get => Settings.ReportOpenAfter;
        set { Settings.ReportOpenAfter = value; Settings.Save(); OnPropertyChanged(); }
    }

    /// <summary>Welche Laufwerke der Gesamtbericht enthält.</summary>
    public string ReportOverallHint =>
        string.Join(" ", Drives.Select(d => d.Letter)) + " · " + L.T($"{Drives.Count} Laufwerke", $"{Drives.Count} drives");

    public string ReportSummary
    {
        get
        {
            if (Reports.Count == 0) return L.T("Noch keine Berichte gespeichert.", "No reports saved yet.");
            long size = Reports.Sum(r => r.File.Size);
            return L.T($"{Reports.Count} Berichte · {Fmt.Bytes(size)}", $"{Reports.Count} reports · {Fmt.Bytes(size)}");
        }
    }

    public void LoadReports()
    {
        ReportDrive ??= Selected ?? Drives.FirstOrDefault();
        Reports.Clear();
        foreach (var f in ReportFiles.List(ReportFolder)) Reports.Add(new ReportRow(f));
        OnPropertyChanged(nameof(ReportSummary));
        OnPropertyChanged(nameof(ReportOverallHint));
    }

    private List<HistoryEntry> AllHistory() => RunHistory.Load();

    /// <summary>Bericht schreiben, Liste auffrischen und je nach Einstellung öffnen.</summary>
    private void CreateReport(Func<string> write)
    {
        try
        {
            string file = write();
            LoadReports();
            StatusLine = L.T("Bericht gespeichert: ", "Report saved: ") + file;
            if (Settings.ReportOpenAfter && App.ScreenshotFolder == null) Open(file);
        }
        catch (Exception ex)
        {
            Dialog.Info(L.T("Bericht konnte nicht gespeichert werden: ", "Could not save the report: ") + ex.Message, DialogKind.Warning);
        }
    }

    [RelayCommand]
    private void ReportOverall() => CreateReport(() => ReportWriter.WriteOverall(Drives.ToList(), AllHistory(), Settings));

    [RelayCommand]
    private void ReportForDrive()
    {
        if ((ReportDrive ?? Selected) is not { } d) return;
        CreateReport(() => ReportWriter.WriteDrive(d, AllHistory(), Settings));
    }

    [RelayCommand]
    private void ReportRuns() => CreateReport(() => ReportWriter.WriteRuns(AllHistory(), Settings.ReportRunDays, Settings));

    /// <summary>Bericht zum gewählten Laufwerk (Knopf auf der Laufwerksseite).</summary>
    [RelayCommand]
    private void Report()
    {
        if (Selected is not { } d) return;
        CreateReport(() => ReportWriter.WriteDrive(d, AllHistory(), Settings));
    }

    [RelayCommand]
    private void OpenReport(ReportRow? row)
    {
        if (row != null) Open(row.File.Path);
    }

    [RelayCommand]
    private void ShowReportInFolder(ReportRow? row)
    {
        if (row == null || !File.Exists(row.File.Path)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.File.Path}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private void DeleteReport(ReportRow? row)
    {
        if (row == null) return;
        try
        {
            if (File.Exists(row.File.Path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(row.File.Path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Dialog.Info(L.T("Bericht konnte nicht gelöscht werden: ", "Could not delete the report: ") + ex.Message, DialogKind.Warning);
        }
        LoadReports();
    }

    [RelayCommand]
    private void OpenReportFolder()
    {
        try
        {
            Directory.CreateDirectory(ReportFolder);
            Open(ReportFolder);
        }
        catch (Exception ex)
        {
            Dialog.Info(ex.Message, DialogKind.Warning);
        }
    }

    [RelayCommand]
    private void ChooseReportFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L.T("Ordner für Berichte wählen", "Choose a folder for reports"),
            InitialDirectory = Directory.Exists(ReportWriter.ConfiguredFolder(Settings)) ? ReportWriter.ConfiguredFolder(Settings) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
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

    /// <summary>Nach einem Durchgang: je fertigem Laufwerk einen Bericht ablegen (nicht öffnen).</summary>
    private void AutoSaveReports(IEnumerable<DriveViewModel> drives)
    {
        if (!Settings.ReportAutoSave) return;
        try
        {
            var history = AllHistory();
            foreach (var d in drives) ReportWriter.WriteDrive(d, history, Settings);
        }
        catch (Exception ex)
        {
            // z. B. Berichtsordner auf einem abgezogenen Laufwerk: Bescheid geben statt still zu scheitern
            Debug.WriteLine(ex);
            Notify?.Invoke(new Notice(NoticeKind.Warning, L.T("Bericht nicht gespeichert", "Report not saved"),
                L.T($"Der Bericht konnte nicht in {ReportWriter.Friendly(ReportWriter.FolderFor(Settings))} gespeichert werden: {ex.Message}",
                    $"The report could not be saved to {ReportWriter.Friendly(ReportWriter.FolderFor(Settings))}: {ex.Message}")));
        }
        try { LoadReports(); } catch (Exception ex) { Debug.WriteLine(ex); }
    }

    private static void Open(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}

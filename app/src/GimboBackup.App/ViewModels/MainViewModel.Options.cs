using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Services;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.ViewModels;

/// <summary>Einstellungen: Darstellung, Start, Läufe, Hinweise, Updates, Über.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowUpdateHighlights))] private bool _updateAvailable;
    /// <summary>Hauptpunkte des gefundenen Updates (aus seinen Release-Notizen), leer ohne Update.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowUpdateHighlights))] private string[] _updateHighlights = [];
    public bool ShowUpdateHighlights => UpdateAvailable && UpdateHighlights.Length > 0;
    [ObservableProperty] private string _updateHighlightsTitle = "";
    [ObservableProperty] private bool _languageChanged;
    [ObservableProperty] private string _pushStatus = "";

    public string VersionText => "Gimbo Backup " + AppVersion;

    /// <summary>„1.0.0“ oder „1.1.0-beta“ (aus der InformationalVersion, ohne Commit-Kennung).</summary>
    public static string AppVersion =>
        (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(App).Assembly)?.InformationalVersion
         ?? typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?").Split('+')[0];

    /// <summary>Offener Reiter (0 Start und Fenster, 1 Arbeitsweise, 2 Hinweise und Darstellung, 3 Updates und Info); nicht gespeichert, nach jedem Start der erste.</summary>
    [ObservableProperty] private int _settingsTab;

    /// <summary>„Pause bei PC-Nutzung“: über das ViewModel, damit Einstellungsseite und Infobereich-Menü denselben Stand zeigen.</summary>
    public bool PauseWhenUserActive
    {
        get => Settings.PauseWhenUserActive;
        set
        {
            if (Settings.PauseWhenUserActive == value) return;
            Settings.PauseWhenUserActive = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Schonend arbeiten: 0 aus, 1 nur automatische Läufe, 2 alle Läufe.</summary>
    public int GentleIndex
    {
        get => !Settings.BackgroundPriority ? 0 : Settings.BackgroundPriorityManual ? 2 : 1;
        set
        {
            Settings.BackgroundPriority = value > 0;
            Settings.BackgroundPriorityManual = value == 2;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    private System.Collections.ObjectModel.ObservableCollection<string>? _excludedFolders;

    /// <summary>Für alle Ordner-Aufgaben ausgelassene Ordner.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> ExcludedFolders => _excludedFolders ??= new(Settings.ExcludedFolders);

    [RelayCommand]
    private void AddExcludedFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Ordner auslassen", "Skip folder"), Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        // Kennung nur für Wechseldatenträger, wie bei den Ordnern einer Aufgabe
        var volumes = Machine.Volumes();
        var refused = new List<string>();
        var ok = dlg.FolderNames.Where(f =>
        {
            // sonst schlüge die Aufgabe ab jetzt bei jedem Lauf fehl
            var hit = Jobs.Where(j => !j.IsImage).FirstOrDefault(j => j.Job.Sync.Pairs.Any(p => GimboBackup.Core.Sync.FolderExclusions.WritesInto([f], j.Job.Sync.Mode == GimboBackup.Core.Jobs.SyncMode.TwoWay,
                JobPaths.Resolve(p.Source, p.SourceVolumeId), JobPaths.Resolve(p.Target, p.TargetVolumeId)) != null));
            if (hit != null) refused.Add(L.T($"„{f}“: Die Aufgabe „{hit.Name}“ schreibt dorthin.", $"“{f}”: the task “{hit.Name}” writes there."));
            return hit == null;
        }).ToList();
        if (refused.Count > 0)
            Dialog.Info(L.T("Nicht eingetragen, weil eine Aufgabe den Ordner braucht:", "Not added because a task needs the folder:") + "\n\n" + string.Join("\n", refused) + "\n\n"
                + L.T("Willst du ihn nur in einer anderen Aufgabe auslassen, geht das dort im Aufgaben-Editor.", "To skip it only in another task, use the task editor there."), DialogKind.Warning);
        Settings.AddExcludedFolders(ok, f => volumes.FirstOrDefault(v => v.IsRemovable && v.Root.Equals(Path.GetPathRoot(f), StringComparison.OrdinalIgnoreCase)
            && v.Id.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase))?.Id);
        ExcludedFoldersChanged();
    }

    [RelayCommand]
    private void RemoveExcludedFolder(string? folder)
    {
        Settings.RemoveExcludedFolder(folder);
        ExcludedFoldersChanged();
    }

    private void ExcludedFoldersChanged()
    {
        Settings.Save();
        ExcludedFolders.Clear();
        foreach (var f in Settings.ExcludedFolders) ExcludedFolders.Add(f);
        // die Echtzeit-Beobachter kennen noch die alte Liste
        foreach (var j in Jobs.Where(j => j.Job.Schedule.Kind == GimboBackup.Core.Jobs.TriggerKind.RealTime)) Triggers?.Reset(j.Job);
    }

    /// <summary>Benachrichtigen: 0 nach jedem Lauf, 1 nur bei Problemen. Fehler und Warnungen kommen immer.</summary>
    public int NotifyIndex
    {
        get => Settings.Notifications && !Settings.NotifyOnlyProblems ? 0 : 1;
        set
        {
            Settings.Notifications = true;
            Settings.NotifyOnlyProblems = value == 1;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Einmal am Tag auf GitHub nach einer neuen Version sehen.</summary>
    public bool UpdateCheck
    {
        get => Settings.UpdateCheck;
        set
        {
            Settings.UpdateCheck = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Gefundene Versionen ohne Rückfrage installieren (sobald kein Lauf aktiv ist, mit geprüfter Prüfsumme).</summary>
    public bool AutoInstallUpdates
    {
        get => Settings.AutoUpdate;
        set
        {
            Settings.AutoUpdate = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Fenster auf die ursprüngliche Größe und mittig auf seinen Bildschirm zurücksetzen (erledigt das Fenster).</summary>
    public event Action? ResetWindowRequested;

    [RelayCommand]
    private void ResetWindow() => ResetWindowRequested?.Invoke();

    public int ThemeIndex
    {
        get => (int)Settings.Theme;
        set
        {
            Settings.Theme = (ThemeChoice)Math.Clamp(value, 0, 2);
            Settings.Save();
            ApplyTheme?.Invoke();
            OnPropertyChanged();
        }
    }

    public bool SidebarLabels
    {
        get => Settings.SidebarLabels;
        set
        {
            if (Settings.SidebarLabels == value) return;
            Settings.SidebarLabels = value;
            Settings.Save();
            ApplySidebar?.Invoke();
            OnPropertyChanged();
        }
    }

    public int LanguageIndex
    {
        get => (int)Settings.Language;
        set
        {
            if ((int)Settings.Language == value) return;
            Settings.Language = (UiLanguage)Math.Clamp(value, 0, 2);
            Settings.Save();
            LanguageChanged = true;
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void Restart() => RestartApp?.Invoke();

    public bool StartWithWindows
    {
        get => Settings.StartWithWindows;
        set { Settings.StartWithWindows = value; Settings.Save(); ApplyStartOptions?.Invoke(); OnPropertyChanged(); }
    }

    public bool StartMinimized
    {
        get => Settings.StartMinimized;
        set { Settings.StartMinimized = value; Settings.Save(); ApplyStartOptions?.Invoke(); OnPropertyChanged(); }
    }

    public bool CloseToTray
    {
        get => Settings.CloseToTray;
        set { Settings.CloseToTray = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool TrayIcon
    {
        get => Settings.TrayIcon;
        set { Settings.TrayIcon = value; Settings.Save(); ApplyStartOptions?.Invoke(); OnPropertyChanged(); }
    }

    public int AfterRunIndex
    {
        get => (int)Settings.After;
        set { Settings.After = (AfterRunAction)Math.Clamp(value, 0, 4); Settings.Save(); OnPropertyChanged(); }
    }

    /// <summary>Danach-Aktion nur für die laufenden Läufe (Infobereich); null: die gespeicherte gilt.</summary>
    public AfterRunAction? AfterThisRun { get; set; }

    public bool ParallelJobs
    {
        get => Settings.ParallelJobs;
        set { Settings.ParallelJobs = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool WarnStale
    {
        get => Settings.WarnStale;
        set { Settings.WarnStale = value; Settings.Save(); OnPropertyChanged(); RefreshOverview(); }
    }

    private static readonly int[] KeepDays = [30, 90, 365, 0];

    public int HistoryKeepIndex
    {
        get => Math.Max(0, Array.IndexOf(KeepDays, Settings.HistoryKeepDays) is var i && i >= 0 ? i : 2);
        set
        {
            Settings.HistoryKeepDays = KeepDays[Math.Clamp(value, 0, KeepDays.Length - 1)];
            Settings.Save();
            OnPropertyChanged();
            PruneHistory();
        }
    }

    /// <summary>Verlauf und Protokolle im Hintergrund kürzen: beim Ändern der Einstellung und einmal am Tag (AutoTriggers).</summary>
    public void PruneHistory()
    {
        if (Demo) return; // die Protokolle liegen im echten Ordner
        int days = Settings.HistoryKeepDays;
        _ = Task.Run(() =>
        {
            try { RunHistory.Prune(days); } catch (Exception ex) { Debug.WriteLine(ex); }
            try { RunLogFile.Prune(days); } catch (Exception ex) { Debug.WriteLine(ex); }
        });
    }

    [RelayCommand]
    private void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(RunLogFile.Folder);
            Services.Explorer.Open(RunLogFile.Folder);
        }
        catch (Exception ex)
        {
            Dialog.Info(ex.Message, DialogKind.Warning);
        }
    }

    [RelayCommand]
    private void ExportConfig()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("Einstellungen sichern", "Back up settings"),
            Filter = L.T("ZIP-Datei (*.zip)|*.zip", "ZIP file (*.zip)|*.zip"),
            FileName = $"Gimbo Backup {L.T("Einstellungen", "settings")} {Environment.MachineName} {DateTime.Now:yyyy-MM-dd}.zip",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            Settings.Save();
            SaveJobs();
            ConfigBackup.Export(dlg.FileName);
            Dialog.Info(L.T("Einstellungen und Aufgaben sind gesichert (ohne gespeicherte Kennwörter):\n", "Settings and tasks have been backed up (without saved passwords):\n") + dlg.FileName, DialogKind.Info);
        }
        catch (Exception ex)
        {
            Dialog.Info(ex.Message, DialogKind.Warning);
        }
    }

    [RelayCommand]
    private void ImportConfig()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Einstellungen wiederherstellen", "Restore settings"),
            Filter = L.T("ZIP-Datei (*.zip)|*.zip", "ZIP file (*.zip)|*.zip"),
        };
        if (dlg.ShowDialog() != true) return;
        // erst in den geschützten Ordner kopieren, dann prüfen: sonst ließe sich die Datei nach der Rückfrage noch austauschen
        string copy = ConfigBackup.PendingPath + ".tmp";
        try
        {
            ConfigBackup.TakeCopy(dlg.FileName, copy);
            var found = ConfigBackup.Read(copy);
            var commands = ConfigBackup.Commands(found);
            string list = commands.Count == 0 ? L.T("keine", "none") : "\n" + string.Join("\n", commands.Select(c => "• " + c));
            // Ergebnisse gehen danach an diese Adresse bzw. in diesen Ordner: wie die Befehle offen zeigen
            var destinations = ConfigBackup.Destinations(found, Settings);
            string targets = destinations.Count == 0 ? "" : L.T("\n\nNeue Ziele für Meldungen und Berichte:", "\n\nNew destinations for notices and reports:")
                + "\n" + string.Join("\n", destinations.Select(d => "• " + d));
            if (!Dialog.Ask(L.T("Die jetzigen Einstellungen und Aufgaben werden durch die aus der Datei ersetzt. Gimbo Backup startet dafür neu.\n\nDie Aufgaben sind danach ausgeschaltet – bitte prüfen und einschalten.\n\nGespeicherte Kennwörter verschlüsselter Aufgaben sichert Gimbo nicht mit: fehlt eines, fragt Gimbo beim nächsten Lauf danach.\n\nBefehle vor/nach Aufgaben (laufen mit Administratorrechten): ",
                                "The current settings and tasks are replaced by those from the file. Gimbo Backup restarts for this.\n\nThe tasks are switched off afterwards – please check them and switch them on.\n\nGimbo does not back up saved passwords of encrypted tasks: if one is missing, Gimbo asks for it at the next run.\n\nCommands before/after tasks (run with administrator rights): ") + list + targets,
                                DialogKind.Question, defaultNo: true))
                return;
            File.Move(copy, ConfigBackup.PendingPath, true);
            RestartApp?.Invoke();
        }
        catch (Exception ex)
        {
            Dialog.Info(ex.Message, DialogKind.Warning);
        }
        finally
        {
            try { File.Delete(copy); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string PushUrlError => L.T("Das ist keine gültige Adresse: https, http nur im eigenen Netz (sonst ginge die Meldung unverschlüsselt durchs Internet).",
                                              "That is not a valid address: https, or http only inside your own network (otherwise the message would travel unencrypted over the internet).");

    public string PushUrl
    {
        get => Settings.PushUrl;
        set
        {
            Settings.PushUrl = value.Trim();
            Settings.Save();
            PushStatus = Settings.PushUrl.Length == 0 || Push.Valid(Settings.PushUrl, out _) ? "" : PushUrlError;
        }
    }

    [RelayCommand]
    private async Task TestPushAsync()
    {
        if (Settings.PushUrl.Trim().Length == 0)
        {
            PushStatus = L.T("Bitte zuerst eine Adresse eintragen.", "Please enter an address first.");
            return;
        }
        PushStatus = L.T("Sende …", "Sending …");
        string? err = await Push.SendAsync(Settings.PushUrl, "Gimbo Backup", L.T("Testnachricht: Meldungen kommen an.", "Test message: notifications arrive."), false);
        PushStatus = err == null ? L.T("Gesendet. Kam die Nachricht an?", "Sent. Did the message arrive?")
            : err == "URL" ? PushUrlError
            : L.T("Senden fehlgeschlagen: ", "Sending failed: ") + err;
    }

    [RelayCommand]
    private async Task CheckUpdateNowAsync()
    {
        if (CheckUpdate != null) await CheckUpdate(true);
    }

    [RelayCommand]
    private async Task InstallUpdateNowAsync()
    {
        if (InstallUpdate != null) await InstallUpdate();
    }

    [RelayCommand]
    private static void OpenGitHub()
    {
        try { Services.Explorer.Open("https://github.com/" + AppUpdate.Repo); } catch { }
    }

    [RelayCommand]
    private static void ShowLicenses()
    {
        var w = new Views.LicensesWindow { Owner = System.Windows.Application.Current.MainWindow };
        w.ShowDialog();
    }

    public string CommandLineText => L.T(
        "gimbo-backup --run \"Windows-System\"   eine Aufgabe starten\ngimbo-backup --run-all                alle aktiven Aufgaben\ngimbo-backup --list                   Aufgaben mit letztem Ergebnis",
        "gimbo-backup --run \"Windows system\"   start one task\ngimbo-backup --run-all                all enabled tasks\ngimbo-backup --list                   tasks with their last result");

    public string LegalText => L.T(
        $"© {DateTime.Now.Year:0000} Hiarni · MIT-Lizenz. Bereitgestellt ohne Gewähr: Prüfe Sicherungen regelmäßig und bewahre wichtige Daten an mehr als einem Ort auf. Microsoft und Windows sind Marken der Microsoft-Unternehmensgruppe.",
        $"© {DateTime.Now.Year:0000} Hiarni · MIT License. Provided without warranty: verify your backups regularly and keep important data in more than one place. Microsoft and Windows are trademarks of the Microsoft group of companies.");
}

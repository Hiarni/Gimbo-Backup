using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;
using Wpf.Ui.Appearance;

namespace GimboBackup.App;

/// <summary>
/// Start: <c>--demo</c> Beispieldaten (nichts wird gesichert oder geändert), <c>--tray</c> nur im Infobereich starten,
/// <c>--run</c>/<c>--run-all</c>/<c>--list</c> Befehlszeile (auch aus der Aufgabenplanung), <c>--screenshots &lt;Ordner&gt; --lang de|en</c>
/// fotografiert die Oberfläche unsichtbar mit Beispieldaten.
/// </summary>
public partial class App
{
    public static string Title => "Gimbo Backup";

    public static string? ScreenshotFolder { get; private set; }

    /// <summary>Echter Pfad der laufenden EXE (auch beim Start über die winget-Verknüpfung).</summary>
    public static string ExePath { get; } = Environment.ProcessPath is { } p ? WingetPackage.RealPath(p) : "";

    /// <summary>Über winget installiert: Updates laufen dann über winget statt über den eigenen Austausch der EXE.</summary>
    public static bool InstalledByWinget { get; } = WingetPackage.IsWingetInstall(ExePath);

    static App() => FocusFrames.Install();

    private AppSettings _settings = new();
    private MainViewModel? _vm;
    private MainWindow? _win;
    private TrayIcon? _tray;
    private Notifier? _notifier;
    private DriveWatcher? _drives;
    private AutoTriggers? _triggers;
    private DispatcherTimer? _pauseTimer;
    private SingleInstance? _single;
    private bool _windowShown;
    private bool _exiting;
    private AppRelease? _release;

    /// <summary>Für einen Lauf aus der Aufgabenplanung oder der Befehlszeile gestartet (danach leise beenden, wenn nie geöffnet).</summary>
    private bool _startedForRun;
    /// <summary>Von der Aufgabenplanung gestartet und fertig, aber ein anderer Lauf lief noch: nach dem letzten Lauf beenden.</summary>
    private bool _exitWhenIdle;

    private Engines? _engines;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        bool demo = Has(args, "--demo");
        // von einer Windows-Benachrichtigung gestartet: still im Infobereich, die Aktion des Knopfs kommt über den Notifier
        bool tray = Has(args, "--tray") || Notifier.StartedByToast(args);
        bool restart = Has(args, "--restart");
        string? lang = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--screenshots", StringComparison.OrdinalIgnoreCase)) ScreenshotFolder = args[i + 1];
            if (args[i].Equals("--lang", StringComparison.OrdinalIgnoreCase)) lang = args[i + 1];
        }
        if (ScreenshotFolder != null)
        {
            demo = true;
            AppSettings.OverridePath = Path.Combine(Path.GetTempPath(), $"gimbo-backup-shots-{Environment.ProcessId}.json");
            RunHistory.OverridePath = Path.Combine(Path.GetTempPath(), $"gimbo-backup-shots-{Environment.ProcessId}-history.json");
        }

        // Sprache vor dem Lesen der Befehlszeile festlegen, sonst kämen Fehler und Meldungen in der Sprache von Windows
        LoadSettings(lang);

        var cmd = ScreenshotFolder == null ? CommandLine.Parse(args) : new CliCommand();
        bool helpOnly = cmd.Action == CliAction.Help || cmd.Error != null;

        if (ScreenshotFolder == null && !helpOnly)
        {
            _single = new SingleInstance(restart ? TimeSpan.FromSeconds(15) : TimeSpan.Zero);
            if (!_single.IsFirst)
            {
                if (cmd.Action == CliAction.List)
                {
                    // die Liste gehört in diese Konsole, nicht in das laufende Programm (das hat keine)
                    ConsoleOut.Write(string.Join(Environment.NewLine, JobStore.Load().Select(JobViewModel.ListLine)));
                    Shutdown(0);
                    return;
                }
                if (cmd.Action != CliAction.None)
                {
                    // Läufe: auf das Ergebnis warten, damit Skripte und die Aufgabenplanung den richtigen Exitcode bekommen
                    bool wait = cmd.Action is CliAction.Run or CliAction.RunAll;
                    string? reply = _single.SendCommand(CommandLine.ForwardArgs(cmd), wait);
                    ConsoleOut.Write(reply != null ? L.T("Auftrag an das laufende Gimbo Backup übergeben.", "Task handed to the running Gimbo Backup.")
                                                   : L.T("Auftrag konnte nicht übergeben werden.", "The task could not be handed over."));
                    // noch kein Fenster offen: hier einfach warten (der Prozess tut sonst nichts)
                    int code = reply == null ? 1 : wait ? _single.WaitForReply(reply) : 0;
                    Shutdown(code);
                    return;
                }
                if (!tray) _single.SignalFirst();
                Shutdown();
                return;
            }
            SingleInstance.DropStaleCommands();
            // Neustart: das alte Programm kann beim Beenden noch gespeichert haben, also frisch lesen
            LoadSettings(lang);
        }

        // Bindungen in WPF nutzen sonst en-US: „2,5“ würde als Eingabe abgelehnt
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag)));

        DispatcherUnhandledException += (_, ex) =>
        {
            ex.Handled = true;
            if (ScreenshotFolder != null)
            {
                Directory.CreateDirectory(ScreenshotFolder);
                File.AppendAllText(Path.Combine(ScreenshotFolder, "FEHLER.txt"), ex.Exception + Environment.NewLine + Environment.NewLine);
                Shutdown(1);
                return;
            }
            Dialog.Info(ex.Exception.Message, DialogKind.Warning);
        };

        ThemeBrushes.Ensure();
        ApplyTheme();

        if (helpOnly)
        {
            string text = cmd.Error != null ? cmd.Error + Environment.NewLine + Environment.NewLine + CommandLine.Help : CommandLine.Help;
            if (ConsoleOut.Available) ConsoleOut.Write(text);
            else Dialog.Info(text, cmd.Error != null ? DialogKind.Warning : DialogKind.Info);
            Shutdown(cmd.Error != null ? 2 : 0);
            return;
        }

        RunHistory.KeepDays = () => _settings.HistoryKeepDays;
        // Verlauf und Protokolldateien beim Start kürzen (die Dateien wuchsen sonst bis zur nächsten Änderung der Einstellung)
        if (!demo)
        {
            int keepDays = _settings.HistoryKeepDays;
            _ = Task.Run(() =>
            {
                try { RunHistory.Prune(); } catch { }
                try { RunLogFile.Prune(keepDays); } catch { }
            });
        }

        var engines = _engines = Engines.Create(demo);
        _vm = new MainViewModel(_settings, demo, engines.Executor, engines.Catalog, engines.Machine)
        {
            ExePath = ExePath,
            RescueBuilder = engines.Rescue,
        };
        _win = new MainWindow(_vm)
        {
            CanHideToTray = () => _tray?.Available == true,
            ExitRequested = ExitApp,
        };
        MainWindow = _win;
        if (_settings.Theme == ThemeChoice.System) SystemThemeWatcher.Watch(_win);
        ThemeBrushes.Changed += () => _vm?.RefreshTexts();
        _vm.ApplyTheme = ApplyTheme;
        _vm.ApplyStartOptions = ApplyStartOptions;
        _vm.CheckUpdate = CheckUpdateAsync;
        _vm.InstallUpdate = InstallUpdateAsync;
        _vm.RestartApp = () => _ = RestartAsync([]);
        _vm.EditDialog = EditJob;
        _vm.RestoreDialog = ChooseRestoreTarget;
        // Rückfragen der Engines kommen aus Arbeits-Threads: im UI-Thread mit sichtbarem Fenster stellen
        engines.Ui.ConfirmDeletions = (job, text) => Dispatcher.InvokeAsync(() =>
        {
            ShowMainWindow();
            return Dialog.Ask(job.Name + ": " + text, DialogKind.Warning, defaultNo: true);
        }).Task;
        engines.Ui.AskPassword = (job, text) => Dispatcher.InvokeAsync(() =>
        {
            ShowMainWindow();
            return Dialog.Password(text + "\n\n" + L.T("Die Sicherung ist verschlüsselt. Das Kennwort gilt bis zum Beenden von Gimbo Backup.", "The backup is encrypted. The password is kept until Gimbo Backup exits."));
        }).Task;
        _vm.Notify += ShowNotice;
        _vm.RunCompleted += OnRunCompleted;

        if (ScreenshotFolder != null)
        {
            StartScreenshots();
            return;
        }

        _notifier = new Notifier(OnNoticeActivated);
        _notifier.Register();
        _tray = new TrayIcon(new AppTrayHost(this, _vm), _notifier) { Visible = _settings.TrayIcon };
        _tray.AvailableChanged += OnTrayAvailableChanged;
        WarnBrokenSettings();

        // Leerlauf, Ziel angeschlossen, Echtzeit und verpasste Termine (nur echte Aufgaben)
        if (!demo)
        {
            _triggers = new AutoTriggers(_vm, OnBattery);
            _vm.Triggers = _triggers;
            _drives = new DriveWatcher(() =>
            {
                if (_exiting) return;
                _triggers?.DrivesChanged();
                // Stick ein- oder ausgesteckt, während die Rettungsseite offen ist: Liste gleich aktualisieren
                if (_win?.CurrentPage == "rescue" && _vm != null) _ = _vm.RefreshRescueSticksAsync();
            });
        }
        // Rücksicht: automatische Läufe pausieren, solange der PC benutzt wird, ein Vollbild läuft oder im Akkubetrieb
        _pauseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _pauseTimer.Tick += (_, _) => { if (_vm.HasActive) _vm.CheckAutoPause(OnBattery()); };
        _pauseTimer.Start();

        _single?.OnRequests(() => Dispatcher.BeginInvoke(ShowMainWindow), () => Dispatcher.BeginInvoke(ShowMainWindow),
            (a, reply) => Dispatcher.BeginInvoke(() => _ = RunCommandAsync(CommandLine.Parse(a), startedByIt: false, reply)));

        bool cli = cmd.Action != CliAction.None;
        _startedForRun = cli && (cmd.Exit || cmd.Trigger is "schedule" or "logon");
        bool hidden = (tray || _startedForRun) && _tray.Available;
        if (!hidden) ShowMainWindow();
        if (cli) _ = RunCommandAsync(cmd, startedByIt: true);

        if (!demo)
        {
            if (!InstalledByWinget) AppUpdate.CleanupOld(ExePath);
            ApplyStartOptions();
            // Einträge der Aufgabenplanung mit den Aufgaben abgleichen (z. B. EXE verschoben, Aufgabe auf anderem PC angelegt)
            _vm.SyncWindowsTasks();
        }
        AfterWingetStart(args);
        _ = UpdateLoopAsync();
    }

    private static bool OnBattery()
    {
        try { return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline; }
        catch { return false; }
    }

    /// <summary>winget: einmal einen Startmenü-Eintrag anlegen und nach einem Update über winget das Ergebnis melden.</summary>
    private void AfterWingetStart(string[] args)
    {
        if (_vm == null || _vm.Demo) return;
        if (InstalledByWinget && !_settings.WingetShortcutCreated && ExePath.Length > 0)
        {
            StartMenuShortcut.Create(Title, ExePath, L.T("Sichert Windows und deine Daten", "Backs up Windows and your data"));
            _settings.WingetShortcutCreated = true;
            _settings.Save();
        }
        int wi = Array.FindIndex(args, a => a.Equals("--nach-winget-update", StringComparison.OrdinalIgnoreCase));
        if (wi >= 0 && wi + 1 < args.Length && int.TryParse(args[wi + 1], out int code))
        {
            string text = WingetPackage.ResultText(code, MainViewModel.AppVersion);
            _vm.UpdateStatus = text;
            var kind = WingetPackage.Interpret(code) switch
            {
                WingetUpgradeResult.Updated => NoticeKind.Done,
                WingetUpgradeResult.NotYetAvailable => NoticeKind.Info,
                _ => NoticeKind.Warning,
            };
            ShowNotice(new Notice(kind, L.T("Update über winget", "Update via winget"), text));
        }
    }

    private static bool Has(string[] args, string a) => args.Any(x => x.Equals(a, StringComparison.OrdinalIgnoreCase));

    /// <summary>Einstellungen lesen (Screenshots: feste Werte) und die Sprache setzen; --lang hat Vorrang.</summary>
    private void LoadSettings(string? lang)
    {
        _settings = ScreenshotFolder != null ? new AppSettings() : AppSettings.Load();
        L.Set(lang switch { "de" => UiLanguage.German, "en" => UiLanguage.English, _ => _settings.Language });
        CultureInfo.DefaultThreadCurrentCulture = L.Culture;
        CultureInfo.DefaultThreadCurrentUICulture = L.Culture;
        Thread.CurrentThread.CurrentCulture = L.Culture;
        Thread.CurrentThread.CurrentUICulture = L.Culture;
    }

    /// <summary>Die Einstellungsdatei war unlesbar: einmal sagen, dass sie zurückgesetzt oder aus der Sicherung geholt wurde.</summary>
    private void WarnBrokenSettings()
    {
        string? text = null;
        if (_settings.RestoredFromBackup)
            text = L.T("Die Einstellungen waren unlesbar und wurden aus der Sicherung geholt.", "The settings were unreadable and were restored from the backup.");
        else if (_settings.LoadFailed || _settings.BrokenCopy != null)
            text = L.T("Die Einstellungen waren unlesbar und wurden zurückgesetzt.", "The settings were unreadable and have been reset.")
                   + (_settings.BrokenCopy is { } copy ? L.T(" Die alte Datei liegt als Kopie daneben: ", " The old file was kept as a copy: ") + copy : "");
        if (text != null) ShowNotice(new Notice(NoticeKind.Warning, L.T("Einstellungen", "Settings"), text));
        // Aufgabenliste unlesbar (auch die Sicherung): nicht still mit leerer Liste weitermachen. Die Windows-Aufgaben bleiben
        // stehen, und beim nächsten Speichern wird die alte Datei als Kopie beiseitegelegt statt überschrieben
        if (_vm is { Demo: false } && JobStore.LoadDamaged)
            ShowNotice(new Notice(NoticeKind.Warning, L.T("Aufgaben nicht lesbar", "Tasks unreadable"),
                L.T($"Die Aufgabenliste {JobStore.FilePath} ist beschädigt und ließ sich nicht lesen. Beim nächsten Speichern bleibt sie als Kopie („.defekt-…“) daneben erhalten.",
                    $"The task list {JobStore.FilePath} is damaged and could not be read. When tasks are next saved, it is kept next to it as a copy (“.defekt-…”).")));
    }

    // ================= Dialoge =================

    private BackupJob? EditJob(BackupJob? job, string? preset)
    {
        if (_vm == null) return null;
        var names = _vm.Jobs.Select(j => j.Name).ToList();
        var model = new JobEditorViewModel(job, preset, _vm.Machine, names);
        var w = new Views.JobEditorWindow(model);
        if (_win is { IsVisible: true }) w.Owner = _win;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (w.ShowDialog() != true || w.Result is not { } result) return null;
        // Kennwort, das nicht gespeichert werden soll: bis zum Beenden merken, damit der erste Lauf nicht noch einmal fragt
        // (bzw. ohne Rückfrage scheitert, wenn er von der Aufgabenplanung kommt)
        if (_engines?.Passwords is { } pw)
        {
            if (result.Kind != JobKind.Image || !result.Image.Encrypt) pw.Forget(result.Id);
            else if (model.Password.Length > 0) pw.Remember(result.Id, model.Password);
        }
        return result;
    }

    private RestoreRequest? ChooseRestoreTarget(JobViewModel job, SnapshotRow snap, Core.Repo.SnapshotManifest manifest, PartitionRow? part)
    {
        if (_vm == null) return null;
        // Plattenliste kurz synchron holen (WMI/IOCTL, unter einer Sekunde); die Oberfläche wartet ohnehin auf den Dialog
        var disks = Task.Run(() => _vm.Machine.DisksAsync()).GetAwaiter().GetResult();
        var w = new Views.RestoreWindow(new Views.RestoreTargetModel(job, snap, manifest, part, disks)) { Owner = _win };
        return w.ShowDialog() == true ? w.Result : null;
    }

    // ================= Fenster, Beenden =================

    public void ShowMainWindow()
    {
        if (_win == null) return;
        _windowShown = true;
        if (!_win.IsVisible) _win.Show();
        if (_win.WindowState == WindowState.Minimized) _win.WindowState = WindowState.Normal;
        _win.Activate();
    }

    private DispatcherTimer? _trayLost;

    /// <summary>Symbol im Infobereich ist weg (Explorer kommt nicht wieder): das versteckte Fenster minimiert in die Taskleiste holen.</summary>
    private void OnTrayAvailableChanged(bool available)
    {
        if (available || _exiting || _win is not { IsVisible: false }) return;
        if (_trayLost == null)
        {
            _trayLost = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _trayLost.Tick += (_, _) =>
            {
                _trayLost!.Stop();
                if (_tray?.Available != true && !_exiting && _win is { IsVisible: false })
                {
                    _win.ShowActivated = false;
                    _win.WindowState = WindowState.Minimized;
                    _win.Show();
                    _win.ShowActivated = true;
                }
            };
        }
        _trayLost.Stop();
        _trayLost.Start();
    }

    /// <summary>Das Anhalten laufender Sicherungen ist schon bestätigt (Update): Beenden/Neustart fragen nicht noch einmal.</summary>
    private bool _stopConfirmed;

    /// <summary>Exitcode beim Beenden (Befehlszeile: 1, wenn ein Lauf nicht gelang).</summary>
    private int _exitCode;

    public async void ExitApp()
    {
        if (_exiting) return;
        if (_vm is { ExclusiveWork: true } && ScreenshotFolder == null)
        {
            _stopConfirmed = false;
            ShowNotice(new Notice(NoticeKind.Warning, L.T("Gimbo Backup bleibt offen", "Gimbo Backup stays open"), _vm.ExclusiveWorkText));
            return;
        }
        if (_vm != null && _vm.AnyRunning && ScreenshotFolder == null && !_stopConfirmed)
        {
            if (!Dialog.Ask(L.T("Es laufen noch Sicherungen. Abbrechen und beenden?\n\nBisherige Sicherungsstände bleiben unberührt, der Lauf wird beim nächsten Termin neu gestartet.",
                                "Backups are still running. Cancel and exit?\n\nExisting backups stay untouched; the run starts again at the next scheduled time."), DialogKind.Question))
                return;
        }
        _exiting = true;
        if (_vm != null) _vm.ShuttingDown = true;
        _trayLost?.Stop();
        _pauseTimer?.Stop();
        _win?.SavePlacement();
        _win?.Hide();
        await StopRunsAsync();
        _settings.Save();
        await WaitForWindowsTasksAsync();
        _triggers?.Dispose();
        _tray?.Dispose();
        _notifier?.Dispose();
        _drives?.Dispose();
        if (_win != null) _win.ReallyClose = true;
        _win?.Close();
        _single?.Dispose();
        Shutdown(_exitCode);
    }

    /// <summary>Alle Läufe abbrechen und höchstens 15 Sekunden warten, bis sie sauber beendet und im Verlauf stehen.</summary>
    private async Task StopRunsAsync()
    {
        if (_vm == null) return;
        _vm.StopAll();
        for (int i = 0; i < 150 && _vm.AnyRunning; i++)
            await Task.Delay(100);
    }

    /// <summary>Vor dem Beenden kurz auf die Aufgabenplanung warten (schtasks mittendrin abgebrochen ließe Einträge halb stehen).</summary>
    private async Task WaitForWindowsTasksAsync()
    {
        var pending = _vm == null ? _autostartChain : Task.WhenAll(_vm.WindowsTasksPending, _autostartChain);
        try { await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(20))); }
        catch { }
    }

    /// <summary>Neu starten. false: kein Neustart (abgelehnt oder gescheitert), dieses Programm läuft weiter.</summary>
    private async Task<bool> RestartAsync(string[] extra)
    {
        bool wasVisible = false;
        try
        {
            var exe = ExePath;
            if (exe.Length == 0 || _exiting) return false;
            if (_vm is { ExclusiveWork: true })
            {
                _stopConfirmed = false;
                ShowNotice(new Notice(NoticeKind.Warning, L.T("Kein Neustart", "No restart"), _vm.ExclusiveWorkText));
                return false;
            }
            if (_vm != null && _vm.AnyRunning && !_stopConfirmed
                && !Dialog.Ask(L.T("Es laufen noch Sicherungen. Abbrechen und neu starten?", "Backups are still running. Cancel and restart?"), DialogKind.Question))
                return false;
            _exiting = true;
            if (_vm != null) _vm.ShuttingDown = true;
            _trayLost?.Stop();
            _win?.SavePlacement();
            wasVisible = _win?.IsVisible == true;
            _win?.Hide();
            await StopRunsAsync();
            var args = string.Join(" ", extra.Where(a => a.Length > 0).Append("--restart").Concat(_vm?.Demo == true ? ["--demo"] : []));
            _settings.Save();
            await WaitForWindowsTasksAsync();
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            _exiting = false;
            _stopConfirmed = false;
            if (_vm != null) _vm.ShuttingDown = false;
            if (wasVisible) _win?.Show();
            Dialog.Info(ex.Message, DialogKind.Warning);
            return false;
        }
        try
        {
            _triggers?.Dispose();
            _tray?.Dispose();
            if (_win != null) _win.ReallyClose = true;
            _win?.Close();
            _single?.Dispose();
        }
        catch
        {
            // nichts darf das Beenden aufhalten
        }
        Shutdown();
        return true;
    }

    /// <summary>Abmelden oder Herunterfahren: Läufe abbrechen und Einstellungen sichern, ohne Rückfrage.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        // Mitten im Wiederherstellen oder Stick-Einrichten nicht abmelden lassen: die Platte bzw. der Stick wäre unbrauchbar
        if (_vm is { ExclusiveWork: true })
        {
            e.Cancel = true;
            return;
        }
        _exiting = true;
        if (_vm != null) _vm.ShuttingDown = true;
        try
        {
            _vm?.StopAll();
            _win?.SavePlacement();
            _settings.Save();
            if (_win != null) _win.ReallyClose = true;
            _tray?.Dispose();
        }
        catch
        {
            // Windows wartet nicht lange; nichts darf das Abmelden aufhalten
        }
    }

    // ================= Design =================

    private void ApplyTheme()
    {
        var window = MainWindow;
        if (_settings.Theme == ThemeChoice.System)
        {
            if (window != null) SystemThemeWatcher.Watch(window);
            bool dark = ApplicationThemeManager.GetSystemTheme() == SystemTheme.Dark;
            ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
        }
        else
        {
            if (window != null) SystemThemeWatcher.UnWatch(window);
            ApplicationThemeManager.Apply(_settings.Theme == ThemeChoice.Light ? ApplicationTheme.Light : ApplicationTheme.Dark);
        }
        ThemeBrushes.Refresh();
    }

    // ================= Start mit Windows, Infobereich =================

    /// <summary>Aufrufe der Aufgabenplanung der Reihe nach im Hintergrund (schtasks kann Sekunden dauern).</summary>
    private Task _autostartChain = Task.CompletedTask;

    private void ApplyStartOptions()
    {
        if (_tray != null) _tray.Visible = _settings.TrayIcon;
        if (_vm?.Demo == true) return;
        if (_settings.LoadFailed) return; // Einstellungen unlesbar: Autostart nicht versehentlich entfernen
        bool on = _settings.StartWithWindows;
        bool minimized = _settings.StartMinimized && _settings.TrayIcon;
        string exe = ExePath;
        _autostartChain = _autostartChain.ContinueWith(_ =>
        {
            string? err;
            try { err = WindowsTasks.SetAutostart(on, minimized, exe); }
            catch (Exception ex) { err = ex.Message; }
            if (err != null) Dispatcher.BeginInvoke(() => ShowNotice(new Notice(NoticeKind.Warning, L.T("Autostart", "Autostart"), err)));
        }, TaskScheduler.Default);
    }

    // ================= Hinweise =================

    private void ShowNotice(Notice n)
    {
        if (!_settings.Notifications && n.Kind is NoticeKind.Done or NoticeKind.Info) return;
        if (_settings.NotifyOnlyProblems && n.Kind == NoticeKind.Done) return;
        _notifier?.Show(n);
    }

    private void OnNoticeActivated(string action, string path)
    {
        switch (action)
        {
            case Notifier.ActionFolder:
                ShowMainWindow();
                _win?.ShowPage("history");
                break;
            case Notifier.ActionUpdate:
                ShowMainWindow();
                _win?.ShowPage("settings");
                break;
            case Notifier.ActionInstall:
                _ = InstallUpdateAsync();
                break;
            default:
                ShowMainWindow();
                break;
        }
    }

    // ================= Befehlszeile und Läufe =================

    /// <summary>
    /// Auftrag von der Befehlszeile oder aus der Aufgabenplanung. startedByIt: dieser Start hat das Programm geöffnet.
    /// reply: ein zweiter Start wartet auf den Exitcode (siehe <see cref="SingleInstance.WaitForReply"/>).
    /// </summary>
    private async Task RunCommandAsync(CliCommand cmd, bool startedByIt, string? reply = null)
    {
        int code = 1;
        try
        {
            code = await RunCommandCoreAsync(cmd, startedByIt);
        }
        finally
        {
            if (reply != null) SingleInstance.Reply(reply, code);
        }
    }

    private async Task<int> RunCommandCoreAsync(CliCommand cmd, bool startedByIt)
    {
        if (_vm == null || cmd.Action is CliAction.None or CliAction.Help) return 0;
        if (cmd.Error != null)
        {
            ShowNotice(new Notice(NoticeKind.Warning, L.T("Befehl nicht verstanden", "Command not understood"), cmd.Error));
            return 2;
        }
        var results = new List<RunResult?>();
        bool failed = false;
        switch (cmd.Action)
        {
            case CliAction.List:
                ConsoleOut.Write(string.Join(Environment.NewLine, _vm.Jobs.Select(j => JobViewModel.ListLine(j.Job))));
                if (startedByIt && !_windowShown) ExitApp();
                return 0;
            case CliAction.RunAll:
                results.AddRange(await Task.WhenAll(_vm.Jobs.Where(j => j.Enabled && !j.IsBusy).Select(j => _vm.RunJobAsync(j, cmd.Trigger))));
                break;
            case CliAction.Run:
                var jobs = new List<JobViewModel>();
                foreach (var key in cmd.Jobs)
                {
                    var j = Find(key);
                    if (j == null)
                    {
                        string msg = L.T($"Keine Aufgabe „{key}“ gefunden.", $"No task “{key}” found.");
                        ConsoleOut.Write(msg);
                        // Aufgabe gelöscht, Eintrag der Aufgabenplanung verwaist: still aufräumen statt jedes Mal zu melden
                        if (cmd.Trigger is "schedule" or "logon") _vm.SyncWindowsTasks();
                        else
                        {
                            ShowNotice(new Notice(NoticeKind.Warning, L.T("Befehl nicht ausgeführt", "Command not run"), msg));
                            failed = true;
                        }
                        continue;
                    }
                    jobs.Add(j);
                }
                // Termin der Aufgabenplanung, inzwischen schon nachgeholt (z. B. von der App selbst): nicht doppelt sichern
                // (die Windows-Aufgabe startet manchmal ein paar Sekunden vor dem Termin: der zählt dann schon)
                if (cmd.Trigger == "schedule") jobs = jobs.Where(j => ScheduleMath.IsDue(j.Job.Schedule, DateTime.Now, Last(j.Job), ScheduleMath.Slack, neverRan: j.Job.LastRun <= j.Job.Created)).ToList();
                // Anmeldung: der Mindestabstand gilt wie bei den anderen Auslösern
                if (cmd.Trigger == "logon") jobs = jobs.Where(j => ScheduleMath.MinGapPassed(j.Job.Schedule, DateTime.Now, j.Job.LastRun)).ToList();
                results.AddRange(await Task.WhenAll(jobs.Select(j => _vm.RunJobAsync(j, cmd.Trigger))));
                break;
        }
        // Exitcode für Skripte: 1, wenn ein Lauf fehlschlug, abgebrochen wurde oder eine Aufgabe fehlte
        int code = failed || results.Any(r => r != null && !r.Outcome.IsOk()) ? 1 : 0;
        if (!startedByIt) return code;
        if (code != 0) _exitCode = code;
        // --exit gilt immer; von der Aufgabenplanung gestartet bleibt Gimbo nur, wenn es ohnehin mit Windows startet
        if (_startedForRun && !_windowShown && (cmd.Exit || !_settings.StartWithWindows))
        {
            // lief noch ein anderer Lauf (Echtzeit, weitergereichter Auftrag), blieb Gimbo bisher für immer unsichtbar offen
            if (_vm.AnyRunning) _exitWhenIdle = true;
            else ExitApp();
        }
        return code;
    }

    private static DateTime Last(BackupJob j) => j.LastRun > j.Created ? j.LastRun : j.Created;

    private JobViewModel? Find(string key)
    {
        if (_vm == null) return null;
        string k = key.Trim();
        return _vm.Jobs.FirstOrDefault(j => j.Id.ToString("N").StartsWith(k.Replace("-", ""), StringComparison.OrdinalIgnoreCase) && k.Length >= 8)
               ?? _vm.Jobs.FirstOrDefault(j => j.Name.Equals(k, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Ein Lauf ist fertig: nach dem letzten Lauf die gewählte Aktion „Danach“ ausführen.</summary>
    private void OnRunCompleted(RunFinished f)
    {
        if (_vm == null || _exiting || !f.QueueEmpty) return;
        var action = _vm.AfterThisRun ?? _settings.After;
        _vm.AfterThisRun = null;
        bool ok = f.Result.Outcome.IsOk();
        if (_vm.Demo || !ok) action = AfterRunAction.Nothing;
        // Echtzeit und Leerlauf schalten den PC nie aus, nur ausdrücklich gewählte oder geplante Läufe
        if (f.Trigger is "realtime" or "idle" or "drive") action = action == AfterRunAction.CloseApp ? action : AfterRunAction.Nothing;
        bool power = action is AfterRunAction.Sleep or AfterRunAction.Hibernate or AfterRunAction.Shutdown;
        if (power && PcInUse(f.Started) is { } why)
        {
            ShowNotice(new Notice(NoticeKind.Warning, action switch
            {
                AfterRunAction.Sleep => L.T("Energiesparen ausgelassen", "Sleep skipped"),
                AfterRunAction.Hibernate => L.T("Ruhezustand ausgelassen", "Hibernate skipped"),
                _ => L.T("Herunterfahren ausgelassen", "Shutdown skipped"),
            }, why));
            action = AfterRunAction.Nothing;
        }
        switch (action)
        {
            case AfterRunAction.CloseApp:
                ExitApp();
                return;
            case AfterRunAction.Sleep:
                if (!Power.Sleep()) WarnPower(L.T("Energiesparen nicht möglich", "Sleep not possible"), hibernate: false);
                break;
            case AfterRunAction.Hibernate:
                if (!Power.Hibernate()) WarnPower(L.T("Ruhezustand nicht möglich", "Hibernate not possible"), hibernate: true);
                break;
            case AfterRunAction.Shutdown:
                if (!Power.Shutdown()) WarnPower(L.T("Herunterfahren nicht möglich", "Shutdown not possible"), hibernate: false);
                break;
        }
        // von der Aufgabenplanung gestartet, Fenster nie geöffnet: nach dem letzten Lauf beenden
        if (_exitWhenIdle && !_windowShown && !_exiting) ExitApp();
    }

    /// <summary>Wird der PC gerade benutzt? Dann nicht ausschalten. Rückgabe: Grund für den Hinweis oder null.</summary>
    private static string? PcInUse(DateTime started)
    {
        var since = started == default ? TimeSpan.Zero : DateTime.Now - started;
        var need = TimeSpan.FromMinutes(Math.Clamp(since.TotalMinutes, 2, 10));
        if (UserPresence.FullscreenApp(null) != null)
            return L.T("Ein Programm läuft im Vollbild.", "A program is running full screen.");
        if (UserPresence.IdleTime() < need)
            return L.T("Der PC wurde während des Laufs benutzt.", "The PC was in use during the run.");
        return null;
    }

    private void WarnPower(string title, bool hibernate) =>
        ShowNotice(new Notice(NoticeKind.Warning, title, hibernate
            ? L.T("Windows hat den Wunsch abgelehnt, z. B. weil der Ruhezustand abgeschaltet ist (powercfg /h on).",
                  "Windows refused the request, e.g. because hibernation is disabled (powercfg /h on).")
            : L.T("Windows hat den Wunsch abgelehnt.", "Windows refused the request.")));

    // ================= Update =================

    private async Task UpdateLoopAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        while (!_exiting)
        {
            if (_settings.UpdateCheck && DateTime.Now - _settings.LastUpdateCheck > TimeSpan.FromHours(20))
                await CheckUpdateAsync(false);
            await Task.Delay(TimeSpan.FromHours(1));
        }
    }

    private Task CheckUpdateAsync(bool manual) => _installingUpdate ? Task.CompletedTask : CheckUpdateCoreAsync(manual);

    private async Task CheckUpdateCoreAsync(bool manual)
    {
        if (_vm == null) return;
        if (manual) _vm.UpdateStatus = L.T("Suche nach Updates …", "Checking for updates …");
        try
        {
            using var http = AppUpdate.CreateClient();
            int stage = AppUpdate.ParseStage(MainViewModel.AppVersion);
            var found = await AppUpdate.CheckGitHubAsync(http, includePrerelease: stage < AppUpdate.Final);
            _settings.LastUpdateCheck = DateTime.Now;
            _settings.Save();
            var current = AppUpdate.Norm(typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0));
            _release = AppUpdate.NewerThan(current, stage, found);
            if (InstalledByWinget && _release != null)
            {
                Version? inWinget = null;
                bool wingetOk = false;
                try { inWinget = await WingetPackage.CheckAsync(http); wingetOk = true; } catch { }
                if (wingetOk && (inWinget == null || inWinget <= current))
                {
                    _vm.UpdateAvailable = false;
                    _vm.UpdateStatus = L.T($"Version {_release.VersionText} ist erschienen und kommt in den nächsten Tagen über winget (Microsoft prüft neue Versionen vor der Freigabe).",
                                           $"Version {_release.VersionText} has been released and arrives via winget in the next days (Microsoft reviews new versions first).");
                    _release = null;
                    return;
                }
                if (inWinget != null) _release = new AppRelease(inWinget, "winget");
            }
            if (_release == null)
            {
                _vm.UpdateAvailable = false;
                _vm.UpdateStatus = InstalledByWinget
                    ? L.T("Du hast die neueste Version (installiert über winget).", "You have the latest version (installed via winget).")
                    : L.T("Du hast die neueste Version.", "You have the latest version.");
                return;
            }
            _vm.UpdateAvailable = true;
            _vm.UpdateStatus = InstalledByWinget
                ? L.T($"Neue Version {_release.VersionText} verfügbar (winget).", $"New version {_release.VersionText} available (winget).")
                : L.T($"Neue Version {_release.VersionText} verfügbar.", $"New version {_release.VersionText} available.");
            bool canWrite = InstalledByWinget || AppUpdate.CanWrite(ExePath);
            // Auto-Update nur, wenn gerade nichts gesichert oder wiederhergestellt wird und kein Dialog offen ist (sonst bliebe ein
            // halber Lauf zurück bzw. gingen Eingaben im Aufgaben-Editor verloren); sonst nur anbieten, die nächste Prüfung versucht es wieder
            if (_settings.AutoUpdate && canWrite && !InstalledByWinget && !manual && !BusyForAutoUpdate(_vm))
            {
                await InstallUpdateAsync(auto: true);
                return;
            }
            if (!manual && _settings.SkippedVersion == _release.VersionText) return;
            ShowNotice(new Notice(NoticeKind.Update, L.T("Neue Version verfügbar", "New version available"),
                L.T($"Gimbo Backup {_release.VersionText} ist da.", $"Gimbo Backup {_release.VersionText} is available."))
            {
                CanInstallUpdate = canWrite,
                ReplaceKey = Notice.ReplaceUpdate,
            });
        }
        catch (Exception ex)
        {
            if (manual) _vm.UpdateStatus = L.T("Update-Suche fehlgeschlagen: ", "Update check failed: ") + AppUpdate.Describe(ex);
        }
    }

    private bool _installingUpdate;

    private Task InstallUpdateAsync() => InstallUpdateAsync(auto: false);

    private async Task InstallUpdateAsync(bool auto)
    {
        if (_vm == null || _installingUpdate || _exiting) return;
        _installingUpdate = true;
        try
        {
            await InstallUpdateCoreAsync(_vm, auto);
        }
        finally
        {
            _installingUpdate = false;
        }
    }

    private async Task InstallUpdateCoreAsync(MainViewModel vm, bool auto)
    {
        if (_release == null) await CheckUpdateCoreAsync(true);
        var release = _release;
        if (release == null) return;
        if (!ConfirmStopForUpdate(release)) return;
        if (InstalledByWinget)
        {
            UpdateWithWinget(release);
            return;
        }
        var exe = ExePath;
        try
        {
            vm.UpdateAvailable = false;
            vm.UpdateStatus = L.T($"Lade Version {release.VersionText} …", $"Downloading version {release.VersionText} …");
            using var http = AppUpdate.CreateClient();
            var progress = new Progress<double>(p => vm.UpdateStatus = L.T($"Lade Version {release.VersionText} … {p:P0}", $"Downloading version {release.VersionText} … {p:P0}"));
            var newExe = await AppUpdate.PrepareAsync(http, release, exe, progress);
            // Während des Downloads kann ein Lauf gestartet sein: Auto-Update tauscht dann nicht, sondern bietet nur wieder an
            if (_exiting || (auto && BusyForAutoUpdate(vm) && !_stopConfirmed) || !ConfirmStopForUpdate(release))
            {
                try { File.Delete(newExe); } catch { }
                OfferUpdateAgain(vm, release);
                return;
            }
            AppUpdate.Swap(exe, newExe);
            if (!await RestartAsync([_windowShown ? "" : "--tray"]))
            {
                AppUpdate.Unswap(exe);
                OfferUpdateAgain(vm, release);
            }
        }
        catch (Exception ex)
        {
            _stopConfirmed = false;
            vm.UpdateAvailable = true;
            vm.UpdateStatus = L.T("Update fehlgeschlagen: ", "Update failed: ") + AppUpdate.Describe(ex);
            ShowNotice(new Notice(NoticeKind.Error, L.T("Update fehlgeschlagen", "Update failed"), AppUpdate.Describe(ex)));
        }
    }

    /// <summary>Laufende Sicherungen: erst fragen, ob sie für das Update abgebrochen werden dürfen.</summary>
    private bool ConfirmStopForUpdate(AppRelease release)
    {
        if (_vm is { ExclusiveWork: true })
        {
            Dialog.Info(_vm.ExclusiveWorkText);
            return false;
        }
        if (_vm == null || !_vm.AnyRunning || _stopConfirmed) return true;
        if (!Dialog.Ask(L.T($"Es laufen noch Sicherungen. Abbrechen und auf Version {release.VersionText} aktualisieren?\n\nBisherige Sicherungsstände bleiben unberührt.",
                            $"Backups are still running. Cancel them and update to version {release.VersionText}?\n\nExisting backups stay untouched."), DialogKind.Question))
            return false;
        _stopConfirmed = true;
        return true;
    }

    /// <summary>Für das automatische Update zu beschäftigt: Läufe, Wiederherstellen/Rettung oder ein offener Dialog.</summary>
    private static bool BusyForAutoUpdate(MainViewModel vm) =>
        vm.AnyRunning || vm.ExclusiveWork || System.Windows.Interop.ComponentDispatcher.IsThreadModal;

    private void OfferUpdateAgain(MainViewModel vm, AppRelease release)
    {
        _stopConfirmed = false;
        vm.UpdateAvailable = true;
        vm.UpdateStatus = L.T($"Neue Version {release.VersionText} verfügbar.", $"New version {release.VersionText} available.");
    }

    /// <summary>winget tauscht die EXE nur, wenn Gimbo beendet ist: Ein Hilfsskript wartet darauf, ruft „winget upgrade“ auf und startet neu.</summary>
    private void UpdateWithWinget(AppRelease offer)
    {
        if (!Dialog.OkCancel(L.T($"Gimbo Backup wird jetzt beendet und mit winget auf Version {offer.VersionText} aktualisiert. Ein Konsolenfenster zeigt den Fortschritt, danach startet Gimbo neu.",
                                 $"Gimbo Backup now closes and is updated to version {offer.VersionText} with winget. A console window shows the progress, then Gimbo restarts.")))
        {
            _stopConfirmed = false;
            return;
        }
        try
        {
            string script = Path.Combine(Path.GetTempPath(), $"gimbo-backup-winget-{Guid.NewGuid().ToString("N")[..6]}.cmd");
            File.WriteAllText(script, WingetPackage.UpgradeScript(), new System.Text.UTF8Encoding(false));
            var psi = new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { UseShellExecute = false };
            psi.Environment["GIMBO_EXE"] = ExePath;
            psi.Environment["GIMBO_PID"] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            Process.Start(psi);
            _stopConfirmed = true;
            ExitApp();
        }
        catch (Exception ex)
        {
            _stopConfirmed = false;
            _vm!.UpdateStatus = L.T("Update fehlgeschlagen: ", "Update failed: ") + AppUpdate.Describe(ex);
        }
    }

    // ================= Screenshots =================

    private void StartScreenshots()
    {
        var win = _win!;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = -32000;
        win.Top = -32000;
        win.Width = 1440;
        win.Height = 900;
        win.WindowState = WindowState.Normal;
        win.ShowActivated = false;
        win.ShowInTaskbar = false;
        win.Show();
        _ = Screenshots.RunAsync(this, win, _vm!, _settings, ScreenshotFolder!, ApplyTheme);
    }

    public static void Save(Window win, string file)
    {
        var root = (FrameworkElement)win.Content;
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(win);
        int w = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var back = Current.TryFindResource("ApplicationBackgroundBrush") as Brush ?? Brushes.Black;
            dc.DrawRectangle(back, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        rtb.Render(dv);
        rtb.Render(root);
        Write(rtb, file);
    }

    public static void SaveElement(FrameworkElement e, string file)
    {
        var host = new System.Windows.Controls.Border
        {
            Padding = new Thickness(24),
            Background = Current.TryFindResource("ApplicationBackgroundBrush") as Brush ?? Brushes.Black,
            Child = e,
        };
        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * 2), (int)Math.Ceiling(host.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        rtb.Render(host);
        Write(rtb, file);
    }

    private static void Write(BitmapSource bmp, string file)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
    }
}

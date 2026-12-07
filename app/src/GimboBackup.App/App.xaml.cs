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
using GimboBackup.Core.Engine;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;
using Wpf.Ui.Appearance;

namespace GimboBackup.App;

/// <summary>
/// Start: <c>--demo</c> simulierte Laufwerke (nichts wird angefasst), <c>--auto</c> Automatik (Zeitplan), <c>--tray</c> nur im
/// Infobereich starten, <c>--screenshots &lt;Ordner&gt; --lang de|en</c> fotografiert die Oberfläche unsichtbar mit Demodaten.
/// </summary>
public partial class App
{
    public static string Title => "Gimbo Backup";

    public static string? ScreenshotFolder { get; private set; }

    /// <summary>Echter Pfad der laufenden EXE (auch beim Start über die winget-Verknüpfung „gimbo-defragger“).</summary>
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
    private SingleInstance? _single;
    private bool _startedAuto;
    /// <summary>Vom Zeitplan gestartet, die Laufwerke werden noch eingelesen (kein Auto-Update dazwischen).</summary>
    private bool _autoPending;
    private bool _windowShown;
    private bool _exiting;
    private AppRelease? _release;
    private bool _mapStyles;
    /// <summary>Screenshots: Laufwerke wie nach dem Start ohne Analyse fotografieren (nur zwei Bilder).</summary>
    private bool _noAnalysis;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        bool demo = Has(args, "--demo");
        bool auto = Has(args, "--auto");
        bool tray = Has(args, "--tray");
        bool restart = Has(args, "--restart");
        _mapStyles = Has(args, "--map-styles");
        _noAnalysis = Has(args, "--ohne-analyse");
        string? lang = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--screenshots", StringComparison.OrdinalIgnoreCase)) ScreenshotFolder = args[i + 1];
            if (args[i].Equals("--lang", StringComparison.OrdinalIgnoreCase)) lang = args[i + 1];
        }
        if (ScreenshotFolder != null)
        {
            demo = !Has(args, "--real"); // --real: echte Laufwerke nur analysieren (braucht Administratorrechte)
            AppSettings.OverridePath = Path.Combine(Path.GetTempPath(), $"gimbo-defragger-shots-{Environment.ProcessId}.json");
            RunHistory.OverridePath = Path.Combine(Path.GetTempPath(), $"gimbo-defragger-shots-{Environment.ProcessId}-history.json");
        }

        // Sprache vor dem Lesen der Befehlszeile festlegen, sonst kämen Fehler und Meldungen der Befehlszeile in der Sprache von Windows
        LoadSettings(lang);

        bool resume = Has(args, "--resume");
        var cmd = ScreenshotFolder == null ? CommandLine.Parse(args) : new CliCommand();
        bool helpOnly = cmd.Action == CliAction.Help || cmd.Error != null;

        if (ScreenshotFolder == null && !helpOnly)
        {
            _single = new SingleInstance(restart ? TimeSpan.FromSeconds(15) : TimeSpan.Zero);
            if (!_single.IsFirst)
            {
                if (cmd.Action != CliAction.None)
                {
                    // Auftrag an das offene Gimbo übergeben (Befehlszeile, Explorer); bei --files mit absoluten Pfaden,
                    // sonst löste das laufende Gimbo relative Angaben gegen seinen eigenen Ordner auf
                    bool sent = _single.SendCommand(CommandLine.ForwardArgs(cmd, args));
                    ConsoleOut.Write(sent ? L.T("Auftrag an das laufende Gimbo Backup übergeben.", "Task handed to the running Gimbo Backup.")
                                          : L.T("Auftrag konnte nicht übergeben werden.", "The task could not be handed over."));
                    Shutdown(sent ? 0 : 1);
                    return;
                }
                if (!resume) _single.SignalFirst(auto);
                Shutdown();
                return;
            }
            SingleInstance.DropStaleCommands();
            // Neustart: das alte Programm kann beim Beenden noch gespeichert haben (z. B. was fortzusetzen ist), also frisch lesen
            LoadSettings(lang);
        }

        // Bindungen in WPF nutzen sonst en-US: „2,5“ würde als Eingabe abgelehnt
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag)));

        DispatcherUnhandledException += (_, ex) =>
        {
            if (ScreenshotFolder != null)
            {
                Directory.CreateDirectory(ScreenshotFolder);
                File.AppendAllText(Path.Combine(ScreenshotFolder, "FEHLER.txt"), ex.Exception + Environment.NewLine + Environment.NewLine);
                ex.Handled = true;
                Shutdown(1);
                return;
            }
            ex.Handled = true;
            Dialog.Info(ex.Exception.Message, DialogKind.Warning);
        };

        ThemeBrushes.Ensure();
        Controls.Palette.ColorBlind = _settings.ColorBlindMap;
        ApplyTheme();

        if (helpOnly)
        {
            string text = cmd.Error != null ? cmd.Error + Environment.NewLine + Environment.NewLine + CommandLine.Help : CommandLine.Help;
            if (ConsoleOut.Available) ConsoleOut.Write(text);
            else Dialog.Info(text, cmd.Error != null ? DialogKind.Warning : DialogKind.Info);
            Shutdown(cmd.Error != null ? 2 : 0);
            return;
        }

        MainViewModel.ApplyProcessPriority(_settings);

        _vm = new MainViewModel(_settings, demo) { ExePath = ExePath };
        // Verlauf nach der eingestellten Zahl Tage von selbst löschen
        RunHistory.KeepDays = FragHistory.KeepDays = () => _settings.HistoryKeepDays;
        _ = Task.Run(() => { RunHistory.Prune(); FragHistory.Prune(); });
        // Screenshots: die Analyse beim Start ist angelaufen; die Einstellungsseite soll den echten Standard (aus) zeigen
        if (ScreenshotFolder != null) _settings.AnalyzeOnStart = false;
        _win = new MainWindow(_vm)
        {
            CanHideToTray = () => _tray?.Available == true,
            ExitRequested = ExitApp,
        };
        MainWindow = _win;
        // „Wie Windows“: den Systemwechsel erst jetzt mit Fenster beobachten (ApplyTheme lief oben noch ohne Fenster)
        if (_settings.Theme == ThemeChoice.System) SystemThemeWatcher.Watch(_win);
        // Legende nach jedem Designwechsel neu einhängen, auch wenn Windows selbst hell/dunkel umstellt
        ThemeBrushes.Changed += () => _vm?.ThemeChanged();
        _vm.ApplyTheme = ApplyTheme;
        _vm.ApplyStartOptions = ApplyStartOptions;
        _vm.CheckUpdate = CheckUpdateAsync;
        _vm.InstallUpdate = InstallUpdateAsync;
        _vm.RestartApp = () => Restart([]);
        _vm.Notify += ShowNotice;
        _vm.BatchFinished += OnBatchFinished;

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
        // eingesteckte oder entfernte Laufwerke gleich zeigen, auch während eines Laufs
        if (!_vm.Demo) _drives = new DriveWatcher(() => { if (!_exiting) _vm.SyncDrives(); });
        _single?.OnRequests(() => Dispatcher.BeginInvoke(ShowMainWindow), () => Dispatcher.BeginInvoke(() => _ = _vm.RunAutomaticAsync("schedule")),
            a => Dispatcher.BeginInvoke(() => _ = RunCommandAsync(CommandLine.Parse(a), startedByIt: false)));
        _win.FilesDropped = paths => _ = _vm.DefragFilesAsync(paths);

        _startedAuto = auto;
        _startedResume = resume;
        bool cli = cmd.Action != CliAction.None;
        bool hidden = (auto || tray || resume || (cli && cmd.Exit)) && _tray.Available;
        if (!hidden) ShowMainWindow();
        if (auto) _ = AutoAfterAnalysisAsync();
        if (cli) _ = RunCommandAsync(cmd, startedByIt: true);
        _ = ResumeAfterStartAsync(resume);

        if (!InstalledByWinget) AppUpdate.CleanupOld(ExePath);
        if (!demo) ApplyStartOptions();
        // eingetragene Zeitplan-Aufgabe mit den Einstellungen abgleichen (veraltete Häufigkeit, Uhrzeit oder Programmpfad)
        if (!demo) _ = _vm.VerifyScheduleAsync();
        if (!demo && _settings.ExplorerMenu)
        {
            // Pfad auffrischen, falls die EXE verschoben wurde (im Hintergrund, der Start soll nicht warten).
            // Klappt das nicht, den Schalter an den echten Zustand angleichen, statt ein Menü zu versprechen, das fehlt.
            var exe = ExePath;
            _ = Task.Run(() =>
            {
                try { return ExplorerMenu.Set(true, exe) == null && ExplorerMenu.IsInstalled(); }
                catch { return false; }
            }).ContinueWith(t =>
            {
                if (t.Result) return;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_exiting || !_settings.ExplorerMenu) return;
                    _settings.ExplorerMenu = false;
                    _settings.Save();
                }, DispatcherPriority.Background);
            }, TaskScheduler.Default);
        }
        AfterWingetStart(args);
        _ = UpdateLoopAsync();
    }

    /// <summary>winget: einmal einen Startmenü-Eintrag anlegen (portable Pakete haben keinen) und nach einem Update über winget
    /// das Ergebnis melden.</summary>
    private void AfterWingetStart(string[] args)
    {
        if (InstalledByWinget && !_settings.WingetShortcutCreated && ExePath.Length > 0)
        {
            StartMenuShortcut.Create(Title, ExePath, L.T("Defragmentiert und ordnet Festplatten", "Defragments and organizes drives"));
            _settings.WingetShortcutCreated = true;
            _settings.Save();
        }
        int wi = Array.FindIndex(args, a => a.Equals("--nach-winget-update", StringComparison.OrdinalIgnoreCase));
        if (wi >= 0 && wi + 1 < args.Length && int.TryParse(args[wi + 1], out int code) && _vm != null)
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
        _settings = ScreenshotFolder != null
            ? new AppSettings { CheckHealthFirst = false, Notifications = false, AnalyzeOnStart = !_noAnalysis }
            : AppSettings.Load();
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
                   + (_settings.BrokenCopy is { } copy
                       ? L.T(" Die alte Datei liegt als Kopie daneben: ", " The old file was kept as a copy: ") + copy
                       : "");
        if (text != null) ShowNotice(new Notice(NoticeKind.Warning, L.T("Einstellungen", "Settings"), text));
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

    /// <summary>Symbol im Infobereich ist weg (Explorer abgestürzt und kommt nicht wieder): Nach einer Schonfrist das versteckte
    /// Fenster minimiert in die Taskleiste holen, sonst wäre das Programm samt Lauf nicht mehr erreichbar.</summary>
    private void OnTrayAvailableChanged(bool available)
    {
        if (available || _exiting || _win is not { IsVisible: false }) return;
        if (_trayLost == null)
        {
            _trayLost = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _trayLost.Tick += (_, _) =>
            {
                _trayLost!.Stop();
                // bewusst ohne _windowShown: automatische Läufe enden danach weiter leise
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

    public async void ExitApp()
    {
        if (_exiting) return;
        // auch eine Analyse oder Vorbereitung zählt: sonst könnten während des Beendens noch Läufe starten
        if (_vm != null && _vm.AnyRunning && ScreenshotFolder == null && !_stopConfirmed)
        {
            if (!Dialog.Ask(L.T("Es laufen noch Optimierungen. Sicher anhalten und beenden?\n\nJede Datei bleibt gültig, der Rest wird beim nächsten Mal erledigt.",
                                "Optimizations are still running. Stop safely and exit?\n\nEvery file stays valid; the rest will be done next time."), DialogKind.Question))
                return;
        }
        _exiting = true;
        if (_vm != null) _vm.ShuttingDown = true; // angehaltene Läufe bleiben zum Fortsetzen stehen
        _trayLost?.Stop();
        // Fenster gleich ausblenden: das Warten auf das Anhalten (bis zu 10 s) soll nicht wie ein Hänger wirken
        _win?.SavePlacement();
        _win?.Hide();
        await StopRunsAsync();
        _settings.Save();
        await WaitForWindowsTasksAsync();
        _tray?.Dispose();
        _notifier?.Dispose();
        _drives?.Dispose();
        if (_win != null) _win.ReallyClose = true;
        _win?.Close();
        _single?.Dispose();
        Shutdown();
    }

    /// <summary>Alle Läufe anhalten und höchstens einige Sekunden warten, bis sie sauber beendet und im Verlauf stehen.</summary>
    private async Task StopRunsAsync()
    {
        if (_vm == null) return;
        _vm.StopAll();
        for (int i = 0; i < 100 && _vm.Drives.Any(d => d.IsWorking); i++)
            await Task.Delay(100);
    }

    /// <summary>Vor dem Beenden kurz auf die Aufgabenplanung warten (Aufgabe „Fortsetzen“, Autostart): Ein mittendrin
    /// abgebrochenes schtasks ließe die Aufgabe sonst halb angelegt oder stehen. Höchstens 20 s.</summary>
    private async Task WaitForWindowsTasksAsync()
    {
        var pending = _vm == null ? _autostartChain : Task.WhenAll(_vm.ResumeTaskPending, _autostartChain);
        try { await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(20))); }
        catch { }
    }

    private async void Restart(string[] extra) => await RestartAsync(extra);

    /// <summary>Neu starten. false: kein Neustart (abgelehnt, schon beim Beenden oder gescheitert), dieses Programm läuft weiter.</summary>
    private async Task<bool> RestartAsync(string[] extra)
    {
        bool wasVisible = false;
        try
        {
            var exe = ExePath;
            if (exe.Length == 0 || _exiting) return false;
            if (_vm != null && _vm.AnyRunning && !_stopConfirmed
                && !Dialog.Ask(L.T("Es laufen noch Optimierungen. Sicher anhalten und neu starten?\n\nJede Datei bleibt gültig, der Rest wird beim nächsten Mal erledigt.",
                                   "Optimizations are still running. Stop safely and restart?\n\nEvery file stays valid; the rest will be done next time."), DialogKind.Question))
                return false;
            _exiting = true;
            if (_vm != null) _vm.ShuttingDown = true; // angehaltene Läufe bleiben zum Fortsetzen stehen
            _trayLost?.Stop();
            // Lage und Größe sichern, bevor der neue Prozess die Einstellungen liest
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
            if (_vm != null)
            {
                _vm.ShuttingDown = false;
                _vm.RequeueInterrupted(); // angehaltene Läufe gehen in dieser Sitzung weiter
            }
            if (wasVisible) _win?.Show();
            Dialog.Info(ex.Message, DialogKind.Warning);
            return false;
        }
        // Der neue Prozess läuft: dieses Programm in jedem Fall beenden
        try
        {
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

    /// <summary>Abmelden oder Herunterfahren: Läufe anhalten und Einstellungen sichern, ohne Rückfrage.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _exiting = true;
        if (_vm != null) _vm.ShuttingDown = true; // angehaltene Läufe bleiben zum Fortsetzen stehen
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
        ThemeBrushes.Refresh(); // meldet Changed, darüber wird auch die Legende neu eingehängt
    }

    // ================= Start mit Windows, Infobereich =================

    /// <summary>Aufrufe der Aufgabenplanung der Reihe nach im Hintergrund (schtasks kann Sekunden dauern und soll die Oberfläche nicht
    /// anhalten; feste Reihenfolge, damit schnelles Umschalten Anlegen und Löschen nicht vertauscht).</summary>
    private Task _autostartChain = Task.CompletedTask;

    private void ApplyStartOptions()
    {
        if (_tray != null) _tray.Visible = _settings.TrayIcon;
        if (_vm?.Demo == true) return;
        if (_settings.LoadFailed) return; // Einstellungen unlesbar: Autostart nicht versehentlich entfernen
        // Werte hier auf der Oberfläche lesen, schtasks läuft danach im Hintergrund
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

    // ================= Automatik =================

    /// <summary>Auftrag von der Befehlszeile oder aus dem Explorer. startedByIt: dieser Start hat das Programm geöffnet (dann gilt --exit).</summary>
    private async Task RunCommandAsync(CliCommand cmd, bool startedByIt)
    {
        if (_vm == null || cmd.Action is CliAction.None or CliAction.Help) return;
        if (cmd.Error != null)
        {
            ShowNotice(new Notice(NoticeKind.Warning, L.T("Befehl nicht verstanden", "Command not understood"), cmd.Error));
            return;
        }
        // erst die automatische Analyse beim Start abwarten, sonst wäre das Laufwerk „beschäftigt“
        for (int i = 0; i < 600 && _vm.Drives.Any(d => d.State == DriveState.Analyzing); i++) await Task.Delay(250);
        if (!cmd.Exit || !startedByIt) ShowMainWindow();
        if (cmd.Job != Core.Engine.JobKind.Files) ConsoleOut.Write(L.T("Gimbo Backup arbeitet …", "Gimbo Backup is working …"));
        string result = await _vm.ExecuteAsync(cmd);
        ConsoleOut.Write(result);
        if (startedByIt && cmd.Exit && !_vm.AnyRunning) ExitApp();
    }

    /// <summary>Beim Start: unterbrochene Läufe fortsetzen. Mit --resume (Aufgabe „Fortsetzen“) danach leise beenden.</summary>
    private async Task ResumeAfterStartAsync(bool resumeStart)
    {
        if (_vm == null) return;
        if (_vm.Demo) return;
        // Windows erst zur Ruhe kommen lassen; beim normalen Start nicht sofort loslegen
        await Task.Delay(TimeSpan.FromSeconds(resumeStart ? 5 : 20));
        // die Analyse beim Start abwarten: ein Laufwerk, das noch eingelesen wird, gilt als beschäftigt, und mit --resume
        // würde sich das Programm sonst beenden, bevor der Lauf weitergehen konnte
        for (int i = 0; i < 600 && !_exiting && _vm.Drives.Any(d => d.State == DriveState.Analyzing); i++) await Task.Delay(500);
        if (_exiting) return;
        await _vm.ResumePendingAsync();
        // nur für das Fortsetzen gestartet und nie geöffnet: nach getaner Arbeit leise beenden
        if (resumeStart && !_windowShown && !_settings.StartWithWindows && !_vm.AnyRunning && !_exiting) ExitApp();
    }

    private bool _startedResume;

    /// <summary>Das Anhalten laufender Optimierungen ist schon bestätigt (Update): Beenden/Neustart fragen nicht noch einmal.</summary>
    private bool _stopConfirmed;

    private async Task AutoAfterAnalysisAsync()
    {
        if (_vm == null) return;
        // laufende Analyse (beim Start eingestellt) abwarten; die Pflege liest fehlende Laufwerke selbst ein
        _autoPending = true;
        try
        {
            for (int i = 0; i < 600 && _vm.Drives.Any(d => d.State == DriveState.Analyzing); i++)
                await Task.Delay(500);
        }
        finally
        {
            _autoPending = false;
        }
        await _vm.RunAutomaticAsync("schedule");
    }

    private void OnBatchFinished(BatchOutcome outcome)
    {
        if (_vm == null || _exiting) return;
        bool automatic = outcome.Automatic;
        // für diesen Durchgang gewählt (Leiste, Infobereich), sonst die gespeicherte Einstellung (die Leiste zeigt sie ohne
        // eigene Wahl an, also muss sie auch gelten); die Leerlauf-Automatik nie
        var action = outcome.AfterThisRun ?? (outcome.IdleOnly ? AfterRunAction.Nothing : _settings.After);
        // nur wenn dieser Durchgang wirklich etwas erledigt hat (nicht nach Stopp oder „nichts zu tun“)
        if (_vm.Demo || outcome.Completed == 0 || outcome.Stopped) action = AfterRunAction.Nothing;
        bool power = action is AfterRunAction.Sleep or AfterRunAction.Hibernate or AfterRunAction.Shutdown;
        // Leerlauf-Automatik, Prüfen und TRIM schalten den PC nur aus, wenn es für diesen Durchgang ausdrücklich gewählt ist
        if (power && (outcome.IdleOnly || outcome.LightOnly) && outcome.AfterThisRun == null) action = AfterRunAction.Nothing;
        else if (power && PcInUse(outcome.Started) is { } why)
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
        // Vom Zeitplan gestartet und nie geöffnet: nach getaner Arbeit leise beenden (außer Symbol im Infobereich soll bleiben)
        if (automatic && _startedAuto && !_windowShown && !_settings.StartWithWindows) ExitApp();
    }

    /// <summary>Wird der PC gerade benutzt? Dann nicht ausschalten. Verlangt keine Eingabe seit Beginn des Durchgangs, höchstens aber
    /// in den letzten 10 Minuten (wer „Danach“ kurz nach dem Start wählt, soll nicht ausgebremst werden), mindestens 2 Minuten.
    /// Rückgabe: Grund für den Hinweis oder null.</summary>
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

    /// <summary>Windows hat Energiesparen, Ruhezustand oder Herunterfahren nach dem Lauf abgelehnt: sagen, warum der PC noch an ist.
    /// Der Hinweis auf powercfg passt nur zum Ruhezustand.</summary>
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

    /// <summary>Während ein Update installiert wird, ändert eine Suche nichts (sonst erschiene der Knopf wieder oder _release fiele weg).</summary>
    private Task CheckUpdateAsync(bool manual) => _installingUpdate ? Task.CompletedTask : CheckUpdateCoreAsync(manual);

    private async Task CheckUpdateCoreAsync(bool manual)
    {
        if (_vm == null) return;
        if (manual) _vm.UpdateStatus = L.T("Suche nach Updates …", "Checking for updates …");
        try
        {
            using var http = AppUpdate.CreateClient();
            // Vorabversionen (Alpha/Beta) nur anbieten, solange selbst eine Vorabversion läuft
            int stage = AppUpdate.ParseStage(MainViewModel.AppVersion);
            var found = await AppUpdate.CheckGitHubAsync(http, includePrerelease: stage < AppUpdate.Final);
            _settings.LastUpdateCheck = DateTime.Now;
            _settings.Save();
            var current = AppUpdate.Norm(typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0));
            _release = AppUpdate.NewerThan(current, stage, found);
            if (InstalledByWinget && _release != null)
            {
                // winget-Installation: angeboten wird nur, was winget schon kennt. Ein neueres Release, das Microsoft noch prüft, wird nur genannt.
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
            if (_settings.AutoUpdate && canWrite && !InstalledByWinget && !manual && !_vm.AnyRunning && !_vm.AutomaticRun
                && !_autoPending && !_vm.Drives.Any(d => d.IsWorking))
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

    /// <summary>Ein Update wird gerade installiert (Toast, Einstellungen und Auto-Update dürfen es nicht doppelt starten).</summary>
    private bool _installingUpdate;

    private Task InstallUpdateAsync() => InstallUpdateAsync(auto: false);

    /// <summary>auto: Auto-Update ohne Nutzer, fragt nicht nach (startet inzwischen ein Lauf, wird das Update nur wieder angeboten).</summary>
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
        // fest halten: eine parallele Suche darf _release nicht mitten im Download ändern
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
            vm.UpdateAvailable = false; // Knopf in den Einstellungen ausblenden, solange geladen wird
            vm.UpdateStatus = L.T($"Lade Version {release.VersionText} …", $"Downloading version {release.VersionText} …");
            using var http = AppUpdate.CreateClient();
            var progress = new Progress<double>(p => vm.UpdateStatus = L.T($"Lade Version {release.VersionText} … {p:P0}", $"Downloading version {release.VersionText} … {p:P0}"));
            var newExe = await AppUpdate.PrepareAsync(http, release, exe, progress);
            // Während des Downloads kann ein Lauf gestartet sein: vor dem Tausch noch einmal fragen
            // (wird das Programm schon beendet, nicht mehr tauschen). Auto-Update fragt nie: Läuft inzwischen etwas oder wartet ein
            // Zeitplan-Lauf noch auf die Analyse, wird das Update nur wieder angeboten, sonst ginge der Lauf mit dem Neustart verloren.
            if (_exiting || (auto && (vm.AnyRunning || vm.AutomaticRun || _autoPending) && !_stopConfirmed) || !ConfirmStopForUpdate(release))
            {
                try { File.Delete(newExe); } catch { }
                OfferUpdateAgain(vm, release);
                return;
            }
            AppUpdate.Swap(exe, newExe);
            if (!await RestartAsync([_windowShown ? "" : "--tray"]))
            {
                // Kein Neustart (abgelehnt oder gescheitert): die laufende Version zurücklegen, sonst hinge jedes weitere Update an der .old
                AppUpdate.Unswap(exe);
                OfferUpdateAgain(vm, release);
            }
        }
        catch (Exception ex)
        {
            _stopConfirmed = false;
            vm.UpdateAvailable = true; // erneuter Versuch bleibt möglich
            vm.UpdateStatus = L.T("Update fehlgeschlagen: ", "Update failed: ") + AppUpdate.Describe(ex);
            ShowNotice(new Notice(NoticeKind.Error, L.T("Update fehlgeschlagen", "Update failed"), AppUpdate.Describe(ex)));
        }
    }

    /// <summary>Laufende oder angehaltene Läufe: sicher anhalten, aktualisieren und nach dem Neustart von selbst fortsetzen.
    /// false: nicht aktualisieren (Fortsetzen nach Neustart ist aus oder der Nutzer will nicht).</summary>
    private bool ConfirmStopForUpdate(AppRelease release)
    {
        if (_vm == null || !_vm.AnyRunning || _stopConfirmed) return true;
        if (!_settings.ResumeAfterRestart)
        {
            Dialog.Info(L.T("Bitte erst warten, bis die laufenden Optimierungen fertig sind.\n\nOder in den Einstellungen „Nach einem Neustart weitermachen“ einschalten, dann geht es nach dem Update von selbst weiter.",
                            "Please wait until the running optimizations are finished.\n\nOr turn on “Continue after a restart” in the settings, then they carry on by themselves after the update."));
            return false;
        }
        if (!Dialog.Ask(L.T($"Die laufenden Optimierungen werden sicher angehalten, Gimbo wird auf Version {release.VersionText} aktualisiert, und danach geht es von selbst weiter.\n\nSchon Erledigtes bleibt erledigt. Jetzt aktualisieren?",
                            $"The running optimizations are stopped safely, Gimbo is updated to version {release.VersionText}, and afterwards they carry on by themselves.\n\nWhat is done stays done. Update now?"), DialogKind.Question))
            return false;
        _stopConfirmed = true;
        return true;
    }

    /// <summary>Update nicht eingespielt: wieder anbieten wie nach der Suche.</summary>
    private void OfferUpdateAgain(MainViewModel vm, AppRelease release)
    {
        _stopConfirmed = false;
        vm.UpdateAvailable = true;
        vm.UpdateStatus = L.T($"Neue Version {release.VersionText} verfügbar.", $"New version {release.VersionText} available.");
    }

    /// <summary>winget tauscht die EXE nur, wenn Gimbo beendet ist: Ein Hilfsskript wartet darauf, ruft „winget upgrade“ auf
    /// und startet Gimbo mit dem Ergebnis neu.</summary>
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
            string script = Path.Combine(Path.GetTempPath(), $"gimbo-defragger-winget-{Guid.NewGuid().ToString("N")[..6]}.cmd");
            File.WriteAllText(script, WingetPackage.UpgradeScript(), new System.Text.UTF8Encoding(false));
            var psi = new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { UseShellExecute = false };
            psi.Environment["GIMBO_EXE"] = ExePath;
            psi.Environment["GIMBO_PID"] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            Process.Start(psi);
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
        _ = ShootAsync(win, _vm!, ScreenshotFolder!);
    }

    private async Task ShootAsync(MainWindow win, MainViewModel vm, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            async Task Settle(int ms = 600)
            {
                await Task.Delay(ms);
                for (int i = 0; i < 300 && vm.Drives.Any(d => d.State == DriveState.Analyzing); i++) await Task.Delay(100);
                await Task.Delay(500);
            }

            if (_mapStyles)
            {
                // Vorschau aller Kästchen-Stile, dunkel und hell
                vm.Selected = vm.Drives.First(d => d.Letter == "D:");
                await Settle(1500);
                foreach (var theme in new[] { ThemeChoice.Dark, ThemeChoice.Light })
                {
                    _settings.Theme = theme;
                    ApplyTheme();
                    foreach (var st in Enum.GetValues<MapStyle>())
                    {
                        vm.MapStyleValue = st;
                        await Task.Delay(700);
                        Save(win, Path.Combine(folder, $"stil-{(theme == ThemeChoice.Dark ? "dunkel" : "hell")}-{(int)st}-{st}.png"));
                    }
                }
                return;
            }

            if (_noAnalysis)
            {
                // Zustand direkt nach dem Start: nichts eingelesen, letzter bekannter Stand aus früheren Läufen
                vm.Settings.Known["D:"] = new KnownDrive(0.241, DateTime.Now.AddDays(-3), vm.Drives.First(d => d.Letter == "D:").Info.TotalBytes);
                vm.Settings.Known["E:"] = new KnownDrive(0.136, DateTime.Now.AddDays(-9), vm.Drives.First(d => d.Letter == "E:").Info.TotalBytes);
                vm.ApplyKnown();
                vm.Selected = vm.Drives.First(d => d.Letter == "D:");
                await Task.Delay(1500);
                Save(win, Path.Combine(folder, "ohne-analyse.png"));
                vm.Selected = vm.Drives.First(d => d.Letter == "F:");
                await Task.Delay(1200);
                Save(win, Path.Combine(folder, "ohne-analyse-2.png"));
                return;
            }

            if (!vm.Demo)
            {
                // Echte Laufwerke: nur analysieren und abfotografieren, nichts verschieben
                await Settle(2000);
                for (int i = 0; i < 1200 && vm.Drives.Any(d => d.Supported && !d.Blocked && d.Model == null && d.State != DriveState.Failed); i++) await Task.Delay(500);
                foreach (var d in vm.Drives.ToList())
                {
                    vm.Selected = d;
                    await Settle(1500);
                    Save(win, Path.Combine(folder, $"echt-{d.Letter.TrimEnd(':')}.png"));
                }
                _settings.Theme = ThemeChoice.Light;
                ApplyTheme();
                await Task.Delay(900);
                Save(win, Path.Combine(folder, "echt-hell.png"));
                return;
            }

            // Laufwerke analysiert, D: gewählt, zwei angekreuzt
            vm.Selected = vm.Drives.First(d => d.Letter == "D:");
            await Settle(1500);
            Save(win, Path.Combine(folder, "start.png"));

            // Mehrere Laufwerke gleichzeitig (D: und F: liegen auf verschiedenen Platten)
            foreach (var d in vm.Drives) d.IsChecked = d.Letter is "D:" or "F:" or "C:";
            _ = vm.MaintainCheckedCommand.ExecuteAsync(null);
            await Task.Delay(3500);
            Save(win, Path.Combine(folder, "optimieren.png"));
            SaveElement(TrayCard.Build(AppTrayHost.Snapshot(vm), DateTime.Now), Path.Combine(folder, "tray-karte.png"));
            vm.StopAll();
            for (int i = 0; i < 100 && vm.AnyRunning; i++) await Task.Delay(100);
            foreach (var d in vm.Drives) d.IsChecked = false;

            // SSD
            vm.Selected = vm.Drives.First(d => d.IsSsd);
            await Settle();
            Save(win, Path.Combine(folder, "ssd.png"));

            // Archiv komplett optimieren: Ergebnis
            vm.Selected = vm.Drives.First(d => d.Letter == "E:");
            await Settle();
            await vm.OptimizeCommand.ExecuteAsync(null);
            await Task.Delay(800);
            Save(win, Path.Combine(folder, "ergebnis.png"));
            SaveElement(NoticeCard.Build(new Notice(NoticeKind.Done, L.T("Pflege fertig", "Maintenance done"),
                L.T($"E: Archiv: 1 816 Dateien verschoben in {Fmt.Duration(TimeSpan.FromSeconds(86))}", $"E: Archive: 1,816 files moved in {Fmt.Duration(TimeSpan.FromSeconds(86))}"))
                { Counts = new RunCounts(2, 1, 0, 0, "E: 14 % → 0 %") }, _ => { }, () => { }), Path.Combine(folder, "hinweis-fertig.png"));

            // Laufwerksliste ausführlich und kompakt
            vm.Selected = vm.Drives.First(d => d.Letter == "D:");
            vm.DriveListMode = 2;
            await Task.Delay(700);
            Save(win, Path.Combine(folder, "liste-ausfuehrlich.png"));
            vm.DriveListMode = 0;
            await Task.Delay(700);
            Save(win, Path.Combine(folder, "liste-kompakt.png"));
            vm.DriveListMode = 1;

            // Alle SMART-Werte (HDD mit Attributen, SSD mit NVMe-Protokoll)
            foreach (var (letter, name) in new[] { ("E:", "smart-hdd.png"), ("C:", "smart-ssd.png") })
            {
                var sw = new Views.SmartWindow(vm.Drives.First(d => d.Letter == letter))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -32000,
                    Top = -32000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                sw.Show();
                await Task.Delay(700);
                Save(sw, Path.Combine(folder, name));
                sw.Close();
            }

            // Verlauf der Fragmentierung und SMART-Verlauf (rechte Spalte unten)
            vm.Selected = vm.Drives.First(d => d.Letter == "D:");
            await Settle();
            win.DrivesPage.ScrollSide(end: true);
            await Task.Delay(500);
            Save(win, Path.Combine(folder, "verlauf-diagramm.png"));
            win.DrivesPage.ScrollSide(end: false);

            // Regeln für ein Laufwerk
            _settings.DriveRules["D:"] = new DriveRule { Consolidate = false, Exclusions = [@"D:\VMs", "*.iso"] };
            var rw = new Views.DriveRulesWindow(_settings, vm.Drives.First(d => d.Letter == "D:"))
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            rw.Show();
            await Task.Delay(700);
            Save(rw, Path.Combine(folder, "regeln.png"));
            rw.Close();

            // Seiten
            win.ShowPage("schedule");
            vm.ScheduleEnabled = true;
            await Task.Delay(500);
            Save(win, Path.Combine(folder, "zeitplan.png"));
            win.ShowPage("history");
            await Task.Delay(500);
            Save(win, Path.Combine(folder, "verlauf.png"));

            // Berichte: drei Arten erzeugen (im Screenshot-Ordner, nicht in Dokumente)
            string reports = Path.Combine(folder, "berichte-demo");
            if (Directory.Exists(reports)) Directory.Delete(reports, true);
            ReportWriter.FolderOverride = reports;
            vm.ReportAutoSave = true;
            vm.ReportRunsCommand.Execute(null);
            vm.ReportDrive = vm.Drives.First(d => d.Letter == "E:");
            vm.ReportForDriveCommand.Execute(null);
            vm.ReportOverallCommand.Execute(null);
            win.ShowPage("reports");
            await Task.Delay(700);
            Save(win, Path.Combine(folder, "berichte.png"));
            win.Width = 1040;
            win.Height = 800;
            await Task.Delay(700);
            Save(win, Path.Combine(folder, "berichte-schmal.png"));
            win.Width = 1440;
            win.Height = 900;
            await Task.Delay(400);

            win.ShowPage("settings");
            await Task.Delay(500);
            Save(win, Path.Combine(folder, "einstellungen.png"));
            // Schmales Fenster: eine Spalte
            win.Width = 1040;
            win.Height = 800;
            await Task.Delay(700);
            Save(win, Path.Combine(folder, "einstellungen-schmal.png"));
            win.SettingsPage.ScrollToEnd();
            await Task.Delay(400);
            Save(win, Path.Combine(folder, "einstellungen-schmal-unten.png"));
            win.Width = 1440;
            win.Height = 900;
            await Task.Delay(500);
            win.SettingsPage.ScrollToEnd();
            await Task.Delay(400);
            Save(win, Path.Combine(folder, "einstellungen-unten.png"));

            // Helles Design
            win.ShowPage("drives");
            vm.Selected = vm.Drives.First(d => d.Letter == "D:");
            _settings.Theme = ThemeChoice.Light;
            ApplyTheme();
            await Task.Delay(900);
            Save(win, Path.Combine(folder, "start-hell.png"));
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "FEHLER.txt"), ex.ToString());
        }
        finally
        {
            try { File.Delete(AppSettings.OverridePath!); } catch { }
            try { File.Delete(RunHistory.OverridePath!); } catch { }
            Shutdown();
        }
    }

    public static void Save(Window win, string file)
    {
        var root = (FrameworkElement)win.Content;
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(win);
        int w = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        // Grund wie Mica (das Fenster selbst wird nicht mitgerendert)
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

    private static void SaveElement(FrameworkElement e, string file)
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

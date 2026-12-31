using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App;

/// <summary>Start: <c>--demo</c> Beispieldaten, <c>--tray</c> nur im Infobereich, <c>--run</c>/<c>--run-all</c>/<c>--list</c> Befehlszeile, <c>--screenshots &lt;Ordner&gt; --lang de|en</c> unsichtbar fotografieren.</summary>
public partial class App
{
    public static string Title => "Gimbo Backup";

    public static string? ScreenshotFolder { get; private set; }

    /// <summary>Echter Pfad der laufenden EXE (auch beim Start über eine symbolische Verknüpfung).</summary>
    public static string ExePath { get; }

    static App()
    {
        // vor jedem Dateizugriff: mit vollen Rechten keiner Junction folgen, die ein Programm ohne Adminrechte unterschoben hat
        if (!RedirectionGuard.Enable()) Debug.WriteLine("Schutz vor Junctions normaler Konten von Windows nicht unterstützt");
        ExePath = Environment.ProcessPath is { } p ? AppInstall.RealPath(p) : "";
        FocusFrames.Install();
    }

    private AppSettings _settings = new();
    private MainViewModel? _vm;
    private MainWindow? _win;
    private TrayIcon? _tray;
    private Notifier? _notifier;
    private DriveWatcher? _drives;
    private AutoTriggers? _triggers;
    private DispatcherTimer? _pauseTimer;
    private SingleInstance? _single;
    private bool _exiting;
    private AppRelease? _release;

    /// <summary>Für einen Lauf aus der Aufgabenplanung oder der Befehlszeile gestartet (danach leise beenden, wenn nie geöffnet).</summary>
    private bool _startedForRun;

    /// <summary>Beenden nach dem Lauf, sobald nichts mehr läuft und die Hinweise gesehen sind.</summary>
    private readonly ExitPlan _exit = new();

    /// <summary>Das Hauptfenster ist nur versteckt, weil gleich beendet wird; fällt das weg, muss es erreichbar bleiben.</summary>
    private bool _hiddenForExit;

    private Engines? _engines;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        if (Has(args, AppInstall.UninstallArg))
        {
            // vom Installer beim Entfernen gestartet: ohne Fenster aufräumen
            UninstallCleanup();
            Shutdown(0);
            return;
        }
        if (Has(args, AppInstall.UpdateQuitArg))
        {
            // vom Installer vor einem Update gestartet: nur das laufende Gimbo beenden, die Aufgabenplanung bleibt
            Shutdown(AskRunningToQuit() ? 0 : 1);
            return;
        }
        if (Has(args, AppInstall.MovedArg))
        {
            // vom Installer nach dem Umzug gestartet: Aufgabenplanung aller Konten umstellen, alten Ordner leeren
            if (Array.FindIndex(args, a => a.Equals(AppInstall.MovedArg, StringComparison.OrdinalIgnoreCase)) is var at && at + 1 < args.Length && AppInstall.IsInstalled(ExePath))
            {
                try { WindowsTasks.MoveAll(args[at + 1], ExePath); } catch { }
                try { AppInstall.RemoveMovedFrom(args[at + 1], ExePath); } catch { }
            }
            Shutdown(0);
            return;
        }
        bool demo = Has(args, "--demo");
        // „-ToastActivated“: Klick auf eine alte Windows-Benachrichtigung (bis 3.0.1), still im Infobereich starten
        bool tray = Has(args, "--tray") || Has(args, "-ToastActivated");
        bool restart = Has(args, "--restart");
        string? lang = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--screenshots", StringComparison.OrdinalIgnoreCase)) ScreenshotFolder = args[i + 1];
            if (args[i].Equals("--lang", StringComparison.OrdinalIgnoreCase)) lang = args[i + 1];
        }
        if (ScreenshotFolder != null) demo = true;
        if (demo)
        {
            // Demo: Einstellungen, Verlauf und Berichte nur unter Temp, sonst überschriebe oder lichtete sie die echten aus
            string tmp = Path.Combine(Path.GetTempPath(), ScreenshotFolder != null ? $"gimbo-backup-shots-{Environment.ProcessId}" : "gimbo-backup-demo");
            AppSettings.OverridePath = tmp + ".json";
            RunHistory.OverridePath = tmp + "-history.json";
            // auch die Aufgaben: sonst sicherte die Demo die echten mit, und eine Wiederherstellung wartete im echten Ordner
            JobStore.OverridePath = tmp + "-jobs.json";
            ReportWriter.FolderOverride = tmp + "-reports";
            // ohne Adminrechte (Screenshots) ist der geschützte Ordner unter ProgramData nicht beschreibbar
            Views.ReportWindow.DataFolder = tmp + "-webview2";
        }

        if (!demo)
        {
            // Aufgaben (Befehle davor/danach), Einstellungen und Stände nur unter ProgramData, das allein Administratoren ändern; vor dem ersten Lesen, ungesichert nicht weiter
            try { GimboBackup.Core.Rescue.SecureFolder.AdminOnlyBelow(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), JobStore.UserFolder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Dialog.Info(ex.Message, DialogKind.Warning);
                Shutdown(1);
                return;
            }
            // Protokolle und Berichte öffnet das Konto selbst (Explorer, Browser): lesbar, schreiben nur Administratoren
            foreach (var dir in new[] { RunLogFile.Folder, ReportWriter.DefaultFolder })
                try { GimboBackup.Core.Rescue.SecureFolder.AdminWriteUserRead(dir); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    // dann erbt der Ordner „nur Administratoren“: sicher, nur nicht ohne Gimbo lesbar
                    Debug.WriteLine(ex);
                }
        }

        // Sprache vor dem Lesen der Befehlszeile festlegen, sonst kämen Fehler und Meldungen in der Sprache von Windows
        LoadSettings(lang);

        var cmd = ScreenshotFolder == null ? CommandLine.Parse(args) : new CliCommand();
        bool helpOnly = cmd.Action == CliAction.Help || cmd.Error != null;

        // Demo nimmt die Einzelinstanz nicht: ein Lauf der Aufgabenplanung landete sonst in der Demo und meldete Erfolg
        if (!demo && !helpOnly)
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
            JobStore.MigrateMachineWide();
            _notTakenOver = JobStore.MigrateFrom(AppSettings.LegacyFolder);
            AppSettings.MigrateFrom(AppSettings.LegacyFolder, AppSettings.Folder);
            SingleInstance.DropStaleCommands();
            _single.PublishOwner();
            // erst mit der Sperre: ein altes Programm (Neustart) speichert danach nichts mehr und überschreibt die eingespielten Dateien nicht
            _configImported = ConfigBackup.ApplyPending();
            // Neustart: das alte Programm hat vor der Freigabe noch gespeichert, also frisch lesen
            LoadSettings(lang);
            // Neustart durch eine alte Version ohne RestartMarker: sie wartet höchstens eine Minute auf die Datei im alten Ordner, darum schon hier
            if (restart && !Has(args, RestartMarker))
                StartChecks.WriteLegacyStarted(AppSettings.LegacyFolder, StartedName, Environment.ProcessId);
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

        Design.SharpText();
        ApplyTheme();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsThemeChanged;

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
        ThemeBrushes.Changed += () => _vm?.RefreshTexts();
        _vm.ApplyTheme = ApplyTheme;
        _vm.ApplySidebar = () => _win?.ApplySidebar(_settings.SidebarLabels);
        _vm.ApplyStartOptions = ApplyStartOptions;
        _vm.CheckUpdate = CheckUpdateAsync;
        _vm.InstallUpdate = InstallUpdateAsync;
        _vm.RestartApp = async () =>
        {
            // kein Neustart (abgelehnt oder gesperrt): eine bereitgelegte Wiederherstellung nicht Tage später still einspielen
            if (!await RestartAsync([]))
                try { File.Delete(ConfigBackup.PendingPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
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
        _tray = new TrayIcon(new AppTrayHost(this, _vm)) { Visible = _settings.TrayIcon };
        _tray.AvailableChanged += OnTrayAvailableChanged;
        WarnBrokenSettings();

        if (!demo)
        {
            _triggers = new AutoTriggers(_vm, OnBattery);
            _vm.Triggers = _triggers;
            _drives = new DriveWatcher(() =>
            {
                if (_exiting) return;
                _triggers?.DrivesChanged();
                _ = _vm.LoadFreeAsync();
                foreach (var j in _vm.Jobs.Where(j => j.StatsProblem != null).ToList()) _ = _vm.LoadStatsAsync(j);
                // Stick ein- oder ausgesteckt, während die Rettungsseite offen ist: Liste gleich aktualisieren
                if (_win?.CurrentPage == "rescue" && _vm != null) _ = _vm.RefreshRescueSticksAsync();
            });
        }
        // Rücksicht: automatische Läufe pausieren, solange der PC benutzt wird, ein Vollbild läuft oder im Akkubetrieb
        _pauseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _pauseTimer.Tick += (_, _) =>
        {
            if (_vm.AnyRunning) _vm.CheckAutoPause(OnBattery());
            ExitIfIdle();
        };
        _pauseTimer.Start();

        _single?.OnRequests(() => Dispatcher.BeginInvoke(ShowMainWindow),
            (a, reply) => Dispatcher.BeginInvoke(() =>
            {
                // das Deinstallieren bittet ums Beenden: Läufe abbrechen und ohne Rückfrage beenden
                if (a.Contains(AppInstall.QuitArg, StringComparer.OrdinalIgnoreCase))
                {
                    // Wiederherstellung oder Stick: bleibt offen, und das Deinstallieren lässt Starteintrag und Arbeitsordner stehen
                    if (reply != null && _vm is { ExclusiveWork: true }) SingleInstance.Reply(reply, SingleInstance.ExclusiveWork);
                    _stopConfirmed = true;
                    ExitApp();
                    return;
                }
                _ = RunCommandAsync(CommandLine.Parse(a), startedByIt: false, reply);
            }));

        bool cli = cmd.Action != CliAction.None;
        _startedForRun = cli && (cmd.Exit || cmd.Trigger is "schedule" or "logon");
        bool hidden = (tray || _startedForRun) && _tray.Available;
        if (!hidden) ShowMainWindow();
        if (cli) _ = RunCommandAsync(cmd, startedByIt: true);

        if (!demo)
        {
            // installiert: nach einem Update aus dem Programm (am Installer vorbei) die Version unter „Apps“ nachziehen
            _ = Task.Run(() => AppInstall.RefreshVersion(ExePath, MainViewModel.AppVersion));
            _ = Task.Run(() => { try { OldToasts.Remove(ExePath, Environment.ProcessPath); } catch (Exception ex) { Debug.WriteLine("Alte Benachrichtigungs-Anmeldung: " + ex.Message); } });
            ApplyStartOptions();
            // Einträge der Aufgabenplanung mit den Aufgaben abgleichen (z. B. EXE verschoben, Aufgabe auf anderem PC angelegt)
            _vm.SyncWindowsTasks();
            // zum Durchsuchen geschriebene VHDX früherer Sitzungen löschen, sie füllten sonst Laufwerk C:
            _ = engines.Catalog.UnmountAllAsync();
        }
        _ = UpdateLoopAsync();
        // erst jetzt dem alten Programm melden, dass dieses hochkam: stürzt der Start vorher ab, läuft das alte weiter bzw. nimmt das Update zurück
        if (restart)
            try { File.WriteAllText(StartedFile, Environment.ProcessId.ToString(CultureInfo.InvariantCulture)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // erst danach: bis dahin wartet das alte Programm und braucht die .old, um das Update zurückzunehmen
        if (!demo) AppUpdate.CleanupOld(ExePath);
        if (!demo) IconCache.RefreshOnce(_settings, MainViewModel.AppVersion);
    }

    /// <summary>Vom Installer beim Deinstallieren: laufendes Gimbo beenden, Einträge der Aufgabenplanung, Starteintrag, Arbeitsordner und Zwischendateien der Rettung entfernen; Aufgaben, Einstellungen, Verlauf und Sicherungen bleiben.</summary>
    private static void UninstallCleanup()
    {
        AskRunningToQuit(out bool exclusive);
        try { WindowsTasks.RemoveAllFor(ExePath); } catch { }
        // laufende Wiederherstellung oder Stickbau braucht Starteintrag und Arbeitsordner; nur auf ausdrückliche Meldung, sonst blieben sie bei hängendem Gimbo für immer
        if (exclusive) return;
        // sonst bliebe ein Eintrag im Startmenü von Windows, dessen Abbild niemand mehr aktualisiert
        try { GimboBackup.Core.Rescue.RescueBootEntry.RemoveAsync(null, CancellationToken.None).GetAwaiter().GetResult(); } catch { }
        GimboBackup.Core.Rescue.RescueImageBuilder.TryDeleteDir(GimboBackup.Core.Rescue.RescueImageBuilder.DefaultWorkDir);
        GimboBackup.Core.Rescue.RescueImageBuilder.TryDeleteDir(Path.Combine(JobStore.Folder, "Temp"));
    }

    /// <summary>Laufendes Gimbo bitten, Läufe abzubrechen und sich zu beenden (höchstens zwei Minuten); bei Wiederherstellung oder Rettungsstick bleibt es offen. True, wenn danach keins mehr läuft.</summary>
    private static bool AskRunningToQuit() => AskRunningToQuit(out _);

    private static bool AskRunningToQuit(out bool exclusive)
    {
        exclusive = false;
        try
        {
            string? id;
            using (var first = new SingleInstance(TimeSpan.Zero))
            {
                if (first.IsFirst) return true;
                if ((id = first.SendCommand([AppInstall.QuitArg], wantReply: true)) == null) return false;
            }
            // gibt das laufende Gimbo die Sperre frei, ist es beendet; meldet es vorher, dass es offen bleibt, nicht die vollen zwei Minuten warten
            for (var until = DateTime.UtcNow.AddMinutes(2); ;)
            {
                using var again = new SingleInstance(TimeSpan.FromMilliseconds(500));
                if (again.IsFirst) return true;
                if (SingleInstance.TakeReply(id) == SingleInstance.ExclusiveWork)
                {
                    exclusive = true;
                    return false;
                }
                if (DateTime.UtcNow >= until) return false;
            }
        }
        catch
        {
            return false;
        }
    }

    private static bool OnBattery()
    {
        try { return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline; }
        catch { return false; }
    }

    private static bool Has(string[] args, string a) => args.Any(x => x.Equals(a, StringComparison.OrdinalIgnoreCase));

    /// <summary>Einstellungen lesen (Screenshots: feste Werte) und die Sprache setzen; --lang hat Vorrang.</summary>
    private void LoadSettings(string? lang)
    {
        _settings = ScreenshotFolder != null ? new AppSettings { ExcludedFolders = [@"C:\Users\Alex\Downloads"] } : AppSettings.Load();
        L.Set(lang switch { "de" => UiLanguage.German, "en" => UiLanguage.English, _ => _settings.Language });
        CultureInfo.DefaultThreadCurrentCulture = L.Culture;
        CultureInfo.DefaultThreadCurrentUICulture = L.Culture;
        Thread.CurrentThread.CurrentCulture = L.Culture;
        Thread.CurrentThread.CurrentUICulture = L.Culture;
    }

    /// <summary>Die Einstellungsdatei war unlesbar: einmal sagen, dass sie zurückgesetzt oder aus der Sicherung geholt wurde.</summary>
    private bool? _configImported;

    /// <summary>Aufgabenliste einer älteren Version, die ungeschützt lag und darum nicht übernommen wurde (Pfad).</summary>
    private string? _notTakenOver;

    private void WarnBrokenSettings()
    {
        if (_configImported == true)
            ShowNotice(new Notice(NoticeKind.Done, L.T("Einstellungen wiederhergestellt", "Settings restored"),
                L.T("Einstellungen und Aufgaben stammen jetzt aus der Sicherung. Die vorigen liegen als „.vor-import“ daneben. Die Aufgaben sind ausgeschaltet – bitte prüfen und einschalten.",
                    "Settings and tasks now come from the backup. The previous ones are kept next to them as \".vor-import\". The tasks are switched off – please check them and switch them on.")));
        else if (_configImported == false)
            ShowNotice(new Notice(NoticeKind.Warning, L.T("Einstellungen wiederherstellen", "Restore settings"),
                L.T("Die Sicherung ließ sich nicht einspielen. Die bisherigen Einstellungen bleiben.",
                    "The backup could not be applied. The previous settings are kept.")));
        string? text = null;
        if (_settings.RestoredFromBackup)
            text = L.T("Die Einstellungen waren unlesbar und wurden aus der Sicherung geholt.", "The settings were unreadable and were restored from the backup.");
        else if (_settings.LoadFailed || _settings.BrokenCopy != null)
            text = L.T("Die Einstellungen waren unlesbar und wurden zurückgesetzt.", "The settings were unreadable and have been reset.")
                   + (_settings.BrokenCopy is { } copy ? L.T(" Die alte Datei liegt als Kopie daneben: ", " The old file was kept as a copy: ") + copy : "");
        if (text != null) ShowNotice(new Notice(NoticeKind.Warning, L.T("Einstellungen", "Settings"), text));
        if (_notTakenOver is { } aside)
            ShowNotice(new Notice(NoticeKind.Warning, L.T("Aufgaben nicht übernommen", "Tasks not taken over"),
                L.T($"Aufgabenliste aus einer älteren Version nicht übernommen (nicht geschützt): {aside}. Bei Bedarf die Aufgaben neu anlegen oder eine Sicherung über Einstellungen › Wiederherstellen einspielen.",
                    $"Task list from an older version not taken over (not protected): {aside}. If needed, create the tasks again or apply a backup via Settings › Restore.")));
        // Aufgabenliste unlesbar: nicht still leer weitermachen; die Windows-Aufgaben bleiben, beim Speichern wird die alte Datei beiseitegelegt
        if (_vm is { Demo: false } && StartChecks.WarnTasksUnreadable(JobStore.LoadDamaged, JobStore.MigrationFailed, _notTakenOver))
            ShowNotice(new Notice(NoticeKind.Warning, L.T("Aufgaben nicht lesbar", "Tasks unreadable"), JobStore.MigrationFailed is { } notMoved
                ? L.T($"Die Aufgaben aus {notMoved} ließen sich nicht übernehmen und bleiben dort liegen. Bis zum nächsten Speichern bleiben die Einträge der Aufgabenplanung stehen.",
                      $"The tasks from {notMoved} could not be taken over and are left there. Until tasks are next saved, the Task Scheduler entries are kept.")
                : L.T($"Die Aufgabenliste {JobStore.FilePath} ist beschädigt und ließ sich nicht lesen. Beim nächsten Speichern bleibt sie als Kopie („.defekt-…“) daneben erhalten.",
                    $"The task list {JobStore.FilePath} is damaged and could not be read. When tasks are next saved, it is kept next to it as a copy (“.defekt-…”).")));
    }

    private BackupJob? EditJob(BackupJob? job, string? preset)
    {
        if (_vm == null) return null;
        string? savedPassword = job?.Image.ProtectedPassword;
        var model = new JobEditorViewModel(job, preset, _vm.Machine, _vm.Jobs.Select(j => j.Job).ToList(), _vm.Settings.ExcludedFoldersNow(JobPaths.Resolve));
        var w = new Views.JobEditorWindow(model);
        if (_win is { IsVisible: true }) w.Owner = _win;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (w.ShowDialog() != true || w.Result is not { } result) return null;
        // nicht zu speicherndes Kennwort bis zum Beenden merken, sonst fragt der erste Lauf erneut bzw. scheitert aus der Aufgabenplanung
        if (_engines?.Passwords is { } pw)
        {
            if (result.Kind != JobKind.Image || !result.Image.Encrypt) pw.Forget(result.Id);
            else if (model.Password.Length > 0) pw.Remember(result.Id, model.Password);
            // „Kennwort speichern“ abgewählt, Feld leer gelassen: das bisher gespeicherte gilt wie ein eingetipptes bis zum Beenden
            else if (result.Image.ProtectedPassword == null && Dpapi.Unprotect(savedPassword) is { Length: > 0 } old) pw.Remember(result.Id, old);
        }
        return result;
    }

    private bool _choosingRestore;

    private async Task<RestoreRequest?> ChooseRestoreTarget(JobViewModel job, SnapshotRow snap, Core.Repo.SnapshotManifest manifest, PartitionRow? part)
    {
        // während die Plattenliste lädt, bleibt die Oberfläche bedienbar: ein zweiter Klick öffnet keinen zweiten Dialog
        if (_vm == null || _choosingRestore) return null;
        _choosingRestore = true;
        try
        {
            // WMI/IOCTL: bei einer schlafenden USB-Platte auch einige Sekunden; das Ziel über die Volume-ID, der Buchstabe kann heute ein anderer sein
            var image = job.Job.Image;
            var store = Task.Run(() =>
            {
                string target = JobPaths.Resolve(image.Target, image.TargetVolumeId);
                return (target, Views.RestoreTargetModel.VhdxFolder(target));
            });
            var disks = await Task.Run(() => _vm.Machine.DisksAsync());
            var (storeTarget, folder) = await store;
            var w = new Views.RestoreWindow(new Views.RestoreTargetModel(job, snap, manifest, part, disks, storeTarget, folder)) { Owner = _win };
            return w.ShowDialog() == true ? w.Result : null;
        }
        finally
        {
            _choosingRestore = false;
        }
    }

    public void ShowMainWindow()
    {
        if (_win == null) return;
        _exit.OnWindowShown();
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
                KeepReachable();
            };
        }
        _trayLost.Stop();
        _trayLost.Start();
    }

    /// <summary>Verstecktes Fenster ohne Symbol im Infobereich: minimiert in die Taskleiste holen, sonst käme niemand mehr heran.</summary>
    private void KeepReachable()
    {
        if (_tray?.Available == true || _exiting || _win is not { IsVisible: false }) return;
        _win.ShowActivated = false;
        _win.WindowState = WindowState.Minimized;
        _win.Show();
        _win.ShowActivated = true;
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
        else if (_vm is { RestoreBusy: true } && ScreenshotFolder == null && !_stopConfirmed
                 && !Dialog.Ask(_vm.StopQuestion("beenden", "exit"), DialogKind.Question))
            return;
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
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsThemeChanged;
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
        _vm.StopRestoreAction();
        for (int i = 0; i < 150 && (_vm.AnyRunning || _vm.RestoreBusy); i++)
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
            if (_vm != null && (_vm.AnyRunning || _vm.RestoreBusy) && !_stopConfirmed
                && !Dialog.Ask(_vm.StopQuestion("neu starten", "restart"), DialogKind.Question))
                return false;
            _exiting = true;
            if (_vm != null) _vm.ShuttingDown = true;
            _trayLost?.Stop();
            _win?.SavePlacement();
            wasVisible = _win?.IsVisible == true;
            _win?.Hide();
            await StopRunsAsync();
            var args = string.Join(" ", extra.Where(a => a.Length > 0).Append("--restart").Append(RestartMarker).Concat(_vm?.Demo == true ? ["--demo"] : []));
            _settings.Save();
            await WaitForWindowsTasksAsync();
            try { File.Delete(StartedFile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            using var started = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
            // erst beenden, wenn das neue Programm hochkam (sonst liefe nach kaputtem Update keine Sicherung mehr); ab der Freigabe liest es, späteres Speichern überschriebe
            AppSettings.SavingPaused = true;
            _single?.Release();
            if (started != null && !await CameUpAsync(started))
            {
                try { started.Kill(); started.WaitForExit(5000); } catch { }
                throw new IOException(L.T("Das neu gestartete Programm meldete sich nicht. Gimbo Backup läuft wie bisher weiter.",
                                          "The restarted program did not respond. Gimbo Backup keeps running as before."));
            }
        }
        catch (Exception ex)
        {
            // die Sperre hat schon ein anderes Programm (etwa das zu spät gemeldete neue): beenden; true heißt, die EXE gehört ihm, nicht zurücktauschen
            if (_single?.Reacquire() != false)
            {
                AppSettings.SavingPaused = false;
                _exiting = false;
                _stopConfirmed = false;
                if (_vm != null) _vm.ShuttingDown = false;
                if (wasVisible) _win?.Show();
                ShowNotice(new Notice(NoticeKind.Warning, L.T("Kein Neustart", "No restart"), ex.Message));
                return false;
            }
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

    /// <summary>Hierher schreibt das neue Programm nach einem Neustart seine Prozess-Id; Demo unter Temp, sonst schriebe sie in den echten Ordner.</summary>
    private static string StartedFile => JobStore.OverridePath is { } demo
        ? Path.ChangeExtension(demo, null) + "-" + StartedName
        : Path.Combine(AppSettings.Folder, StartedName);

    private const string StartedName = "restart-ok.txt";

    /// <summary>Fehlt er bei --restart, kam der Neustart von einer alten Version ohne diesen Marker.</summary>
    private const string RestartMarker = "--restart-neu";

    /// <summary>Wartet bis zu drei Minuten, bis das neu gestartete Programm ganz hochkam; false, wenn es vorher endete oder schwieg.</summary>
    private static async Task<bool> CameUpAsync(Process p)
    {
        for (int i = 0; i < 360; i++)
        {
            await Task.Delay(500);
            try { if (File.ReadAllText(StartedFile).Trim() == p.Id.ToString(CultureInfo.InvariantCulture)) return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (p.HasExited) return false;
        }
        return false;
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
            _vm?.StopRestoreAction();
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

    private void ApplyTheme() => Design.Apply(_settings.Theme switch
    {
        ThemeChoice.Light => Look.Light,
        ThemeChoice.Warm => Look.Warm,
        ThemeChoice.Dark => Look.Dark,
        _ => WindowsIsLight() ? Look.Light : Look.Dark,
    });

    private static bool WindowsIsLight()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    /// <summary>„Automatisch“ folgt Windows auch im laufenden Programm.</summary>
    private void OnWindowsThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category != Microsoft.Win32.UserPreferenceCategory.General) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_exiting && _settings.Theme == ThemeChoice.System && WindowsIsLight() != Design.IsLight) ApplyTheme();
        });
    }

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

    private void ShowNotice(Notice n)
    {
        if (!_settings.Notifications && n.Kind is NoticeKind.Done or NoticeKind.Info) return;
        if (_settings.NotifyOnlyProblems && n.Kind == NoticeKind.Done) return;
        _notifier?.Show(n);
    }

    private void OnNoticeActivated(string action, string path)
    {
        // „Danach: Programm beenden“ hebt erst das Hauptfenster auf (ShowMainWindow); nach einem Bericht endet Gimbo, sobald er zu ist
        switch (action)
        {
            case Notifier.ActionHistory:
                ShowMainWindow();
                _win?.ShowPage("history");
                break;
            case Notifier.ActionReport:
                if (File.Exists(path) && ReportFiles.IsInFolder(ReportWriter.FolderFor(_settings), path))
                    Views.ReportWindow.Show(path, _settings.ReportInApp);
                else
                {
                    ShowMainWindow();
                    _win?.ShowPage("reports");
                }
                break;
            case Notifier.ActionUpdate:
                ShowMainWindow();
                _win?.ShowPage("settings");
                break;
            case Notifier.ActionInstall:
                _exit.AfterNotices = false;
                _ = InstallUpdateAsync();
                break;
            default:
                ShowMainWindow();
                break;
        }
    }

    /// <summary>Auftrag von Befehlszeile oder Aufgabenplanung; startedByIt: dieser Start hat das Programm geöffnet, reply: ein zweiter Start wartet auf den Exitcode.</summary>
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
        bool failed = false, onBatteryLater = false;
        switch (cmd.Action)
        {
            case CliAction.List:
                ConsoleOut.Write(string.Join(Environment.NewLine, _vm.Jobs.Select(j => JobViewModel.ListLine(j.Job))));
                if (startedByIt && !_exit.WindowShown) ExitApp();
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
                // Termin schon nachgeholt: nicht doppelt sichern (die Windows-Aufgabe startet manchmal Sekunden vor dem Termin, der zählt dann schon)
                if (cmd.Trigger == "schedule") jobs = jobs.Where(j => ScheduleMath.IsDue(j.Job, DateTime.Now, ScheduleMath.Slack)).ToList();
                // Windows holt einen wegen Akku ausgelassenen Start nie nach: die Aufgabe startet immer, und AutoTriggers holt ihn am Netzstrom nach
                if (cmd.Trigger == "schedule" && OnBattery())
                {
                    onBatteryLater = jobs.Any(j => j.Job.Schedule.NotOnBattery);
                    jobs = jobs.Where(j => !j.Job.Schedule.NotOnBattery).ToList();
                }
                if (cmd.Trigger == "logon") jobs = jobs.Where(j => ScheduleMath.MinGapPassed(j.Job.Schedule, DateTime.Now, j.Job.LastRun)).ToList();
                results.AddRange(await Task.WhenAll(jobs.Select(j => _vm.RunJobAsync(j, cmd.Trigger))));
                break;
        }
        // Exitcode 1 bei Fehlschlag, Abbruch oder fehlender Aufgabe; beim Beenden nicht gestartet ist kein Erfolg, sonst holte die Aufgabenplanung nie nach
        int code = failed || results.Any(r => r != null && !r.Outcome.IsOk()) || (_vm.ShuttingDown && results.Any(r => r == null)) ? 1 : 0;
        if (!startedByIt) return code;
        if (code != 0) _exitCode = code;
        // --exit gilt immer; von der Aufgabenplanung gestartet bleibt Gimbo nur, wenn es ohnehin mit Windows startet
        if (_startedForRun && !_exit.WindowShown && (cmd.Exit || !_settings.StartWithWindows))
        {
            // läuft noch ein anderer Lauf (Echtzeit, weitergereichter Auftrag), bliebe Gimbo sonst für immer unsichtbar offen
            _exit.Soon = cmd.Exit;
            if (_vm.AnyRunning || onBatteryLater || AnyWindowVisible || NoticesHold) _exit.WhenIdle = true;
            else ExitApp();
        }
        return code;
    }

    private JobViewModel? Find(string key)
    {
        if (_vm == null) return null;
        string k = key.Trim();
        return _vm.Jobs.FirstOrDefault(j => j.Id.ToString("N").StartsWith(k.Replace("-", ""), StringComparison.OrdinalIgnoreCase) && k.Length >= 8)
               ?? _vm.Jobs.FirstOrDefault(j => j.Name.Equals(k, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Letzter fertiger Lauf, der über „Danach“ entscheidet, solange noch andere laufen oder warten.</summary>
    private RunFinished? _lastStarted;

    /// <summary>Ein Lauf ist fertig: nach dem letzten Lauf die gewählte Aktion „Danach“ ausführen.</summary>
    private void OnRunCompleted(RunFinished f)
    {
        if (_vm == null || _exiting || _vm.ShuttingDown) return;
        // Echtzeit, Leerlauf und Laufwerk entscheiden nichts: endet so ein Lauf zuletzt, gilt der letzte gestartete davor
        if (f.Started != default && !AfterRun.KeepsAppRunning(f.Trigger)) _lastStarted = f;
        if (!f.QueueEmpty) return;
        f = _lastStarted ?? f;
        _lastStarted = null;
        var chosen = _vm.AfterThisRun ?? _settings.After;
        // Echtzeit, Leerlauf und Laufwerk verbrauchen die einmalige Wahl nicht: sie gilt dem nächsten gestarteten Lauf
        if (f.Started != default && !AfterRun.KeepsAppRunning(f.Trigger))
        {
            _vm.AfterThisRun = null;
            _exit.AfterNotices = false; // der neue Lauf entscheidet neu
        }
        var (action, why) = AfterRun.Decide(chosen, f.Trigger, f.Result.Outcome.IsOk(), _vm.Demo, () => PcInUse(f.Started), OwnWork);
        if (why != null)
            ShowNotice(new Notice(NoticeKind.Warning, chosen switch
            {
                AfterRunAction.CloseApp => L.T("Beenden ausgelassen", "Exit skipped"),
                AfterRunAction.Sleep => L.T("Energiesparen ausgelassen", "Sleep skipped"),
                AfterRunAction.Hibernate => L.T("Ruhezustand ausgelassen", "Hibernate skipped"),
                _ => L.T("Herunterfahren ausgelassen", "Shutdown skipped"),
            }, why));
        switch (action)
        {
            case AfterRunAction.CloseApp:
                // hinten anstellen: dieses Ereignis kommt vor dem Ende von RunJobAsync, sofort beendet gingen Antwort und Exitcode von --run verloren
                Dispatcher.BeginInvoke(() =>
                {
                    if (_vm is not { AnyRunning: false }) return;
                    if (ComponentDispatcher.IsThreadModal)
                    {
                        // Aufgaben-Editor oder Dialog: die Eingaben wären weg
                        ShowNotice(new Notice(NoticeKind.Warning, L.T("Beenden ausgelassen", "Exit skipped"), L.T("Ein Fenster mit Eingaben ist noch offen.", "A window with unsaved input is still open.")));
                        return;
                    }
                    if (!NoticesHold && !_installingUpdate) { ExitApp(); return; } // ein laufendes Update erst fertig werden lassen (ExitIfIdle)
                    // wie beendet: nur der Hinweis bleibt, bis er gesehen ist
                    _exit.AfterNotices = true;
                    _hiddenForExit = true;
                    _win?.Hide();
                }, DispatcherPriority.Background);
                return;
            case AfterRunAction.Sleep:
                if (!Power.Sleep()) WarnPower(L.T("Energiesparen nicht möglich", "Sleep not possible"), hibernate: false);
                break;
            case AfterRunAction.Hibernate:
                if (!Power.Hibernate()) WarnPower(L.T("Ruhezustand nicht möglich", "Hibernate not possible"), hibernate: true);
                break;
            case AfterRunAction.Shutdown:
                uint err = Power.Shutdown();
                if (err != 0)
                    WarnPower(L.T("Herunterfahren nicht möglich", "Shutdown not possible"), hibernate: false, err != Power.UsersLoggedOn ? null
                        : L.T("Ein anderer Benutzer ist angemeldet, der PC wurde nicht heruntergefahren.", "Another user is signed in, the PC was not shut down."));
                break;
        }
        Dispatcher.BeginInvoke(ExitIfIdle, DispatcherPriority.Background); // wie oben: erst der Exitcode
    }

    /// <summary>Ein Fenster ist zu sehen (etwa ein Bericht aus einer Benachrichtigung): dann nicht still beenden. Hinweiskarten zählen über <see cref="NoticesHold"/>.</summary>
    private bool AnyWindowVisible => Windows.OfType<Window>().Any(w => w.IsVisible && w is not NoticeWindow);

    /// <summary>Ein Hinweis ist noch offen oder wartet auf das Ende eines Vollbilds; ist niemand am PC, bleibt er bis zur Rückkehr.</summary>
    private bool NoticesHold => _notifier?.Holds(_exit.NoticeLimit) == true;

    /// <summary>Nur zum Lauf gestartet: beenden, sobald nichts mehr läuft und kein wegen Akku verschobener Termin wartet; auch vom 2-s-Takt, sonst bliebe Gimbo unsichtbar offen.</summary>
    private void ExitIfIdle()
    {
        if (_hiddenForExit && !_exit.Pending && !_installingUpdate)
        {
            _hiddenForExit = false;
            KeepReachable();
        }
        if (_vm != null && _exit.Pending && _exit.ShouldExit(_exiting || _installingUpdate || _vm.AnyRunning || ComponentDispatcher.IsThreadModal, NoticesHold, OwnWork() != null, AnyWindowVisible,
                ScheduleMath.BatteryWaitPending(_vm.Jobs.Select(j => j.Job), DateTime.Now)))
            ExitApp();
    }

    /// <summary>Wiederherstellung, VHDX-Ausgabe oder Rettungsstick in Arbeit: „Danach“ beendete sie mittendrin.</summary>
    private string? OwnWork() =>
        _vm is { ExclusiveWork: true } ? _vm.ExclusiveWorkText
        : _vm is { RestoreBusy: true } ? L.T("Auf der Seite „Zurückholen“ läuft noch eine Aktion.", "An action is still running on the “Restore” page.")
        : null;

    /// <summary>Wird der PC gerade benutzt oder zurückgeschrieben? Dann nicht ausschalten. Rückgabe: Grund für den Hinweis oder null.</summary>
    private string? PcInUse(DateTime started)
    {
        if (OwnWork() is { } work) return work;
        var since = started == default ? TimeSpan.Zero : DateTime.Now - started;
        var need = TimeSpan.FromMinutes(Math.Clamp(since.TotalMinutes, 2, 10));
        if (UserPresence.FullscreenApp() != null)
            return L.T("Ein Programm läuft im Vollbild.", "A program is running full screen.");
        if (UserPresence.IdleTime() < need)
            return L.T("Der PC wurde während des Laufs benutzt.", "The PC was in use during the run.");
        return null;
    }

    private void WarnPower(string title, bool hibernate, string? reason = null) =>
        ShowNotice(new Notice(NoticeKind.Warning, title, reason ?? (hibernate
            ? L.T("Windows hat den Wunsch abgelehnt, z. B. weil der Ruhezustand abgeschaltet ist (powercfg /h on).",
                  "Windows refused the request, e.g. because hibernation is disabled (powercfg /h on).")
            : L.T("Windows hat den Wunsch abgelehnt.", "Windows refused the request."))));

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
            _vm.UpdateHighlights = _release is { Unsigned: false } ? ChangelogNotes.Highlights(_release.Notes, L.German) : [];
            _vm.UpdateHighlightsTitle = _release == null ? "" : L.T($"Neuerungen in {_release.VersionText}", $"What's new in {_release.VersionText}");
            if (_release == null)
            {
                _vm.UpdateAvailable = false;
                _vm.UpdateStatus = L.T("Du hast die neueste Version.", "You have the latest version.");
                return;
            }
            // ohne gültige Signatur weder anbieten noch selbst installieren (sonst jede Stunde eine Fehlermeldung)
            if (_release.Unsigned)
            {
                _vm.UpdateAvailable = false;
                _vm.UpdateStatus = L.T($"Version {_release.VersionText}: ", $"Version {_release.VersionText}: ") + AppUpdate.UnsignedText;
                _release = null;
                return;
            }
            _vm.UpdateAvailable = true;
            _vm.UpdateStatus = L.T($"Neue Version {_release.VersionText} verfügbar.", $"New version {_release.VersionText} available.");
            bool canWrite = AppUpdate.CanWrite(ExePath);
            // Auto-Update nur ohne laufende Sicherung, Wiederherstellung oder offenen Dialog (sonst halber Lauf oder verlorene Eingaben); sonst nur anbieten
            if (_settings.AutoUpdate && canWrite && !manual && !BusyForAutoUpdate(_vm) && !AppUpdate.UsedInOtherSession(ExePath))
            {
                await InstallUpdateAsync(auto: true);
                return;
            }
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
        var exe = ExePath;
        if (UsedInOtherSession(exe, auto) || !ConfirmStopForUpdate(release)) return;
        try
        {
            vm.UpdateAvailable = false;
            vm.UpdateStatus = L.T($"Lade Version {release.VersionText} …", $"Downloading version {release.VersionText} …");
            using var http = AppUpdate.CreateClient();
            var progress = new Progress<double>(p => vm.UpdateStatus = L.T($"Lade Version {release.VersionText} … {p:P0}", $"Downloading version {release.VersionText} … {p:P0}"));
            var files = await AppUpdate.PrepareAsync(http, release, exe, progress);
            // Während des Downloads kann ein Lauf gestartet sein: Auto-Update tauscht dann nicht, sondern bietet nur wieder an
            if (_exiting || (auto && BusyForAutoUpdate(vm) && !_stopConfirmed) || UsedInOtherSession(exe, auto) || !ConfirmStopForUpdate(release))
            {
                AppUpdate.Discard(files);
                OfferUpdateAgain(vm, release);
                return;
            }
            // während des Downloads ein Fenster geöffnet (Aufgabe bearbeiten, Wiederherstellen): der Neustart verwürfe die Eingaben
            if (ComponentDispatcher.IsThreadModal)
            {
                AppUpdate.Discard(files);
                OfferUpdateAgain(vm, release);
                ShowNotice(new Notice(NoticeKind.Update, L.T("Update wartet", "Update is waiting"),
                    L.T("Es ist noch ein Fenster offen. Bitte erst schließen, dann das Update erneut starten.", "A window is still open. Please close it first, then start the update again."))
                {
                    CanInstallUpdate = true,
                    ReplaceKey = Notice.ReplaceUpdate,
                });
                return;
            }
            AppUpdate.Swap(files);
            // das Fenster nur zeigen, wenn es gerade offen ist: ein Auto-Update um drei Uhr holte es sonst nach vorn
            if (!await RestartAsync([_win is { IsVisible: true, WindowState: not WindowState.Minimized } ? "" : "--tray"]))
            {
                AppUpdate.Unswap(files);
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

    private static bool UsedInOtherSession(string exe, bool auto)
    {
        if (!AppUpdate.UsedInOtherSession(exe)) return false;
        if (!auto) Dialog.Info(L.T("Gimbo Backup läuft noch in einer anderen angemeldeten Benutzersitzung. Bitte dort beenden (Symbol im Infobereich, „Beenden“) und das Update dann erneut starten.",
                                   "Gimbo Backup is still running in another signed-in user session. Please exit it there (icon in the notification area, “Exit”), then start the update again."));
        return true;
    }

    /// <summary>Laufende Sicherungen: erst fragen, ob sie für das Update abgebrochen werden dürfen.</summary>
    private bool ConfirmStopForUpdate(AppRelease release)
    {
        if (_vm is { ExclusiveWork: true })
        {
            Dialog.Info(_vm.ExclusiveWorkText);
            return false;
        }
        if (_vm == null || !(_vm.AnyRunning || _vm.RestoreBusy) || _stopConfirmed) return true;
        if (!Dialog.Ask(_vm.StopQuestion($"auf Version {release.VersionText} aktualisieren", $"update to version {release.VersionText}")
                        + L.T("\n\nBisherige Sicherungsstände bleiben unberührt.", "\n\nExisting backups stay untouched."), DialogKind.Question))
            return false;
        _stopConfirmed = true;
        return true;
    }

    /// <summary>Für das automatische Update zu beschäftigt: Läufe, Wiederherstellen/Rettung, ein offener Dialog, eine ungesehene Fehlermeldung oder ein nur bis zum Beenden gemerktes Kennwort (der Neustart verwürfe beides) oder ein anstehendes Beenden (ein Skript bekäme den falschen Exitcode).</summary>
    private bool BusyForAutoUpdate(MainViewModel vm) =>
        vm.AnyRunning || vm.RestoreBusy || vm.ExclusiveWork || ComponentDispatcher.IsThreadModal
        || _exit.Pending || _notifier?.HasProblem == true
        || (_engines?.Passwords is { } pw && vm.Jobs.Any(j => pw.OnlyInSession(j.Job)));

    private void OfferUpdateAgain(MainViewModel vm, AppRelease release)
    {
        _stopConfirmed = false;
        vm.UpdateAvailable = true;
        vm.UpdateStatus = L.T($"Neue Version {release.VersionText} verfügbar.", $"New version {release.VersionText} available.");
    }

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
        // das ganze Fenster samt eigener Titelleiste, nicht nur der Inhalt
        var root = (FrameworkElement)VisualTreeHelper.GetChild(win, 0);
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(win);
        int w = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var back = Design.Brush("Bg0");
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
            Background = Design.Brush("Bg0"),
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

using System.Windows;
using GimboBackup.App.Controls;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Fotografiert die Oberfläche mit Beispieldaten, unsichtbar außerhalb des Bildschirms (für README und Vorschau).</summary>
internal static class Screenshots
{
    public static async Task RunAsync(App app, MainWindow win, MainViewModel vm, AppSettings settings, string folder, Action applyTheme)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var exec = (Demo.Executor)vm.Executor;
            string F(string name) => Path.Combine(folder, name);

            await Task.Delay(1500);
            App.Save(win, F("uebersicht.png"));

            // Zwei Läufe mitten in der Arbeit: Übersicht, Aufgaben und Karte am Infobereich
            exec.HoldAt = 0.62;
            var system = vm.Jobs.First(j => j.Id == Demo.SystemJob);
            var data = vm.Jobs.First(j => j.Id == Demo.ProjectsJob);
            vm.Settings.ParallelJobs = true;
            _ = vm.RunJobAsync(system, "manual");
            _ = vm.RunJobAsync(data, "schedule");
            await Task.Delay(3500);
            App.Save(win, F("uebersicht-laeuft.png"));
            vm.ShowJob(system);
            await Task.Delay(900);
            App.Save(win, F("aufgaben-laeuft.png"));
            App.SaveElement(TrayCard.Build(AppTrayHost.Snapshot(vm), DateTime.Now), F("infobereich-karte.png"));
            // die beiden Läufe zu Ende laufen lassen (im Verlauf erscheinen sie dann als erfolgreich)
            exec.HoldAt = null;
            for (int i = 0; i < 600 && vm.AnyRunning; i++) await Task.Delay(100);
            vm.Settings.ParallelJobs = false;
            vm.LoadHistory();
            vm.RefreshOverview();

            // Aufgaben: Ordner mit Versionen gewählt
            vm.ShowJob(vm.Jobs.First(j => j.Id == Demo.ProjectsJob));
            await Task.Delay(900);
            App.Save(win, F("aufgaben.png"));

            // Editor: Art, Ziel, Zeitplan, Optionen
            var editor = new JobEditorViewModel(null, null, vm.Machine, vm.Jobs.Select(j => j.Name).ToList());
            var ew = Offscreen(new Views.JobEditorWindow(editor));
            await Task.Delay(800);
            App.Save(ew, F("editor-art.png"));
            editor.ChooseKindCommand.Execute("2");
            editor.Pairs[0].Source = @"C:\Users\Alex\Documents";
            editor.Pairs[0].Target = @"E:\Sicherung\Dokumente";
            editor.AddPairCommand.Execute(null);
            editor.Pairs[1].Source = @"C:\Users\Alex\Pictures";
            editor.Pairs[1].Target = @"E:\Sicherung\Bilder";
            await Task.Delay(600);
            App.Save(ew, F("editor-ordner.png"));
            editor.Step = 2;
            await Task.Delay(600);
            App.Save(ew, F("editor-zeitplan.png"));
            editor.Step = 3;
            await Task.Delay(600);
            App.Save(ew, F("editor-optionen.png"));
            ew.Close();

            var image = new JobEditorViewModel(null, "system", vm.Machine, vm.Jobs.Select(j => j.Name).ToList()) { ImageTarget = @"E:\Gimbo Backup" };
            var iw = Offscreen(new Views.JobEditorWindow(image));
            await Task.Delay(800);
            App.Save(iw, F("editor-system.png"));
            iw.Close();

            // Zurückholen, Rettung, Verlauf, Einstellungen
            win.ShowPage("restore");
            await Task.Delay(1500);
            App.Save(win, F("zurueckholen.png"));
            if (vm.Manifest is { } m && vm.RestoreJob is { } rj && vm.SelectedSnapshot is { } snap)
            {
                var disks = await vm.Machine.DisksAsync();
                var model = new Views.RestoreTargetModel(rj, snap, m, null, disks);
                var rw = Offscreen(new Views.RestoreWindow(model));
                await Task.Delay(700);
                App.Save(rw, F("wiederherstellen.png"));
                rw.Close();
            }
            win.ShowPage("rescue");
            await Task.Delay(1200);
            App.Save(win, F("rettung.png"));
            win.ShowPage("history");
            await Task.Delay(800);
            App.Save(win, F("verlauf.png"));
            win.ShowPage("settings");
            string[] tabs = ["einstellungen", "einstellungen-laeufe", "einstellungen-hinweise", "einstellungen-info"];
            for (int t = 0; t < tabs.Length; t++)
            {
                vm.SettingsTab = t;
                await Task.Delay(t == 0 ? 800 : 500);
                App.Save(win, F(tabs[t] + ".png"));
            }
            vm.SettingsTab = 1;
            // Breitbild (21:9) und schmales Fenster: die Spalte bleibt mittig und lesbar breit
            win.Width = 2400;
            win.Height = 1000;
            await Task.Delay(700);
            App.Save(win, F("einstellungen-breit.png"));
            win.Width = 1000;
            win.Height = 800;
            await Task.Delay(700);
            App.Save(win, F("einstellungen-schmal.png"));
            win.Width = 1440;
            win.Height = 900;
            vm.SettingsTab = 0;

            // Schmales Fenster
            win.Width = 1040;
            win.Height = 800;
            win.ShowPage("overview");
            await Task.Delay(900);
            App.Save(win, F("uebersicht-schmal.png"));
            win.Width = 1440;
            win.Height = 900;

            // Helles Design
            settings.Theme = ThemeChoice.Light;
            applyTheme();
            await Task.Delay(900);
            App.Save(win, F("uebersicht-hell.png"));
            win.ShowPage("jobs");
            await Task.Delay(800);
            App.Save(win, F("aufgaben-hell.png"));
            App.SaveElement(NoticeCard.Build(new Notice(NoticeKind.Done, L.T("Sicherung fertig", "Backup done"),
                L.T($"Windows-System: 3,2 GB neu gespeichert in {Fmt.Duration(TimeSpan.FromSeconds(412))}", $"Windows system: 3.2 GB newly stored in {Fmt.Duration(TimeSpan.FromSeconds(412))}")), _ => { }, () => { }),
                F("hinweis-fertig.png"));
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "FEHLER.txt"), ex.ToString());
        }
        finally
        {
            try { File.Delete(AppSettings.OverridePath!); } catch { }
            try { File.Delete(RunHistory.OverridePath!); } catch { }
            app.Shutdown();
        }
    }

    private static T Offscreen<T>(T w) where T : Window
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -32000;
        w.Top = -32000;
        w.ShowActivated = false;
        w.ShowInTaskbar = false;
        w.Show();
        return w;
    }
}

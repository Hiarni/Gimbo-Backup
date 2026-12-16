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

            // Berichte nur im Screenshot-Ordner (nicht unter Dokumente), dazu Beispielberichte älterer Läufe
            ReportWriter.FolderOverride = Path.Combine(folder, "_berichte");
            WriteSampleReports(vm, settings);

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
            var editor = new JobEditorViewModel(null, null, vm.Machine, vm.Jobs.Select(j => j.Job).ToList());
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

            var image = new JobEditorViewModel(null, "system", vm.Machine, vm.Jobs.Select(j => j.Job).ToList()) { ImageTarget = @"E:\Gimbo Backup" };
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
            win.ShowPage("reports");
            await Task.Delay(800);
            App.Save(win, F("berichte.png"));
            // ein Bericht zum Ansehen (für die README als Bild aus dem Browser)
            if (vm.Reports.FirstOrDefault(r => r.File.Kind == Core.Automation.ReportKind.Sync) is { } sample)
            {
                File.Copy(sample.File.Path, F("bericht-beispiel.html"), overwrite: true);
                // der Bericht im eigenen Fenster (mit Suche), sofern WebView2 da ist
                if (Views.ReportWindow.Available)
                {
                    try
                    {
                        // höchstens 40 s: zeichnet WebView2 auf einem Bau-Server nicht, fehlt nur dieses Bild
                        var rep = Offscreen(Views.ReportWindow.ForScreenshot(sample.File.Path));
                        async Task Take()
                        {
                            await rep.SearchForScreenshotAsync("galerie");
                            await rep.SaveScreenshotAsync(F("bericht-fenster.png"));
                        }
                        await Task.WhenAny(Take(), Task.Delay(40000));
                        rep.Close();
                    }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                }
            }
            win.ShowPage("settings");
            string[] tabs = ["einstellungen", "einstellungen-laeufe", "einstellungen-hinweise", "einstellungen-info"];
            for (int t = 0; t < tabs.Length; t++)
            {
                vm.SettingsTab = t;
                await Task.Delay(t == 0 ? 800 : 500);
                App.Save(win, F(tabs[t] + ".png"));
                if (t == 1)
                {
                    // weiter unten: Berichte und Ausnahmen
                    win.SettingsPage.WorkScroll.ScrollToEnd();
                    await Task.Delay(400);
                    App.Save(win, F("einstellungen-berichte.png"));
                    win.SettingsPage.WorkScroll.ScrollToTop();
                }
            }
            // Updates: ein gefundenes Update mit seinen Neuerungen und der eingebaute Changelog, aufgeklappt
            vm.SettingsTab = 3;
            var log = Views.SettingsView.LoadChangelog();
            vm.UpdateHighlightsTitle = L.T("Neuerungen in 9.9.9", "What's new in 9.9.9");
            vm.UpdateHighlights = log.Count > 0 ? log[0].Points : [];
            vm.UpdateAvailable = true;
            win.SettingsPage.ExpandChangelogForScreenshot();
            await Task.Delay(600);
            App.Save(win, F("einstellungen-aenderungen.png"));
            vm.UpdateAvailable = false;
            vm.UpdateHighlights = [];
            vm.SettingsTab = 1;
            // Breitbild (21:9) und schmales Fenster: die Spalte bleibt mittig und lesbar breit
            win.Width = 2400;
            win.Height = 1000;
            await Task.Delay(700);
            App.Save(win, F("einstellungen-breit.png"));
            // alle anderen Seiten im Breitbild: Inhalt bleibt in seiner Spalte und mittig
            foreach (var (page, name) in new[] { ("overview", "uebersicht"), ("jobs", "aufgaben"), ("history", "verlauf"), ("reports", "berichte"), ("restore", "zurueckholen"), ("rescue", "rettung") })
            {
                win.ShowPage(page);
                await Task.Delay(700);
                App.Save(win, F(name + "-breit.png"));
            }
            win.ShowPage("settings");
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
            // weitere Seiten im Hellen (zum Prüfen der Lesbarkeit)
            foreach (var (page, name) in new[] { ("history", "verlauf-hell"), ("reports", "berichte-hell"), ("settings", "einstellungen-hell") })
            {
                if (page == "settings") vm.SettingsTab = 1;
                win.ShowPage(page);
                await Task.Delay(700);
                App.Save(win, F(name + ".png"));
            }
            vm.SettingsTab = 0;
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
            try { Directory.Delete(Path.Combine(folder, "_berichte"), recursive: true); } catch { }
            ReportWriter.FolderOverride = null;
            try { File.Delete(AppSettings.OverridePath!); } catch { }
            try { File.Delete(RunHistory.OverridePath!); } catch { }
            app.Shutdown();
        }
    }

    /// <summary>Berichte zu einigen älteren Läufen des Beispiel-Verlaufs (Datum wie der Lauf), damit die Seite „Berichte“ gefüllt ist.</summary>
    private static void WriteSampleReports(MainViewModel vm, AppSettings settings)
    {
        int seed = 1;
        vm.AttachDemoReports(9, r =>
        {
            var job = vm.Jobs.FirstOrDefault(j => j.Id == r.JobId)?.Job;
            if (job == null) return null;
            var journal = new RunJournal();
            if (job.Kind == JobKind.Image)
                journal.Image = Demo.Executor.ImageSample(r.BytesTotal, r.BytesWritten, Path.Combine(job.Image.Target, "Gimbo Backup"), r.Start.ToString("yyyyMMdd-HHmmss"));
            else if (r.Outcome != RunOutcome.Failed)
                Demo.Executor.FillSync(journal, job, (int)Math.Max(r.Files, 16), seed++, withException: seed % 3 == 0, bytes: r.BytesWritten);
            string file = ReportWriter.Write(job, r, journal, settings);
            File.SetLastWriteTime(file, r.Start + r.Duration);
            return file;
        });
        vm.LoadReports();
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

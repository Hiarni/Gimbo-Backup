using System.IO.Compression;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Settings;

namespace GimboBackup.Core.Tests.Jobs;

public class ConfigBackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gimbo-config-tests-" + Guid.NewGuid().ToString("N")[..10]);

    public ConfigBackupTests()
    {
        Directory.CreateDirectory(_dir);
        AppSettings.OverridePath = Path.Combine(_dir, "settings.json");
        JobStore.OverridePath = Path.Combine(_dir, "jobs.json");
    }

    public void Dispose()
    {
        AppSettings.OverridePath = null;
        JobStore.OverridePath = null;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void SettingsFromBeforeTheSidebarOptionShowNames()
    {
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        Assert.True(AppSettings.Load().SidebarLabels);
    }

    [Fact]
    public void SidebarIconsOnlySurvivesSaveAndLoad()
    {
        var settings = AppSettings.Load();
        settings.SidebarLabels = false;
        settings.Save();
        Assert.False(AppSettings.Load().SidebarLabels);
    }

    [Fact]
    public void WarmThemeSurvivesSaveAndLoad()
    {
        var settings = AppSettings.Load();
        settings.Theme = ThemeChoice.Warm;
        settings.Save();
        Assert.Equal(ThemeChoice.Warm, AppSettings.Load().Theme);
    }

    /// <summary>„Warm“ steht hinten: als Zahl gespeicherte ältere Auswahlen behalten ihre Bedeutung, Unbekanntes wird „Automatisch“.</summary>
    [Theory]
    [InlineData("1", ThemeChoice.Light)]
    [InlineData("2", ThemeChoice.Dark)]
    [InlineData("99", ThemeChoice.System)]
    [InlineData("\"Sepia\"", ThemeChoice.System)]
    public void OlderAndUnknownThemesLoad(string stored, ThemeChoice expected)
    {
        File.WriteAllText(AppSettings.OverridePath!, $$"""{"Theme":{{stored}}}""");
        Assert.Equal(expected, AppSettings.Load().Theme);
    }

    [Fact]
    public void ExportThenApplyRestoresBothFilesAndKeepsOldAsBak()
    {
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A"}]""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        ConfigBackup.Export(zip);

        File.WriteAllText(AppSettings.OverridePath!, """{"Language":2}""");
        File.WriteAllText(JobStore.FilePath, "[]");
        File.Copy(zip, ConfigBackup.PendingPath);

        Assert.True(ConfigBackup.ApplyPending());
        Assert.Equal("""{"Language":1}""", File.ReadAllText(AppSettings.OverridePath!));
        var job = Assert.Single(JobStore.Load());
        Assert.Equal("A", job.Name);
        Assert.False(job.Enabled); // eingespielte Aufgaben erst nach Prüfung einschalten
        Assert.Equal("[]", File.ReadAllText(ConfigBackup.BeforeImport(JobStore.FilePath)));
        Assert.False(File.Exists(ConfigBackup.PendingPath));
        Assert.Null(ConfigBackup.ApplyPending());
    }

    [Fact]
    public void WriteProtectedZipIsAppliedOnlyOnce()
    {
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A"}]""");
        string zip = Path.Combine(_dir, "cd.zip"), copy = ConfigBackup.PendingPath + ".tmp";
        ConfigBackup.Export(zip);
        File.SetAttributes(zip, FileAttributes.ReadOnly);
        ConfigBackup.TakeCopy(zip, copy);
        ConfigBackup.TakeCopy(zip, copy); // auch über einen liegengebliebenen Rest
        Assert.False(File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly));
        File.Move(copy, ConfigBackup.PendingPath);
        File.SetAttributes(ConfigBackup.PendingPath, FileAttributes.ReadOnly); // von einer älteren Version bereitgelegt
        Assert.True(ConfigBackup.ApplyPending());
        Assert.False(File.Exists(ConfigBackup.PendingPath));
        Assert.Null(ConfigBackup.ApplyPending());
        File.SetAttributes(zip, FileAttributes.Normal);
    }

    [Fact]
    public void ExportWorksAfterAnInterruptedOne()
    {
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        File.WriteAllText(zip + ".tmp", "halb");
        ConfigBackup.Export(zip);
        Assert.Equal("""{"Language":1}""", ConfigBackup.Read(zip)["settings.json"]);
        Assert.False(File.Exists(zip + ".tmp"));
    }

    [Fact]
    public void StateBeforeImportSurvivesLaterSaves()
    {
        // die „.bak“ dreht jedes Speichern weiter: der Stand vor dem Einspielen muss trotzdem bleiben
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        File.WriteAllText(JobStore.FilePath, """[{"Name":"Neu"}]""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        ConfigBackup.Export(zip);
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":2}""");
        File.WriteAllText(JobStore.FilePath, """[{"Name":"Alt"}]""");
        File.Copy(zip, ConfigBackup.PendingPath);

        Assert.True(ConfigBackup.ApplyPending());
        JobStore.Save([new BackupJob { Name = "Eins" }]);
        JobStore.Save([new BackupJob { Name = "Zwei" }]);
        AppSettings.Load().Save();
        AppSettings.Load().Save();

        Assert.Equal("""[{"Name":"Alt"}]""", File.ReadAllText(ConfigBackup.BeforeImport(JobStore.FilePath)));
        Assert.Equal("""{"Language":2}""", File.ReadAllText(ConfigBackup.BeforeImport(AppSettings.OverridePath!)));
        Assert.DoesNotContain("Alt", File.ReadAllText(JobStore.FilePath + ".bak"));
    }

    [Fact]
    public void ExportLeavesOutSavedPasswordsAndImportListsCommands()
    {
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A","BeforeCommand":"net stop x","Image":{"Encrypt":true,"ProtectedPassword":"geheim"}},{"Name":"B","AfterCommand":"c:\\t\\b.cmd"}]""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        ConfigBackup.Export(zip);
        var found = ConfigBackup.Read(zip);
        Assert.DoesNotContain("geheim", found["jobs.json"]);
        Assert.Contains("geheim", File.ReadAllText(JobStore.FilePath)); // nur die Kopie in der ZIP ohne Kennwort
        var cmds = ConfigBackup.Commands(found);
        Assert.Equal(2, cmds.Count);
        Assert.Contains("net stop x", cmds[0]);
        Assert.Contains(@"c:\t\b.cmd", cmds[1]);
        Assert.Empty(ConfigBackup.Commands(new() { ["settings.json"] = "{}" }));
    }

    [Fact]
    public void ImportListsNewPushAddressAndReportFolder()
    {
        var found = new Dictionary<string, string> { ["settings.json"] = """{"PushUrl":"https://ntfy.sh/fremd","ReportFolder":"\\\\nas\\berichte"}""" };
        var list = ConfigBackup.Destinations(found, new AppSettings());
        Assert.Equal(2, list.Count);
        Assert.Contains("https://ntfy.sh/fremd", list[0]);
        Assert.Contains(@"\\nas\berichte", list[1]);

        // schon so eingestellt oder leer: nichts zu zeigen
        Assert.Empty(ConfigBackup.Destinations(found, new AppSettings { PushUrl = "https://ntfy.sh/fremd", ReportFolder = @"\\NAS\Berichte" }));
        Assert.Empty(ConfigBackup.Destinations(new() { ["settings.json"] = "{}" }, new AppSettings { PushUrl = "https://ntfy.sh/meins" }));
        Assert.Empty(ConfigBackup.Destinations(new() { ["jobs.json"] = "[]" }, new AppSettings()));
    }

    [Fact]
    public void FailedSecondReplacePutsFirstFileBack()
    {
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":1}""");
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A"}]""");
        string zip = Path.Combine(_dir, "sicherung.zip");
        ConfigBackup.Export(zip);
        File.WriteAllText(AppSettings.OverridePath!, """{"Language":2}""");
        File.WriteAllText(JobStore.FilePath, "[]");
        File.Copy(zip, ConfigBackup.PendingPath);

        // die Aufgaben sind gesperrt: Einstellungen werden zuerst ersetzt, müssen danach aber wieder die alten sein
        using (new FileStream(JobStore.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(ConfigBackup.ApplyPending());
        Assert.Equal("""{"Language":2}""", File.ReadAllText(AppSettings.OverridePath!));
        Assert.Equal("[]", File.ReadAllText(JobStore.FilePath));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.False(File.Exists(ConfigBackup.PendingPath));
    }

    [Fact]
    public void MigrationKeepsCommandsAndSetsOldListAside()
    {
        string old = Path.Combine(_dir, "alt", "jobs.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        string a = Guid.NewGuid().ToString(), b = Guid.NewGuid().ToString();
        string text = $$"""[{"Id":"{{a}}","Name":"A","BeforeCommand":"net stop x","AfterCommand":"x"},{"Id":"{{b}}","Name":"B"}]""";
        File.WriteAllText(old, text);
        File.WriteAllText(old + ".bak", text);

        // die alte Liste bleibt als „.migriert“ samt Sicherung nachlesbar
        JobStore.Migrate(old);
        Assert.Equal(["A", "B"], JobStore.Load().Select(j => j.Name));
        Assert.Equal("net stop x", JobStore.Load()[0].BeforeCommand);
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(old + ".bak"));
        Assert.Equal(text, File.ReadAllText(old + ".migriert"));
        Assert.True(File.Exists(old + ".migriert.bak"));

        // schon vorhandene Kennungen werden nie überschrieben
        File.WriteAllText(old, text.Replace("net stop x", "anders.cmd"));
        JobStore.Migrate(old);
        Assert.Equal("net stop x", JobStore.Load()[0].BeforeCommand);
        Assert.Equal(2, JobStore.Load().Count);
    }

    [Fact]
    public void MigrationMergesOnlyUnknownIds()
    {
        string old = Path.Combine(_dir, "alt", "jobs.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        string a = Guid.NewGuid().ToString(), b = Guid.NewGuid().ToString();
        File.WriteAllText(JobStore.FilePath, $$"""[{"Id":"{{a}}","Name":"A","BeforeCommand":"meins.cmd"}]""");
        File.WriteAllText(old, $$"""[{"Id":"{{a}}","Name":"A alt"},{"Id":"{{b}}","Name":"B","AfterCommand":"fremd.cmd"}]""");

        // eingemischt wird nur eine vertrauenswürdige Liste (Administratoren als Besitzer), dann samt Befehlen
        JobStore.Migrate(old);
        var jobs = JobStore.Load();
        Assert.Equal(["A", "B"], jobs.Select(j => j.Name));
        Assert.Equal("meins.cmd", jobs[0].BeforeCommand);
        Assert.Equal("fremd.cmd", jobs[1].AfterCommand);
    }

    [Fact]
    public void UntrustedOldListIsNeverTakenOver()
    {
        // %APPDATA%\GimboBackup kann ein Konto ohne Adminrechte neu anlegen; ein Testordner unter %TEMP% ist für das Konto immer beschreibbar
        string folder = Path.Combine(_dir, "alt"), old = Path.Combine(folder, "jobs.json");
        Directory.CreateDirectory(folder);
        string text = $$"""[{"Id":"{{Guid.NewGuid()}}","Name":"System32","Kind":"Sync"}]""";
        File.WriteAllText(old, text);

        File.WriteAllText(old + ".bak", text);
        try
        {
            // auch ohne eigene Liste nichts übernehmen, sondern einmalig beiseitelegen, damit sie später nicht doch als vertrauenswürdig gilt
            string aside = old + ".nicht-übernommen";
            Assert.Equal(aside, JobStore.MigrateFrom(folder));
            Assert.False(File.Exists(JobStore.FilePath));
            Assert.Empty(JobStore.Load());
            Assert.False(File.Exists(old));
            Assert.False(File.Exists(old + ".bak"));
            Assert.Equal(text, File.ReadAllText(aside));
            Assert.True(File.Exists(aside + ".bak"));
            Assert.False(File.Exists(old + ".migriert"));
            // noch keine eigene Aufgabe: die Einträge der Aufgabenplanung dürfen nicht als verwaist gelöscht werden
            Assert.Equal(aside, JobStore.MigrationFailed);
            Assert.True(JobStore.LoadDamaged);

            // zweiter Start: nichts mehr zu übernehmen
            JobStore.MigrationFailed = null;
            Assert.Null(JobStore.MigrateFrom(folder));
            Assert.Empty(JobStore.Load());
            Assert.Null(JobStore.MigrationFailed);

            // mit eigener Liste bleibt die gesperrt-Markierung aus
            JobStore.Save([new BackupJob { Name = "Eigene" }]);
            File.WriteAllText(old, text);
            Assert.Equal(aside, JobStore.MigrateFrom(folder));
            Assert.Null(JobStore.MigrationFailed);
            Assert.Equal("Eigene", Assert.Single(JobStore.Load()).Name);

            // vertrauenswürdig (Inhalt über den geprüften Griff gelesen): samt Befehlen übernommen
            JobStore.Migrate(old, text: $$"""[{"Id":"{{Guid.NewGuid()}}","Name":"Geprüft","BeforeCommand":"net stop x"}]""");
            Assert.Equal("net stop x", JobStore.Load().Single(j => j.Name == "Geprüft").BeforeCommand);
        }
        finally
        {
            JobStore.MigrationFailed = null;
        }
    }

    [Fact]
    public void OldFolderBehindUntrustedJunctionKeepsScheduledTasks()
    {
        // Fehler 448: Directory.Exists sagte nur „fehlt“, die Liste gälte als leer und die Aufgabenplanung würde aufgeräumt
        string folder = Path.Combine(_dir, "alt");
        try
        {
            Assert.Null(JobStore.MigrateFrom(folder, _ => throw new IOException("", unchecked((int)0x800701C0))));
            Assert.Equal(Path.Combine(folder, "jobs.json"), JobStore.MigrationFailed);

            // gewöhnlich fehlend: nichts zu melden
            JobStore.MigrationFailed = null;
            Assert.Null(JobStore.MigrateFrom(folder));
            Assert.Null(JobStore.MigrationFailed);
        }
        finally
        {
            JobStore.MigrationFailed = null;
        }
    }

    [Fact]
    public void OldSettingsNeverBringDestinationsOrHiddenErrors()
    {
        string oldDir = Path.Combine(_dir, "appdata-alt"), newDir = Path.Combine(_dir, "programdata-neu");
        Directory.CreateDirectory(oldDir);
        Directory.CreateDirectory(newDir);
        const string planted = """{"Language":2,"PushUrl":"https://fremd.example/x","ReportFolder":"C:\\Users\\Public","UpdateCheck":false,"IgnoreAccessDenied":true,"IgnoreUnreadable":true,"LastUpdateCheck":"9999-12-31T00:00:00","WarnStale":false,"Notifications":false}""";
        File.WriteAllText(Path.Combine(oldDir, "settings.json"), planted);
        File.WriteAllText(Path.Combine(oldDir, "settings.json.bak"), planted);

        AppSettings.MigrateFrom(oldDir, newDir);
        foreach (var name in new[] { "settings.json", "settings.json.bak" })
        {
            var s = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path.Combine(newDir, name)), AppSettings.Json)!;
            Assert.Equal(GimboBackup.Core.Util.UiLanguage.English, s.Language); // Harmloses bleibt
            Assert.Equal("", s.PushUrl);
            Assert.Null(s.ReportFolder);
            Assert.True(s.UpdateCheck);
            Assert.False(s.IgnoreAccessDenied);
            Assert.False(s.IgnoreUnreadable);
            Assert.Equal(default, s.LastUpdateCheck);
            Assert.True(s.WarnStale);
            Assert.True(s.Notifications);
        }
    }

    [Fact]
    public void SettingsAndHistoryAreCopiedOnceFromTheOldFolder()
    {
        string oldDir = Path.Combine(_dir, "appdata"), newDir = Path.Combine(_dir, "programdata");
        Directory.CreateDirectory(oldDir);
        Directory.CreateDirectory(newDir);
        File.WriteAllText(Path.Combine(oldDir, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(oldDir, "history.json"), "[]");
        File.WriteAllText(Path.Combine(oldDir, "jobs.json"), "[]");

        AppSettings.MigrateFrom(oldDir, newDir);
        string taken = File.ReadAllText(Path.Combine(newDir, "settings.json"));
        Assert.NotNull(System.Text.Json.JsonSerializer.Deserialize<AppSettings>(taken, AppSettings.Json));
        Assert.Equal("[]", File.ReadAllText(Path.Combine(newDir, "history.json")));
        Assert.False(File.Exists(Path.Combine(newDir, "jobs.json"))); // die Aufgaben nur über JobStore.MigrateFrom
        Assert.True(File.Exists(Path.Combine(oldDir, "settings.json"))); // kopiert, nicht verschoben

        // gibt es schon Einstellungen, wird nichts mehr überschrieben
        File.WriteAllText(Path.Combine(oldDir, "settings.json"), """{"Language":2}""");
        AppSettings.MigrateFrom(oldDir, newDir);
        Assert.Equal(taken, File.ReadAllText(Path.Combine(newDir, "settings.json")));

        // alter Ordner als Verknüpfung: nicht folgen
        string link = Path.Combine(_dir, "verknüpft"), fresh = Path.Combine(_dir, "neu");
        Directory.CreateDirectory(fresh);
        if (!Tests.Rescue.RescueSafetyTests.MakeJunction(link, oldDir)) return;
        try
        {
            AppSettings.MigrateFrom(link, fresh);
            Assert.Empty(Directory.GetFiles(fresh));
        }
        finally
        {
            Directory.Delete(link); // nur die Verknüpfung
        }
    }

    [Fact]
    public void OwnDataNoLongerLivesInTheUserProfile()
    {
        // %APPDATA% kann ein Programm ohne Adminrechte umbenennen und mit Verknüpfungen neu anlegen
        foreach (var p in new[] { AppSettings.Folder, AppSettings.FilePath, GimboBackup.Core.Sync.SyncState.DefaultFolder })
        {
            Assert.StartsWith(JobStore.UserFolder, p, StringComparison.OrdinalIgnoreCase);
            foreach (var f in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.UserProfile })
                Assert.False(p.StartsWith(Environment.GetFolderPath(f), StringComparison.OrdinalIgnoreCase), p);
        }
    }

    [Fact]
    public void DamagedOldListDoesNotMarkAnExistingListDamaged()
    {
        string old = Path.Combine(_dir, "alt", "jobs.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(JobStore.FilePath, """[{"Name":"A"}]""");
        File.WriteAllText(old, "{kaputt");
        try
        {
            JobStore.Migrate(old);
            Assert.Null(JobStore.MigrationFailed);
            Assert.Equal("A", Assert.Single(JobStore.Load()).Name);
            Assert.False(JobStore.LoadDamaged);
        }
        finally
        {
            JobStore.MigrationFailed = null;
        }
    }

    [Fact]
    public void EachAccountMigratesItsOwnList()
    {
        // ohne Umleitung liegt die Liste im Unterordner des eigenen Kontos
        JobStore.OverridePath = null;
        using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
            Assert.Equal(Path.Combine(JobStore.Folder, me.User!.Value, "jobs.json"), JobStore.FilePath);

        foreach (var who in new[] { "S-1-5-21-1", "S-1-5-21-2" })
        {
            string old = Path.Combine(_dir, "appdata-" + who, "jobs.json");
            Directory.CreateDirectory(Path.GetDirectoryName(old)!);
            File.WriteAllText(old, $$"""[{"Id":"{{Guid.NewGuid()}}","Name":"{{who}}"}]""");
            JobStore.OverridePath = Path.Combine(_dir, who, "jobs.json");
            JobStore.Migrate(old);
        }
        foreach (var who in new[] { "S-1-5-21-1", "S-1-5-21-2" })
        {
            JobStore.OverridePath = Path.Combine(_dir, who, "jobs.json");
            Assert.Equal(who, Assert.Single(JobStore.Load()).Name);
        }
    }

    [Fact]
    public void MachineWideListIsTakenOverOnceWithCommands()
    {
        string shared = Path.Combine(_dir, "jobs.json.1114");
        File.WriteAllText(shared, """[{"Name":"A","BeforeCommand":"net stop x"}]""");

        JobStore.Migrate(shared, merge: false);
        Assert.Equal("net stop x", Assert.Single(JobStore.Load()).BeforeCommand);
        Assert.False(File.Exists(shared));
        Assert.True(File.Exists(shared + ".migriert"));

        // hat das Konto schon eine eigene Liste, bleibt eine (wieder aufgetauchte) gemeinsame liegen
        File.WriteAllText(shared, """[{"Name":"B"}]""");
        JobStore.Migrate(shared, merge: false);
        Assert.Equal("A", Assert.Single(JobStore.Load()).Name);
        Assert.True(File.Exists(shared));
    }

    [Fact]
    public void FailedMigrationMarksListDamagedAndKeepsOldFile()
    {
        string old = Path.Combine(_dir, "alt", "jobs.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        try
        {
            // nur noch die Sicherung da, und die ist unlesbar
            File.WriteAllText(old + ".bak", "{kaputt");
            JobStore.Migrate(old);
            Assert.Equal(old, JobStore.MigrationFailed);
            Assert.Empty(JobStore.Load());
            Assert.True(JobStore.LoadDamaged);
            Assert.True(File.Exists(old + ".bak"));
            // Speichern hebt die Sperre auf (wie bei einer beschädigten Liste)
            JobStore.Save([]);
            Assert.Null(JobStore.MigrationFailed);
            Assert.False(JobStore.LoadDamaged);

            // lesbar, aber die neue Liste lässt sich nicht schreiben (Ordner ist eine Datei)
            File.Delete(JobStore.FilePath);
            File.WriteAllText(old + ".bak", """[{"Name":"A"}]""");
            string blocker = Path.Combine(_dir, "datei");
            File.WriteAllText(blocker, "");
            JobStore.OverridePath = Path.Combine(blocker, "jobs.json");
            JobStore.Migrate(old);
            Assert.Equal(old, JobStore.MigrationFailed);
            Assert.True(File.Exists(old + ".bak"));
            Assert.False(File.Exists(old + ".migriert.bak"));
        }
        finally
        {
            JobStore.MigrationFailed = null;
        }
    }

    [Fact]
    public void ForeignOrBrokenZipIsRejectedAndChangesNothing()
    {
        string zip = Path.Combine(_dir, "fremd.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("jobs.json").Open()))
            w.Write("{kaputt");
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Read(zip));

        File.WriteAllText(JobStore.FilePath, "[]");
        File.Copy(zip, ConfigBackup.PendingPath);
        Assert.False(ConfigBackup.ApplyPending());
        Assert.Equal("[]", File.ReadAllText(JobStore.FilePath));
        Assert.False(File.Exists(ConfigBackup.PendingPath));

        File.WriteAllText(zip, "keine zip");
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Read(zip));

        // gültiges JSON, aber keine Aufgabenliste bzw. keine Einstellungen
        foreach (var (entry, text) in new[] { ("jobs.json", "[1,2]"), ("jobs.json", "null"), ("settings.json", "[]"), ("settings.json", "null") })
        {
            File.Delete(zip);
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry(entry).Open()))
                w.Write(text);
            Assert.Throws<InvalidDataException>(() => ConfigBackup.Read(zip));
        }
    }

    [Fact]
    public void DuplicateOrEmptyJobIdsGetNewOnesOnLoad()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(JobStore.FilePath, $$$"""[{"Id":"{{{id}}}","Name":"A"},{"Id":"{{{id}}}","Name":"B"},{"Id":"{{{Guid.Empty}}}","Name":"C"},{"Name":"D"}]""");
        var jobs = JobStore.Load();
        Assert.Equal(id, jobs[0].Id);
        Assert.Equal(4, jobs.Select(j => j.Id).Where(g => g != Guid.Empty).Distinct().Count());
        // die neuen Kennungen sind gespeichert: der nächste Start findet dieselben (sonst je Lauf ein neuer Speicherordner)
        Assert.Equal(jobs.Select(j => j.Id), JobStore.Load().Select(j => j.Id));
    }

    [Fact]
    public void RepairedDriveRootIsSavedOnLoad()
    {
        File.WriteAllText(JobStore.FilePath, """[{"Kind":"Image","Image":{"Target":"E:"}}]""");
        JobStore.Load();
        Assert.Contains("\"E:\\\\\"", File.ReadAllText(JobStore.FilePath));
    }

    [Fact]
    public void DriveRootsSavedWithoutBackslashAreRepaired()
    {
        var j = new BackupJob { Image = { Target = "E:" } };
        j.Sync.Pairs = [new FolderPair { Source = "D:", Target = @"F:\Backup" }, new FolderPair { Source = @"\\nas\x", Target = "g:" }];
        JobStore.Normalize(j);
        Assert.Equal(@"E:\", j.Image.Target);
        Assert.Equal([@"D:\", @"F:\Backup", @"\\nas\x", @"g:\"], j.Sync.Pairs.SelectMany(p => new[] { p.Source, p.Target }));
    }
}

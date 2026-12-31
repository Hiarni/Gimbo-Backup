using System.Text.Json;
using System.Text.Json.Serialization;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Settings;

// Nur in der App (nicht in der Rettungsumgebung): JSON per Reflection ist hier in Ordnung.
#pragma warning disable IL2026, IL3050

namespace GimboBackup.Core.Jobs;

/// <summary>Nur Administratoren und SYSTEM dürfen die Datei ändern: die Befehle davor und danach laufen mit vollen Rechten.</summary>
public static class JobStore
{
    private static readonly object Lock = new();

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        // ein unbekannter Wert (Handbearbeitung, ältere Version) macht nicht die ganze Datei unlesbar, Normalize setzt ihn sicher
        Converters = { new TolerantEnumConverter() },
    };

    public static string? OverridePath { get; set; }

    /// <summary>Beim Start mit <see cref="Rescue.SecureFolder.AdminOnlyBelow"/> abgesichert.</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GimboBackup");

    private static readonly string Sid = CurrentSid();

    private static string CurrentSid()
    {
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        return me.User!.Value;
    }

    /// <summary>Je Konto (SID): eine gemeinsame Liste ließe ein Konto die Einträge der Aufgabenplanung des anderen löschen.</summary>
    public static string UserFolder => Path.Combine(Folder, Sid);

    public static string FilePath => OverridePath ?? Path.Combine(UserFolder, "jobs.json");

    /// <summary>Alte Liste nicht übernehmbar und noch keine eigene: sie bleibt liegen, und die Liste gilt bis zum Speichern als beschädigt, damit die Einträge der Aufgabenplanung bleiben.</summary>
    public static string? MigrationFailed { get; internal set; }

    /// <summary>Nur übernehmen, wenn Ordner und Datei allein Administratoren ändern dürfen (die Aufgaben laufen erhöht); eine andere Liste wird als „jobs.json.nicht-übernommen“ beiseitegelegt (Rückgabe: ihr Pfad), sonst gälte sie später doch als vertrauenswürdig.</summary>
    public static string? MigrateFrom(string oldFolder) => MigrateFrom(oldFolder, File.GetAttributes);

    internal static string? MigrateFrom(string oldFolder, Func<string, FileAttributes> attributes)
    {
        string old = Path.Combine(oldFolder, "jobs.json");
        FileAttributes attr;
        try { attr = attributes(oldFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Directory.Exists hieße bei jedem Fehler „fehlt“: hinter einer Junction eines normalen Kontos (Fehler 448) liegt die alte Liste womöglich noch
            if (Runs.Problems.CodeOf(ex) == Util.RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT)
                lock (Lock)
                    if (SafeFile.Load(FilePath, Parse, out _) is not { Count: > 0 }) MigrationFailed = old;
            return null;
        }
        string? text = null;
        try
        {
            if ((attr & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory
                || (!File.Exists(old) && !File.Exists(SafeFile.BackupOf(old)))) return null;
            text = ReadIfTrusted(oldFolder, old);
        }
        catch (Exception)
        {
            // Besitzer oder Rechte nicht lesbar: wie eine fremde Liste behandeln
        }
        if (text != null)
        {
            Migrate(old, text: text);
            return null;
        }
        string aside = old + ".nicht-übernommen";
        try
        {
            // nur umbenennen: folgt keiner Verknüpfung (eine verknüpfte Datei wird selbst umbenannt)
            foreach (var (from, to) in new[] { (old, aside), (SafeFile.BackupOf(old), SafeFile.BackupOf(aside)) })
                if (File.Exists(from)) File.Move(from, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            aside = old;
        }
        lock (Lock)
            if (SafeFile.Load(FilePath, Parse, out _) is not { Count: > 0 }) MigrationFailed = aside;
        return aside;
    }

    /// <summary>Rechte, Ort und Inhalt über denselben Griff (FileShare.Read sperrt Ersetzen und Umbenennen): zwischen Prüfen und Lesen lässt sich nichts tauschen.</summary>
    private static string? ReadIfTrusted(string oldFolder, string old)
    {
        const System.Security.AccessControl.AccessControlSections acl = System.Security.AccessControl.AccessControlSections.Owner
                                                                        | System.Security.AccessControl.AccessControlSections.Access;
        if (Rescue.SecureFolder.Writable(new DirectoryInfo(oldFolder).GetAccessControl(acl), Rescue.SecureFolder.Change)) return null;
        using var fs = new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Rescue.SecureFolder.Writable(fs.GetAccessControl(), Rescue.SecureFolder.Change)
            || Util.RedirectionGuard.FinalDirectory(oldFolder) is not { } real || !Util.RedirectionGuard.DirectlyIn(fs.SafeFileHandle, real))
            return null;
        using var r = new StreamReader(fs);
        return r.ReadToEnd();
    }

    /// <summary>Gemeinsame Liste aller Konten am alten Ort: das erste Konto ohne eigene übernimmt sie, samt Befehlen (erhöht geschrieben).</summary>
    // shortcut: starten zwei Konten im selben Augenblick zum ersten Mal nach dem Update, können beide sie übernehmen; erst bei Meldungen absichern
    public static void MigrateMachineWide() => Migrate(Path.Combine(Folder, "jobs.json"), merge: false);

    /// <summary>Mit merge nur Aufgaben mit unbekannter Kennung anhängen; die alte Datei wird als „.migriert“ beiseitegelegt.</summary>
    /// <param name="text">Schon gelesener Inhalt (dann ohne .bak).</param>
    internal static void Migrate(string oldFile, bool merge = true, string? text = null)
    {
        lock (Lock)
        {
            // beschädigt nur, solange es keine eigene gibt: sonst bliebe sie es bei jedem Start, und die Aufgabenplanung würde nie mehr abgeglichen
            bool own = false;
            try
            {
                var list = SafeFile.Load(FilePath, Parse, out bool damaged);
                own = list != null;
                // eigene Liste unlesbar: nichts darüberschreiben (Load meldet sie als beschädigt)
                if (damaged || (own && !merge)) return;
                bool oldDamaged = false;
                var old = text == null ? SafeFile.Load(oldFile, Parse, out oldDamaged) : TryParse(text, out oldDamaged);
                if (old == null)
                {
                    if (oldDamaged && !own) MigrationFailed = oldFile;
                    return;
                }
                list ??= new();
                list.RemoveAll(j => j is null);
                var ids = list.Select(j => j.Id).ToHashSet();
                list.AddRange(old.Where(j => j is not null && !ids.Contains(j.Id)));
                SafeFile.Write(FilePath, Serialize(list));
                string moved = oldFile + ".migriert";
                foreach (var (from, to) in new[] { (oldFile, moved), (SafeFile.BackupOf(oldFile), SafeFile.BackupOf(moved)) })
                    try { if (File.Exists(from)) File.Move(from, to, overwrite: true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // die neue Liste ließ sich nicht schreiben: die alte bleibt liegen (beim nächsten Start neuer Versuch)
                if (!own) MigrationFailed = oldFile;
            }
        }
    }

    private static List<BackupJob>? Parse(string text) => JsonSerializer.Deserialize<List<BackupJob>>(text, Json);

    private static List<BackupJob>? TryParse(string text, out bool damaged)
    {
        List<BackupJob>? list = null;
        try { list = Parse(text); }
        catch (JsonException) { }
        damaged = list == null;
        return list;
    }

    /// <summary>Datei da, aber unlesbar: beim Speichern beiseitelegen statt überschreiben.</summary>
    public static bool LoadDamaged { get; private set; }

    public static List<BackupJob> Load()
    {
        lock (Lock)
        {
            var list = SafeFile.Load(FilePath, Parse, out bool damaged);
            LoadDamaged = damaged || MigrationFailed != null;
            if (list == null) return new();
            list.RemoveAll(j => j is null);
            bool repaired = list.Any(j => IsBareDrive(j.Image?.Target) || j.Sync?.Pairs?.Any(p => IsBareDrive(p?.Source) || IsBareDrive(p?.Target)) == true);
            foreach (var j in list) Normalize(j);
            // doppelte oder leere Kennung (Handbearbeitung, kopierter Eintrag): sonst träfen Lauf, Verlauf und Aufgabenplanung beide
            var ids = new HashSet<Guid>();
            foreach (var j in list)
                if (j.Id == Guid.Empty || !ids.Add(j.Id))
                {
                    ids.Add(j.Id = Guid.NewGuid());
                    repaired = true;
                }
            // Reparatur gleich speichern: sonst bekäme die Aufgabe bei jedem Start eine neue Kennung (und einen neuen Speicherordner)
            if (repaired) Save(list);
            return list;
        }
    }

    /// <summary>Nur lesend: die eigene Liste und die aller anderen Konten (je SID-Ordner). unreadable: die erste nicht ganz lesbare Liste.</summary>
    public static List<BackupJob> LoadAllAccounts(out string? unreadable)
    {
        var all = Load();
        unreadable = LoadDamaged ? MigrationFailed ?? FilePath : null;
        if (OverridePath != null) return all;
        all.AddRange(LoadOtherAccounts(Folder, UserFolder, ref unreadable));
        return all;
    }

    internal static List<BackupJob> LoadOtherAccounts(string folder, string own, ref string? unreadable)
    {
        var all = new List<BackupJob>();
        IEnumerable<string> dirs;
        try { dirs = Directory.GetDirectories(folder, "S-1-*"); }
        catch (DirectoryNotFoundException) { return all; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unreadable ??= folder; return all; }
        foreach (var dir in dirs)
        {
            if (string.Equals(dir.TrimEnd('\\'), own.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
            string file = Path.Combine(dir, "jobs.json");
            try
            {
                var list = SafeFile.Load(file, Parse, out bool d);
                if (d) unreadable ??= file;
                if (list == null) continue;
                foreach (var j in list.Where(j => j != null))
                {
                    Normalize(j);
                    all.Add(j);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { unreadable ??= file; }
        }
        return all;
    }

    public static void Save(IEnumerable<BackupJob> jobs)
    {
        if (AppSettings.SavingPaused) return;
        lock (Lock)
        {
            if (LoadDamaged)
            {
                SafeFile.KeepDamaged(FilePath);
                LoadDamaged = false;
                MigrationFailed = null;
            }
            SafeFile.Write(FilePath, Serialize(jobs));
        }
    }

    public static string Serialize(IEnumerable<BackupJob> jobs) => JsonSerializer.Serialize(jobs.ToList(), Json);

    public static BackupJob Clone(BackupJob j) =>
        JsonSerializer.Deserialize<BackupJob>(JsonSerializer.Serialize(j, Json), Json)!;

    public static void Normalize(BackupJob j)
    {
        j.Name ??= "";
        // unbekannte Art oder Quelle (neuere Version): ausschalten statt mit geratenen Einstellungen laufen
        if (!Enum.IsDefined(j.Kind))
        {
            j.Kind = JobKind.Sync;
            j.Enabled = false;
        }
        if (j.LastOutcome is { } lo && !Enum.IsDefined(lo)) j.LastOutcome = null;
        j.Schedule ??= new JobSchedule();
        j.BeforeCommand ??= "";
        j.AfterCommand ??= "";
        j.LastSummary ??= "";
        // beide Teile immer gültig halten (die Datei kann von Hand geändert oder älter sein)
        j.Sync ??= new SyncSettings();
        j.Sync.Pairs ??= new();
        j.Sync.Pairs.RemoveAll(p => p is null);
        foreach (var p in j.Sync.Pairs) (p.Source, p.Target) = (DriveRoot(p.Source), DriveRoot(p.Target));
        j.Sync.Filter ??= new FilterSet();
        j.Sync.Filter.Include ??= new();
        j.Sync.Filter.Exclude ??= new();
        j.Sync.Filter.ExcludeFolders = GimboBackup.Core.Sync.FolderExclusions.Clean(j.Sync.Filter.ExcludeFolders);
        j.Sync.VersionFolder ??= "";
        if (!Enum.IsDefined(j.Sync.Mode))
        {
            j.Sync.Mode = SyncMode.Mirror;
            j.Enabled = false;
        }
        if (!Enum.IsDefined(j.Sync.Compare)) j.Sync.Compare = CompareMethod.TimeAndSize;
        if (!Enum.IsDefined(j.Sync.Deletion)) j.Sync.Deletion = DeletionHandling.Versioning;
        if (!Enum.IsDefined(j.Sync.Conflicts)) j.Sync.Conflicts = ConflictPolicy.KeepBoth;
        j.Sync.MaxDeletePercent = Math.Clamp(j.Sync.MaxDeletePercent, 0, 100);
        j.Sync.Threads = Math.Clamp(j.Sync.Threads, 0, 64);
        j.Image ??= new ImageSettings();
        j.Image.Sources ??= new();
        j.Image.Sources.RemoveAll(s => s is null);
        if (j.Image.Sources.RemoveAll(s => !Enum.IsDefined(s.Kind)) > 0) j.Enabled = false;
        j.Image.Target = DriveRoot(j.Image.Target);
        j.Image.Retention ??= new Repo.RetentionPolicy();
        j.Image.SkipFolders = Imaging.ImageFolders.Clean(j.Image.SkipFolders);
        j.Image.Compression = Math.Clamp(j.Image.Compression, 0, 2);
        var s = j.Schedule;
        s.Days ??= new();
        s.Days.RemoveAll(d => d is < 0 or > 6);
        s.Time ??= "20:00";
        s.MonthDay = Math.Clamp(s.MonthDay, 1, 28);
        s.IntervalHours = Math.Clamp(s.IntervalHours, ScheduleMath.MinIntervalHours, ScheduleMath.MaxIntervalHours);
        s.IdleMinutes = Math.Clamp(s.IdleMinutes, 1, 240);
        s.MinHoursBetween = Math.Clamp(s.MinHoursBetween, 0, 24 * 31);
        s.RealTimeDelaySeconds = Math.Clamp(s.RealTimeDelaySeconds, 2, 3600);
        if (!Enum.IsDefined(s.Kind)) s.Kind = TriggerKind.Manual;
        // Echtzeit gibt es nur für den Ordner-Abgleich
        if (s.Kind == TriggerKind.RealTime && j.Kind != JobKind.Sync) s.Kind = TriggerKind.Manual;
        j.WarnAfterDays = Math.Clamp(j.WarnAfterDays, 0, 365);
    }

    /// <summary>„E:“ ist der aktuelle Ordner auf E:, nicht E:\.</summary>
    private static string DriveRoot(string? p) => IsBareDrive(p) ? p + "\\" : p ?? "";

    private static bool IsBareDrive(string? p) => p is [_, ':'] && char.IsAsciiLetter(p[0]);
}

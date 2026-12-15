using System.Text.Json;
using System.Text.Json.Serialization;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Settings;

// Nur in der App (nicht in der Rettungsumgebung): JSON per Reflection ist hier in Ordnung.
#pragma warning disable IL2026, IL3050

namespace GimboBackup.Core.Jobs;

/// <summary>
/// Die Aufgaben in %ProgramData%\GimboBackup\(SID des Kontos)\jobs.json (nur Administratoren und SYSTEM: die Befehle davor und danach laufen mit
/// vollen Rechten). Sicher geschrieben (erst vollständig, dann ersetzen, vorige Fassung als .bak), damit ein Stromausfall nie
/// alle Aufgaben kostet.
/// </summary>
public static class JobStore
{
    private static readonly object Lock = new();

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        // tolerant: ein unbekannter Wert (Handbearbeitung, Rückkehr zu einer älteren Version) macht nicht die ganze Datei
        // unlesbar, sondern wird in Normalize auf einen sicheren Wert gesetzt
        Converters = { new TolerantEnumConverter() },
    };

    public static string? OverridePath { get; set; }

    /// <summary>Geschützter Ordner der App für alle Konten (beim Start mit <see cref="Rescue.SecureFolder.AdminOnlyBelow"/> abgesichert).</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GimboBackup");

    private static readonly string Sid = CurrentSid();

    private static string CurrentSid()
    {
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        return me.User!.Value;
    }

    /// <summary>
    /// Eigener Unterordner je Konto (SID) für Aufgaben und Aufträge: Einstellungen, Verlauf und Autostart gelten je Konto, und die
    /// Aufgabenplanung räumt nur Einträge des eigenen Kontos auf. Eine gemeinsame Liste ließe ein Konto die Einträge des anderen löschen.
    /// </summary>
    public static string UserFolder => Path.Combine(Folder, Sid);

    public static string FilePath => OverridePath ?? Path.Combine(UserFolder, "jobs.json");

    /// <summary>
    /// Eine alte Liste ließ sich nicht übernehmen (unlesbar, auch die .bak, oder die neue nicht schreibbar) und es gibt noch keine eigene: sie bleibt liegen,
    /// und die Liste gilt bis zum nächsten Speichern als beschädigt, damit die Einträge der Aufgabenplanung stehen bleiben.
    /// </summary>
    public static string? MigrationFailed { get; internal set; }

    /// <summary>
    /// Einmalig: Aufgaben vom Ort bis 1.1.13 (%APPDATA%\GimboBackup) übernehmen, samt Befehlen davor/danach. Den Ordner kann ein
    /// Konto ohne Adminrechte umbenennen und mit eigener Liste neu anlegen, und die Aufgaben laufen erhöht (auch ohne Befehle:
    /// etwa „Aktualisieren“ nach C:\Windows\System32). Darum nur, wenn Ordner und Datei den Administratoren gehören und kein
    /// anderes Konto sie ändern darf (so von 1.1.12 und 1.1.13 abgesichert); eine andere Liste bleibt unberührt liegen.
    /// </summary>
    public static void MigrateFrom(string oldFolder)
    {
        string old = Path.Combine(oldFolder, "jobs.json");
        try
        {
            if (!Directory.Exists(oldFolder) || (File.GetAttributes(oldFolder) & FileAttributes.ReparsePoint) != 0) return;
            const System.Security.AccessControl.AccessControlSections acl = System.Security.AccessControl.AccessControlSections.Owner
                                                                            | System.Security.AccessControl.AccessControlSections.Access;
            bool trusted = Rescue.SecureFolder.OwnedByAdmins(oldFolder) && Rescue.SecureFolder.OwnedByAdmins(old)
                           && !Rescue.SecureFolder.Writable(new DirectoryInfo(oldFolder).GetAccessControl(acl), Rescue.SecureFolder.Change)
                           && !Rescue.SecureFolder.Writable(new FileInfo(old).GetAccessControl(acl), Rescue.SecureFolder.Change);
            if (!trusted) return;
        }
        catch (Exception)
        {
            // Besitzer oder Rechte nicht lesbar: wie eine fremde Liste behandeln
            return;
        }
        Migrate(old);
    }

    /// <summary>
    /// 1.1.14 hielt eine Liste für alle Konten direkt in <see cref="Folder"/>: das erste Konto, das startet und noch keine eigene
    /// hat, übernimmt sie. Von einer erhöhten 1.1.14 geschrieben, darum samt Befehlen.
    /// </summary>
    // shortcut: starten zwei Konten im selben Augenblick zum ersten Mal nach dem Update, können beide sie übernehmen; erst bei Meldungen absichern
    public static void MigrateMachineWide() => Migrate(Path.Combine(Folder, "jobs.json"), merge: false);

    /// <summary>
    /// Alte Liste übernehmen; gibt es schon eine eigene (und merge), werden nur Aufgaben mit unbekannter Kennung angehängt. Die alte
    /// Datei wird nicht gelöscht, sondern als „.migriert“ beiseitegelegt.
    /// </summary>
    internal static void Migrate(string oldFile, bool merge = true)
    {
        lock (Lock)
        {
            // Als beschädigt gilt die eigene Liste nur, wenn es noch keine gibt: sonst bliebe sie es bei jedem Start, und die
            // Aufgabenplanung würde nie mehr abgeglichen
            bool own = false;
            try
            {
                var list = SafeFile.Load(FilePath, Parse, out bool damaged);
                own = list != null;
                // eigene Liste unlesbar: nichts darüberschreiben (Load meldet sie als beschädigt)
                if (damaged || (own && !merge)) return;
                var old = SafeFile.Load(oldFile, Parse, out bool oldDamaged);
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

    /// <summary>Die Datei war da, aber unlesbar (dann beim Speichern beiseitelegen statt überschreiben).</summary>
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

    /// <summary>Fehlende Teile (Handbearbeitung, ältere Fassung) ergänzen und Werte in gültige Bereiche bringen.</summary>
    public static void Normalize(BackupJob j)
    {
        j.Name ??= "";
        // unbekannte Werte (aus einer neueren Version) auf sichere Standards; eine Aufgabe, deren Art oder Quelle unbekannt ist,
        // wird ausgeschaltet statt mit geratenen Einstellungen zu laufen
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

    /// <summary>Ältere Fassungen speicherten Laufwerkswurzeln als „E:“, das ist aber der aktuelle Ordner auf E:, nicht E:\.</summary>
    private static string DriveRoot(string? p) => IsBareDrive(p) ? p + "\\" : p ?? "";

    private static bool IsBareDrive(string? p) => p is [_, ':'] && char.IsAsciiLetter(p[0]);
}

using GimboBackup.Core.Disks;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

public sealed record RescueState(bool BootEntry, bool WinReAvailable, string WinReNote)
{
    /// <summary>Kennung des aktuellen Stands der Wiederherstellungsumgebung (Größe und Zeit), null = unbekannt.</summary>
    public string? Source { get; init; }

    /// <summary>Kennung des eingebetteten Rettungswerkzeugs (SHA-256), null = unbekannt. Ändert sich mit jedem Update des Werkzeugs.</summary>
    public string? Tool { get; init; }

    /// <summary>Warum dieser PC keine Rettung bauen kann (etwa ARM-Prozessor); null = er kann.</summary>
    public string? Unsupported { get; init; }

    /// <summary>Warnung zum vorhandenen Starteintrag (etwa: sein Laufwerk ist inzwischen mit BitLocker verschlüsselt); null = keine.</summary>
    public string? BootWarning { get; init; }
}

/// <summary>Sticks zur Auswahl und, mit Grund, die USB-Platten, die wegen Sicherungen darauf nicht angeboten werden.</summary>
public sealed record RescueStickList(IReadOnlyList<RescueStickChoice> Sticks, IReadOnlyList<string> Refused);

/// <summary>Merkt sich die Platte (Nummer, Größe, Modell, Seriennummer), damit genau dieser Stick gelöscht wird und kein anderer mit demselben Buchstaben.</summary>
public sealed record RescueStickChoice(DiskIdentity Disk, string Letter, string Label)
{
    public long Size => Disk.Size;

    public string Display => Letter.Length > 0
        ? $"{Letter.TrimEnd('\\')} {(Label.Length > 0 ? Label : L.T("Ohne Namen", "Unnamed"))}"
        : Disk.Model.Trim().Length > 0 ? Disk.Model.Trim() : L.T("USB-Stick", "USB stick");

    /// <summary>Für die Rückfrage vor dem Löschen: Name, Modell und Größe.</summary>
    public string ConfirmText => Letter.Length > 0 && Disk.Model.Trim().Length > 0
        ? $"{Display} ({Disk.Model.Trim()}, {Fmt.Bytes(Size)})"
        : $"{Display} ({Fmt.Bytes(Size)})";

    /// <summary>Dieselbe Hardware wie <paramref name="other"/> (Buchstabe und Name dürfen sich geändert haben).</summary>
    public bool SameStick(RescueStickChoice other) => Disk.Number == other.Disk.Number && RescueStick.Same(Disk, other.Disk);

    public static RescueStickChoice From(DiskInfo disk)
    {
        var vol = disk.Partitions.Select(p => p.Volume).FirstOrDefault(v => v?.Letter != null);
        return new RescueStickChoice(disk.Identity, vol?.Letter ?? "", vol?.Label ?? "") { Unreadable = string.Join(", ", RescueStick.UnreadableParts(disk)) };
    }

    /// <summary>Partitionen ohne lesbares Dateisystem, für die Rückfrage vor dem Löschen; leer = keine.</summary>
    public string Unreadable { get; init; } = "";
}

/// <summary>WinRE mit dem Rückspiel-Werkzeug von Gimbo, als Starteintrag dieses PCs oder auf einem USB-Stick (startet jeden UEFI-PC).</summary>
public interface IRescueBuilder
{
    Task<RescueState> StateAsync();

    /// <summary>Mögliche Rettungssticks; Platten mit Aufgabenziel oder Sicherungsspeicher nie, sondern mit Grund in <see cref="RescueStickList.Refused"/>.</summary>
    Task<RescueStickList> SticksAsync(CancellationToken ct = default);

    Task<RunResult> CreateUsbAsync(RescueStickChoice stick, IProgress<RunProgress> progress, CancellationToken ct);

    Task<RunResult> SetBootEntryAsync(bool enabled, IProgress<RunProgress> progress, CancellationToken ct);
}

/// <summary>Simulierte Rettungsumgebung (Demo, Screenshots).</summary>
public sealed class DemoRescue : IRescueBuilder
{
    private bool _boot = true;

    public Task<RescueState> StateAsync() => Task.FromResult(new RescueState(_boot, true, L.T("Windows-Wiederherstellungsumgebung gefunden (Windows 11 25H2)", "Windows recovery environment found (Windows 11 25H2)")) { Source = "demo" });

    public Task<RescueStickList> SticksAsync(CancellationToken ct = default) => Task.FromResult(new RescueStickList(
        [new RescueStickChoice(new DiskIdentity(4, 64L << 30, "SanDisk Ultra 64GB", "0401123456789", DiskStyle.Mbr, Guid.Empty, 0x1234ABCD), "G:", "USB-STICK")], []));

    public async Task<RunResult> CreateUsbAsync(RescueStickChoice stick, IProgress<RunProgress> progress, CancellationToken ct)
    {
        // Ein Balken über alle Schritte (Vorbereiten, Kopieren, Prüfen), ohne Rücksprung
        double from = 0;
        foreach (var (phase, ms, share) in new[] { (RunPhase.Prepare, 800, 0.2), (RunPhase.Copy, 2500, 0.6), (RunPhase.Verify, 800, 0.2) })
        {
            for (int i = 0; i <= 20; i++)
            {
                progress.Report(RescueProgress.Part(phase, i, 20, from, from + share));
                await Task.Delay(ms / 20, ct);
            }
            from += share;
        }
        return new RunResult(RunOutcome.Success, L.T($"Rettungsstick auf {stick.Letter} erstellt", $"Rescue stick created on {stick.Letter}"));
    }

    public async Task<RunResult> SetBootEntryAsync(bool enabled, IProgress<RunProgress> progress, CancellationToken ct)
    {
        progress.Report(new RunProgress(RunPhase.Prepare, 0, 0));
        await Task.Delay(1200, ct);
        _boot = enabled;
        return new RunResult(RunOutcome.Success, enabled ? L.T("Starteintrag angelegt", "Boot entry created") : L.T("Starteintrag entfernt", "Boot entry removed"));
    }
}

/// <summary>Baut aus WinRE und dem in die EXE eingebetteten Rettungswerkzeug das Abbild für Starteintrag oder Stick.</summary>
public sealed class RealRescue : IRescueBuilder
{
    private readonly RescueImageBuilder _builder = new(RescueImageBuilder.DefaultWorkDir);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<RescueState> StateAsync()
    {
        var winre = await Task.Run(() => WinRe.Locate());
        bool entry = Environment.IsPrivilegedProcess && await RescueBootEntry.ExistsAsync();
        string? host = entry ? await RescueBootEntry.HostLetterAsync() : null;
        string? source = null;
        try { if (winre.WimPath != null) source = winre.Size + "@" + File.GetLastWriteTimeUtc(winre.WimPath).Ticks; } catch { }
        string? tool = await Task.Run(() => ToolStamp.Value);
        // BitLocker kann nach dem Anlegen eingeschaltet worden sein: dann startet der Eintrag nicht mehr
        string? warning = null;
        if (host != null)
        {
            try { warning = await Task.Run(() => RescueBootEntry.MissingImage(host) ?? RescueBootEntry.HostWarning(DiskCatalog.Read(), host)); }
            catch { }
        }
        return new RescueState(entry, winre.Found, winre.Note) { Source = source, Tool = tool, Unsupported = RescuePlatform.Unsupported(), BootWarning = warning };
    }

    /// <summary>SHA-256 des eingebetteten Rettungswerkzeugs: einmal je Programmstart berechnet.</summary>
    private static readonly Lazy<string?> ToolStamp = new(() =>
    {
        try
        {
            using var s = typeof(RealRescue).Assembly.GetManifestResourceStream(RescueNames.ToolExe);
            return s == null ? null : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s));
        }
        catch
        {
            return null;
        }
    });

    public async Task<RescueStickList> SticksAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            // ohne vollständige Aufgabenlisten ist nicht bekannt, welche Platten Sicherungen tragen: dann keinen Stick anbieten
            if (JobVolumes(out string? unreadable) is not { } volumes)
                return new RescueStickList([], [UnreadableJobs(unreadable)]);
            var catalog = DiskCatalog.Read();
            var sticks = RescueStick.Candidates(catalog, volumes, out var refused, ct: ct);
            return new RescueStickList(sticks.Select(RescueStickChoice.From).ToList(),
                refused.Select(r => $"{RescueStickChoice.From(r.Disk).ConfirmText}: {r.Reason}").ToList());
        }, ct);
    }

    private static string UnreadableJobs(string? file) =>
        L.T($"Die Aufgabenliste {file ?? JobStore.Folder} ist nicht lesbar, Gimbo weiß nicht sicher, welche Platten Sicherungen tragen",
            $"The task list {file ?? JobStore.Folder} cannot be read, Gimbo cannot tell for sure which disks hold backups");

    /// <summary>Volume-Kennungen aller Ziele und Abgleich-Quellen aller Konten (gemerkt oder über den Buchstaben): Platten damit werden nie als Rettungsstick gelöscht. null, wenn eine Aufgabenliste nicht lesbar ist.</summary>
    private static List<string>? JobVolumes(out string? unreadable)
    {
        unreadable = null;
        var ids = new List<string>();
        void Add(string target, string? volumeId)
        {
            if (!string.IsNullOrEmpty(volumeId)) ids.Add(volumeId);
            try
            {
                string path = JobPaths.Resolve(target, volumeId);
                if (path.Length == 0) return;
                // das Volume, auf dem der Ordner wirklich liegt: auch ein Stick in einem Bereitstellungsordner oder hinter einer Freigabe dieses PCs (Netzwerk: null)
                if (RunOverlap.VolumeOf(path) is { } id) ids.Add(id);
            }
            catch
            {
                // Ziel gerade nicht erreichbar: dann zählt nur die gemerkte Kennung (und die Suche nach Sicherungsspeichern)
            }
        }
        List<BackupJob> jobs;
        try
        {
            jobs = JobStore.LoadAllAccounts(out unreadable);
            if (unreadable != null) return null;
        }
        catch
        {
            return null;
        }
        foreach (var job in jobs)
        {
            if (job.Kind == JobKind.Image)
            {
                Add(job.Image.Target, job.Image.TargetVolumeId);
                // ein gesichertes Laufwerk (etwa ein USB-Stick) ist kein Rettungsstick
                ids.AddRange(job.Image.Sources.Where(s => s.Kind == ImageSourceKind.Volume && s.Id.Length > 0).Select(s => s.Id));
            }
            else
            {
                foreach (var p in job.Sync.Pairs)
                {
                    Add(p.Target, p.TargetVolumeId);
                    // bei Zwei-Wege eine gleichwertige Kopie, sonst die Daten selbst
                    Add(p.Source, p.SourceVolumeId);
                }
                if (Path.IsPathFullyQualified(job.Sync.VersionFolder)) Add(job.Sync.VersionFolder, null);
            }
        }
        return ids;
    }

    public async Task<RunResult> SetBootEntryAsync(bool enabled, IProgress<RunProgress> progress, CancellationToken ct)
    {
        if (!Environment.IsPrivilegedProcess) return RunResult.Failed(L.T("Dafür braucht Gimbo Backup Administratorrechte.", "This needs administrator rights."));
        if (enabled && RescuePlatform.Unsupported() is { } arch) return RunResult.Failed(arch);
        await _gate.WaitAsync(ct);
        using var log = new RescueBuildLog(_builder.WorkDir);
        try
        {
            if (!enabled)
            {
                await Task.Run(() => RescueBootEntry.RemoveAsync(log, ct), ct);
                return new RunResult(RunOutcome.Success, L.T("Starteintrag entfernt.", "Boot entry removed."));
            }
            var catalog = await Task.Run(DiskCatalog.Read, ct);
            var (chosen, why) = await Task.Run(() => (RescueBootEntry.ChooseHost(catalog, WinRe.Locate(catalog).Size + (300L << 20), out string w), w), ct);
            if (chosen is not { } host) return RunResult.Failed(why);
            var stamp = await BuildAsync(Range(progress, 0, 0.7), log, ct);
            var rest = Range(progress, 0.7, 1);
            await Task.Run(() => RescueBootEntry.CreateAsync(_builder.WimPath, stamp, host, rest, log, ct), ct);
            return new RunResult(RunOutcome.Success, L.T(
                $"Starteintrag „{RescueNames.EntryName}“ angelegt. Beim Einschalten zeigt Windows jetzt {RescueBootEntry.MenuSeconds} Sekunden lang die Auswahl.",
                $"Boot entry “{RescueNames.EntryName}” created. At startup Windows now shows the choice for {RescueBootEntry.MenuSeconds} seconds."));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Error(ex.ToString());
            return RunResult.Failed(ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RunResult> CreateUsbAsync(RescueStickChoice stick, IProgress<RunProgress> progress, CancellationToken ct)
    {
        if (!Environment.IsPrivilegedProcess) return RunResult.Failed(L.T("Dafür braucht Gimbo Backup Administratorrechte.", "This needs administrator rights."));
        if (RescuePlatform.Unsupported() is { } arch) return RunResult.Failed(arch);
        await _gate.WaitAsync(ct);
        using var log = new RescueBuildLog(_builder.WorkDir);
        try
        {
            // Nur genau die Platte, die beim Auswählen gelistet und bestätigt wurde (nie über den Laufwerksbuchstaben)
            var catalog = await Task.Run(DiskCatalog.Read, ct);
            var disk = catalog.Disk(stick.Disk.Number);
            if (disk == null || !RescueStick.Matches(disk, stick.Disk))
                return RunResult.Failed(L.T("Der Stick wurde nicht gefunden oder gewechselt. Ist er noch eingesteckt? Bitte ihn in der Liste neu wählen.",
                                            "The stick was not found or has changed. Is it still plugged in? Please choose it again in the list."));
            if (await Task.Run(() => RescueStick.Refusal(disk, WinRe.Locate(catalog).Size), ct) is { } why) return RunResult.Failed(why);
            var (jobVolumes, unreadable) = await Task.Run(() => (JobVolumes(out var u), u), ct);
            if (jobVolumes == null) return RunResult.Failed(UnreadableJobs(unreadable) + ".");
            if (await Task.Run(() => RescueStick.BackupRefusal(disk, jobVolumes), ct) is { } backup) return RunResult.Failed(backup);
            var stamp = await BuildAsync(Range(progress, 0, 0.5), log, ct);
            var rest = Range(progress, 0.5, 1);
            // nicht im UI-Thread: vor dem Löschen wird der ganze Stick noch einmal nach Sicherungen durchsucht
            string letter = await Task.Run(() => RescueStick.CreateAsync(stick.Disk, _builder.WimPath, stamp, jobVolumes, rest, log, ct), ct);
            return new RunResult(RunOutcome.Success, L.T($"Rettungsstick {letter} erstellt und geprüft.", $"Rescue stick {letter} created and verified."));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Error(ex.ToString());
            return RunResult.Failed(ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<RescueBuildStamp> BuildAsync(IProgress<RunProgress> progress, IRunLog log, CancellationToken ct)
    {
        // nicht im UI-Thread: BuildConfig fragt die Ziele aller Abbild-Aufgaben ab und wartet bei ausgeschaltetem NAS
        var (tool, config) = await Task.Run(() => (ExtractTool(), BuildConfig()), ct);
        return await Task.Run(() => _builder.EnsureAsync(tool, config, progress, log, ct), ct);
    }

    /// <summary>Das Rettungswerkzeug liegt als Ressource in der EXE; ausgepackt wird es nur, wenn es sich geändert hat.</summary>
    private string ExtractTool()
    {
        using var s = typeof(RealRescue).Assembly.GetManifestResourceStream(RescueNames.ToolExe)
                      ?? throw new InvalidOperationException(L.T("Das Rettungswerkzeug fehlt in diesem Build von Gimbo Backup.", "The rescue tool is missing in this build of Gimbo Backup."));
        RescueImageBuilder.SecureWorkDir(_builder.WorkDir);
        string path = Path.Combine(_builder.WorkDir, RescueNames.ToolExe);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        byte[] data = ms.ToArray();
        if (!File.Exists(path) || !data.AsSpan().SequenceEqual(File.ReadAllBytes(path))) File.WriteAllBytes(path, data);
        return path;
    }

    /// <summary>Sprache, Zeitzone, Tastaturbelegung und die Speicher aller Abbild-Aufgaben (über die Seriennummer ihres Laufwerks wiederzufinden).</summary>
    private static RescueConfig BuildConfig()
    {
        var cfg = new RescueConfig
        {
            AppVersion = typeof(RealRescue).Assembly.GetName().Version?.ToString(3) ?? "",
            Created = DateTime.Now,
            Language = L.German ? "de" : "en",
            Machine = Environment.MachineName,
            TimeZone = TimeZoneInfo.Local.Id,
            KeyboardLayout = SystemTools.KeyboardLayout(),
        };
        IEnumerable<BackupJob> jobs;
        try { jobs = JobStore.Load(); }
        catch { jobs = []; }
        foreach (var job in jobs.Where(j => j.Kind == JobKind.Image))
        {
            try
            {
                string target = JobPaths.Resolve(job.Image.Target, job.Image.TargetVolumeId);
                if (target.Length == 0) continue;
                // rename: false, sonst benennt das Bauen des Sticks nebenbei Sicherungsordner um
                string folder = Path.GetFullPath(JobPaths.StoreFolder(job, target, rename: false));
                bool unc = folder.StartsWith(@"\\", StringComparison.Ordinal);
                var (root, relative) = unc ? ("", "") : StoreFinder.VolumeOf(folder);
                cfg.Stores.Add(new RescueStoreHint
                {
                    JobName = job.Name,
                    Path = folder,
                    VolumeSerial = unc ? 0 : StoreFinder.VolumeSerial(root),
                    RelativePath = relative,
                });
            }
            catch
            {
                // Aufgabe mit unerreichbarem Ziel: die Rettung sucht ohnehin auf allen Laufwerken
            }
        }
        return cfg;
    }

    /// <summary>Bildet den Fortschritt eines Teilschritts auf einen Abschnitt des Gesamtbalkens ab; der Balken läuft nie zurück.</summary>
    private static IProgress<RunProgress> Range(IProgress<RunProgress> outer, double from, double to)
    {
        double last = 0;
        return new Progress<RunProgress>(p =>
        {
            last = Math.Max(last, p.Total > 0 ? p.Fraction : 0);
            outer.Report(RescueProgress.Part(p.Phase, (long)(last * 1000), 1000, from, to));
        });
    }
}

/// <summary>Protokoll beim Bauen der Rettung (im Arbeitsordner, das letzte bleibt liegen).</summary>
internal sealed class RescueBuildLog : IRunLog, IDisposable
{
    private readonly StreamWriter? _w;

    public RescueBuildLog(string dir)
    {
        try
        {
            RescueImageBuilder.SecureWorkDir(dir);
            _w = new StreamWriter(Path.Combine(dir, "rettung.log"), append: false) { AutoFlush = true };
        }
        catch
        {
            _w = null;
        }
    }

    public void Write(LogLevel level, string text)
    {
        lock (this)
        {
            try { _w?.WriteLine($"{DateTime.Now:HH:mm:ss} {level} {text}"); } catch { }
        }
    }

    public void Dispose() => _w?.Dispose();
}

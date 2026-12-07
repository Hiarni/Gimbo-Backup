using GimboBackup.Core.Disks;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Zustand der Rettungsumgebung auf diesem PC.</summary>
public sealed record RescueState(bool BootEntry, bool WinReAvailable, string WinReNote)
{
    /// <summary>Kennung des aktuellen Stands der Wiederherstellungsumgebung (Größe und Zeit), null = unbekannt.</summary>
    public string? Source { get; init; }
}

/// <summary>
/// Baut die Rettungsumgebung: Windows-Wiederherstellungsumgebung (WinRE) mit dem Rückspiel-Werkzeug von Gimbo, als Starteintrag
/// im Bootmenü dieses PCs oder auf einem USB-Stick (startet jeden UEFI-PC).
/// </summary>
public interface IRescueBuilder
{
    Task<RescueState> StateAsync();

    Task<RunResult> CreateUsbAsync(VolumeChoice stick, IProgress<RunProgress> progress, CancellationToken ct);

    Task<RunResult> SetBootEntryAsync(bool enabled, IProgress<RunProgress> progress, CancellationToken ct);
}

/// <summary>Simulierte Rettungsumgebung (Demo, Screenshots).</summary>
public sealed class DemoRescue : IRescueBuilder
{
    private bool _boot = true;

    public Task<RescueState> StateAsync() => Task.FromResult(new RescueState(_boot, true, L.T("Windows-Wiederherstellungsumgebung gefunden (Windows 11 25H2)", "Windows recovery environment found (Windows 11 25H2)")) { Source = "demo" });

    public async Task<RunResult> CreateUsbAsync(VolumeChoice stick, IProgress<RunProgress> progress, CancellationToken ct)
    {
        foreach (var (phase, ms) in new[] { (RunPhase.Prepare, 800), (RunPhase.Copy, 2500), (RunPhase.Verify, 800) })
        {
            for (int i = 0; i <= 20; i++)
            {
                progress.Report(new RunProgress(phase, i, 20));
                await Task.Delay(ms / 20, ct);
            }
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

/// <summary>
/// Rettungsumgebung auf diesem PC: baut aus der Windows-Wiederherstellungsumgebung (WinRE) das Rettungs-Abbild mit dem
/// Rettungswerkzeug (in dieser EXE eingebettet) und legt damit den Starteintrag oder einen Rettungsstick an.
/// </summary>
public sealed class RealRescue : IRescueBuilder
{
    private readonly RescueImageBuilder _builder = new(RescueImageBuilder.DefaultWorkDir);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<RescueState> StateAsync()
    {
        var winre = await Task.Run(() => WinRe.Locate());
        bool entry = Environment.IsPrivilegedProcess && await RescueBootEntry.ExistsAsync();
        string? source = null;
        try { if (winre.WimPath != null) source = winre.Size + "@" + File.GetLastWriteTimeUtc(winre.WimPath).Ticks; } catch { }
        return new RescueState(entry, winre.Found, winre.Note) { Source = source };
    }

    public async Task<RunResult> SetBootEntryAsync(bool enabled, IProgress<RunProgress> progress, CancellationToken ct)
    {
        if (!Environment.IsPrivilegedProcess) return RunResult.Failed(L.T("Dafür braucht Gimbo Backup Administratorrechte.", "This needs administrator rights."));
        await _gate.WaitAsync(ct);
        using var log = new RescueBuildLog(_builder.WorkDir);
        try
        {
            if (!enabled)
            {
                await RescueBootEntry.RemoveAsync(log, ct);
                return new RunResult(RunOutcome.Success, L.T("Starteintrag entfernt.", "Boot entry removed."));
            }
            var catalog = await Task.Run(DiskCatalog.Read, ct);
            long need = WinRe.Locate(catalog).Size + (300L << 20);
            if (RescueBootEntry.ChooseHost(catalog, need, out string why) is not { } host) return RunResult.Failed(why);
            var stamp = await BuildAsync(Range(progress, 0, 0.7), log, ct);
            await RescueBootEntry.CreateAsync(_builder.WimPath, stamp, host, Range(progress, 0.7, 1), log, ct);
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

    public async Task<RunResult> CreateUsbAsync(VolumeChoice stick, IProgress<RunProgress> progress, CancellationToken ct)
    {
        if (!Environment.IsPrivilegedProcess) return RunResult.Failed(L.T("Dafür braucht Gimbo Backup Administratorrechte.", "This needs administrator rights."));
        await _gate.WaitAsync(ct);
        using var log = new RescueBuildLog(_builder.WorkDir);
        try
        {
            var catalog = await Task.Run(DiskCatalog.Read, ct);
            var vol = catalog.FindVolume(stick.Id) ?? catalog.FindVolume(stick.Letter);
            if (vol == null || catalog.Locate(vol) is not { } loc)
                return RunResult.Failed(L.T("Der Stick wurde nicht gefunden. Ist er noch eingesteckt?", "The stick was not found. Is it still plugged in?"));
            var disk = loc.Disk;
            if (RescueStick.Refusal(disk, WinRe.Locate(catalog).Size) is { } why) return RunResult.Failed(why);
            var stamp = await BuildAsync(Range(progress, 0, 0.5), log, ct);
            string letter = await RescueStick.CreateAsync(disk.Identity, _builder.WimPath, stamp, Range(progress, 0.5, 1), log, ct);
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
        string tool = ExtractTool();
        return await _builder.EnsureAsync(tool, BuildConfig(), progress, log, ct);
    }

    /// <summary>Das Rettungswerkzeug liegt als Ressource in der EXE; ausgepackt wird es nur, wenn es sich geändert hat.</summary>
    private string ExtractTool()
    {
        using var s = typeof(RealRescue).Assembly.GetManifestResourceStream(RescueNames.ToolExe)
                      ?? throw new InvalidOperationException(L.T("Das Rettungswerkzeug fehlt in diesem Build von Gimbo Backup.", "The rescue tool is missing in this build of Gimbo Backup."));
        Directory.CreateDirectory(_builder.WorkDir);
        string path = Path.Combine(_builder.WorkDir, RescueNames.ToolExe);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        byte[] data = ms.ToArray();
        if (!File.Exists(path) || !data.AsSpan().SequenceEqual(File.ReadAllBytes(path))) File.WriteAllBytes(path, data);
        return path;
    }

    /// <summary>Sprache, Zeitzone und die Speicher aller Abbild-Aufgaben (über die Seriennummer ihres Laufwerks wiederzufinden).</summary>
    private static RescueConfig BuildConfig()
    {
        var cfg = new RescueConfig
        {
            AppVersion = typeof(RealRescue).Assembly.GetName().Version?.ToString(3) ?? "",
            Created = DateTime.Now,
            Language = L.German ? "de" : "en",
            Machine = Environment.MachineName,
            TimeZone = TimeZoneInfo.Local.Id,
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
                string folder = Path.GetFullPath(JobPaths.StoreFolder(job, target));
                string root = Path.GetPathRoot(folder) ?? "";
                bool unc = folder.StartsWith(@"\\", StringComparison.Ordinal);
                cfg.Stores.Add(new RescueStoreHint
                {
                    JobName = job.Name,
                    Path = folder,
                    VolumeSerial = unc ? 0 : StoreFinder.VolumeSerial(root),
                    VolumeLabel = unc ? "" : SafeLabel(root),
                    RelativePath = unc ? "" : folder[root.Length..],
                    Encrypted = job.Image.Encrypt,
                });
            }
            catch
            {
                // Aufgabe mit unerreichbarem Ziel: die Rettung sucht ohnehin auf allen Laufwerken
            }
        }
        return cfg;
    }

    private static string SafeLabel(string root)
    {
        try { return new DriveInfo(root).VolumeLabel; }
        catch { return ""; }
    }

    /// <summary>Bildet den Fortschritt eines Teilschritts auf einen Abschnitt des Gesamtbalkens ab.</summary>
    private static IProgress<RunProgress> Range(IProgress<RunProgress> outer, double from, double to) =>
        new Progress<RunProgress>(p =>
        {
            double f = p.Total > 0 ? p.Fraction : 0;
            outer.Report(new RunProgress(p.Phase, (long)((from + (to - from) * f) * 1000), 1000));
        });
}

/// <summary>Protokoll beim Bauen der Rettung (im Arbeitsordner, das letzte bleibt liegen).</summary>
internal sealed class RescueBuildLog : IRunLog, IDisposable
{
    private readonly StreamWriter? _w;

    public RescueBuildLog(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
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

using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Zustand der Rettungsumgebung auf diesem PC.</summary>
public sealed record RescueState(bool BootEntry, bool WinReAvailable, string WinReNote);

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

    public Task<RescueState> StateAsync() => Task.FromResult(new RescueState(_boot, true, L.T("Windows-Wiederherstellungsumgebung gefunden (Windows 11 25H2)", "Windows recovery environment found (Windows 11 25H2)")));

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
/// Rettungsumgebung auf diesem PC: erkennt, ob die Windows-Wiederherstellungsumgebung (WinRE) eingerichtet ist. Das Einbauen des
/// Rückspiel-Werkzeugs (Starteintrag, USB-Stick) folgt in einer späteren Version; bis dahin melden die Knöpfe das ehrlich.
/// </summary>
public sealed class RealRescue : IRescueBuilder
{
    public Task<RescueState> StateAsync() => Task.Run(() =>
    {
        try
        {
            string xml = Path.Combine(Environment.SystemDirectory, "Recovery", "ReAgent.xml");
            if (!File.Exists(xml))
                return new RescueState(false, false, L.T("Keine Windows-Wiederherstellungsumgebung eingerichtet.", "No Windows recovery environment set up."));
            var doc = System.Xml.Linq.XDocument.Load(xml);
            string? state = doc.Descendants("InstallState").FirstOrDefault()?.Attribute("state")?.Value;
            bool on = state == "1";
            return new RescueState(false, on, on
                ? L.T("Windows-Wiederherstellungsumgebung ist eingerichtet.", "Windows recovery environment is set up.")
                : L.T("Windows-Wiederherstellungsumgebung ist ausgeschaltet (reagentc /enable schaltet sie ein).", "Windows recovery environment is turned off (reagentc /enable turns it on)."));
        }
        catch (Exception ex)
        {
            return new RescueState(false, false, ex.Message);
        }
    });

    public Task<RunResult> CreateUsbAsync(VolumeChoice stick, IProgress<RunProgress> progress, CancellationToken ct) =>
        Task.FromResult(RunResult.Failed(L.T("Der Rettungsstick kommt in einer der nächsten Versionen.", "The rescue stick comes in one of the next versions.")));

    public Task<RunResult> SetBootEntryAsync(bool enabled, IProgress<RunProgress> progress, CancellationToken ct) =>
        Task.FromResult(RunResult.Failed(L.T("Der Starteintrag kommt in einer der nächsten Versionen.", "The boot entry comes in one of the next versions.")));
}

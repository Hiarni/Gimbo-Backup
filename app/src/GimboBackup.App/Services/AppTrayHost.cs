using GimboBackup.App.ViewModels;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Verbindet Karte und Menü am Infobereich mit dem Programm.</summary>
internal sealed class AppTrayHost(App app, MainViewModel vm) : ITrayHost
{
    public TrayState State() => Snapshot(vm);

    public static TrayState Snapshot(MainViewModel vm)
    {
        var busy = vm.Jobs.Where(j => j.IsBusy).ToList();
        var running = busy.Where(j => j.State != JobState.Queued).ToList();
        bool paused = running.Count > 0 && running.All(j => j.State == JobState.Paused);
        var phase = busy.Count == 0 ? TrayPhase.Ready : running.Count == 0 ? TrayPhase.Waiting : paused ? TrayPhase.Paused : TrayPhase.Running;
        var last = vm.RecentRuns.FirstOrDefault();
        double percent = running.Count == 0 ? 0 : running.Average(j => j.Progress) * 100;
        return new TrayState
        {
            Phase = phase,
            Stage = running.Count == 1 ? running[0].PhaseText.TrimEnd(' ', '…') : L.T("Sicherung", "Backup"),
            AutoPaused = paused && running.All(j => j.AutoPaused),
            BatteryPaused = paused && vm.AutoPauseReason == L.T("Akkubetrieb", "On battery"),
            Profile = busy.Count == 0 ? L.T($"{vm.Jobs.Count(j => j.Enabled)} Aufgaben aktiv", $"{vm.Jobs.Count(j => j.Enabled)} tasks active") : "",
            ListPercent = percent,
            Done = 0,
            Total = busy.Count,
            Waiting = busy.Count - running.Count,
            // Wartende Aufgaben haben noch nicht begonnen: keine Werte aus ihrem vorigen Lauf zeigen
            Slots = busy.Select(j => j.State == JobState.Queued
                ? new TraySlot($"{j.Name} · {L.T("wartet", "queued")}", 0, true, 0, "", 0)
                : new TraySlot($"{j.Name} · {j.PhaseText.TrimEnd(' ', '…')}", j.Progress * 100, j.Indeterminate, 0, j.SpeedText, j.RemainingSeconds)
                {
                    Activity = j.ActivityText,
                    ActivityTone = j.ActivityTone,
                    Current = j.CurrentItem,
                    Tally = string.Join(" · ", j.Tally.Select(t => t.Text)),
                }).ToList(),
            RemainingSeconds = running.Count == 0 ? null : running.Max(j => j.RemainingSeconds),
            Status = vm.StatusLine,
            LastRun = last == null ? "" : $"{last.Time} · {last.Job} · {last.Outcome}",
            Update = vm.UpdateAvailable ? vm.UpdateStatus : "",
            CanStart = vm.Jobs.Any(j => j.Enabled && !j.IsBusy),
            CanPause = running.Count > 0,
            PauseIsResume = vm.AllPaused,
            CanStop = busy.Count > 0,
            CanCancel = busy.Count > 0,
            PauseOnUse = vm.Settings.PauseWhenUserActive,
            AfterRun = vm.AfterThisRun ?? vm.Settings.After,
        };
    }

    public void Open() => app.ShowMainWindow();

    public void Start() => _ = vm.RunAllAsync("tray");

    public void PauseResume() => vm.PauseAll();

    public void StopAfterCurrent() => vm.StopAll();

    public void Cancel() => vm.StopAll();

    public void SetPauseOnUse(bool on)
    {
        vm.PauseWhenUserActive = on;
        vm.Settings.Save();
    }

    /// <summary>Gilt nur für die laufenden Sicherungen (die gespeicherte Einstellung bleibt für Zeitplan-Läufe).</summary>
    public void SetAfterRun(AfterRunAction action) => vm.AfterThisRun = action;

    public void SelectProfile(string name)
    {
    }

    /// <summary>Menüpunkt „Aufgaben …“.</summary>
    public void OpenTargetFolder()
    {
        app.ShowMainWindow();
        vm.NavigateCommand.Execute("jobs");
    }

    public void OpenLog()
    {
        app.ShowMainWindow();
        vm.NavigateCommand.Execute("history");
    }

    public void OpenConvert()
    {
    }

    public void Exit() => app.ExitApp();
}

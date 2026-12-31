namespace GimboBackup.Core.Jobs;

/// <summary>Wann eine Aufgabe überfällig ist und wann daran erinnert wird.</summary>
public static class Overdue
{
    /// <summary>So oft höchstens, auch über einen Neustart hinweg.</summary>
    public static readonly TimeSpan RemindEvery = TimeSpan.FromDays(1);

    /// <summary>Ein Fehlschlag meldet sich selbst; so lange danach nicht zusätzlich erinnern.</summary>
    public static readonly TimeSpan FailureCovers = TimeSpan.FromDays(2);

    /// <summary>Ist die letzte erfolgreiche Sicherung zu alt (Warnschwelle der Aufgabe)?</summary>
    public static bool Is(BackupJob j, DateTime now) =>
        j.Enabled && j.WarnAfterDays > 0 && now - (j.LastSuccess == default ? j.Created : j.LastSuccess) > TimeSpan.FromDays(j.WarnAfterDays);

    /// <summary>Woran jetzt zu erinnern ist: sobald eine Erinnerung fällig ist, alle überfälligen zusammen (eine Karte), sonst keine.</summary>
    public static List<BackupJob> ToRemind(IEnumerable<BackupJob> jobs, DateTime now)
    {
        var overdue = jobs.Where(j => Is(j, now) && !(j.LastOutcome == Runs.RunOutcome.Failed && Within(j.LastRun, FailureCovers, now))).ToList();
        return overdue.Any(j => !Within(j.OverdueNotified, RemindEvery, now)) ? overdue : [];
    }

    // ein Zeitpunkt in der Zukunft stammt von einer verstellten Uhr und zählt nicht
    private static bool Within(DateTime t, TimeSpan span, DateTime now) => t <= now && now - t < span;
}

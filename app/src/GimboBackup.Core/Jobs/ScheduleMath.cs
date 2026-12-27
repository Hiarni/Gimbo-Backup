using System.Globalization;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Jobs;

public static class ScheduleMath
{
    /// <summary>Windows startet eine Aufgabe auch etwas früher oder später; so viel Spielraum gilt noch als Termin.</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromMinutes(10);

    public static TimeOnly TimeOf(JobSchedule s) =>
        TimeOnly.TryParseExact(s.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t
            : TimeOnly.TryParse(s.Time, CultureInfo.InvariantCulture, out t) ? t : new TimeOnly(20, 0);

    public static bool IsTimed(JobSchedule s) => s.Kind is TriggerKind.Daily or TriggerKind.Weekly or TriggerKind.Monthly or TriggerKind.Interval;

    public static bool NeedsRunningApp(JobSchedule s) => s.Kind is TriggerKind.Idle or TriggerKind.DriveConnected or TriggerKind.RealTime;

    /// <summary>Die Windows-Aufgabe wiederholt nur innerhalb eines Tages.</summary>
    public const int MinIntervalHours = 1, MaxIntervalHours = 23;

    /// <summary>Wie die Windows-Aufgabe: jeden Tag ab der Uhrzeit alle n Stunden bis zur Uhrzeit des nächsten Tages; gibt den Tagesbeginn des Rasters um <paramref name="now"/> zurück.</summary>
    internal static DateTime IntervalDay(DateTime now, TimeSpan time)
    {
        var d = now.Date + time;
        return d <= now ? d : d.AddDays(-1);
    }

    private static TimeSpan IntervalStep(JobSchedule s) => TimeSpan.FromHours(Math.Clamp(s.IntervalHours, MinIntervalHours, MaxIntervalHours));

    /// <summary>Bis einschließlich <paramref name="now"/>; null ohne feste Termine.</summary>
    public static DateTime? Last(JobSchedule s, DateTime now)
    {
        var time = TimeOf(s).ToTimeSpan();
        switch (s.Kind)
        {
            case TriggerKind.Daily:
            {
                var d = now.Date + time;
                return d <= now ? d : d.AddDays(-1);
            }
            case TriggerKind.Weekly:
            {
                var days = s.Days.Count > 0 ? s.Days : [1];
                for (int i = 0; i <= 7; i++)
                {
                    var d = now.Date.AddDays(-i) + time;
                    if (d <= now && days.Contains((int)d.DayOfWeek)) return d;
                }
                return now.Date.AddDays(-7) + time;
            }
            case TriggerKind.Monthly:
            {
                int day = Math.Clamp(s.MonthDay, 1, 28);
                var d = new DateTime(now.Year, now.Month, day) + time;
                return d <= now ? d : d.AddMonths(-1);
            }
            case TriggerKind.Interval:
            {
                var day = IntervalDay(now, time);
                var step = IntervalStep(s);
                long n = (now - day).Ticks / step.Ticks;
                return day + TimeSpan.FromTicks(n * step.Ticks);
            }
            default:
                return null;
        }
    }

    /// <summary>null ohne feste Termine.</summary>
    public static DateTime? Next(JobSchedule s, DateTime now)
    {
        var time = TimeOf(s).ToTimeSpan();
        switch (s.Kind)
        {
            case TriggerKind.Daily:
            {
                var d = now.Date + time;
                return d > now ? d : d.AddDays(1);
            }
            case TriggerKind.Weekly:
            {
                var days = s.Days.Count > 0 ? s.Days : [1];
                for (int i = 0; i <= 7; i++)
                {
                    var d = now.Date.AddDays(i) + time;
                    if (d > now && days.Contains((int)d.DayOfWeek)) return d;
                }
                return now.Date.AddDays(7) + time;
            }
            case TriggerKind.Monthly:
            {
                int day = Math.Clamp(s.MonthDay, 1, 28);
                var d = new DateTime(now.Year, now.Month, day) + time;
                return d > now ? d : d.AddMonths(1);
            }
            case TriggerKind.Interval:
            {
                var day = IntervalDay(now, time);
                var step = IntervalStep(s);
                long n = (now - day).Ticks / step.Ticks + 1;
                var next = day + TimeSpan.FromTicks(n * step.Ticks);
                return next < day.AddDays(1) ? next : day.AddDays(1);
            }
            default:
                return null;
        }
    }

    /// <summary>Fällig, wenn seit dem letzten Termin keiner lief: holt Verpasstes nach, startet aber nicht doppelt. early: Vorlauf, weil die Windows-Aufgabe manchmal Sekunden zu früh startet; neverRan: ohne Spielraum (eine um 19:55 angelegte Aufgabe „täglich 20:00“ läuft heute); failed: fast ohne (ein um 19:52 gescheiterter Lauf ersetzt den um 20:00 nicht).</summary>
    public static bool IsDue(JobSchedule s, DateTime now, DateTime lastRun, TimeSpan early = default, bool neverRan = false, bool failed = false)
    {
        if (!IsTimed(s)) return false;
        if (lastRun > now + ClockBack) return true; // Uhr wurde zurückgestellt
        var last = Last(s, now + early);
        if (last == null) return false;
        if (lastRun >= last.Value - (neverRan ? TimeSpan.Zero : failed ? TimeSpan.FromMinutes(1) : Slack)) return false;
        // ohne Nachholen nur, wenn der Termin gerade erst war
        return s.CatchUp || now - last.Value <= TimeSpan.FromMinutes(30);
    }

    /// <summary><see cref="IsDue(JobSchedule, DateTime, DateTime, TimeSpan, bool, bool)"/> mit dem letzten Lauf der Aufgabe; vor dem ersten Lauf zählt das Anlegen.</summary>
    public static bool IsDue(BackupJob j, DateTime now, TimeSpan early = default) =>
        IsDue(j.Schedule, now, j.LastRun > j.Created ? j.LastRun : j.Created, early, neverRan: j.LastRun <= j.Created,
              failed: j.LastOutcome is Runs.RunOutcome.Failed or Runs.RunOutcome.Cancelled);

    /// <summary>Mindestabstand bei „Ziel angeschlossen“: ein gescheiterter Lauf (Kontakt verloren) zählt nicht, neu Anstecken versucht es wieder. Eine Schleife droht nicht, der Merker entsteht nur beim Anstecken.</summary>
    public static bool DriveGapPassed(BackupJob j, DateTime now) =>
        MinGapPassed(j.Schedule, now, j.LastOutcome == Runs.RunOutcome.Failed ? j.LastSuccess : j.LastRun);

    /// <summary>Wartet eine Aufgabe „nicht im Akkubetrieb“ noch auf ihren Termin? Ohne Nachholen nur bis 30 Minuten danach wie <see cref="IsDue"/>.</summary>
    public static bool BatteryWaitPending(IEnumerable<BackupJob> jobs, DateTime now) =>
        jobs.Any(j => j.Enabled && j.Schedule.NotOnBattery && IsDue(j, now));

    public static bool MinGapPassed(JobSchedule s, DateTime now, DateTime lastRun) =>
        lastRun > now + ClockBack || now - lastRun >= TimeSpan.FromHours(Math.Max(0, s.MinHoursBetween));

    /// <summary>Merker „Ziel steckt, Lauf steht aus“: kommt beim Anstecken (beim Programmstart gilt ein steckendes Ziel als gerade angeschlossen), geht beim Abziehen, bleibt, solange <paramref name="canRun"/> falsch ist; Run verbraucht ihn.</summary>
    public static (bool Pending, bool Run) DriveConnectedStep(bool pending, bool wasPresent, bool present, bool canRun)
    {
        if (!present) return (false, false);
        pending |= !wasPresent;
        return pending && canRun ? (false, true) : (pending, false);
    }

    /// <summary>Ein auf ein anderes, schon steckendes Laufwerk geändertes Ziel gilt als gerade angeschlossen, sonst käme es erst nach Abziehen und Anstecken dran.</summary>
    public static bool StillPresent(bool wasPresent, (string Path, string? VolumeId) before, (string Path, string? VolumeId) target) =>
        wasPresent && before == target;

    /// <summary>Ziel, an dem „Ziel angeschlossen“ hängt: Abbildziel bzw. Ziel des ersten Paares, mit Volume-Kennung.</summary>
    public static (string Path, string? VolumeId) DriveTarget(BackupJob job) => job.Kind == JobKind.Image
        ? (job.Image.Target, job.Image.TargetVolumeId)
        : (job.Sync.Pairs.FirstOrDefault()?.Target ?? "", job.Sync.Pairs.FirstOrDefault()?.TargetVolumeId);

    /// <summary>Wechseldatenträger über die Volume-Kennung (der Buchstabe kann wechseln), sonst über die Wurzel (Laufwerk oder „\\server\freigabe“).</summary>
    public static bool PathReady(string path, string? volumeId, Func<string, bool> present)
    {
        if (!string.IsNullOrEmpty(volumeId)) return present(volumeId);
        string? root = Path.GetPathRoot(RunOverlap.LocalForm(path));
        return !string.IsNullOrEmpty(root) && present(root);
    }

    /// <summary>Höchstens ein Lauf je Leerlaufphase: ein fertiger Lauf lässt den PC untätig zurück, mit Abstand 0 begänne er sonst bei jeder Prüfung von vorn.</summary>
    public static bool IdleDue(JobSchedule s, DateTime now, TimeSpan idle, DateTime lastRun) =>
        idle >= TimeSpan.FromMinutes(s.IdleMinutes) && MinGapPassed(s, now, lastRun)
        && (now - idle > lastRun || lastRun > now + ClockBack);

    /// <summary>Letzter Lauf weiter als das in der Zukunft: Uhr zurückgestellt. Weniger ist die Winterzeit (2 bis 3 Uhr kommt zweimal), da darf nichts doppelt starten.</summary>
    public static readonly TimeSpan ClockBack = TimeSpan.FromHours(2);

    /// <summary>„Werktags 20:00“, „Täglich 03:00“, „Alle 4 Stunden“, „Wenn die Platte angeschlossen wird“ …</summary>
    public static string Describe(JobSchedule s)
    {
        string t = TimeOf(s).ToString("HH:mm", CultureInfo.InvariantCulture);
        return s.Kind switch
        {
            TriggerKind.Daily => L.T($"Täglich {t}", $"Daily {t}"),
            TriggerKind.Weekly => DaysText(s.Days) + " " + t,
            TriggerKind.Monthly => L.T($"Monatlich am {s.MonthDay}. um {t}", $"Monthly on day {s.MonthDay} at {t}"),
            TriggerKind.Interval => s.IntervalHours == 1 ? L.T("Stündlich", "Hourly") : L.T($"Alle {s.IntervalHours} Stunden", $"Every {s.IntervalHours} hours"),
            TriggerKind.Logon => L.T("Beim Anmelden", "At sign-in"),
            TriggerKind.Idle => L.T($"Nach {s.IdleMinutes} min Leerlauf", $"After {s.IdleMinutes} min idle"),
            TriggerKind.DriveConnected => L.T("Wenn das Ziel angeschlossen wird", "When the target is connected"),
            TriggerKind.RealTime => L.T("Echtzeit", "Real time"),
            _ => L.T("Von Hand", "Manual"),
        };
    }

    public static string DaysText(IReadOnlyCollection<int> days)
    {
        var set = days.Distinct().Order().ToList();
        if (set.Count == 7) return L.T("Täglich", "Daily");
        if (set.SequenceEqual([1, 2, 3, 4, 5])) return L.T("Werktags", "Weekdays");
        if (set.SequenceEqual([0, 6])) return L.T("Am Wochenende", "Weekends");
        var names = L.German ? new[] { "So", "Mo", "Di", "Mi", "Do", "Fr", "Sa" } : new[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
        // Montag zuerst
        return string.Join(", ", set.OrderBy(d => (d + 6) % 7).Select(d => names[d]));
    }
}

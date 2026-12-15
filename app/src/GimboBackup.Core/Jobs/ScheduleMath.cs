using System.Globalization;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Jobs;

/// <summary>Termine einer Aufgabe berechnen (reine Funktionen, unabhängig von der Windows-Aufgabe).</summary>
public static class ScheduleMath
{
    /// <summary>Windows startet eine Aufgabe auch etwas früher oder später; so viel Spielraum gilt noch als Termin.</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromMinutes(10);

    public static TimeOnly TimeOf(JobSchedule s) =>
        TimeOnly.TryParseExact(s.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t
            : TimeOnly.TryParse(s.Time, CultureInfo.InvariantCulture, out t) ? t : new TimeOnly(20, 0);

    /// <summary>Hat die Aufgabe feste Termine (Kalender oder Intervall)?</summary>
    public static bool IsTimed(JobSchedule s) => s.Kind is TriggerKind.Daily or TriggerKind.Weekly or TriggerKind.Monthly or TriggerKind.Interval;

    /// <summary>Braucht die Aufgabe das laufende Programm (Leerlauf, Laufwerk angeschlossen, Echtzeit)?</summary>
    public static bool NeedsRunningApp(JobSchedule s) => s.Kind is TriggerKind.Idle or TriggerKind.DriveConnected or TriggerKind.RealTime;

    /// <summary>Kleinstes und größtes Intervall „alle n Stunden“ (die Windows-Aufgabe wiederholt innerhalb eines Tages).</summary>
    public const int MinIntervalHours = 1, MaxIntervalHours = 23;

    /// <summary>
    /// Termine „alle n Stunden“ wie die Windows-Aufgabe: jeden Tag ab der Uhrzeit, dann alle n Stunden bis zur Uhrzeit des
    /// nächsten Tages (dort beginnt das Raster neu). Gibt den Tagesbeginn des Rasters zurück, in dem <paramref name="now"/> liegt.
    /// </summary>
    internal static DateTime IntervalDay(DateTime now, TimeSpan time)
    {
        var d = now.Date + time;
        return d <= now ? d : d.AddDays(-1);
    }

    private static TimeSpan IntervalStep(JobSchedule s) => TimeSpan.FromHours(Math.Clamp(s.IntervalHours, MinIntervalHours, MaxIntervalHours));

    /// <summary>Letzter planmäßiger Termin bis einschließlich <paramref name="now"/> (null ohne feste Termine).</summary>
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

    /// <summary>Nächster Termin nach <paramref name="now"/> (null ohne feste Termine).</summary>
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

    /// <summary>
    /// Ist ein geplanter Lauf jetzt fällig? Ja, wenn seit dem letzten Termin noch keiner lief. So wird ein verpasster Termin
    /// nachgeholt (wenn CatchUp), ein doppelter Start der Windows-Aufgabe aber nicht.
    /// <paramref name="early"/>: so viel früher darf der Termin noch zählen. Die Windows-Aufgabe startet manchmal ein paar
    /// Sekunden zu früh (dort <see cref="Slack"/>); die App selbst prüft ohne Vorlauf, damit sie nie vor dem Termin startet.
    /// <paramref name="neverRan"/>: lastRun ist nur der Zeitpunkt des Anlegens. Dann zählt der Spielraum nicht (eine um 19:55
    /// angelegte Aufgabe „täglich 20:00“ läuft um 20:00 und nicht erst morgen).
    /// </summary>
    public static bool IsDue(JobSchedule s, DateTime now, DateTime lastRun, TimeSpan early = default, bool neverRan = false)
    {
        if (!IsTimed(s)) return false;
        if (lastRun > now + ClockBack) return true; // Uhr wurde zurückgestellt
        var last = Last(s, now + early);
        if (last == null) return false;
        if (lastRun >= last.Value - (neverRan ? TimeSpan.Zero : Slack)) return false;
        // ohne Nachholen nur, wenn der Termin gerade erst war
        return s.CatchUp || now - last.Value <= TimeSpan.FromMinutes(30);
    }

    /// <summary>
    /// Wartet noch eine Aufgabe „nicht im Akkubetrieb“ auf ihren fälligen Termin (am Netzstrom holt die App ihn nach)? Ohne
    /// Nachholen nur bis 30 Minuten nach dem Termin wie <see cref="IsDue"/>, danach startet sie erst zum nächsten.
    /// </summary>
    public static bool BatteryWaitPending(IEnumerable<BackupJob> jobs, DateTime now) =>
        jobs.Any(j => j.Enabled && j.Schedule.NotOnBattery
                      && IsDue(j.Schedule, now, j.LastRun > j.Created ? j.LastRun : j.Created, neverRan: j.LastRun <= j.Created));

    /// <summary>Für Leerlauf, Anmelden und Laufwerk-angeschlossen: genug Zeit seit dem letzten Lauf vergangen?</summary>
    public static bool MinGapPassed(JobSchedule s, DateTime now, DateTime lastRun) =>
        lastRun > now + ClockBack || now - lastRun >= TimeSpan.FromHours(Math.Max(0, s.MinHoursBetween));

    /// <summary>
    /// „Ziel angeschlossen“: Merker „Ziel steckt, Lauf steht noch aus“ fortschreiben. Er kommt beim Anstecken (beim Programmstart
    /// ist der Zustand vorher unbekannt, also gilt ein steckendes Ziel als gerade angeschlossen) und geht beim Abziehen. Darf die
    /// Aufgabe gerade nicht laufen (<paramref name="canRun"/>: Mindestabstand, läuft schon), bleibt er stehen, bis sie darf.
    /// Run = jetzt starten; der Merker ist dann verbraucht.
    /// </summary>
    public static (bool Pending, bool Run) DriveConnectedStep(bool pending, bool wasPresent, bool present, bool canRun)
    {
        if (!present) return (false, false);
        pending |= !wasPresent;
        return pending && canRun ? (false, true) : (pending, false);
    }

    /// <summary>
    /// Nach dem Bearbeiten: galt das Ziel schon als angeschlossen? Nur, wenn es dasselbe Ziel ist; ein auf ein anderes, schon
    /// steckendes Laufwerk geändertes Ziel gilt als gerade angeschlossen (es käme sonst erst nach Abziehen und Anstecken dran).
    /// </summary>
    public static bool StillPresent(bool wasPresent, (string Path, string? VolumeId) before, (string Path, string? VolumeId) target) =>
        wasPresent && before == target;

    /// <summary>Ziel, an dem „Ziel angeschlossen“ hängt: Abbildziel bzw. Ziel des ersten Paares, mit Volume-Kennung.</summary>
    public static (string Path, string? VolumeId) DriveTarget(BackupJob job) => job.Kind == JobKind.Image
        ? (job.Image.Target, job.Image.TargetVolumeId)
        : (job.Sync.Pairs.FirstOrDefault()?.Target ?? "", job.Sync.Pairs.FirstOrDefault()?.TargetVolumeId);

    /// <summary>
    /// Ist der Ordner erreichbar? Wechseldatenträger über die Volume-Kennung (der Buchstabe kann sich ändern), sonst über seine
    /// Wurzel: Laufwerk oder Netzfreigabe „\\server\freigabe“. <paramref name="present"/> prüft die Wurzel bzw. Kennung.
    /// </summary>
    public static bool PathReady(string path, string? volumeId, Func<string, bool> present)
    {
        if (!string.IsNullOrEmpty(volumeId)) return present(volumeId);
        string? root = Path.GetPathRoot(RunOverlap.LocalForm(path));
        return !string.IsNullOrEmpty(root) && present(root);
    }

    /// <summary>
    /// Leerlauf: lange genug untätig, Mindestabstand vorbei und höchstens ein Lauf je Leerlaufphase (lastRun ist der Start des
    /// letzten Laufs). Ein fertiger Lauf lässt den PC untätig zurück; mit Abstand 0 begänne er sonst bei jeder Prüfung von vorn.
    /// </summary>
    public static bool IdleDue(JobSchedule s, DateTime now, TimeSpan idle, DateTime lastRun) =>
        idle >= TimeSpan.FromMinutes(s.IdleMinutes) && MinGapPassed(s, now, lastRun)
        && (now - idle > lastRun || lastRun > now + ClockBack);

    /// <summary>
    /// Liegt der letzte Lauf mehr als so weit in der Zukunft, wurde die Uhr zurückgestellt. Weniger ist die Umstellung auf
    /// Winterzeit (Zeiten sind Ortszeit): die Stunde von 2 bis 3 Uhr kommt zweimal, ein Lauf darin darf nicht doppelt starten.
    /// </summary>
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

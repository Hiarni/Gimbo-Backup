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

    /// <summary>Letzter planmäßiger Termin bis einschließlich <paramref name="now"/> (null ohne feste Termine).</summary>
    public static DateTime? Last(JobSchedule s, DateTime now, DateTime anchor)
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
                // Raster ab dem Anker (Anlegen der Aufgabe bzw. Tagesanfang), damit die Termine stabil bleiben
                var step = TimeSpan.FromHours(Math.Max(1, s.IntervalHours));
                var start = anchor == default ? now.Date + time : anchor;
                if (start > now) return null;
                long n = (now - start).Ticks / step.Ticks;
                return start + TimeSpan.FromTicks(n * step.Ticks);
            }
            default:
                return null;
        }
    }

    /// <summary>Nächster Termin nach <paramref name="now"/> (null ohne feste Termine).</summary>
    public static DateTime? Next(JobSchedule s, DateTime now, DateTime anchor = default)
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
                var step = TimeSpan.FromHours(Math.Max(1, s.IntervalHours));
                var start = anchor == default ? now.Date + time : anchor;
                if (start > now) return start;
                long n = (now - start).Ticks / step.Ticks + 1;
                return start + TimeSpan.FromTicks(n * step.Ticks);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// Ist ein geplanter Lauf jetzt fällig? Ja, wenn seit dem letzten Termin noch keiner lief. So wird ein verpasster Termin
    /// nachgeholt (wenn CatchUp), ein doppelter Start der Windows-Aufgabe aber nicht.
    /// </summary>
    public static bool IsDue(JobSchedule s, DateTime now, DateTime lastRun, DateTime anchor = default)
    {
        if (!IsTimed(s)) return false;
        if (lastRun > now + Slack) return true; // Uhr wurde zurückgestellt
        var last = Last(s, now + Slack, anchor);
        if (last == null) return false;
        if (lastRun >= last.Value - Slack) return false;
        // ohne Nachholen nur, wenn der Termin gerade erst war
        return s.CatchUp || now - last.Value <= TimeSpan.FromMinutes(30);
    }

    /// <summary>Für Leerlauf, Anmelden und Laufwerk-angeschlossen: genug Zeit seit dem letzten Lauf vergangen?</summary>
    public static bool MinGapPassed(JobSchedule s, DateTime now, DateTime lastRun) =>
        lastRun > now || now - lastRun >= TimeSpan.FromHours(Math.Max(0, s.MinHoursBetween));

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

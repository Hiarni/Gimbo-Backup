using System.Globalization;

namespace GimboBackup.Core.Repo;

/// <summary>
/// Aufbewahrung wie bei restic: Stände neueste zuerst; die letzten <see cref="RetentionPolicy.KeepLast"/> bleiben, dazu je
/// Tag/Woche (ISO 8601)/Monat/Jahr der jeweils neueste Stand für die angegebene Zahl solcher Zeiträume (Zeiträume ohne Stand
/// zählen nicht). Immer behalten: angeheftete Stände, den neuesten Stand und Stände mit Zeitpunkt in der Zukunft (Uhr
/// falsch gestellt – lieber behalten als falsch löschen). Reine Funktion ohne Zugriff auf Dateien oder Uhr.
/// </summary>
public static class Retention
{
    public const string ReasonPinned = "pinned";
    public const string ReasonNewest = "newest";
    public const string ReasonLast = "last";
    public const string ReasonDaily = "daily";
    public const string ReasonWeekly = "weekly";
    public const string ReasonMonthly = "monthly";
    public const string ReasonYearly = "yearly";
    public const string ReasonFuture = "future";
    public const string ReasonKeepAll = "keep-all";

    /// <param name="snapshots">Alle Stände (Reihenfolge egal).</param>
    /// <param name="policy">Regeln.</param>
    /// <param name="now">Jetzt (UTC); nur für die Erkennung von Ständen aus der Zukunft.</param>
    /// <param name="zone">Zeitzone, in der Tage/Wochen/Monate/Jahre gezählt werden; null = UTC (unabhängig vom Rechner).</param>
    public static RetentionPlan Select(IReadOnlyList<SnapshotInfo> snapshots, RetentionPolicy policy, DateTime now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Utc;
        DateTime nowUtc = ToUtc(now);
        var sorted = snapshots
            .OrderByDescending(s => ToUtc(s.Created))
            .ThenByDescending(s => s.Id, StringComparer.Ordinal)
            .ToList();

        int last = Math.Max(0, policy.KeepLast);
        var counts = new[] { Math.Max(0, policy.KeepDaily), Math.Max(0, policy.KeepWeekly), Math.Max(0, policy.KeepMonthly), Math.Max(0, policy.KeepYearly) };
        var lastKey = new long?[4];
        string[] names = [ReasonDaily, ReasonWeekly, ReasonMonthly, ReasonYearly];

        var items = new List<RetentionItem>(sorted.Count);
        bool first = true;
        foreach (var s in sorted)
        {
            var reasons = new List<string>();
            DateTime utc = ToUtc(s.Created);
            if (policy.KeepAll) reasons.Add(ReasonKeepAll);
            if (s.Pinned) reasons.Add(ReasonPinned);
            if (utc > nowUtc.AddHours(1))
            {
                // Uhr war falsch gestellt: behalten, aber keinen Platz der Regeln belegen (sonst fielen echte neue Stände weg)
                reasons.Add(ReasonFuture);
                items.Add(new RetentionItem(s, true, reasons));
                continue;
            }
            if (first) reasons.Add(ReasonNewest);
            first = false;
            if (last > 0)
            {
                reasons.Add(ReasonLast);
                last--;
            }
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
            for (int k = 0; k < 4; k++)
            {
                if (counts[k] <= 0) continue;
                long key = Bucket(k, local);
                if (lastKey[k] == key) continue;
                lastKey[k] = key;
                counts[k]--;
                reasons.Add(names[k]);
            }
            items.Add(new RetentionItem(s, reasons.Count > 0, reasons));
        }
        return new RetentionPlan { Items = items };
    }

    private static long Bucket(int kind, DateTime t) => kind switch
    {
        0 => t.Year * 10000L + t.Month * 100 + t.Day,
        1 => ISOWeek.GetYear(t) * 100L + ISOWeek.GetWeekOfYear(t),
        2 => t.Year * 100L + t.Month,
        _ => t.Year,
    };

    // Ohne Angabe gilt UTC: Manifeste speichern UTC, und so hängt nichts von der Zeitzone des Rechners ab.
    internal static DateTime ToUtc(DateTime t) => t.Kind switch
    {
        DateTimeKind.Utc => t,
        DateTimeKind.Local => t.ToUniversalTime(),
        _ => DateTime.SpecifyKind(t, DateTimeKind.Utc),
    };
}

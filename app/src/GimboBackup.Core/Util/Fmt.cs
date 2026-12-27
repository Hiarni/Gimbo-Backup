namespace GimboBackup.Core.Util;

public static class Fmt
{
    /// <summary>Gespeicherter Zeitpunkt (UTC) liegt in der Zukunft: die Uhr ging damals falsch, er gilt als unbekannt.</summary>
    public static bool InFuture(DateTime utc) => utc > DateTime.UtcNow.AddHours(1);

    /// <summary>Ganze Zahl aus einem Eingabefeld: nur Ziffern (Vorzeichen, Leerraum außen). „1.5“ und „1.000“ sind ungültig statt still 15 und 1000.</summary>
    public static bool TryWhole(string? text, out int value) =>
        int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value);

    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static System.Globalization.CultureInfo De => L.Culture;

    public static string Size(double bytes) => double.IsNaN(bytes) || bytes <= 0 ? "-" : Bytes((long)bytes);

    public static string Time(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "--:--:--";
        if (seconds >= 360000)
        {
            // ab 100 Stunden passt hh:mm:ss nicht mehr: Tage und Stunden (große HDDs am Anfang eines Laufs)
            var t = TimeSpan.FromSeconds(Math.Min(seconds, TimeSpan.MaxValue.TotalSeconds / 2));
            const char nb = ' ';
            return L.T($"{(long)t.TotalDays}{nb}T{nb}{t.Hours}{nb}h", $"{(long)t.TotalDays}{nb}d{nb}{t.Hours}{nb}h");
        }
        var s = (long)Math.Floor(seconds);
        return $"{s / 3600:00}:{s % 3600 / 60:00}:{s % 60:00}";
    }

    /// <summary>Voraussichtliches Ende kurz: am selben Tag „HH:mm“, innerhalb von 6 Tagen „ddd HH:mm“, sonst mit Datum.</summary>
    public static string EndAt(DateTime now, DateTime end)
    {
        if (end.Date == now.Date) return end.ToString("HH:mm", L.Culture);
        if (end > now && end.Date < now.Date.AddDays(6)) return end.ToString("ddd HH:mm", L.Culture);
        return end.ToString(L.T("dd.MM. HH:mm", "MMM d, HH:mm"), L.Culture);
    }

    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        string num = u == 0 ? v.ToString("0", L.Culture) : v.ToString(v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00", L.Culture);
        return $"{num} {Units[u]}";
    }

    public static string Number(long n) => n.ToString("N0", L.Culture);

    public static string Percent(double fraction, int decimals = 1) =>
        (fraction * 100).ToString(decimals == 0 ? "0" : "0." + new string('0', decimals), L.Culture) + " %";

    /// <summary>Dauer kurz, mit geschützten Leerzeichen (Zahl und Einheit werden nie getrennt umbrochen).</summary>
    public static string Duration(TimeSpan t)
    {
        const char nb = '\u00A0';
        if (t.TotalSeconds < 1) return $"<{nb}1{nb}s";
        if (t.TotalMinutes < 1) return $"{(int)t.TotalSeconds}{nb}s";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes}{nb}min{nb}{t.Seconds:00}{nb}s";
        return $"{(int)t.TotalHours}{nb}h{nb}{t.Minutes:00}{nb}min";
    }

    public static string Speed(double bytesPerSecond) => Bytes((long)bytesPerSecond) + "/s";
}

namespace GimboBackup.Core.Util;

/// <summary>Regeln für die Hinweiskarten unten rechts, ohne Fenster.</summary>
public static class NoticeRules
{
    public const int Most = 3;

    /// <summary>Welche Karten einer neuen Platz machen: die mit demselben Schlüssel, danach die ältesten, bis höchstens <see cref="Most"/> übrig sind. Warnungen und Fehler (important) weichen nur einem weiteren Problem, nie einer Erfolgsmeldung; die kommt dann als eine Karte mehr.</summary>
    public static List<T> Displaced<T>(IReadOnlyList<T> open, Func<T, string> key, Func<T, bool> important, string newKey, bool newImportant) where T : class
    {
        var gone = open.Where(x => newKey.Length > 0 && key(x) == newKey).ToList();
        var rest = open.Except(gone).ToList();
        gone.AddRange(rest.Where(x => newImportant || !important(x)).OrderBy(important).Take(rest.Count - (Most - 1)));
        return gone;
    }

    /// <summary>Soll das Programm mit dem Beenden noch warten, weil Hinweise offen sind oder auf das Ende eines Vollbilds warten? Mit atMost nur, solange einer jünger ist.</summary>
    public static bool Holds(IEnumerable<DateTime> shown, DateTime now, TimeSpan? atMost) => shown.Any(t => atMost is not { } m || now - t < m);
}

namespace GimboBackup.App.Services;

// Reine Logik rund um den Infobereich (ohne WPF und ohne Windows-Aufrufe).

public static partial class TrayNative
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;

        public readonly bool Contains(Point p, int grow = 0) =>
            p.X >= Left - grow && p.X < Right + grow && p.Y >= Top - grow && p.Y < Bottom + grow;

        public readonly bool Intersects(Rect o) => Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom;

        public static Rect Of(int left, int top, int right, int bottom) => new() { Left = left, Top = top, Right = right, Bottom = bottom };
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Point
    {
        public int X, Y;

        public static Point Of(int x, int y) => new() { X = x, Y = y };
    }

    public enum Edge { Bottom, Top, Left, Right }

    /// <summary>Taskleiste laut Windows (SHAppBarMessage): Lage, Seite und ob sie automatisch ausgeblendet wird.</summary>
    public readonly record struct Taskbar(Rect Bounds, Edge Edge, bool AutoHide);

    /// <summary>Auf welcher Seite die Taskleiste liegt: dort, wo der Arbeitsbereich kleiner ist als der Bildschirm.</summary>
    public static Edge TaskbarEdge(Rect monitor, Rect work, Point near)
    {
        if (work.Bottom < monitor.Bottom) return Edge.Bottom;
        if (work.Top > monitor.Top) return Edge.Top;
        if (work.Left > monitor.Left) return Edge.Left;
        if (work.Right < monitor.Right) return Edge.Right;
        // Automatisch ausgeblendete Taskleiste ohne Angabe von Windows: nach der Lage des Symbols raten.
        var dx = Math.Min(near.X - monitor.Left, monitor.Right - near.X);
        var dy = Math.Min(near.Y - monitor.Top, monitor.Bottom - near.Y);
        if (dy <= dx) return near.Y - monitor.Top < monitor.Bottom - near.Y ? Edge.Top : Edge.Bottom;
        return near.X - monitor.Left < monitor.Right - near.X ? Edge.Left : Edge.Right;
    }
}

/// <summary>Wohin ein Fenster am Infobereich (Karte, Hinweis) kommt, in Bildschirmpixeln.</summary>
public static class TrayPlacement
{
    /// <summary>Linke obere Ecke des Fensters (samt Schattenrand <paramref name="margin"/>) an der Taskleiste; der Streifen einer ausgeblendeten Taskleiste bleibt frei,
    /// mit <paramref name="anchor"/> endet es vor der Symbolkante. <paramref name="corner"/>: in die Ecke statt mittig am Symbol. <paramref name="stack"/>: Abstand gestapelter Karten von der Taskleiste weg.</summary>
    public static TrayNative.Point Place(TrayNative.Rect monitor, TrayNative.Rect work, TrayNative.Taskbar? taskbar, TrayNative.Rect? anchor,
        TrayNative.Point center, bool corner, int width, int height, int margin, int gap, int stack = 0)
    {
        var bar = taskbar is { } t && t.Bounds.Intersects(monitor) ? t : (TrayNative.Taskbar?)null;
        var edge = bar?.Edge ?? TrayNative.TaskbarEdge(monitor, work, center);
        var area = work;
        if (bar is { AutoHide: true } b) area = WithoutStrip(monitor, work, b);
        if (anchor is { } a) area = BeforeAnchor(area, edge, a, width, height, margin, gap);

        int ClampX(int v) => Math.Clamp(v, area.Left - margin + gap, Math.Max(area.Left - margin + gap, area.Right - width + margin - gap));
        int ClampY(int v) => Math.Clamp(v, area.Top - margin + gap, Math.Max(area.Top - margin + gap, area.Bottom - height + margin - gap));
        var right = area.Right - width + margin - gap;
        var bottom = area.Bottom - height + margin - gap;
        return edge switch
        {
            TrayNative.Edge.Top => TrayNative.Point.Of(corner ? right : ClampX(center.X - width / 2), area.Top - margin + gap + stack),
            TrayNative.Edge.Left => TrayNative.Point.Of(area.Left - margin + gap, (corner ? bottom : ClampY(center.Y - height / 2)) - stack),
            TrayNative.Edge.Right => TrayNative.Point.Of(right, (corner ? bottom : ClampY(center.Y - height / 2)) - stack),
            _ => TrayNative.Point.Of(corner ? right : ClampX(center.X - width / 2), bottom - stack),
        };
    }

    /// <summary>Arbeitsbereich ohne den Streifen der ausgeblendeten Taskleiste; Dicke = schmale Seite ihres Rechtecks (stimmt auch eingefahren).</summary>
    private static TrayNative.Rect WithoutStrip(TrayNative.Rect monitor, TrayNative.Rect work, TrayNative.Taskbar bar)
    {
        var r = work;
        var thick = bar.Edge is TrayNative.Edge.Top or TrayNative.Edge.Bottom ? bar.Bounds.Height : bar.Bounds.Width;
        var limit = (bar.Edge is TrayNative.Edge.Top or TrayNative.Edge.Bottom ? monitor.Height : monitor.Width) / 3;
        thick = Math.Clamp(thick, 0, Math.Max(0, limit));
        switch (bar.Edge)
        {
            case TrayNative.Edge.Top: r.Top = Math.Max(r.Top, monitor.Top + thick); break;
            case TrayNative.Edge.Left: r.Left = Math.Max(r.Left, monitor.Left + thick); break;
            case TrayNative.Edge.Right: r.Right = Math.Min(r.Right, monitor.Right - thick); break;
            default: r.Bottom = Math.Min(r.Bottom, monitor.Bottom - thick); break;
        }
        return r;
    }

    /// <summary>Bereich bis zur Symbolkante; passt das Fenster dann nicht (Symbol mittig, falsche Angabe), bleibt er, wie er war.</summary>
    private static TrayNative.Rect BeforeAnchor(TrayNative.Rect area, TrayNative.Edge edge, TrayNative.Rect a, int width, int height, int margin, int gap)
    {
        var r = area;
        switch (edge)
        {
            case TrayNative.Edge.Top: r.Top = Math.Max(r.Top, a.Bottom); break;
            case TrayNative.Edge.Left: r.Left = Math.Max(r.Left, a.Right); break;
            case TrayNative.Edge.Right: r.Right = Math.Min(r.Right, a.Left); break;
            default: r.Bottom = Math.Min(r.Bottom, a.Top); break;
        }
        var need = 2 * (gap - margin);
        var fits = edge is TrayNative.Edge.Top or TrayNative.Edge.Bottom ? r.Height >= height + need : r.Width >= width + need;
        return fits ? r : area;
    }
}

/// <summary>Die Aufrufe von Shell_NotifyIcon, die <see cref="TrayIconKeeper"/> braucht (im Programm echt, in Tests nachgebildet).</summary>
internal interface IShellIconCalls
{
    /// <summary>NIM_ADD. false auch bei Zeitüberschreitung des Explorers, obwohl das Symbol dann oft trotzdem da ist.</summary>
    bool Add();

    /// <summary>NIM_MODIFY: gelingt nur, wenn das Symbol wirklich existiert.</summary>
    bool Modify();

    bool Delete();

    /// <summary>NIM_SETVERSION (Version 4).</summary>
    void SetVersion();
}

/// <summary>Hält das Symbol am Leben: scheitert NIM_ADD, prüft NIM_MODIFY, ob es doch da ist, sonst neuer Versuch (zwei Minuten alle 2 s, dann alle 30 s);
/// nach „TaskbarCreated“ neu anlegen, beim Ende immer entfernen (kein Geistersymbol).</summary>
internal sealed class TrayIconKeeper
{
    public static readonly TimeSpan FastRetry = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan SlowRetry = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan FastPhase = TimeSpan.FromMinutes(2);

    private readonly IShellIconCalls _calls;
    private readonly Func<TimeSpan> _now;
    private readonly Action<TimeSpan?> _schedule;
    private TimeSpan? _failingSince;
    private bool _disposed;

    /// <param name="now">fortlaufende Uhr (z. B. Environment.TickCount64)</param>
    /// <param name="schedule">nächster Versuch in …, null = keiner</param>
    public TrayIconKeeper(IShellIconCalls calls, Func<TimeSpan> now, Action<TimeSpan?> schedule)
    {
        _calls = calls;
        _now = now;
        _schedule = schedule;
    }

    public bool Wanted { get; private set; }

    /// <summary>Ob das Symbol wirklich im Infobereich ist.</summary>
    public bool Added { get; private set; }

    public event Action<bool>? AddedChanged;

    /// <summary>Meldung für das Protokoll (nur beim ersten Fehlschlag und beim Erfolg danach, nicht bei jedem Versuch).</summary>
    public Action<string>? Log { get; set; }

    public void SetWanted(bool wanted)
    {
        if (_disposed || wanted == Wanted) return;
        var before = Added;
        Wanted = wanted;
        if (wanted) TryAdd();
        else
        {
            // Auch ohne bestätigtes Symbol löschen: ein NIM_ADD mit Zeitüberschreitung kann es trotzdem angelegt haben.
            _calls.Delete();
            Added = false;
            StopRetry();
        }
        Raise(before);
    }

    /// <summary>Explorer neu gestartet: alle Symbole sind weg.</summary>
    public void TaskbarCreated()
    {
        if (_disposed || !Wanted) return;
        var before = Added;
        Added = false;
        _calls.Delete(); // Ergebnis egal, falls ein Rest noch da ist.
        _failingSince = null;
        TryAdd();
        Raise(before);
    }

    public void Retry()
    {
        if (_disposed || !Wanted || Added) { _schedule(null); return; }
        TryAdd();
        Raise(false);
    }

    /// <summary>Text oder Bild geändert. Scheitert NIM_MODIFY, ist das Symbol weg (z. B. Explorer abgestürzt) und wird neu angelegt.</summary>
    public void Refresh()
    {
        if (_disposed || !Wanted || !Added) return;
        if (_calls.Modify()) return;
        Added = false;
        TryAdd();
        Raise(true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopRetry();
        if (Wanted || Added) _calls.Delete();
        Added = false;
        Wanted = false;
    }

    private void TryAdd()
    {
        if (_calls.Add() || _calls.Modify())
        {
            _calls.SetVersion();
            Added = true;
            if (_failingSince is not null) Log?.Invoke("Symbol im Infobereich nach erneutem Versuch angelegt.");
            StopRetry();
            return;
        }
        var now = _now();
        if (_failingSince is null) Log?.Invoke("Symbol im Infobereich konnte nicht angelegt werden, versuche es weiter.");
        _failingSince ??= now;
        _schedule(now - _failingSince.Value < FastPhase ? FastRetry : SlowRetry);
    }

    private void StopRetry()
    {
        _failingSince = null;
        _schedule(null);
    }

    private void Raise(bool before)
    {
        if (Added != before) AddedChanged?.Invoke(Added);
    }
}

public static class NoticeRules
{
    public const int Most = 3;

    /// <summary>Welche offenen Karten einer neuen Platz machen: die mit demselben Schlüssel, danach die ältesten, bis höchstens <see cref="Most"/> übrig sind.</summary>
    public static List<T> Displaced<T>(IReadOnlyList<T> open, Func<T, string> key, string newKey) where T : class
    {
        var gone = open.Where(x => newKey.Length > 0 && key(x) == newKey).ToList();
        var rest = open.Except(gone).ToList();
        gone.AddRange(rest.Take(rest.Count - (Most - 1)));
        return gone;
    }
}

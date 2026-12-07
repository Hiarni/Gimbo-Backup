namespace GimboBackup.App.Services;

// Reine Logik rund um den Infobereich (ohne WPF und ohne Windows-Aufrufe), damit die Kerntests sie prüfen können:
// Die Testbibliothek bindet diese Datei direkt ein (GimboBackup.Core.Tests.csproj).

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
    /// <summary>
    /// Linke obere Ecke des Fensters (samt Schattenrand <paramref name="margin"/>) an der Taskleiste.
    /// Liegt die Taskleiste auf diesem Bildschirm und wird sie automatisch ausgeblendet, ist der Arbeitsbereich so groß wie der
    /// Bildschirm; dann bleibt ihr Streifen frei, damit das Fenster weder Symbol noch Taskleiste verdeckt. Ist die Lage des Symbols
    /// bekannt (<paramref name="anchor"/>), endet das Fenster außerdem vor dessen Kante (auch bei Symbolen im Überlaufbereich).
    /// <paramref name="corner"/>: in die Ecke am Infobereich statt mittig am Symbol.
    /// </summary>
    public static TrayNative.Point Place(TrayNative.Rect monitor, TrayNative.Rect work, TrayNative.Taskbar? taskbar, TrayNative.Rect? anchor,
        TrayNative.Point center, bool corner, int width, int height, int margin, int gap)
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
            TrayNative.Edge.Top => TrayNative.Point.Of(corner ? right : ClampX(center.X - width / 2), area.Top - margin + gap),
            TrayNative.Edge.Left => TrayNative.Point.Of(area.Left - margin + gap, corner ? bottom : ClampY(center.Y - height / 2)),
            TrayNative.Edge.Right => TrayNative.Point.Of(right, corner ? bottom : ClampY(center.Y - height / 2)),
            _ => TrayNative.Point.Of(corner ? right : ClampX(center.X - width / 2), bottom),
        };
    }

    /// <summary>Arbeitsbereich ohne den Streifen der (ausgeblendeten) Taskleiste. Ihre Dicke ist die schmale Seite ihres Rechtecks;
    /// das stimmt auch, wenn Windows sie gerade eingefahren meldet.</summary>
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

    /// <summary>Bereich bis zur Kante des Symbols auf der Seite der Taskleiste. Passt das Fenster dann nicht mehr hinein
    /// (Symbol mitten auf dem Bildschirm, falsche Angabe), bleibt der Bereich wie er war.</summary>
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

    /// <summary>NIM_DELETE.</summary>
    bool Delete();

    /// <summary>NIM_SETVERSION (Version 4).</summary>
    void SetVersion();
}

/// <summary>
/// Hält das Symbol im Infobereich am Leben. Trennt den Wunsch (<see cref="Wanted"/>) vom Zustand (<see cref="Added"/>):
/// Schlägt NIM_ADD fehl (Windows startet noch, Explorer antwortet nicht), prüft NIM_MODIFY, ob das Symbol nicht doch da ist,
/// sonst kommt ein neuer Versuch (zwei Minuten lang alle 2 Sekunden, danach alle 30 Sekunden). Nach einem Neustart des Explorers
/// („TaskbarCreated“) wird das Symbol neu angelegt, beim Ende immer entfernt, wenn es gewünscht war (kein Geistersymbol).
/// </summary>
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

    /// <summary>Added hat sich geändert (neuer Wert).</summary>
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

    /// <summary>Zeitgeber: nächster Versuch.</summary>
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

/// <summary>Laufzeit eines Durchlaufs ohne Pausen: startet je Durchlauf neu und steht, solange pausiert ist.</summary>
internal sealed class RunClock
{
    private TimeSpan _sum;
    private TimeSpan? _since;
    private bool _active;

    public void Restart(TimeSpan now, bool paused)
    {
        _active = true;
        _sum = TimeSpan.Zero;
        _since = paused ? null : now;
    }

    public void Stop()
    {
        _active = false;
        _sum = TimeSpan.Zero;
        _since = null;
    }

    public void SetPaused(TimeSpan now, bool paused)
    {
        if (!_active) return;
        if (paused && _since is { } s)
        {
            _sum += now - s;
            _since = null;
        }
        else if (!paused && _since is null) _since = now;
    }

    /// <summary>Gelaufene Zeit, null wenn kein Lauf.</summary>
    public TimeSpan? Elapsed(TimeSpan now) => _active ? _sum + (_since is { } s ? now - s : TimeSpan.Zero) : null;
}

/// <summary>Restzeit für Karte und Menü am Infobereich.</summary>
public static class TrayEstimate
{
    /// <summary>Obergrenze für die Restzeit (größere Werte sind Unsinn und lassen DateTime.AddSeconds werfen).</summary>
    public const double MaxSeconds = 99 * 24 * 3600d;

    /// <summary>Restzeit des ganzen Durchlaufs: Sind nur noch die laufenden Dateien übrig, deren längste Restzeit; sonst grob aus dem
    /// bisherigen Tempo (erst nach fünf Minuten Laufzeit ohne Pausen und drei Dateien, sonst wäre die Zahl Unsinn).</summary>
    /// <param name="busy">laufende Dateien: Anteil fertig (0…1) und deren eigene Restzeit in Sekunden</param>
    /// <param name="elapsed">Laufzeit dieses Durchlaufs ohne Pausen</param>
    public static double? Remaining(int total, int done, IReadOnlyList<(double Fraction, double Eta)> busy, TimeSpan? elapsed)
    {
        if (busy.Count == 0) return null;
        var left = total - done - busy.Count;
        if (left <= 0) return busy.All(x => x.Eta > 0) ? Cap(busy.Max(x => x.Eta)) : null;
        if (elapsed is not { } el) return null;
        var seconds = el.TotalSeconds;
        var progress = done + busy.Sum(x => Math.Clamp(x.Fraction, 0, 1));
        if (seconds < 300 || done < 3 || progress <= 0) return null;
        return Cap(Math.Max(0, total - progress) * seconds / progress);
    }

    public static double? Cap(double seconds) => double.IsNaN(seconds) ? null : Math.Min(seconds, MaxSeconds);
}

/// <summary>Regeln für Windows-Benachrichtigungen und den Start des Programms über eine Benachrichtigung.</summary>
public static class NoticeRules
{
    /// <summary>Tag einer Benachrichtigung: Gleiches Tag ersetzt die ältere im Infocenter. Nur bewusst ersetzbare Hinweise
    /// (z. B. je fertiger Datei, neue Version) teilen sich eins; alle anderen bekommen ein eigenes (max. 64 Zeichen).</summary>
    public static string ToastTag(string replaceKey, Guid id) =>
        replaceKey.Length > 0 ? (replaceKey.Length > 64 ? replaceKey[..64] : replaceKey) : "n" + id.ToString("N")[..20];

    /// <summary>Startet Windows das Programm nur für „Zielordner“ einer Benachrichtigung, beendet es sich danach wieder –
    /// außer es ist so eingerichtet, dass es ohnehin ständig im Hintergrund läuft (mit Windows starten und Symbol im Infobereich).</summary>
    public static bool ExitAfterToastFolder(bool startWithWindows, bool showTrayIcon) => !(startWithWindows && showTrayIcon);
}

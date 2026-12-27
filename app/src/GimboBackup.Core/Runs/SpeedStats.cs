namespace GimboBackup.Core.Runs;

/// <summary>Tempo eines Laufs aus einer Abfrage je Sekunde: jetzt, Durchschnitt, Spitze, Dateien (Blöcke) je Sekunde und Verlauf der letzten Minute. Fragt auch ab, wenn der Lauf nichts meldet: steht die Platte, zeigt es 0 statt des letzten Werts.</summary>
public sealed class SpeedStats
{
    /// <summary>So viele Abfragen zeigt der Verlauf (bei einer je Sekunde eine Minute).</summary>
    public const int HistoryLength = 60;

    private const double CurrentSeconds = 3, ItemsSeconds = 5;

    private readonly Queue<(double Seconds, double Bytes, double Items)> _recent = new();
    private readonly List<double> _history = new(HistoryLength);
    private string? _phase;
    private TimeSpan _at;
    private long _done, _items;
    private double _seconds, _bytes;

    /// <summary>Bytes je Sekunde über die letzten Sekunden.</summary>
    public double Current { get; private set; }

    /// <summary>Bytes je Sekunde seit Beginn der Übertragung, ohne Pausen.</summary>
    public double Average => _seconds > 0 ? _bytes / _seconds : 0;

    /// <summary>Schnellste Abfrage.</summary>
    public double Peak { get; private set; }

    public double ItemsPerSecond { get; private set; }

    /// <summary>Mittel der letzten Minute: für die Restzeit, die sonst mit jedem Schub und jeder Lücke der Platte springt.</summary>
    public double Steady => _history.Count > 0 ? _history.Average() : 0;

    /// <summary>Bytes je Sekunde, älteste zuerst.</summary>
    public IReadOnlyList<double> History => _history.ToArray();

    public bool HasData => _seconds > 0;

    /// <summary>Phasen, deren Done echte Bytes zählt.</summary>
    public static bool Counts(string phase) => phase is RunPhase.Copy or RunPhase.Backup or RunPhase.Verify;

    public void Sample(TimeSpan now, RunProgress p, bool paused)
    {
        bool counts = Counts(p.Phase) && p.Total > 0;
        if (counts && _phase != p.Phase)
        {
            // Sichern und Prüfen sind verschieden schnell: neu beginnen
            Reset();
            _phase = p.Phase;
            Base(now, p);
            return;
        }
        double seconds = (now - _at).TotalSeconds;
        // Pause, Zwischenschritt oder nächstes Ordnerpaar (zählt wieder ab 0): zählt nicht als Stillstand
        if (!counts || paused || p.Done < _done || p.Items < _items)
        {
            Base(now, p);
            return;
        }
        if (seconds < 0.2) return;
        double bytes = p.Done - _done, items = p.Items - _items;
        Base(now, p);
        _seconds += seconds;
        _bytes += bytes;
        double rate = bytes / seconds;
        Peak = Math.Max(Peak, rate);
        if (_history.Count == HistoryLength) _history.RemoveAt(0);
        _history.Add(rate);
        _recent.Enqueue((seconds, bytes, items));
        while (_recent.Count > 1 && _recent.Skip(1).Sum(r => r.Seconds) >= ItemsSeconds - 0.5) _recent.Dequeue();
        Current = Rate(CurrentSeconds, r => r.Bytes);
        ItemsPerSecond = Rate(ItemsSeconds, r => r.Items);
    }

    private double Rate(double window, Func<(double Seconds, double Bytes, double Items), double> value)
    {
        double seconds = 0, sum = 0;
        foreach (var r in _recent.Reverse())
        {
            seconds += r.Seconds;
            sum += value(r);
            if (seconds >= window - 0.5) break;
        }
        return seconds > 0 ? sum / seconds : 0;
    }

    private void Base(TimeSpan now, RunProgress p) => (_at, _done, _items) = (now, p.Done, p.Items);

    private void Reset()
    {
        _recent.Clear();
        _history.Clear();
        (_seconds, _bytes, Current, Peak, ItemsPerSecond) = (0, 0, 0, 0, 0);
    }
}

using System.Windows.Threading;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

public enum NoticeKind
{
    Info,
    Done,
    Warning,
    Error,
    Update,
}

/// <summary>Ein Hinweis an den Nutzer. Folder: Zielordner, dann führt ein Knopf zum Verlauf.</summary>
public sealed record Notice(NoticeKind Kind, string Title, string Text)
{
    public string Folder { get; init; } = "";

    /// <summary>Bericht zum Lauf (HTML) für den Knopf „Bericht“; leer = keiner.</summary>
    public string Report { get; init; } = "";
    public bool CanInstallUpdate { get; init; }
    public DateTime Time { get; init; } = DateTime.Now;

    /// <summary>Gleicher Schlüssel ersetzt den älteren Hinweis; leer: eigene Karte.</summary>
    public string ReplaceKey { get; init; } = "";

    public const string ReplaceUpdate = "update";

    /// <summary>Warnung oder Fehler: macht einer neuen Karte zuletzt Platz.</summary>
    public bool Important => Kind is NoticeKind.Warning or NoticeKind.Error;
}

/// <summary>Hinweise als eigene Karten unten rechts, höchstens drei übereinander; Knöpfe und Klicks kommen als Aktion zurück.</summary>
public sealed class Notifier : IDisposable
{
    public const string ActionOpen = "open", ActionHistory = "history", ActionUpdate = "update", ActionInstall = "install", ActionReport = "report";

    private readonly Action<string, string> _activated;
    private readonly Dispatcher _dispatcher;
    private readonly List<NoticeWindow> _open = [];
    private readonly List<Notice> _waiting = [];
    private readonly DispatcherTimer _retry;
    private bool _disposed;

    public Notifier(Action<string, string> activated)
    {
        _activated = activated;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _retry = new DispatcherTimer(TimeSpan.FromSeconds(15), DispatcherPriority.Background, (_, _) => ShowWaiting(), _dispatcher);
        _retry.Stop();
    }

    public void Show(Notice n)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => Show(n));
            return;
        }
        if (_disposed || App.ScreenshotFolder is not null) return;
        // Vollbild (Film, Spiel, Präsentation): erst danach zeigen, in der Reihenfolge, in der sie kamen
        NoticeRules.Displaced(_waiting, w => w.ReplaceKey, w => w.Important, n.ReplaceKey, n.Important).ForEach(w => _waiting.Remove(w));
        _waiting.Add(n);
        _retry.Start();
        ShowWaiting();
    }

    /// <summary>Noch nicht gesehene Hinweise: mit dem Beenden warten, sonst gingen sie verloren (siehe <see cref="NoticeRules.Holds"/>).</summary>
    public bool Holds(TimeSpan? atMost) => NoticeRules.Holds(_open.Select(w => w.Notice).Concat(_waiting).Select(n => n.Time), DateTime.Now, atMost);

    /// <summary>Eine Warnung oder ein Fehler ist noch nicht gesehen.</summary>
    public bool HasProblem => _open.Any(w => w.Notice.Important) || _waiting.Any(n => n.Important);

    private void ShowWaiting()
    {
        if (_disposed) { _retry.Stop(); return; }
        if (UserPresence.FullscreenApp() is not null) return;
        _retry.Stop();
        var due = _waiting.ToList();
        _waiting.Clear();
        foreach (var n in due) ShowWindow(n);
    }

    /// <summary>Knöpfe eines Hinweises (Beschriftung, Aktion). Der letzte ist der Hauptknopf.</summary>
    public static List<(string Label, string Action)> Buttons(Notice n)
    {
        var list = new List<(string, string)>();
        switch (n.Kind)
        {
            case NoticeKind.Update:
                list.Add((L.T("Ansehen", "View"), ActionUpdate));
                if (n.CanInstallUpdate) list.Add((L.T("Jetzt aktualisieren", "Update now"), ActionInstall));
                break;
            case NoticeKind.Done or NoticeKind.Warning or NoticeKind.Error:
                if (n.Report.Length > 0) list.Add((L.T("Bericht", "Report"), ActionReport));
                else if (n.Folder.Length > 0) list.Add((L.T("Verlauf", "History"), ActionHistory));
                list.Add((L.T("Öffnen", "Open"), ActionOpen));
                break;
        }
        return list;
    }

    private void ShowWindow(Notice n)
    {
        try
        {
            foreach (var old in NoticeRules.Displaced(_open, w => w.Notice.ReplaceKey, w => w.Notice.Important, n.ReplaceKey, n.Important)) old.Close();
            NoticeWindow? w = null;
            w = new NoticeWindow(n, action => { w!.Close(); _activated(action, n.Report); });
            w.Closed += (_, _) => { _open.Remove(w); Stack(); };
            w.SizeChanged += (_, _) => Stack();
            _open.Add(w);
            w.ShowInCorner();
            Stack();
        }
        catch (Exception ex)
        {
            // Hinweise sind nicht kritisch, eine Protokolldatei gibt es nicht: nur für den Debugger
            System.Diagnostics.Debug.WriteLine("Hinweis konnte nicht gezeigt werden: " + ex.Message);
        }
    }

    // Die älteste Karte liegt unten, jede neue darüber.
    private void Stack()
    {
        double up = 0;
        foreach (var w in _open.Where(w => w.IsVisible))
        {
            w.StackOffset = up;
            up += w.CardHeight + 10;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _retry.Stop();
        foreach (var w in _open.ToList()) w.Close();
    }
}

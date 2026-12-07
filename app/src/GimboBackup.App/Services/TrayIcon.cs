using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using GimboBackup.App.Controls;
using GimboBackup.Core.Util;
using Forms = System.Windows.Forms;

namespace GimboBackup.App.Services;

/// <summary>
/// Symbol im Infobereich: Darüberfahren zeigt nur den Windows-Tooltip, ein Linksklick öffnet (und schließt) eine Karte
/// mit dem Fortschritt, ein Doppelklick öffnet das Fenster, der Rechtsklick ein Menü im Stil des Programms.
/// Hinweise laufen über <see cref="Notifier"/>.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    /// <summary>So lange bleibt die Karte, wenn die Maus weder über Symbol noch Karte ist (sonst bis zum Klick daneben).</summary>
    private const int AwayMs = 6000;

    private readonly ITrayHost _host;
    private readonly Notifier _notices;
    private System.Drawing.Icon _iconImage;
    private int _iconPx;
    private readonly DispatcherTimer _iconCheck;
    private readonly ShellIcon _shell;
    private readonly DispatcherTimer _click;
    private readonly DispatcherTimer _watch;
    private readonly DispatcherTimer _tip;
    private FlyoutWindow? _card;
    private System.Windows.Controls.ContextMenu? _menu;
    private TrayNative.Point _lastPoint;
    private long _lastMove;
    private long _awaySince;
    private long _dblClickAt;
    private bool _buttonWasDown;
    private int _ticks;
    private bool _visible;
    private bool _disposed;

    public TrayIcon(ITrayHost host, Notifier notices)
    {
        _host = host;
        _notices = notices;
        _iconPx = Forms.SystemInformation.SmallIconSize.Width;
        _iconImage = LoadIcon(_iconPx);
        _shell = new ShellIcon(_iconImage.Handle, App.Title, text => LogSink?.Invoke(text));
        _shell.Message += OnMessage;
        _shell.AddedChanged += _ => RaiseAvailable();
        // Skalierung geändert (ohne Abmelden): Symbol in passender Größe neu laden, sonst bleibt es unscharf.
        // Nicht direkt in der Meldung, sondern kurz danach und gesammelt (Windows schickt oft mehrere hintereinander).
        _iconCheck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _iconCheck.Tick += (_, _) => { _iconCheck.Stop(); UpdateIconSize(); };
        _shell.IconSizeMayHaveChanged += () => { _iconCheck.Stop(); _iconCheck.Start(); };
        UpdateIconSize(); // die Größe beim Start kann schon von der beim Anmelden abweichen
        // Ein einfacher Klick zählt erst, wenn kein Doppelklick mehr kommen kann (sonst blitzt die Karte vor dem Fenster auf)
        _click = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(Forms.SystemInformation.DoubleClickTime, 200, 900)) };
        _click.Tick += (_, _) => { _click.Stop(); ToggleCard(); };
        _watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _watch.Tick += (_, _) => Watch();
        _tip = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _tip.Tick += (_, _) => UpdateTip();
        _notices.Anchor = () => _visible ? _shell.Bounds() : null;
    }

    /// <summary>Ob das Symbol nach Wunsch des Nutzers sichtbar ist. Ob es wirklich da ist: <see cref="Available"/>.</summary>
    public bool Visible
    {
        get => _visible;
        set
        {
            _visible = value;
            _shell.Visible = value;
            if (value) { UpdateTip(); _tip.Start(); }
            else { _tip.Stop(); HideCard(); }
            RaiseAvailable();
        }
    }

    /// <summary>Ob das Symbol gewünscht und wirklich im Infobereich ist. Nur dann darf sich das Fenster dorthin verstecken,
    /// sonst wäre das Programm nicht mehr erreichbar (z. B. wenn der Explorer beim Windows-Start nicht antwortet).</summary>
    public bool Available => !_disposed && _visible && _shell.Added;

    /// <summary><see cref="Available"/> hat sich geändert (neuer Wert).</summary>
    public event Action<bool>? AvailableChanged;

    private bool _lastAvailable;

    private void RaiseAvailable()
    {
        var now = Available;
        if (now == _lastAvailable) return;
        _lastAvailable = now;
        if (!now) HideCard();
        AvailableChanged?.Invoke(now);
    }

    /// <summary>Lage des Symbols in Bildschirmpixeln (für Hinweisfenster), null wenn nicht sichtbar.</summary>
    public TrayNative.Rect? Bounds() => _visible ? _shell.Bounds() : null;

    private static System.Drawing.Icon LoadIcon(int px)
    {
        var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/GimboBackup;component/Assets/GimboBackup-tray.ico"));
        using var s = info!.Stream;
        return new System.Drawing.Icon(s, new System.Drawing.Size(px, px));
    }

    /// <summary>Symbol in der Größe laden, die Windows für die aktuelle Skalierung erwartet (nur wenn sie sich geändert hat).</summary>
    private void UpdateIconSize()
    {
        if (_disposed) return;
        int px = TrayNative.SmallIconPx(_shell.Handle);
        if (px <= 0 || px == _iconPx) return;
        System.Drawing.Icon fresh;
        try { fresh = LoadIcon(px); }
        catch (Exception ex) { LogSink?.Invoke("Symbol im Infobereich: " + ex.Message); return; }
        var old = _iconImage;
        _iconImage = fresh;
        _iconPx = px;
        _shell.SetIcon(fresh.Handle);
        old.Dispose(); // erst nach dem Umstellen, damit der Explorer nie ein freigegebenes Bild bekommt
    }

    private void OnMessage(int msg, int x, int y)
    {
        if (_disposed) return;
        switch (msg)
        {
            case ShellIcon.WmMouseMove:
                _lastPoint = new TrayNative.Point { X = x, Y = y };
                _lastMove = Environment.TickCount64;
                break;
            case ShellIcon.WmLButtonUp:
                // das Loslassen nach einem Doppelklick ist kein neuer Klick
                if (Environment.TickCount64 - _dblClickAt < 1000) { _dblClickAt = 0; break; }
                _lastPoint = new TrayNative.Point { X = x, Y = y };
                if (_click.IsEnabled) { OpenWindow(); break; } // zweiter Klick ohne eigene Doppelklick-Meldung
                _click.Start();
                break;
            case ShellIcon.WmLButtonDblClk:
                _dblClickAt = Environment.TickCount64;
                OpenWindow();
                break;
            case ShellIcon.NinKeySelect:
                // Tastatur (Eingabe/Leertaste auf dem Symbol): Karte wie beim Klick
                ToggleCard();
                break;
            case ShellIcon.WmContextMenu:
                _click.Stop();
                HideCard();
                ShowMenu();
                break;
        }
    }

    // ---------------- Karte ----------------

    private TrayNative.Rect IconRect() =>
        _shell.Bounds() ?? new TrayNative.Rect { Left = _lastPoint.X - 12, Top = _lastPoint.Y - 12, Right = _lastPoint.X + 12, Bottom = _lastPoint.Y + 12 };

    private bool OverIcon(int grow) => IconRect().Contains(TrayNative.Cursor(), grow);

    // Liegt das Symbol im Überlaufbereich, meldet Windows nicht immer seine Lage; dann zählen die Mausmeldungen des Symbols.
    private bool MovedRecently(int ms) => Environment.TickCount64 - _lastMove < ms;

    private void OpenWindow()
    {
        _click.Stop();
        HideCard();
        _host.Open();
    }

    private void ToggleCard()
    {
        if (_card is { IsVisible: true }) HideCard();
        else if (_menu?.IsOpen != true) ShowCard();
    }

    private void ShowCard()
    {
        if (_disposed || !_visible) return;
        try
        {
            if (_card is null)
            {
                _card = new FlyoutWindow { Title = App.Title };
                _card.MouseLeftButtonUp += (_, _) => { HideCard(); _host.Open(); };
                _card.Closed += (_, _) => _card = null;
            }
            _card.SetCard(TrayCard.Build(_host.State(), DateTime.Now));
            _card.ShowAt(_shell.Bounds() ?? IconRect(), corner: false);
            _awaySince = 0;
            _buttonWasDown = true; // der Klick, der die Karte geöffnet hat, zählt nicht als Klick daneben
            _ticks = 0;
            _watch.Start();
        }
        catch (Exception ex)
        {
            LogSink?.Invoke("Karte am Infobereich: " + ex.Message);
            HideCard();
        }
    }

    private void HideCard()
    {
        _watch.Stop();
        if (_card is { } c)
        {
            _card = null;
            try { c.Close(); } catch { }
        }
    }

    /// <summary>
    /// Die Karte bleibt, bis man daneben klickt (oder das Symbol erneut anklickt) und wird jede Sekunde aufgefrischt.
    /// Ist die Maus länger weg von Symbol und Karte, schließt sie von selbst.
    /// </summary>
    private void Watch()
    {
        if (_card is not { IsVisible: true } card) { _watch.Stop(); return; }
        var p = TrayNative.Cursor();
        bool near = OverIcon(4) || card.CardRect().Contains(p, 6);
        // Klick daneben: Maustaste gedrückt, aber weder über Karte noch über Symbol (das Symbol schaltet selbst um)
        bool down = TrayNative.AnyMouseButtonDown();
        if (down && !_buttonWasDown && !near) { HideCard(); return; }
        _buttonWasDown = down;
        long now = Environment.TickCount64;
        if (near || MovedRecently(1500)) _awaySince = 0;
        else if (_awaySince == 0) _awaySince = now;
        else if (now - _awaySince > AwayMs) { HideCard(); return; }
        if (++_ticks % 7 == 0)
        {
            try { card.SetCard(TrayCard.Build(_host.State(), DateTime.Now)); }
            catch { HideCard(); }
        }
    }

    // ---------------- Menü ----------------

    private void ShowMenu()
    {
        if (_menu?.IsOpen == true) _menu.IsOpen = false;
        var menu = TrayMenu.Build(_host.State(), _host);
        menu.Placement = PlacementMode.MousePoint;
        menu.Closed += (_, _) =>
        {
            if (_menu == menu) _menu = null;
            _shell.AfterMenu();
        };
        _menu = menu;
        menu.IsOpen = true;
        // Ohne Vordergrundfenster schließt das Menü nicht, wenn man daneben klickt, und Tastatur (Pfeile, Esc) geht nicht.
        // Vordergrund bekommt das Popup des Menüs selbst (erst nach IsOpen vorhanden), wie bei Hardcodet.NotifyIcon.
        var popup = PresentationSource.FromVisual(menu) is HwndSource source ? source.Handle : IntPtr.Zero;
        _shell.TakeForeground(popup);
    }

    // ---------------- Tooltip-Text (für Sprachausgabe) und Hinweise ----------------

    private void UpdateTip()
    {
        try
        {
            var s = _host.State();
            var tip = App.Title + " – " + s.PhaseText;
            // Fortschritt auch ohne Karte (Sprachausgabe, Darüberfahren), bei mehreren Laufwerken mit ihrer Zahl
            if (s.Phase is TrayPhase.Running or TrayPhase.Paused)
            {
                var p = double.IsNaN(s.ListPercent) ? 0 : Math.Clamp(s.ListPercent, 0, 100);
                tip += " · " + Math.Floor(p).ToString("0", L.Culture) + " %";
                if (s.Slots.Count > 1) tip += " · " + L.T($"{s.Slots.Count} Laufwerke", $"{s.Slots.Count} drives");
            }
            _shell.Tip = tip;
        }
        catch
        {
        }
    }

    /// <summary>Hinweis wie bisher (Titel, Text, Warnung); erscheint als Windows-Benachrichtigung.</summary>
    public void Notify(string title, string text, bool warning = false) => Notify(Notice.From(title, text, warning));

    public void Notify(Notice notice)
    {
        if (_disposed) return;
        _notices.Show(Enrich?.Invoke(notice) ?? notice);
    }

    /// <summary>Protokoll für Fehler von Karte und Menü (das Programm setzt AppState.WriteLog).</summary>
    public Action<string>? LogSink { get; set; }

    /// <summary>Ergänzt Hinweise um Programmwissen (z. B. ob „Jetzt aktualisieren“ geht).</summary>
    public Func<Notice, Notice>? Enrich { get; set; }

    public void Dispose()
    {
        _disposed = true;
        AvailableChanged = null;
        _click.Stop();
        _watch.Stop();
        _tip.Stop();
        _iconCheck.Stop();
        HideCard();
        if (_menu is { IsOpen: true } m) m.IsOpen = false;
        _shell.Dispose();
        _iconImage.Dispose();
    }
}

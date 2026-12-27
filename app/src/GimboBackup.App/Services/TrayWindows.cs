using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using GimboBackup.App.Controls;

namespace GimboBackup.App.Services;

/// <summary>Randlos und durchsichtig, immer oben, nicht in Taskleiste und Alt+Tab, nimmt keinen Fokus; liegt am Rand der Taskleiste.</summary>
internal class FlyoutWindow : Window
{
    private const double Gap = 10;
    private TrayNative.Rect? _anchor;
    private bool _corner;
    private double _stackOffset;

    /// <summary>Abstand von der Taskleiste weg (Karten übereinander).</summary>
    public double StackOffset
    {
        get => _stackOffset;
        set
        {
            if (Math.Abs(_stackOffset - value) < 0.5) return;
            _stackOffset = value;
            Place();
        }
    }

    public FlyoutWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = -32000;
        Opacity = 0;
        UseLayoutRounding = true;
        Focusable = false;
        SourceInitialized += (_, _) => TrayNative.MakeToolWindow(this);
        SizeChanged += (_, _) => { if (IsVisible) Place(); };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place, DispatcherPriority.Render);
    }

    public void SetCard(FrameworkElement card) => Content = TrayUi.Shadowed(card);

    /// <summary>Zeigen und am Symbol (bzw. in der Ecke am Infobereich) ausrichten.</summary>
    public void ShowAt(TrayNative.Rect? anchor, bool corner)
    {
        _anchor = anchor;
        _corner = corner;
        if (!IsVisible) Show();
        UpdateLayout();
        Place();
        Opacity = 1;
    }

    /// <summary>Fensterrand ohne Schattenrand, in Bildschirmpixeln.</summary>
    public TrayNative.Rect CardRect()
    {
        var r = TrayNative.WindowRect(this);
        var m = (int)Math.Round(TrayUi.ShadowMargin * TrayNative.Scale(this));
        return new TrayNative.Rect { Left = r.Left + m, Top = r.Top + m, Right = r.Right - m, Bottom = r.Bottom - m };
    }

    protected static bool IsInButton(object? source)
    {
        for (var x = source as DependencyObject; x is not null; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is System.Windows.Controls.Primitives.ButtonBase) return true;
        return false;
    }

    /// <summary>Klick auf die Karte, aber nicht auf einen ihrer Knöpfe.</summary>
    public event Action? CardClicked;

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsInButton(e.OriginalSource)) CardClicked?.Invoke();
    }

    private void Place()
    {
        if (!IsVisible) return;
        var scale = TrayNative.Scale(this);
        var win = TrayNative.WindowRect(this);
        var w = win.Width;
        var h = win.Height;
        var m = (int)Math.Round(TrayUi.ShadowMargin * scale);
        var gap = (int)Math.Round(Gap * scale);
        TrayNative.Point center;
        if (_anchor is { } a) center = new TrayNative.Point { X = (a.Left + a.Right) / 2, Y = (a.Top + a.Bottom) / 2 };
        else if (_corner)
        {
            // Ohne sichtbares Symbol: Ecke des Hauptbildschirms an der Taskleiste.
            var (_, pw) = TrayNative.MonitorAt(new TrayNative.Point());
            center = new TrayNative.Point { X = pw.Right - 1, Y = pw.Bottom - 1 };
        }
        else center = TrayNative.Cursor();
        var (mon, work) = TrayNative.MonitorAt(center);
        // ausgeblendete Taskleiste: der Arbeitsbereich ist der ganze Bildschirm; Streifen und Symbolkante freihalten, sonst lägen Karte und Hinweis darüber
        var p = TrayPlacement.Place(mon, work, TrayNative.TaskbarInfo(), _anchor, center, _corner, w, h, m, gap, (int)Math.Round(_stackOffset * scale));
        TrayNative.MoveTo(this, p.X, p.Y);
    }
}

/// <summary>Karte einer Benachrichtigung: nach 9 Sekunden weg, aber nicht, solange die Maus darauf steht oder niemand am PC ist.</summary>
internal sealed class NoticeWindow : FlyoutWindow
{
    private const int Seconds = 9;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _left = Seconds;

    public Notice Notice { get; }

    /// <summary>Höhe der Karte ohne Schattenrand.</summary>
    public double CardHeight => Math.Max(0, ActualHeight - 2 * TrayUi.ShadowMargin);

    public NoticeWindow(Notice n, Action<string> act)
    {
        Notice = n;
        Title = App.Title + ": " + n.Title;
        var card = NoticeCard.Build(n, act, Close);
        card.Cursor = System.Windows.Input.Cursors.Hand;
        CardClicked += () => act(n.Kind == NoticeKind.Update ? Notifier.ActionUpdate : Notifier.ActionOpen);
        SetCard(card);
        _timer.Tick += (_, _) =>
        {
            if (IsMouseOver) { _left = 4; return; }
            // Ist niemand am PC (Lauf über Nacht), bleibt die Karte bis zur Rückkehr
            if (UserPresence.IdleTime() > TimeSpan.FromSeconds(60)) { _left = Seconds; return; }
            if (--_left <= 0) Close();
        };
        Closed += (_, _) => _timer.Stop();
    }

    public void ShowInCorner()
    {
        ShowAt(null, corner: true);
        _timer.Start();
        // die Karte bekommt nie den Fokus: Bildschirmlesern eigens ansagen
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(
            System.Windows.Automation.AutomationNotificationKind.Other, System.Windows.Automation.AutomationNotificationProcessing.All, Notice.Title + ". " + Notice.Text, "GimboNotice");
    }
}

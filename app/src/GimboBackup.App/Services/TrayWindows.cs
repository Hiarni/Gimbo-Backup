using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using GimboBackup.App.Controls;

namespace GimboBackup.App.Services;

/// <summary>
/// Randloses, durchsichtiges Fenster am Infobereich (Karte, Hinweis): immer oben, nicht in der Taskleiste und in Alt+Tab,
/// nimmt beim Erscheinen und beim Klicken keinen Fokus. Liegt je nach Taskleiste (unten, oben, links, rechts) an deren Rand.
/// </summary>
internal class FlyoutWindow : Window
{
    private const double Gap = 10;
    private TrayNative.Rect? _anchor;
    private bool _corner;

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
        // Bei automatisch ausgeblendeter Taskleiste ist der Arbeitsbereich der ganze Bildschirm: Streifen der Taskleiste und
        // Kante des Symbols freihalten (TrayPlacement), sonst lägen Karte und Hinweis über Symbol und Taskleiste.
        var p = TrayPlacement.Place(mon, work, TrayNative.TaskbarInfo(), _anchor, center, _corner, w, h, m, gap);
        TrayNative.MoveTo(this, p.X, p.Y);
    }
}

/// <summary>Eigenes Hinweisfenster, wenn Windows-Benachrichtigungen nicht gehen: verschwindet nach 8 Sekunden,
/// solange die Maus darüber ist nicht.</summary>
internal sealed class NoticeWindow : FlyoutWindow
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(8) };

    public NoticeWindow(Notice n, Action<string> act)
    {
        Title = App.Title;
        var card = NoticeCard.Build(n, act, Close);
        card.Cursor = System.Windows.Input.Cursors.Hand;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInButton(d)) return;
            act(Notifier.ActionOpen);
        };
        SetCard(card);
        _timer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => { _timer.Interval = TimeSpan.FromSeconds(4); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    private static bool IsInButton(DependencyObject d)
    {
        for (var x = d; x is not null; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is System.Windows.Controls.Primitives.ButtonBase) return true;
        return false;
    }

    public void ShowNear(TrayNative.Rect? anchor)
    {
        ShowAt(anchor, corner: true);
        _timer.Start();
    }
}

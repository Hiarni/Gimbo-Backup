using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App;

public partial class MainWindow
{
    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        Vm = vm;
        vm.NavigateRequested += ShowPage;
        IsVisibleChanged += (_, _) => vm.WindowVisible = IsVisible && WindowState != WindowState.Minimized;
        StateChanged += (_, _) => vm.WindowVisible = IsVisible && WindowState != WindowState.Minimized;
        // Start im Infobereich: das Fenster erscheint nie, die Ereignisse oben kämen nicht (sonst rechnete der Takt wie bei offenem Fenster)
        vm.WindowVisible = IsVisible && WindowState != WindowState.Minimized;
        RestorePlacement();
        // erst jetzt steht der Bildschirm fest, auf dem das Fenster erscheint
        SourceInitialized += (_, _) => FitToWorkArea(place: true);
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => FitToWorkArea(place: false), DispatcherPriority.Background);
        Services.FileDrop.Enable(this, paths => FilesDropped?.Invoke(paths));
    }

    public MainViewModel Vm { get; }

    /// <summary>Dateien oder Ordner wurden ins Fenster gezogen.</summary>
    public Action<string[]>? FilesDropped { get; set; }

    /// <summary>Schließen versteckt das Fenster im Infobereich (falls gewünscht und möglich), sonst beendet es.</summary>
    public Func<bool>? CanHideToTray { get; set; }

    public Action? ExitRequested { get; set; }

    public bool ReallyClose { get; set; }

    public string CurrentPage { get; private set; } = "drives";

    public void ShowPage(string page)
    {
        CurrentPage = page;
        DrivesPage.Visibility = page == "drives" ? Visibility.Visible : Visibility.Collapsed;
        SchedulePage.Visibility = page == "schedule" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = page == "history" ? Visibility.Visible : Visibility.Collapsed;
        ReportsPage.Visibility = page == "reports" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;
        var nav = page switch { "schedule" => NavSchedule, "history" => NavHistory, "reports" => NavReports, "settings" => NavSettings, _ => NavDrives };
        if (nav.IsChecked != true) nav.IsChecked = true;
        if (page == "drives") Vm.SettingsChanged(); // Einstellungen evtl. geändert: Hinweise auf der Laufwerksseite auffrischen
        if (page == "schedule") Vm.LoadAutoDrives();
        if (page == "history") Vm.LoadHistory();
        if (page == "reports") Vm.LoadReports();
        if (page == "settings") _ = Vm.LoadOthersAsync();
    }

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (DrivesPage == null || Vm == null) return; // beim Laden des Fensters
        if (sender == NavDrives) ShowPage("drives");
        else if (sender == NavSchedule) ShowPage("schedule");
        else if (sender == NavHistory) ShowPage("history");
        else if (sender == NavReports) ShowPage("reports");
        else if (sender == NavSettings) ShowPage("settings");
    }

    private void OnExit(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton r) r.IsChecked = false;
        ExitRequested?.Invoke();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SavePlacement();
        if (Vm == null || App.ScreenshotFolder != null) ReallyClose = true;
        if (!ReallyClose && Vm!.Settings.CloseToTray && CanHideToTray?.Invoke() == true)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (!ReallyClose)
        {
            e.Cancel = true;
            ExitRequested?.Invoke();
            return;
        }
        base.OnClosing(e);
    }

    /// <summary>Mindestgröße aus MainWindow.xaml; auf kleinen Bildschirmen (Laptop mit 150 %) wird sie auf den Arbeitsbereich begrenzt.</summary>
    private const double BaseMinWidth = 1120, BaseMinHeight = 680;

    /// <summary>
    /// Fenster in den Arbeitsbereich seines Bildschirms einpassen: Mindestgröße und Größe höchstens so groß wie der Arbeitsbereich,
    /// place: zusätzlich so verschieben, dass es ganz darin liegt (die Titelleiste bleibt erreichbar). Gilt für den ersten Start
    /// und für eine auf einem großen Bildschirm gespeicherte Lage.
    /// </summary>
    private void FitToWorkArea(bool place)
    {
        if (App.ScreenshotFolder != null) return; // Screenshots liegen absichtlich außerhalb des Bildschirms
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        Rect wa = SystemParameters.WorkArea;
        if (Services.TrayNative.WorkAreaOf(hwnd) is { } px)
        {
            var m = target.TransformFromDevice;
            wa = new Rect(m.Transform(new Point(px.Left, px.Top)), m.Transform(new Point(px.Right, px.Bottom)));
        }
        if (wa.Width < 200 || wa.Height < 200) return;
        MinWidth = Math.Min(BaseMinWidth, wa.Width);
        MinHeight = Math.Min(BaseMinHeight, wa.Height);
        if (!place) return;
        if (Width > wa.Width) Width = wa.Width;
        if (Height > wa.Height) Height = wa.Height;
        if (double.IsNaN(Left) || double.IsNaN(Top))
        {
            // „Mitte des Bildschirms“: selbst mit der begrenzten Größe zentrieren, sonst läge die Titelleiste über dem oberen Rand
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = wa.Left + (wa.Width - Width) / 2;
            Top = wa.Top + (wa.Height - Height) / 2;
            return;
        }
        Left = Math.Max(wa.Left, Math.Min(Left, wa.Right - Width));
        Top = Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Height));
    }

    private void RestorePlacement()
    {
        var s = Vm.Settings;
        // Mindestgröße vorab auf den Arbeitsbereich des Hauptbildschirms begrenzen (genau für den Zielbildschirm in FitToWorkArea),
        // damit eine auf einem kleinen Bildschirm gespeicherte Größe nicht verworfen wird
        var wa = SystemParameters.WorkArea;
        if (App.ScreenshotFolder == null && wa.Width >= 200 && wa.Height >= 200)
        {
            MinWidth = Math.Min(BaseMinWidth, wa.Width);
            MinHeight = Math.Min(BaseMinHeight, wa.Height);
        }
        if (s.WindowWidth >= MinWidth && s.WindowHeight >= MinHeight)
        {
            Width = s.WindowWidth;
            Height = s.WindowHeight;
        }
        if (!double.IsNaN(s.WindowLeft) && !double.IsNaN(s.WindowTop))
        {
            var r = new Rect(s.WindowLeft, s.WindowTop, Width, Height);
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (screen.IntersectsWith(r) && r.Left >= screen.Left - 50 && r.Top >= screen.Top - 10)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = s.WindowLeft;
                Top = s.WindowTop;
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    public void SavePlacement()
    {
        if (App.ScreenshotFolder != null || !IsLoaded || Vm == null) return;
        var s = Vm.Settings;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (b.Width <= 0 || double.IsInfinity(b.Left)) return;
        s.WindowLeft = b.Left;
        s.WindowTop = b.Top;
        s.WindowWidth = b.Width;
        s.WindowHeight = b.Height;
        s.WindowMaximized = WindowState == WindowState.Maximized;
    }
}

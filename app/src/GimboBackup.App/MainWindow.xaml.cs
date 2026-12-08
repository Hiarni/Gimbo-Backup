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
        vm.ResetWindowRequested += ResetPlacement;
        IsVisibleChanged += (_, _) => vm.WindowVisible = IsVisible && WindowState != WindowState.Minimized;
        StateChanged += (_, _) => vm.WindowVisible = IsVisible && WindowState != WindowState.Minimized;
        // Start im Infobereich: das Fenster erscheint nie, die Ereignisse oben kämen nicht (sonst rechnete der Takt wie bei offenem Fenster)
        vm.WindowVisible = IsVisible && WindowState != WindowState.Minimized;
        RestorePlacement();
        // erst jetzt steht der Bildschirm fest, auf dem das Fenster erscheint
        SourceInitialized += (_, _) => FitToWorkArea(place: true);
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => FitToWorkArea(place: false), DispatcherPriority.Background);
    }

    public MainViewModel Vm { get; }

    /// <summary>Schließen versteckt das Fenster im Infobereich (falls gewünscht und möglich), sonst beendet es.</summary>
    public Func<bool>? CanHideToTray { get; set; }

    public Action? ExitRequested { get; set; }

    public bool ReallyClose { get; set; }

    public string CurrentPage { get; private set; } = "overview";

    public void ShowPage(string page)
    {
        CurrentPage = page;
        OverviewPage.Visibility = page == "overview" ? Visibility.Visible : Visibility.Collapsed;
        JobsPage.Visibility = page == "jobs" ? Visibility.Visible : Visibility.Collapsed;
        RestorePage.Visibility = page == "restore" ? Visibility.Visible : Visibility.Collapsed;
        RescuePage.Visibility = page == "rescue" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = page == "history" ? Visibility.Visible : Visibility.Collapsed;
        ReportsPage.Visibility = page == "reports" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;
        var nav = page switch { "jobs" => NavJobs, "restore" => NavRestore, "rescue" => NavRescue, "history" => NavHistory, "reports" => NavReports, "settings" => NavSettings, _ => NavOverview };
        if (nav.IsChecked != true) nav.IsChecked = true;
        if (page == "restore") Vm.OpenRestorePage();
        if (page == "rescue") _ = Vm.OpenRescuePageAsync();
        if (page == "history") Vm.LoadHistory();
        if (page == "reports") Vm.LoadReports();
        if (page == "overview") Vm.RefreshOverview();
    }

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (OverviewPage == null || Vm == null) return; // beim Laden des Fensters
        if (sender == NavOverview) ShowPage("overview");
        else if (sender == NavJobs) ShowPage("jobs");
        else if (sender == NavRestore) ShowPage("restore");
        else if (sender == NavRescue) ShowPage("rescue");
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

    /// <summary>Ursprüngliche Fenstergröße aus MainWindow.xaml (erster Start, „Zurücksetzen“ in den Einstellungen).</summary>
    private const double DefaultWidth = 1380, DefaultHeight = 880;

    /// <summary>
    /// „Fenstergröße zurücksetzen“: nicht mehr maximiert, Größe wie beim ersten Start (auf kleinen Bildschirmen höchstens der
    /// Arbeitsbereich) und mittig auf dem Bildschirm, auf dem das Fenster gerade liegt. Das Fenster kommt dabei nicht nach vorn.
    /// </summary>
    public void ResetPlacement()
    {
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        Rect wa = SystemParameters.WorkArea;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && PresentationSource.FromVisual(this)?.CompositionTarget is { } target
            && Services.TrayNative.WorkAreaOf(hwnd) is { } px)
        {
            var m = target.TransformFromDevice;
            var r = new Rect(m.Transform(new Point(px.Left, px.Top)), m.Transform(new Point(px.Right, px.Bottom)));
            if (r.Width >= 200 && r.Height >= 200) wa = r;
        }
        Width = Math.Max(MinWidth, Math.Min(DefaultWidth, wa.Width));
        Height = Math.Max(MinHeight, Math.Min(DefaultHeight, wa.Height));
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + (wa.Height - Height) / 2;
        SavePlacement();
        Vm.Settings.Save();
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

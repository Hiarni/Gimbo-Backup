using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App;

/// <summary>Rahmen des Fensters: Seitenleiste und Titelleiste.</summary>
public partial class MainWindow
{
    /// <summary>Breite der Seitenleiste mit Namen und nur mit Symbolen.</summary>
    internal const double WideBar = 92, SlimBar = 64;

    private readonly DispatcherTimer _pillTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private void InitShell()
    {
        VersionText.Text = MainViewModel.AppVersion;
        ApplySidebar(Vm.Settings.SidebarLabels);
        StateChanged += (_, _) => UpdateMaximized();
        _pillTimer.Tick += (_, _) => UpdateRunPill();
        IsVisibleChanged += (_, _) => UpdateRunPill();
        Vm.PropertyChanged += OnVmChanged;
        Closed += (_, _) => _pillTimer.Stop();
        UpdateRunPill();
        UpdateMaximized();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.AnyRunning)) UpdateRunPill();
        if (e.PropertyName is nameof(MainViewModel.FreeText) or nameof(MainViewModel.NextRunText)) FitTitlePills();
    }

    private void OnSidebarToggle(object sender, RoutedEventArgs e) => Vm.SidebarLabels = !Vm.SidebarLabels;

    /// <summary>Seitenleiste mit Namen unter den Symbolen oder nur mit Symbolen; Breite und Höhe der Einträge passen sich an.</summary>
    public void ApplySidebar(bool labels)
    {
        Nav.SetLabels(Sidebar, labels);
        Sidebar.Width = labels ? WideBar : SlimBar;
        SidebarToggle.Icon = new SymbolIcon { Symbol = labels ? SymbolRegular.PanelLeftContract24 : SymbolRegular.PanelLeftExpand24 };
        var tip = labels ? L.T("Seitenleiste: nur Symbole", "Sidebar: icons only") : L.T("Seitenleiste: mit Beschriftung", "Sidebar: with labels");
        SidebarToggle.ToolTip = tip;
        AutomationProperties.SetName(SidebarToggle, tip);
        FitSidebar(Sidebar.ActualHeight);
    }

    private void OnSidebarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged) FitSidebar(e.NewSize.Height);
    }

    private void FitSidebar(double height)
    {
        if (height <= 0) return;
        var labels = Nav.GetLabels(Sidebar);
        var (item, logo, tight) = SidebarLayout.For(height, labels);
        Logo.Height = logo;
        LogoImage.Width = LogoImage.Height = logo < 60 ? 28 : labels ? 34 : 30;
        Nav.SetTight(Sidebar, tight);
        Nav.SetItemHeight(Sidebar, item);
    }

    private void UpdateRunPill()
    {
        if (Vm.AnyRunning)
        {
            var s = AppTrayHost.Snapshot(Vm);
            RunDot.Tone = TrayCard.Tone(s.Phase);
            RunName.Text = s.Phase switch { TrayPhase.Paused => L.T("PAUSE", "PAUSED"), TrayPhase.Waiting => L.T("WARTET", "WAITING"), _ => L.T("LÄUFT", "RUNNING") };
            RunText.Text = $"{Vm.Jobs.Count(j => j.IsBusy)} · " + (double.IsNaN(s.ListPercent) ? "…" : Math.Floor(Math.Clamp(s.ListPercent, 0, 100)).ToString("0", L.Culture) + "\u00A0%");
        }
        // zählt nur, solange etwas läuft und das Fenster zu sehen ist
        if (Vm.AnyRunning && IsVisible) _pillTimer.Start();
        else _pillTimer.Stop();
        FitTitlePills();
    }

    private void OnTitleAreaSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) FitTitlePills();
    }

    // Schmales Fenster: erst fällt der freie Platz weg, dann der nächste Termin; der Stand des Laufs bleibt.
    private void FitTitlePills()
    {
        if (Vm == null) return;
        var width = TitleArea.ActualWidth;
        var busy = Vm.AnyRunning;
        RunPill.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        NextPill.Visibility = Vm.NextRunText is { Length: > 1 } && (width <= 0 || width >= (busy ? 780 : 640)) ? Visibility.Visible : Visibility.Collapsed;
        SpacePill.Visibility = Vm.FreeText.Length > 0 && (width <= 0 || width >= (busy ? 1000 : 860)) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateMaximized()
    {
        // Mit eigener Titelleiste ragt das maximierte Fenster über den Bildschirmrand: Rand ausgleichen.
        var max = WindowState == WindowState.Maximized;
        Root.Margin = new Thickness(max ? 7 : 0);
        MaxButton.Content = max ? "\uE923" : "\uE922";
        AutomationProperties.SetName(MaxButton, max ? L.T("Wiederherstellen", "Restore") : L.T("Maximieren", "Maximize"));
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}

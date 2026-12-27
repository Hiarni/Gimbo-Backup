using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shell;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Controls;

/// <summary>Weiteres Fenster (Aufgabe, Bericht, Lizenzen) mit derselben eigenen Titelleiste wie das Hauptfenster; Aussehen in Styles.xaml.</summary>
public class AppWindow : Window
{
    /// <summary>Auch Minimieren und Maximieren zeigen.</summary>
    public static readonly DependencyProperty FullControlsProperty = DependencyProperty.Register(nameof(FullControls), typeof(bool), typeof(AppWindow), new PropertyMetadata(false));

    public bool FullControls { get => (bool)GetValue(FullControlsProperty); set => SetValue(FullControlsProperty, value); }

    public AppWindow()
    {
        SetResourceReference(StyleProperty, typeof(AppWindow));
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 48, CornerRadius = default, GlassFrameThickness = new Thickness(0, 0, 0, 1), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false });
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Close") is Button close) close.Click += (_, _) => Close();
        if (GetTemplateChild("PART_Min") is Button min) min.Click += (_, _) => WindowState = WindowState.Minimized;
        if (GetTemplateChild("PART_Max") is Button max)
        {
            max.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            StateChanged += (_, _) => Update();
            Update();

            void Update()
            {
                var full = WindowState == WindowState.Maximized;
                max.Content = full ? "\uE923" : "\uE922";
                AutomationProperties.SetName(max, full ? L.T("Wiederherstellen", "Restore") : L.T("Maximieren", "Maximize"));
                // Mit eigener Titelleiste ragt das maximierte Fenster über den Bildschirmrand: Rand ausgleichen.
                if (GetTemplateChild("PART_Root") is FrameworkElement root) root.Margin = new Thickness(full ? 7 : 0);
            }
        }
    }
}

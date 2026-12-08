using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App.Controls;

/// <summary>
/// Lauf-Feld für Übersicht und Aufgaben: Schritte, was gerade mit welcher Datei wohin geschieht, Balken in der Farbe der
/// Aktivität, farbige Zähler je Art und was noch bleibt. DataContext: <see cref="JobViewModel"/>.
/// Compact: ohne Geschwindigkeit und Restzeit (die stehen in der Übersicht schon in der Kopfzeile).
/// </summary>
public partial class RunDetails : UserControl
{
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(RunDetails),
        new PropertyMetadata(false, (d, _) => ((RunDetails)d).ApplyCompact()));

    private JobViewModel? _job;

    public RunDetails()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Attach(e.NewValue as JobViewModel);
        Loaded += (_, _) => Attach(DataContext as JobViewModel);
        Unloaded += (_, _) => Attach(null);
        ApplyCompact();
    }

    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    private void Attach(JobViewModel? job)
    {
        if (_job != null) _job.PropertyChanged -= OnJobChanged;
        _job = job;
        if (_job != null) _job.PropertyChanged += OnJobChanged;
        ColorBar();
    }

    private void ApplyCompact()
    {
        FullOnly.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible;
        Bar.Height = Compact ? 6 : 8;
        ActivityBadge.Size = Compact ? 30 : 36;
    }

    private void OnJobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(JobViewModel.ActivityTone) or nameof(JobViewModel.ActivityText)) ColorBar();
    }

    /// <summary>Balken in der Farbe der Aktivität (Kopieren Akzent, Ersetzen lila, Verschieben gelb, Löschen rot).</summary>
    private void ColorBar()
    {
        if (_job is { HasActivity: true } j && UiConverters.ToneBrush.Convert(j.ActivityTone, typeof(Brush), null, System.Globalization.CultureInfo.CurrentCulture) is Brush b)
            Bar.Foreground = b;
        else
            Bar.ClearValue(ForegroundProperty);
    }
}

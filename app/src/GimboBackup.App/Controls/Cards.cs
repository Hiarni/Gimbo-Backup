using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Kennzahlkarte; Aussehen in Controls/Styles.xaml.</summary>
public sealed class KpiCard : Control
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(Brush), typeof(KpiCard), new PropertyMetadata(null));
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(string), typeof(KpiCard), new PropertyMetadata(""));
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(nameof(Caption), typeof(string), typeof(KpiCard), new PropertyMetadata(""));
    public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(nameof(Detail), typeof(string), typeof(KpiCard), new PropertyMetadata(""));
    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register(nameof(Share), typeof(double), typeof(KpiCard), new PropertyMetadata(double.NaN));

    public Brush? Tone { get => (Brush?)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public string Detail { get => (string)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    /// <summary>Anteil 0–100 für den Balken unten, NaN blendet ihn aus.</summary>
    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }
}

/// <summary>Kopf einer Karte; Content steht rechts (z. B. Knöpfe).</summary>
public sealed class PanelHeader : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(PanelHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(PanelHeader), new PropertyMetadata(""));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
}

/// <summary>Legt je nach Breite 1/1, 1/2 oder 1/3 … der Elemente in eine Zeile (6 → 6, 3 oder 2 Spalten), damit Karten nicht zu schmal werden; alle Karten einer Zeile sind gleich hoch.</summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(AdaptiveGrid), new FrameworkPropertyMetadata(170d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(AdaptiveGrid), new FrameworkPropertyMetadata(14d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private List<UIElement> Visible => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();

    private int Columns(double width, int n)
    {
        if (n == 0) return 1;
        if (double.IsInfinity(width)) return n;
        for (var rows = 1; rows <= n; rows++)
        {
            var cols = (int)Math.Ceiling(n / (double)rows);
            if ((width - Gap * (cols - 1)) / cols >= MinItemWidth) return cols;
        }
        return 1;
    }

    private double[] _rowHeights = [];
    private int _measuredCols;

    protected override Size MeasureOverride(Size available)
    {
        var items = Visible;
        foreach (UIElement c in InternalChildren)
            if (c.Visibility == Visibility.Collapsed) c.Measure(new Size(0, 0));
        var cols = Columns(available.Width, items.Count);
        var w = double.IsInfinity(available.Width) ? MinItemWidth : Math.Max(0, (available.Width - Gap * (cols - 1)) / cols);
        var rows = (int)Math.Ceiling(items.Count / (double)cols);
        _rowHeights = new double[rows];
        _measuredCols = cols;
        for (var i = 0; i < items.Count; i++)
        {
            items[i].Measure(new Size(w, double.PositiveInfinity));
            _rowHeights[i / cols] = Math.Max(_rowHeights[i / cols], items[i].DesiredSize.Height);
        }
        var height = _rowHeights.Sum() + Gap * Math.Max(0, rows - 1);
        var width = double.IsInfinity(available.Width) ? cols * w + Gap * (cols - 1) : available.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var items = Visible;
        var cols = Columns(final.Width, items.Count);
        var w = Math.Max(0, (final.Width - Gap * (cols - 1)) / cols);
        var rows = (int)Math.Ceiling(items.Count / (double)cols);
        if (_rowHeights.Length != rows || cols != _measuredCols)
        {
            // Anordnen mit anderer Breite als beim Messen ergibt eine andere Aufteilung: Zeilenhöhen neu bestimmen, sonst bekämen die Karten Höhe 0.
            _rowHeights = new double[rows];
            for (var i = 0; i < items.Count; i++)
            {
                items[i].Measure(new Size(w, double.PositiveInfinity));
                _rowHeights[i / cols] = Math.Max(_rowHeights[i / cols], items[i].DesiredSize.Height);
            }
            _measuredCols = cols;
        }
        var y = 0d;
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var i = r * cols + c;
                if (i >= items.Count) break;
                items[i].Arrange(new Rect(c * (w + Gap), y, w, _rowHeights[r]));
            }
            y += _rowHeights[r] + Gap;
        }
        return final;
    }
}

/// <summary>Titel links, zweites Kind rechts daneben; reicht die Breite nicht, steht es darunter.</summary>
public sealed class HeadPanel : Panel
{
    private const double MinTitle = 260, Gap = 12;

    private bool _below;

    protected override Size MeasureOverride(Size available)
    {
        if (InternalChildren.Count < 2) return new Size();
        UIElement title = InternalChildren[0], rest = InternalChildren[1];
        rest.Measure(available);
        title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var want = Math.Min(title.DesiredSize.Width, Math.Max(MinTitle, available.Width * 0.5));
        _below = rest.DesiredSize.Width > 0 && !double.IsInfinity(available.Width) && want + rest.DesiredSize.Width > available.Width;
        title.Measure(new Size(_below ? available.Width : Math.Max(0, available.Width - rest.DesiredSize.Width), double.PositiveInfinity));
        var width = double.IsInfinity(available.Width) ? title.DesiredSize.Width + rest.DesiredSize.Width : available.Width;
        return _below
            ? new Size(width, title.DesiredSize.Height + Gap + rest.DesiredSize.Height)
            : new Size(width, Math.Max(title.DesiredSize.Height, rest.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (InternalChildren.Count < 2) return final;
        UIElement title = InternalChildren[0], rest = InternalChildren[1];
        if (_below)
        {
            title.Arrange(new Rect(0, 0, final.Width, title.DesiredSize.Height));
            rest.Arrange(new Rect(0, title.DesiredSize.Height + Gap, Math.Min(final.Width, rest.DesiredSize.Width), rest.DesiredSize.Height));
        }
        else
        {
            var w = Math.Min(final.Width, rest.DesiredSize.Width);
            title.Arrange(new Rect(0, 0, final.Width - w, final.Height));
            rest.Arrange(new Rect(final.Width - w, 0, w, final.Height));
        }
        return final;
    }
}

/// <summary>Zahl &gt; 0 → sichtbar; Parameter "number": jede Zahl außer NaN; "invert" kehrt um.</summary>
public sealed class PositiveVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var v = value switch { int i => i, double d => d, long l => l, _ => double.NaN };
        var show = parameter as string == "number" ? !double.IsNaN(v) : v > 0 && !double.IsNaN(v);
        if (parameter as string == "invert") show = !show;
        return show ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

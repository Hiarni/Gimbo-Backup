using System.Collections;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GimboBackup.App.Controls;

/// <summary>Fortschrittsring (0–100) mit runden Enden. Inhalt in der Mitte setzt die Seite per Grid darüber.</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(RingGauge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(nameof(TrackBrush), typeof(Brush), typeof(RingGauge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush? Brush { get => (Brush?)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness) return;
        var brush = Brush ?? Tones.Accent;
        var r = (size - Thickness) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var track = new Pen(TrackBrush ?? Tones.Tint(brush, 0.18), Thickness);
        dc.DrawEllipse(null, track, c, r, r);
        var v = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 100);
        if (v <= 0) return;
        var pen = new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (v >= 99.95)
        {
            dc.DrawEllipse(null, pen, c, r, r);
            return;
        }
        dc.DrawGeometry(null, pen, Arc(c, r, 0, v / 100 * 360));
    }

    internal static Point On(Point c, double r, double deg)
    {
        var a = (deg - 90) * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
    }

    internal static Geometry Arc(Point c, double r, double fromDeg, double toDeg)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(On(c, r, fromDeg), false, false);
            ctx.ArcTo(On(c, r, toDeg), new Size(r, r), 0, toDeg - fromDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>Verlaufskurve mit getönter Fläche: neuester Wert rechts, wächst von dort nach links, bis <see cref="Slots"/> Werte da sind.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SlotsProperty = DependencyProperty.Register(nameof(Slots), typeof(int), typeof(Sparkline), new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush? Brush { get => (Brush?)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
    public int Slots { get => (int)GetValue(SlotsProperty); set => SetValue(SlotsProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 4) return;
        // auch leere Stellen zeigen den ToolTip
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var brush = Brush ?? Tones.Accent;
        var values = Values;
        dc.DrawLine(new Pen(Tones.Tint(brush, 0.25), 1), new Point(0, h - 0.5), new Point(w, h - 0.5));
        if (values is not { Count: > 1 }) return;
        double max = values.Max(), step = w / (Math.Max(2, Slots) - 1), left = w - (values.Count - 1) * step;
        if (max <= 0) return;
        Point At(int i) => new(left + i * step, h - 1 - values[i] / max * (h - 3));
        StreamGeometry Path(bool area)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(area ? new Point(left, h) : At(0), area, area);
                for (int i = area ? 0 : 1; i < values.Count; i++) ctx.LineTo(At(i), true, true);
                if (area) ctx.LineTo(new Point(w, h), true, false);
            }
            g.Freeze();
            return g;
        }
        dc.DrawGeometry(Tones.Tint(brush, 0.16), null, Path(true));
        dc.DrawGeometry(null, new Pen(brush, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Path(false));
    }
}

using System.Windows;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Fortschrittsring 0–100, unten offen; den Inhalt in der Mitte setzt die Seite per Grid darüber.</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(15d, FrameworkPropertyMetadataOptions.AffectsRender));

    // Winkel ab oben im Uhrzeigersinn
    private const double Start = 225, Sweep = 270;

    public RingGauge()
    {
        Loaded += (_, _) => { ThemeBrushes.Changed -= InvalidateVisual; ThemeBrushes.Changed += InvalidateVisual; };
        Unloaded += (_, _) => ThemeBrushes.Changed -= InvalidateVisual;
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        var t = Thickness;
        var r = (size - t) / 2 - t * 0.6; // Platz für das Leuchten
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawGeometry(null, Pen(Design.Brush("Track"), t), Arc(c, r, Start, Start + Sweep));
        // Teilstriche nur bei großen Ringen, in kleinen kreuzen sie sich in der Mitte
        for (var i = 0; i <= 10 && r - t / 2 - 14 > 40; i++)
        {
            var a = Start + Sweep * i / 10;
            dc.DrawLine(Pen(Design.Brush("Track"), 1.2), On(c, r - t / 2 - 6, a), On(c, r - t / 2 - (i % 5 == 0 ? 14 : 10), a));
        }
        var v = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 100) / 100;
        if (v <= 0.001) return;
        var arc = Arc(c, r, Start, Start + Sweep * v);
        Color from = Design.Color("Accent"), to = Design.Color("AccentHi");
        dc.DrawGeometry(null, Pen(new SolidColorBrush(Contrast.WithAlpha(from, 0.1)), t * 2.2), arc);
        dc.DrawGeometry(null, Pen(new LinearGradientBrush(from, to, new Point(0, 1), new Point(1, 0)), t), arc);
        dc.DrawEllipse(Design.Brush("Bg2"), null, On(c, r, Start + Sweep * v), t * 0.26, t * 0.26);
    }

    private static Pen Pen(Brush brush, double thickness)
    {
        var p = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return p;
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

    public Sparkline()
    {
        Loaded += (_, _) => { ThemeBrushes.Changed -= InvalidateVisual; ThemeBrushes.Changed += InvalidateVisual; };
        Unloaded += (_, _) => ThemeBrushes.Changed -= InvalidateVisual;
    }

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
        dc.DrawLine(new Pen(Design.Brush("Track"), 1), new Point(0, h - 0.5), new Point(w, h - 0.5));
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
        dc.PushOpacity(0.16);
        dc.DrawGeometry(brush, null, Path(true));
        dc.Pop();
        dc.DrawGeometry(null, new Pen(brush, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Path(false));
    }
}

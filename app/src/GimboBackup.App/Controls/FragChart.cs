using System.Globalization;
using System.Windows;
using System.Windows.Media;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Controls;

/// <summary>
/// Fragmentierung über die Zeit: Linie mit Punkten, Optimierungen als grüne Punkte, Schwelle der Automatik gestrichelt.
/// Gezeichnet statt aus Steuerelementen gebaut, damit es bei hunderten Punkten leicht bleibt.
/// </summary>
public sealed class FragChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<FragPoint>), typeof(FragChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThresholdProperty = DependencyProperty.Register(nameof(Threshold), typeof(double), typeof(FragChart),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<FragPoint>? Points { get => (IReadOnlyList<FragPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }

    /// <summary>Schwelle in Prozent (0 = keine Linie).</summary>
    public double Threshold { get => (double)GetValue(ThresholdProperty); set => SetValue(ThresholdProperty, value); }

    public FragChart()
    {
        ThemeBrushes.Changed += InvalidateVisual;
        Height = 120;
    }

    private Typeface Face => new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private FormattedText Label(string s, Brush b) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 10.5, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var pts = Points;
        var faint = ThemeBrushes.TextTertiary;
        var grid = new Pen(Tones.Tint(faint, 0.25), 1);
        const double left = 34, bottom = 18, top = 6, right = 6;
        double pw = w - left - right, ph = h - top - bottom;
        if (pw < 40 || ph < 30) return;

        double maxPct = Math.Max(Math.Max(Threshold * 1.25, 2), (pts?.Count > 0 ? pts.Max(p => p.Fragmentation) * 100 : 0) * 1.15);
        double step = maxPct <= 4 ? 1 : maxPct <= 10 ? 2 : maxPct <= 25 ? 5 : maxPct <= 50 ? 10 : 20;
        maxPct = Math.Ceiling(maxPct / step) * step;

        // waagerechte Hilfslinien mit Prozent
        for (double v = 0; v <= maxPct + 0.001; v += step)
        {
            double y = top + ph - v / maxPct * ph;
            dc.DrawLine(grid, new Point(left, y), new Point(left + pw, y));
            var t = Label(Fmt.Percent(v / 100, 0), faint);
            dc.DrawText(t, new Point(left - 6 - t.Width, y - t.Height / 2));
        }
        if (Threshold > 0 && Threshold <= maxPct)
        {
            double y = top + ph - Threshold / maxPct * ph;
            var warn = ThemeBrushes.Warn;
            dc.DrawLine(new Pen(warn, 1.2) { DashStyle = new DashStyle([4, 3], 0) }, new Point(left, y), new Point(left + pw, y));
        }
        if (pts == null || pts.Count == 0)
        {
            var t = Label(L.T("Noch kein Verlauf", "No history yet"), faint);
            dc.DrawText(t, new Point(left + (pw - t.Width) / 2, top + (ph - t.Height) / 2));
            return;
        }

        var t0 = pts[0].Time;
        var t1 = pts[^1].Time;
        double span = Math.Max((t1 - t0).TotalHours, 24);
        Point P(FragPoint p) => new(left + (p.Time - t0).TotalHours / span * pw, top + ph - Math.Min(p.Fragmentation * 100, maxPct) / maxPct * ph);

        // Datum links und rechts
        string fmt = L.German ? "dd.MM." : "d MMM";
        var a = Label(t0.ToString(fmt, L.Culture), faint);
        var b = Label(t1.ToString(fmt, L.Culture), faint);
        dc.DrawText(a, new Point(left, h - a.Height));
        if (pts.Count > 1) dc.DrawText(b, new Point(left + pw - b.Width, h - b.Height));

        var accent = Tones.Accent;
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(P(pts[0]), false, false);
            for (int i = 1; i < pts.Count; i++) g.LineTo(P(pts[i]), true, true);
        }
        line.Freeze();
        // Fläche darunter, leicht getönt
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(P(pts[0]).X, top + ph), true, true);
            foreach (var p in pts) g.LineTo(P(p), true, true);
            g.LineTo(new Point(P(pts[^1]).X, top + ph), true, true);
        }
        area.Freeze();
        dc.DrawGeometry(Tones.Tint(accent, 0.12), null, area);
        dc.DrawGeometry(null, new Pen(accent, 2) { LineJoin = PenLineJoin.Round }, line);
        var ok = ThemeBrushes.Ok;
        foreach (var p in pts)
        {
            var c = P(p);
            if (p.AfterRun) dc.DrawEllipse(ok, null, c, 4, 4);
            else if (pts.Count <= 60) dc.DrawEllipse(accent, null, c, 2.4, 2.4);
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using GimboBackup.App.Services;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace GimboBackup.App.Controls;

/// <summary>Bausteine für Karte, Hinweisfenster und Menü am Infobereich. Farben kommen aus den WPF-UI-Ressourcen
/// (wechseln mit dem Design) bzw. aus <see cref="ThemeColors"/> und <see cref="Palette"/>.</summary>
internal static class TrayUi
{
    public const double CardWidth = 348;

    public static TextBlock Text(string text, double size = 13, string brush = "TextFillColorPrimaryBrush", FontWeight? weight = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static bool Light => Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() == Wpf.Ui.Appearance.ApplicationTheme.Light;

    /// <summary>Farbiges Abzeichen mit getönter Fläche und gut lesbarer Schrift in derselben Farbe.</summary>
    public static Border Chip(string text, SolidColorBrush? color)
    {
        var t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 3), Child = t, VerticalAlignment = VerticalAlignment.Center };
        if (color is null)
        {
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            b.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
            b.BorderThickness = new Thickness(1);
            b.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        }
        else
        {
            // Getönter Grund, Schrift in derselben Farbe, aber so kräftig, dass sie darauf mindestens 4,5:1 erreicht.
            var tint = Light ? 0.13 : 0.18;
            t.Foreground = ThemeBrushes.ReadableText(color, tint);
            b.Background = ThemeBrushes.Tint(color, tint);
        }
        return b;
    }

    /// <summary>Schmaler Balken in Akzentfarbe.</summary>
    public static Grid Bar(double percent, bool indeterminate = false, double height = 4)
    {
        var p = indeterminate || double.IsNaN(percent) ? 0 : Math.Clamp(percent, 0, 100);
        var g = new Grid { Height = height, ClipToBounds = true };
        var track = new Border { CornerRadius = new CornerRadius(height / 2) };
        track.SetResourceReference(Border.BackgroundProperty, "ControlStrongFillColorDisabledBrush");
        track.Opacity = 0.55;
        g.Children.Add(track);
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(p, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - p, GridUnitType.Star) });
        Grid.SetColumnSpan(track, 2);
        var fill = new Border { CornerRadius = new CornerRadius(height / 2) };
        fill.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
        g.Children.Add(fill);
        return g;
    }

    /// <summary>Gestapelter Balken: komprimiert (grün), schon in Ordnung (grau), übersprungen (gelb), Fehler (rot).</summary>
    public static Grid StackBar(RunCounts c, double height = 6)
    {
        var g = new Grid { Height = height };
        var parts = Segments(c).ToList();
        if (parts.Count == 0)
        {
            var empty = new Border { CornerRadius = new CornerRadius(height / 2) };
            empty.SetResourceReference(Border.BackgroundProperty, "ControlStrongFillColorDisabledBrush");
            g.Children.Add(empty);
            return g;
        }
        for (var i = 0; i < parts.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(parts[i].Count, GridUnitType.Star), MinWidth = 4 });
            var left = i == 0 ? height / 2 : 0;
            var right = i == parts.Count - 1 ? height / 2 : 0;
            var seg = new Border
            {
                Background = parts[i].Brush,
                CornerRadius = new CornerRadius(left, right, right, left),
                Margin = new Thickness(0, 0, i == parts.Count - 1 ? 0 : 2, 0),
            };
            Grid.SetColumn(seg, i);
            g.Children.Add(seg);
        }
        return g;
    }

    // Balkenfarben (hell, dunkel): auf Karte bzw. Benachrichtigung mindestens 3:1, Bedeutung wie überall (grün, grau, gelb, rot).
    private static readonly (SolidColorBrush Light, SolidColorBrush Dark) SegGreen = (Palette.B("#1A7F37"), Palette.B("#3FB950"));
    private static readonly (SolidColorBrush Light, SolidColorBrush Dark) SegSlate = (Palette.B("#6E7781"), Palette.B("#8B949E"));
    private static readonly (SolidColorBrush Light, SolidColorBrush Dark) SegAmber = (Palette.B("#B45309"), Palette.B("#D29922"));
    private static readonly (SolidColorBrush Light, SolidColorBrush Dark) SegRed = (Palette.B("#CF222E"), Palette.B("#F85149"));

    /// <summary>Teile des gestapelten Balkens im aktuellen Design der App.</summary>
    public static IEnumerable<(int Count, SolidColorBrush Brush, string Label)> Segments(RunCounts c) => Segments(c, Light);

    /// <summary>Teile des gestapelten Balkens für helles oder dunkles Design (Benachrichtigungsbild: nach Windows).</summary>
    public static IEnumerable<(int Count, SolidColorBrush Brush, string Label)> Segments(RunCounts c, bool light)
    {
        SolidColorBrush Pick((SolidColorBrush Light, SolidColorBrush Dark) p) => light ? p.Light : p.Dark;
        if (c.Compressed > 0) yield return (c.Compressed, Pick(SegGreen), L.T("optimiert", "optimized"));
        if (c.Ok > 0) yield return (c.Ok, Pick(SegSlate), L.T("schon in Ordnung", "already fine"));
        if (c.Skipped > 0) yield return (c.Skipped, Pick(SegAmber), L.T("übersprungen", "skipped"));
        if (c.Errors > 0) yield return (c.Errors, Pick(SegRed), c.Errors == 1 ? L.T("Fehler", "error") : L.T("Fehler", "errors"));
    }

    /// <summary>Das Symbol aus dem Infobereich (Kachel mit Kästchen) für Hinweisfenster und Infobereich-Karte.</summary>
    public static Image AppIcon(double size)
    {
        var img = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        try
        {
            img.Source = new BitmapImage(new Uri(size > 24 ? "pack://application:,,,/GimboBackup;component/Assets/tray-256.png" : "pack://application:,,,/GimboBackup;component/Assets/tray-64.png"));
        }
        catch
        {
        }
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    /// <summary>Kartenfläche wie eine WPF-UI-Karte: Grund des Designs, darüber die Kartenfarbe, feiner Rand.</summary>
    public static Border Surface(UIElement content, double width = CardWidth)
    {
        var inner = new Border { Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(8), Child = content };
        inner.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        var outer = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = inner, Width = width };
        outer.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");
        outer.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return outer;
    }

    /// <summary>Rand mit Schatten um eine Karte (das Fenster ist durchsichtig, der Schatten liegt im Rand).</summary>
    public static Border Shadowed(FrameworkElement card) => new()
    {
        Padding = new Thickness(ShadowMargin),
        Background = Brushes.Transparent,
        Child = new Border
        {
            Child = card,
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = Light ? 0.22 : 0.45, Color = Colors.Black },
        },
    };

    public const double ShadowMargin = 18;
}

/// <summary>Fortschrittsring mit Prozent in der Mitte.</summary>
internal sealed class Ring : FrameworkElement
{
    public double Value { get; init; }
    public double Thickness { get; init; } = 5;

    protected override Size MeasureOverride(Size availableSize) => new(Width is > 0 ? Width : 56, Height is > 0 ? Height : 56);

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        var r = (size - Thickness) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var track = TryFindResource("ControlStrongFillColorDisabledBrush") as Brush ?? Brushes.Gray;
        var trackPen = new Pen(track, Thickness) { };
        dc.PushOpacity(0.55);
        dc.DrawEllipse(null, trackPen, c, r, r);
        dc.Pop();
        var accent = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.DodgerBlue;
        var v = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 100);
        if (v <= 0) return;
        var pen = new Pen(accent, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (v >= 99.95)
        {
            dc.DrawEllipse(null, pen, c, r, r);
            return;
        }
        var angle = v / 100 * 360;
        Point At(double deg)
        {
            var rad = (deg - 90) * Math.PI / 180;
            return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
        }
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(0), false, false);
            ctx.ArcTo(At(angle), new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>Karte beim Klick auf das Symbol im Infobereich.</summary>
internal static class TrayCard
{
    public static Border Build(TrayState s, DateTime now)
    {
        var root = new StackPanel();

        // Kopf: Symbol, Name, Abzeichen mit Phase und Profil
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(TrayUi.AppIcon(18));
        var title = TrayUi.Text(App.Title, 14, weight: FontWeights.SemiBold);
        title.Margin = new Thickness(8, 0, 10, 0);
        Grid.SetColumn(title, 1);
        head.Children.Add(title);
        var chip = TrayUi.Chip(s.PhaseText, s.Phase switch
        {
            TrayPhase.Paused => ThemeColors.Warn,
            TrayPhase.Running or TrayPhase.Starting => ThemeColors.Info,
            _ => null,
        });
        Grid.SetColumn(chip, 2);
        head.Children.Add(chip);
        root.Children.Add(head);

        if (s.Active)
        {
            // Ring mit Gesamtfortschritt, daneben Dateien und Restzeit
            var sum = new Grid { Margin = new Thickness(0, 14, 0, 2) };
            sum.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sum.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var ringBox = new Grid { Width = 58, Height = 58 };
            ringBox.Children.Add(new Ring { Value = s.ListPercent, Width = 58, Height = 58, Thickness = 5 });
            var pct = TrayUi.Text(Math.Floor(double.IsNaN(s.ListPercent) ? 0 : Math.Clamp(s.ListPercent, 0, 100)).ToString("0", L.Culture) + "\u00A0%", 14, weight: FontWeights.SemiBold);
            pct.HorizontalAlignment = HorizontalAlignment.Center;
            ringBox.Children.Add(pct);
            sum.Children.Add(ringBox);
            var lines = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(TrayUi.Text(s.FilesText, 13, weight: FontWeights.SemiBold));
            var rest = s.RemainingText(now);
            if (s.Phase == TrayPhase.Paused) rest = s.BatteryPaused ? L.T("geht am Netz von selbst weiter", "continues on mains power") : s.AutoPaused ? L.T("geht von selbst weiter, wenn der PC frei ist", "continues on its own when the PC is free") : L.T("angehalten, Fortsetzen im Menü", "on hold, resume from the menu");
            else if (rest.Length == 0 && s.Slots.Count == 0 && s.Status.Length > 0) rest = s.Status;
            if (rest.Length > 0)
            {
                var r = TrayUi.Text(rest, 12, "TextFillColorSecondaryBrush");
                r.Margin = new Thickness(0, 3, 0, 0);
                lines.Children.Add(r);
            }
            Grid.SetColumn(lines, 1);
            sum.Children.Add(lines);
            root.Children.Add(sum);

            foreach (var slot in s.Slots) root.Children.Add(SlotRow(slot));
        }
        else
        {
            var idle = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            idle.Children.Add(TrayUi.Text(L.T("Bereit", "Ready") + (s.Profile.Length > 0 ? " · " + s.Profile : ""), 13, weight: FontWeights.SemiBold));
            if (s.LastRun.Length > 0)
            {
                var last = TrayUi.Text(L.T("Letzter Lauf: ", "Last run: ") + s.LastRun, 12, "TextFillColorSecondaryBrush");
                last.Margin = new Thickness(0, 4, 0, 0);
                idle.Children.Add(last);
            }
            if (s.Status.Length > 0)
            {
                var st = TrayUi.Text(s.Status, 12, "TextFillColorSecondaryBrush", wrap: true);
                st.MaxHeight = 34;
                st.Margin = new Thickness(0, 4, 0, 0);
                idle.Children.Add(st);
            }
            root.Children.Add(idle);
        }

        if (s.OtherWork.Length > 0)
        {
            var o = TrayUi.Text(s.OtherWork, 12, "TextFillColorSecondaryBrush");
            o.Margin = new Thickness(0, 10, 0, 0);
            root.Children.Add(o);
        }

        if (s.Update.Length > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(new SymbolIcon { Symbol = SymbolRegular.ArrowDownload24, FontSize = 14, Foreground = ThemeColors.Info, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var u = TrayUi.Text(s.Update, 12);
            u.Foreground = ThemeColors.Info;
            u.MaxWidth = TrayUi.CardWidth - 60;
            row.Children.Add(u);
            root.Children.Add(row);
        }

        var c = s.Counts;
        if (c.Compressed + c.Skipped + c.Errors > 0 || c.HasGain)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            void Add(string text, SolidColorBrush color)
            {
                var ch = TrayUi.Chip(text, color);
                ch.Margin = new Thickness(0, 0, 6, 4);
                chips.Children.Add(ch);
            }
            var n = (int x) => x.ToString("N0", L.Culture);
            Add(n(c.Compressed) + " " + L.T("optimiert", "optimized"), ThemeColors.Ok);
            if (c.HasGain) Add(c.Gain, ThemeColors.Info);
            if (c.Errors > 0) Add(n(c.Errors) + " " + (c.Errors == 1 ? L.T("Fehler", "error") : L.T("Fehler", "errors")), ThemeColors.Err);
            if (c.Skipped > 0) Add(n(c.Skipped) + " " + L.T("übersprungen", "skipped"), ThemeColors.Warn);
            root.Children.Add(chips);
        }

        return TrayUi.Surface(root);
    }

    private static UIElement SlotRow(TraySlot slot)
    {
        var box = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = TrayUi.Text(slot.File, 13);
        top.Children.Add(name);
        var pct = TrayUi.Text(slot.PercentText, 13, weight: FontWeights.SemiBold);
        pct.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(pct, 1);
        top.Children.Add(pct);
        box.Children.Add(top);
        var bar = TrayUi.Bar(slot.Percent, slot.Indeterminate);
        bar.Margin = new Thickness(0, 6, 0, 5);
        box.Children.Add(bar);
        if (slot.Activity.Length > 0 && slot.Current.Length > 0)
        {
            // was gerade mit welcher Datei geschieht, in der Farbe der Aktivität
            var now = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var chip = TrayUi.Chip(slot.Activity, UiConverters.ToneBrush.Convert(slot.ActivityTone, typeof(SolidColorBrush), null, L.Culture) as SolidColorBrush);
            chip.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(chip, Dock.Left);
            now.Children.Add(chip);
            var file = TrayUi.Text(slot.Current, 12, "TextFillColorSecondaryBrush");
            file.TextTrimming = TextTrimming.CharacterEllipsis;
            file.VerticalAlignment = VerticalAlignment.Center;
            file.ToolTip = slot.Current;
            now.Children.Add(file);
            box.Children.Add(now);
        }
        var detail = slot.Detail;
        if (detail.Length > 0) box.Children.Add(TrayUi.Text(detail, 12, "TextFillColorTertiaryBrush"));
        if (slot.Tally.Length > 0)
        {
            var tally = TrayUi.Text(slot.Tally, 12, "TextFillColorTertiaryBrush");
            tally.TextTrimming = TextTrimming.CharacterEllipsis;
            tally.Margin = new Thickness(0, 2, 0, 0);
            box.Children.Add(tally);
        }
        return box;
    }
}

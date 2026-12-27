using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using GimboBackup.App.Services;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace GimboBackup.App.Controls;

/// <summary>Bausteine für Karte, Hinweise, Rückfragen und Menü.</summary>
internal static class TrayUi
{
    public const double CardWidth = 366;

    public static readonly GridLength Star = new(1, GridUnitType.Star);

    public static TextBlock Text(string text, double size = 13, string brush = "Text1", FontWeight? weight = null, bool wrap = false)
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

    /// <summary>Text in einem Stil aus Styles.xaml („Caps“, „Num“, „Faint“).</summary>
    public static TextBlock Styled(string text, string style, double size = 0)
    {
        var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (size > 0) t.FontSize = size;
        return t;
    }

    public static Grid Columns(params GridLength[] widths)
    {
        var g = new Grid();
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    public static T At<T>(T element, int column) where T : UIElement
    {
        Grid.SetColumn(element, column);
        return element;
    }

    public static Border StatusPill(string text, UiTone tone)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new UiDot { Tone = tone, Margin = new Thickness(0, 0, 7, 0) });
        var t = Text(text, 12, "Text2");
        t.MaxWidth = 170;
        row.Children.Add(t);
        var b = new Border { Child = row };
        b.SetResourceReference(FrameworkElement.StyleProperty, "Pill");
        b.Margin = new Thickness(0);
        return b;
    }

    public static ProgressBar Bar(double percent, bool indeterminate = false, double height = 6) =>
        new() { Height = height, Value = indeterminate || double.IsNaN(percent) ? 0 : Math.Clamp(percent, 0, 100) };

    /// <summary>Knopfreihe über die ganze Breite.</summary>
    public static UIElement ButtonRow(IReadOnlyList<(string Label, SymbolRegular? Icon, bool Primary, bool Enabled, Action Click)> buttons)
    {
        var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = buttons.Count, Margin = new Thickness(-5, 14, -5, 0) };
        foreach (var (label, icon, primary, enabled, click) in buttons)
        {
            var b = new Button
            {
                Content = label,
                Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Secondary,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(5, 0, 5, 0),
                IsEnabled = enabled,
                Focusable = false,
            };
            if (icon is { } i) b.Icon = new SymbolIcon { Symbol = i };
            b.Click += (_, _) => click();
            row.Children.Add(b);
        }
        // Klicks auf gesperrte Knöpfe hier abfangen: sie gälten sonst der Karte und öffneten das Programm
        var area = new Border { Background = Brushes.Transparent, Child = row };
        area.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return area;
    }

    /// <summary>Das Symbol aus dem Infobereich in der passenden Größe aus der ICO-Datei (kein verkleinertes großes Bild, das wirkt unscharf).</summary>
    public static Image AppIcon(double size)
    {
        var img = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        try
        {
            var scale = Application.Current?.MainWindow is { } w ? VisualTreeHelper.GetDpi(w).DpiScaleX : 1.0;
            _symbolFrames ??= BitmapDecoder.Create(new Uri("pack://application:,,,/GimboBackup;component/Assets/GimboBackup-tray.ico"),
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderBy(f => f.PixelWidth).ToArray();
            img.Source = _symbolFrames.FirstOrDefault(f => f.PixelWidth >= Math.Round(size * scale)) ?? _symbolFrames.LastOrDefault();
        }
        catch
        {
        }
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    private static BitmapFrame[]? _symbolFrames;

    public static Border Surface(UIElement content, double width = CardWidth, double padding = 18)
    {
        var card = new Border { Width = width, Padding = new Thickness(padding), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = content, UseLayoutRounding = true };
        card.SetResourceReference(Border.BackgroundProperty, "Bg2");
        card.SetResourceReference(Border.BorderBrushProperty, "Stroke2");
        card.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "UiFont");
        card.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text1");
        // durchsichtiges Fenster: ClearType nur auf deckendem Grund und nur auf Ansage
        RenderOptions.SetClearTypeHint(card, ClearTypeHint.Enabled);
        return card;
    }

    /// <summary>Karte mit getöntem Kopf (<see cref="PopHead"/>) für Hinweise und Rückfragen.</summary>
    public static Border Pop(UIElement head, FrameworkElement body, double width)
    {
        var root = new StackPanel();
        root.Children.Add(head);
        body.Margin = new Thickness(18, 4, 18, 18);
        root.Children.Add(body);
        return Surface(root, width, 0);
    }

    public static Border PopHead(UiTone tone, SymbolRegular symbol, string title, string sub, params UIElement[] right)
    {
        var tile = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top };
        tile.SetResourceReference(Border.BackgroundProperty, UiTheme.FillKey(tone));
        tile.Child = new UiIcon { Symbol = symbol, Tone = tone, Size = 22, HorizontalAlignment = HorizontalAlignment.Center };
        var texts = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var heading = Text(title, 15, weight: FontWeights.SemiBold, wrap: true);
        heading.TextTrimming = TextTrimming.None;
        texts.Children.Add(heading);
        if (sub.Length > 0)
        {
            var s = Text(sub, 12.5, "Text2", wrap: true);
            s.Margin = new Thickness(0, 2, 0, 0);
            texts.Children.Add(s);
        }
        var grid = Columns([GridLength.Auto, Star, .. right.Select(_ => GridLength.Auto)]);
        grid.Children.Add(tile);
        grid.Children.Add(At(texts, 1));
        for (var i = 0; i < right.Length; i++) grid.Children.Add(At(right[i], i + 2));

        var c = UiTheme.ToneColor(tone);
        var tint = new LinearGradientBrush(Contrast.WithAlpha(c, 0.22), Contrast.WithAlpha(c, 0), new Point(0, 0), new Point(0.75, 0.5));
        tint.Freeze();
        return new Border { Background = tint, CornerRadius = new CornerRadius(13, 13, 0, 0), Padding = new Thickness(18, 16, 18, 14), Child = grid };
    }

    /// <summary>Rand mit Schatten um eine Karte (das Fenster ist durchsichtig, der Schatten liegt im Rand). Der Schatten hängt an einer eigenen Fläche dahinter: als Effekt der Karte würde ihre Schrift unscharf.</summary>
    public static Grid Shadowed(FrameworkElement card, double margin = ShadowMargin)
    {
        var shade = new Border
        {
            CornerRadius = new CornerRadius(14),
            Effect = new DropShadowEffect { BlurRadius = margin * 1.2, ShadowDepth = 3, Direction = 270, Opacity = Design.IsLight ? 0.24 : 0.55, Color = Colors.Black },
        };
        shade.SetResourceReference(Border.BackgroundProperty, "Bg2");
        var g = new Grid { Background = Brushes.Transparent };
        shade.Margin = card.Margin = new Thickness(margin);
        g.Children.Add(shade);
        g.Children.Add(card);
        return g;
    }

    public const double ShadowMargin = 18;
}

/// <summary>Kleiner Fortschrittsring für die Karte.</summary>
internal sealed class Ring : FrameworkElement
{
    public double Value { get; init; }
    public double Thickness { get; init; } = 6;

    protected override void OnRender(DrawingContext dc)
    {
        var r = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Design.Brush("Track"), Thickness), c, r, r);
        var v = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 100);
        if (v <= 0) return;
        var pen = new Pen(Design.Brush("AccentHi"), Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (v >= 99.95) dc.DrawEllipse(null, pen, c, r, r);
        else dc.DrawGeometry(null, pen, RingGauge.Arc(c, r, 0, v * 3.6));
    }
}

/// <summary>Karte beim Klick auf das Symbol im Infobereich.</summary>
internal static class TrayCard
{
    /// <param name="act">Knopf gedrückt: die Karte schließen und die Aktion ausführen; null ohne Funktion (Bilder)</param>
    public static Border Build(TrayState s, DateTime now, ITrayHost? host = null, Action<Action>? act = null)
    {
        void Do(Action<ITrayHost> a) { if (host is not null) act?.Invoke(() => a(host)); }
        var root = new StackPanel();

        var head = TrayUi.Columns(GridLength.Auto, TrayUi.Star, GridLength.Auto);
        head.Children.Add(TrayUi.AppIcon(24));
        var name = TrayUi.Text(App.Title, 15, weight: FontWeights.SemiBold);
        name.Margin = new Thickness(10, 0, 10, 0);
        head.Children.Add(TrayUi.At(name, 1));
        head.Children.Add(TrayUi.At(TrayUi.StatusPill(s.PhaseText, Tone(s.Phase)), 2));
        root.Children.Add(head);

        if (s.Active)
        {
            var percent = double.IsNaN(s.ListPercent) ? 0 : Math.Clamp(s.ListPercent, 0, 100);
            var ring = new Grid { Width = 70, Height = 70 };
            ring.Children.Add(new Ring { Value = percent });
            var pct = TrayUi.Styled(Math.Floor(percent).ToString("0", L.Culture) + "\u00A0%", "Num", 15);
            pct.HorizontalAlignment = HorizontalAlignment.Center;
            ring.Children.Add(pct);
            var lines = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(TrayUi.Text(s.FilesText, 13.5, weight: FontWeights.SemiBold, wrap: true));
            var rest = s.RemainingText(now);
            if (s.Phase == TrayPhase.Paused) rest = s.BatteryPaused ? L.T("geht am Netz von selbst weiter", "continues on mains power") : s.AutoPaused ? L.T("geht von selbst weiter, wenn der PC frei ist", "continues on its own when the PC is free") : L.T("angehalten, bis du fortsetzt", "on hold until you resume");
            else if (rest.Length == 0 && s.Slots.Count == 0 && s.Status.Length > 0) rest = s.Status;
            foreach (var part in rest.Split(" · ", StringSplitOptions.RemoveEmptyEntries).Take(3))
            {
                var r = TrayUi.Text(part, 12.5, "Text2", wrap: true);
                r.MaxHeight = 36;
                r.Margin = new Thickness(0, 3, 0, 0);
                lines.Children.Add(r);
            }
            var sum = TrayUi.Columns(GridLength.Auto, TrayUi.Star);
            sum.Margin = new Thickness(0, 16, 0, 2);
            sum.Children.Add(ring);
            sum.Children.Add(TrayUi.At(lines, 1));
            root.Children.Add(sum);
            foreach (var slot in s.Slots.Take(MostSlots)) root.Children.Add(SlotRow(slot));
            if (s.Slots.Count > MostSlots)
            {
                var more = TrayUi.Text(L.T($"und {s.Slots.Count - MostSlots} weitere", $"and {s.Slots.Count - MostSlots} more"), 12.5, "Text2");
                more.Margin = new Thickness(0, 12, 0, 0);
                root.Children.Add(more);
            }
        }
        else
        {
            var idle = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            idle.Children.Add(TrayUi.Text(s.Profile.Length > 0 ? s.Profile : L.T("Bereit", "Ready"), 13.5, weight: FontWeights.SemiBold));
            foreach (var line in new[] { s.LastRun.Length > 0 ? L.T("Letzter Lauf: ", "Last run: ") + s.LastRun : "", s.Status })
            {
                if (line.Length == 0) continue;
                var t = TrayUi.Text(line, 12.5, "Text2", wrap: true);
                t.MaxHeight = 36;
                t.Margin = new Thickness(0, 4, 0, 0);
                idle.Children.Add(t);
            }
            root.Children.Add(idle);
        }

        if (s.Update.Length > 0)
        {
            var row = TrayUi.Columns(GridLength.Auto, TrayUi.Star);
            row.Margin = new Thickness(0, 12, 0, 0);
            row.Children.Add(new UiDot { Tone = UiTone.Info, Margin = new Thickness(0, 6, 9, 0), VerticalAlignment = VerticalAlignment.Top });
            row.Children.Add(TrayUi.At(TrayUi.Text(s.Update, 12.5, wrap: true), 1));
            root.Children.Add(row);
        }

        root.Children.Add(TrayUi.ButtonRow(
        [
            (L.T("Öffnen", "Open"), SymbolRegular.Open24, true, true, () => Do(h => h.Open())),
            s.Active
                ? (s.PauseIsResume ? L.T("Fortsetzen", "Resume") : L.T("Pausieren", "Pause"), s.PauseIsResume ? SymbolRegular.Play24 : SymbolRegular.Pause24, false, s.CanPause, () => Do(h => h.PauseResume()))
                : (L.T("Jetzt sichern", "Back up now"), SymbolRegular.Play24, false, s.CanStart, () => Do(h => h.Start())),
        ]));
        return TrayUi.Surface(root);
    }

    // mehr passen bei 150 % Skalierung nicht über die Taskleiste
    private const int MostSlots = 4;

    internal static UiTone Tone(TrayPhase phase) => phase switch
    {
        TrayPhase.Paused => UiTone.Warn,
        TrayPhase.Waiting => UiTone.Info,
        _ => UiTone.Ok,
    };

    private static UIElement SlotRow(TraySlot slot)
    {
        var box = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var top = TrayUi.Columns(TrayUi.Star, GridLength.Auto);
        top.Children.Add(TrayUi.Text(slot.File, 13));
        var pct = TrayUi.Styled(slot.PercentText, "Num", 13);
        pct.Margin = new Thickness(10, 0, 0, 0);
        top.Children.Add(TrayUi.At(pct, 1));
        box.Children.Add(top);
        var bar = TrayUi.Bar(slot.Percent, slot.Indeterminate);
        bar.Margin = new Thickness(0, 6, 0, 6);
        box.Children.Add(bar);
        if (slot.Activity.Length > 0 && slot.Current.Length > 0)
        {
            var now = TrayUi.Columns(GridLength.Auto, TrayUi.Star);
            now.Margin = new Thickness(0, 0, 0, 4);
            now.Children.Add(new UiChip { Text = slot.Activity, Tone = slot.ActivityTone, Margin = new Thickness(0, 0, 8, 0) });
            var file = TrayUi.Text(slot.Current, 12, "Text2");
            file.ToolTip = slot.Current;
            now.Children.Add(TrayUi.At(file, 1));
            box.Children.Add(now);
        }
        foreach (var line in new[] { slot.Detail, slot.Tally })
        {
            if (line.Length == 0) continue;
            var t = TrayUi.Styled(line, "Faint");
            t.Margin = new Thickness(0, 1, 0, 0);
            box.Children.Add(t);
        }
        return box;
    }
}

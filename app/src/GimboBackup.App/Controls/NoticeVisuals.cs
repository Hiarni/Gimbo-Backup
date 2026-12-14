using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GimboBackup.App.Services;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace GimboBackup.App.Controls;

/// <summary>Hinweiskarte (Rückfall, wenn Windows-Benachrichtigungen nicht gehen): Statuskreis, Titel, Uhrzeit, Text,
/// farbiger Stapelbalken und Knöpfe.</summary>
internal static class NoticeCard
{
    public static Border Build(Notice n, Action<string> act, Action close)
    {
        var root = new StackPanel();

        // Kopfzeile wie bei Windows: Symbol, Programmname, Uhrzeit, Schließen
        var head = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(TrayUi.AppIcon(16));
        var app = TrayUi.Text(App.Title, 12, "TextFillColorSecondaryBrush");
        app.Margin = new Thickness(8, 0, 8, 0);
        Grid.SetColumn(app, 1);
        head.Children.Add(app);
        var time = TrayUi.Text(n.Time.ToString("HH:mm", L.Culture), 12, "TextFillColorTertiaryBrush");
        Grid.SetColumn(time, 2);
        head.Children.Add(time);
        var x = new Button
        {
            Icon = new SymbolIcon { Symbol = SymbolRegular.Dismiss24, FontSize = 12 },
            Appearance = ControlAppearance.Transparent,
            Padding = new Thickness(6),
            Margin = new Thickness(6, -4, -6, -4),
            BorderThickness = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            ToolTip = L.T("Schließen", "Close"),
        };
        x.Click += (_, _) => close();
        Grid.SetColumn(x, 3);
        head.Children.Add(x);
        root.Children.Add(head);

        // Statuskreis und Text
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(StatusCircle(n.Kind, 38));
        var texts = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(TrayUi.Text(n.Title, 14, weight: FontWeights.SemiBold));
        if (n.Text.Length > 0)
        {
            var t = TrayUi.Text(n.Text, 13, "TextFillColorSecondaryBrush", wrap: true);
            t.MaxHeight = 58;
            t.Margin = new Thickness(0, 3, 0, 0);
            texts.Children.Add(t);
        }
        Grid.SetColumn(texts, 1);
        body.Children.Add(texts);
        root.Children.Add(body);

        var buttons = Notifier.Buttons(n);
        if (buttons.Count > 0)
        {
            var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = buttons.Count, Margin = new Thickness(0, 14, 0, 0) };
            for (var i = 0; i < buttons.Count; i++)
            {
                var (label, action) = buttons[i];
                var b = new Button
                {
                    Content = label,
                    Appearance = i == 0 ? ControlAppearance.Primary : ControlAppearance.Secondary,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(i == 0 ? 0 : 4, 0, i == buttons.Count - 1 ? 0 : 4, 0),
                };
                b.Click += (_, _) => act(action);
                row.Children.Add(b);
            }
            root.Children.Add(row);
        }
        return TrayUi.Surface(root, 364);
    }

    public static (SolidColorBrush Fill, SymbolRegular Symbol) Look(NoticeKind kind) => kind switch
    {
        NoticeKind.Done => (Palette.BadgeGreen, SymbolRegular.Checkmark24),
        NoticeKind.Warning => (Palette.BadgeAmber, SymbolRegular.Warning24),
        NoticeKind.Error => (Palette.BadgeRed, SymbolRegular.Dismiss24),
        NoticeKind.Update => (Palette.BadgeBlue, SymbolRegular.ArrowDownload24),
        _ => (Palette.BadgeBlue, SymbolRegular.Info24),
    };

    public static Grid StatusCircle(NoticeKind kind, double size)
    {
        var (fill, symbol) = Look(kind);
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        g.Children.Add(new Ellipse { Fill = fill });
        g.Children.Add(new SymbolIcon
        {
            Symbol = symbol,
            FontSize = size * 0.5,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return g;
    }
}

/// <summary>Bilder für Windows-Benachrichtigungen: runder Statuskreis (als Logo) und der farbige Balken mit Zahlen.
/// Windows zeigt Benachrichtigungen im Windows-Design (nicht im Design des Programms), deshalb hell/dunkel nach Windows.</summary>
internal static class ToastImages
{
    private const double Scale = 2;

    public static void SavePng(FrameworkElement e, double width, double height, string file)
    {
        e.Measure(new Size(width, height > 0 ? height : double.PositiveInfinity));
        if (height <= 0) height = Math.Ceiling(e.DesiredSize.Height);
        e.Arrange(new Rect(0, 0, width, height));
        e.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(width * Scale), (int)Math.Ceiling(height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        rtb.Render(e);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        var tmp = file + ".tmp";
        using (var fs = File.Create(tmp)) enc.Save(fs);
        File.Move(tmp, file, true);
    }

    /// <summary>Runder Statuskreis mit Symbol, gezeichnet (nicht aus der Symbolschrift), damit er überall gleich aussieht.</summary>
    public static FrameworkElement StatusLogo(NoticeKind kind)
    {
        var (fill, _) = NoticeCard.Look(kind);
        var g = new Grid { Width = 48, Height = 48 };
        g.Children.Add(new Ellipse { Fill = fill });
        var pen = new Pen(Brushes.White, 4.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        Geometry geo = kind switch
        {
            NoticeKind.Done => Geometry.Parse("M 14,25 L 21,32 L 34,17"),
            NoticeKind.Warning => Geometry.Parse("M 24,13 L 24,27 M 24,34.5 L 24,35"),
            NoticeKind.Error => Geometry.Parse("M 16,16 L 32,32 M 32,16 L 16,32"),
            NoticeKind.Update => Geometry.Parse("M 24,13 L 24,31 M 17,24 L 24,31 L 31,24 M 15,36 L 33,36"),
            _ => Geometry.Parse("M 24,22 L 24,34 M 24,14.5 L 24,15"),
        };
        g.Children.Add(new System.Windows.Shapes.Path { Data = geo, Stroke = pen.Brush, StrokeThickness = pen.Thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
        return g;
    }

    internal static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
}

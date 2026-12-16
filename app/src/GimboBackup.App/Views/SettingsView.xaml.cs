using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Views;

/// <summary>
/// Einstellungen in vier Reitern wie beim Gimbo Converter: Start und Fenster, Arbeitsweise, Hinweise und Darstellung, Updates und Info.
/// </summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // Viele Schalter und Felder binden direkt an die Einstellungen: nach jeder Änderung sofort sichern
        PageLayout.AutoSave(this);
        BuildChangelog();
    }

    /// <summary>Der eingebaute Changelog in der Sprache der Oberfläche.</summary>
    internal static IReadOnlyList<ChangelogEntry> LoadChangelog()
    {
        using var stream = typeof(SettingsView).Assembly.GetManifestResourceStream(L.German ? "Changelog.de.md" : "Changelog.en.md");
        return stream is null ? [] : ChangelogNotes.Parse(new StreamReader(stream).ReadToEnd());
    }

    /// <summary>
    /// Wie Gimbo Wall: nur die installierte Version (zugeklappt), darunter zugeklappt „Frühere Versionen · N“ mit den fünf neuesten
    /// früheren und einem Link für den Rest. Je Version die Hauptpunkte und die Fehlerbehebungen.
    /// </summary>
    private void BuildChangelog()
    {
        ChangelogPanel.Children.Clear();
        var entries = LoadChangelog();
        const int shownEarlier = 5;
        var earlier = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(20, 0, 0, 0) };
        var older = new StackPanel { Visibility = Visibility.Collapsed };

        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            bool current = i == 0;
            var panel = current ? ChangelogPanel : i <= shownEarlier ? earlier : older;
            if (i == 1)
            {
                var group = Toggle(earlier, L.T("Frühere Versionen", "Earlier versions"), "  ·  " + (entries.Count - 1), 13.5);
                group.Margin = new Thickness(0, 4, 0, 0);
                ChangelogPanel.Children.Add(group);
                ChangelogPanel.Children.Add(earlier);
            }

            var body = new StackPanel { Margin = new Thickness(26, 2, 0, current ? 0 : 8), Visibility = Visibility.Collapsed };
            foreach (var point in entry.Points)
                body.Children.Add(Line("✓  " + point, 12.5, "TextFillColorPrimaryBrush", new Thickness(0, 2, 0, 2)));
            if (entry.Fixes.Length > 0)
            {
                var head = Line(L.T(entry.Fixes.Length == 1 ? "1 Fehlerbehebung" : $"{entry.Fixes.Length} Fehlerbehebungen",
                                    entry.Fixes.Length == 1 ? "1 fix" : $"{entry.Fixes.Length} fixes"), 12, "TextFillColorSecondaryBrush", new Thickness(0, 8, 0, 2));
                head.FontWeight = FontWeights.SemiBold;
                body.Children.Add(head);
                foreach (var fix in entry.Fixes)
                    body.Children.Add(Line("•  " + fix, 12, "TextFillColorSecondaryBrush", new Thickness(0, 1, 0, 1)));
            }

            panel.Children.Add(Toggle(body,
                current ? L.T($"Neuerungen in {entry.Version}", $"What's new in {entry.Version}") : entry.Version,
                current || entry.Points.Length == 0 ? "" : "  ·  " + entry.Points[0],
                current ? 13.5 : 13));
            panel.Children.Add(body);
        }
        if (older.Children.Count == 0) return;

        int hidden = entries.Count - 1 - shownEarlier;
        string More() => hidden == 1 ? L.T("1 ältere Version anzeigen", "Show 1 older version") : L.T($"{hidden} ältere Versionen anzeigen", $"Show {hidden} older versions");
        var label = Line(More(), 12.5, "AccentTextFillColorPrimaryBrush", new Thickness(22, 4, 0, 0));
        label.FontWeight = FontWeights.SemiBold;
        label.TextWrapping = TextWrapping.NoWrap;
        var more = HeaderButton(label);
        more.Click += (_, _) =>
        {
            bool open = older.Visibility != Visibility.Visible;
            older.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            label.Text = open ? L.T("Weniger anzeigen", "Show less") : More();
        };
        earlier.Children.Add(older);
        earlier.Children.Add(more);
    }

    /// <summary>Screenshots: installierte Version und „Frühere Versionen“ aufklappen.</summary>
    internal void ExpandChangelogForScreenshot()
    {
        foreach (var b in ChangelogPanel.Children.OfType<Button>().Take(2))
            b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        UpdateLayout();
    }

    private static TextBlock Line(string text, double size, string brush, Thickness margin)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>Eine Kopfzeile mit Pfeil, die <paramref name="target"/> auf- und zuklappt.</summary>
    private Button Toggle(UIElement target, string text, string teaserText, double fontSize)
    {
        var arrow = new System.Windows.Shapes.Path
        {
            Width = 10, Height = 10, Margin = new Thickness(2, 0, 10, 0), Stretch = Stretch.Uniform, StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center,
        };
        arrow.SetResourceReference(Shape.StrokeProperty, "TextFillColorSecondaryBrush");
        var title = Line(text, fontSize, "TextFillColorPrimaryBrush", default);
        title.FontWeight = FontWeights.SemiBold;
        title.TextWrapping = TextWrapping.NoWrap;
        title.VerticalAlignment = VerticalAlignment.Center;
        var teaser = Line(teaserText, 12.5, "TextFillColorSecondaryBrush", default);
        teaser.TextWrapping = TextWrapping.NoWrap;
        teaser.TextTrimming = TextTrimming.CharacterEllipsis;
        teaser.VerticalAlignment = VerticalAlignment.Center;
        var head = new DockPanel();
        DockPanel.SetDock(arrow, Dock.Left);
        DockPanel.SetDock(title, Dock.Left);
        head.Children.Add(arrow);
        head.Children.Add(title);
        head.Children.Add(teaser);
        void SetArrow() => arrow.Data = Geometry.Parse(target.Visibility == Visibility.Visible ? "M 1 3 L 5 7 L 9 3" : "M 3 1 L 7 5 L 3 9");
        SetArrow();

        var button = HeaderButton(head);
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        button.Click += (_, _) =>
        {
            target.Visibility = target.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            SetArrow();
        };
        return button;
    }

    private Button HeaderButton(object content) => new() { Content = content, Style = (Style)FindResource("ChangelogHeaderButton") };
}

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using GimboBackup.Core.Util;

namespace GimboBackup.App;

public enum DialogKind
{
    Info,
    Question,
    Warning,
}

/// <summary>
/// Rückfragen und Hinweise statt der System-MessageBox: deren Knöpfe (Ja/Nein, Abbrechen) folgen der Windows-Sprache statt der
/// eingestellten App-Sprache, und sie bleibt bei dunkler App hell. Modal und synchron wie MessageBox.Show, Texte kommen schon
/// übersetzt (L.T), die Knöpfe übersetzt der Dialog selbst.
/// </summary>
internal static class Dialog
{
    /// <summary>Ja/Nein. <paramref name="defaultNo"/>: Enter wählt „Nein“ (für Löschen und Ähnliches).</summary>
    public static bool Ask(string text, DialogKind kind = DialogKind.Question, bool defaultNo = false) =>
        Show(text, kind, L.T("Ja", "Yes"), L.T("Nein", "No"), defaultNo);

    /// <summary>OK/Abbrechen, Enter wählt OK.</summary>
    public static bool OkCancel(string text, DialogKind kind = DialogKind.Info) =>
        Show(text, kind, "OK", L.T("Abbrechen", "Cancel"), false);

    /// <summary>Nur ein Hinweis mit OK.</summary>
    public static void Info(string text, DialogKind kind = DialogKind.Info) => Show(text, kind, "OK", null, false);

    /// <summary>Kennwort erfragen (OK/Abbrechen). Rückgabe: Kennwort oder null.</summary>
    public static string? Password(string text)
    {
        var box = new Wpf.Ui.Controls.PasswordBox { PlaceholderText = L.T("Kennwort", "Password"), Margin = new Thickness(0, 16, 0, 0) };
        var window = new DialogWindow(text, DialogKind.Question, "OK", L.T("Abbrechen", "Cancel"), false, box);
        return Run(window) && box.Password.Length > 0 ? box.Password : null;
    }

    private static bool Show(string text, DialogKind kind, string yes, string? no, bool defaultNo) =>
        Run(new DialogWindow(text, kind, yes, no, defaultNo));

    private static bool Run(DialogWindow window)
    {
        if (FindOwner() is { } owner)
        {
            // Während des Schließens (Rückfrage beim Beenden) ist das Hauptfenster noch gültig; scheitert es doch, ohne Besitzer.
            try { window.Owner = owner; } catch (InvalidOperationException) { }
        }
        window.WindowStartupLocation = window.Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        window.ShowInTaskbar = window.Owner is null;
        return window.ShowDialog() == true;
    }

    private static Window? FindOwner()
    {
        if (Application.Current is not { } app) return null;
        return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible && w is not DialogWindow)
               ?? (app.MainWindow is { IsVisible: true } main ? main : null);
    }
}

internal sealed class DialogWindow : Window
{
    private readonly System.Windows.Controls.Button _default;

    public DialogWindow(string text, DialogKind kind, string yes, string? no, bool defaultNo, FrameworkElement? extra = null)
    {
        Title = App.Title;
        Icon = Application.Current?.MainWindow?.Icon;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = 420;
        Controls.UiTheme.Ensure();
        UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        var (heading, body) = Split(text, kind);
        var badge = new Controls.UiIconBadge
        {
            Size = 44,
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Filled = true,
            Symbol = kind switch
            {
                DialogKind.Warning => Wpf.Ui.Controls.SymbolRegular.Warning24,
                DialogKind.Question => Wpf.Ui.Controls.SymbolRegular.QuestionCircle24,
                _ => Wpf.Ui.Controls.SymbolRegular.Info24,
            },
            Tone = kind switch
            {
                DialogKind.Warning => Controls.UiTone.Warn,
                DialogKind.Question => Controls.UiTone.Accent,
                _ => Controls.UiTone.Info,
            },
        };
        var title = new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var message = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20, Margin = new Thickness(0, 8, 0, 0) };
        message.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var texts = new StackPanel { MaxWidth = 480 };
        texts.Children.Add(title);
        if (body.Length > 0) texts.Children.Add(message);
        if (extra != null) texts.Children.Add(extra);
        // Lange Texte (z. B. die Ordnerliste beim Löschen) scrollen, statt über den Bildschirm hinauszuwachsen.
        var scroll = new ScrollViewer
        {
            Content = texts,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height * 0.6),
            Focusable = false,
        };
        var top = new DockPanel { Margin = new Thickness(24, 24, 28, 24) };
        DockPanel.SetDock(badge, Dock.Left);
        top.Children.Add(badge);
        top.Children.Add(scroll);

        var yesButton = NewButton(yes, true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(yesButton);
        if (no is null)
        {
            yesButton.IsCancel = true;
            _default = yesButton;
        }
        else
        {
            var noButton = NewButton(no, false);
            noButton.Margin = new Thickness(8, 0, 0, 0);
            noButton.IsCancel = true;
            buttons.Children.Add(noButton);
            _default = defaultNo ? noButton : yesButton;
        }
        _default.IsDefault = true;
        if (_default is Wpf.Ui.Controls.Button primary) primary.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;

        var footer = new Border { Padding = new Thickness(24, 16, 24, 16), BorderThickness = new Thickness(0, 1, 0, 0), Child = buttons };
        footer.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        footer.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(top);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            // Titelleiste passend zum App-Design (Windows zeichnet sie sonst nach dem Windows-Design).
            if (Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() == Wpf.Ui.Appearance.ApplicationTheme.Dark)
                Wpf.Ui.Appearance.WindowBackgroundManager.ApplyDarkThemeToWindow(this);
        };
        Loaded += (_, _) =>
        {
            if (extra != null) extra.Focus();
            else _default.Focus();
        };
    }

    /// <summary>
    /// Überschrift und Text: Ist der erste Absatz kurz (meist die eigentliche Frage) und folgt noch mehr, wird er zur Überschrift.
    /// Sonst steht eine Überschrift passend zur Art darüber.
    /// </summary>
    internal static (string Heading, string Body) Split(string text, DialogKind kind)
    {
        text = text.Trim();
        var cut = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (cut > 0 && cut <= 120 && text[..cut].IndexOf('\n') < 0)
            return (text[..cut], text[(cut + 2)..].Trim());
        var heading = kind switch
        {
            DialogKind.Warning => L.T("Achtung", "Attention"),
            DialogKind.Question => L.T("Bitte bestätigen", "Please confirm"),
            _ => L.T("Hinweis", "Note"),
        };
        return (heading, text);
    }

    private System.Windows.Controls.Button NewButton(string text, bool result)
    {
        // Als TextBlock, damit ein Unterstrich im Text nicht als Zugriffstaste verschluckt wird.
        var b = new Wpf.Ui.Controls.Button { Content = new TextBlock { Text = text }, MinWidth = 110, Padding = new Thickness(18, 7, 18, 7) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => DialogResult = result;
        return b;
    }
}

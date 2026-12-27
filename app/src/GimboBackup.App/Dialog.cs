using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GimboBackup.App.Controls;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace GimboBackup.App;

public enum DialogKind
{
    Info,
    Question,
    Warning,
}

/// <summary>Statt MessageBox: deren Knöpfe folgen der Windows-Sprache und sie bleibt bei dunkler App hell; modal und synchron, Texte kommen übersetzt, die Knöpfe übersetzt der Dialog.</summary>
internal static class Dialog
{
    /// <summary>Ja/Nein. <paramref name="defaultNo"/>: für Löschen und Ähnliches, Enter wählt „Nein“ und der andere Knopf ist rot. <paramref name="action"/>: Knopf sagt, was geschieht (dann daneben „Abbrechen“).</summary>
    public static bool Ask(string text, DialogKind kind = DialogKind.Question, bool defaultNo = false, string? action = null) =>
        Run(new DialogWindow(text, kind, action ?? L.T("Ja", "Yes"), action != null ? L.T("Abbrechen", "Cancel") : L.T("Nein", "No"), defaultNo));

    public static void Info(string text, DialogKind kind = DialogKind.Info) => Run(new DialogWindow(text, kind, "OK", null, false));

    /// <summary>Kennwort erfragen (OK/Abbrechen). Rückgabe: Kennwort oder null.</summary>
    public static string? Password(string text)
    {
        var box = new Wpf.Ui.Controls.PasswordBox { PlaceholderText = L.T("Kennwort", "Password"), Margin = new Thickness(0, 14, 0, 0) };
        var window = new DialogWindow(text, DialogKind.Question, "OK", L.T("Abbrechen", "Cancel"), false, box, SymbolRegular.LockClosed24);
        return Run(window) && box.Password.Length > 0 ? box.Password : null;
    }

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
    private readonly Wpf.Ui.Controls.Button _default;

    public DialogWindow(string text, DialogKind kind, string yes, string? no, bool defaultNo, FrameworkElement? extra = null, SymbolRegular symbol = SymbolRegular.Empty)
    {
        Title = App.Title;
        Icon = Application.Current?.MainWindow?.Icon;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        UseLayoutRounding = true;
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(ForegroundProperty, "Text1");
        // Sprachausgabe: der Inhalt gehört zum Fensternamen, sonst liest sie nur „Gimbo Backup“
        AutomationProperties.SetHelpText(this, text);

        var (heading, body) = Split(text, kind);
        var tone = defaultNo ? UiTone.Error : kind == DialogKind.Warning ? UiTone.Warn : UiTone.Info;
        if (symbol == SymbolRegular.Empty)
            symbol = kind == DialogKind.Warning || defaultNo ? SymbolRegular.Warning24 : kind == DialogKind.Question ? SymbolRegular.QuestionCircle24 : SymbolRegular.Info24;

        var texts = new StackPanel();
        if (body.Length > 0)
        {
            var message = TrayUi.Text(body, 14, "Text2", wrap: true);
            message.TextTrimming = TextTrimming.None;
            message.LineHeight = 21;
            texts.Children.Add(message);
        }
        if (extra != null) texts.Children.Add(extra);
        // Lange Texte (z. B. die Ordnerliste beim Löschen) scrollen, statt über den Bildschirm hinauszuwachsen.
        var scroll = new ScrollViewer
        {
            Content = texts,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height * 0.6),
            Focusable = false,
            Visibility = texts.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
        };

        var yesButton = NewButton(yes, true);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        if (no is null)
        {
            yesButton.IsCancel = true;
            _default = yesButton;
        }
        else
        {
            var noButton = NewButton(no, false);
            noButton.IsCancel = true;
            row.Children.Add(noButton);
            _default = defaultNo ? noButton : yesButton;
        }
        row.Children.Add(yesButton);
        if (defaultNo && no != null) MakeRed(yesButton);
        else yesButton.Appearance = ControlAppearance.Primary;
        _default.IsDefault = true;

        var content = new StackPanel();
        content.Children.Add(scroll);
        content.Children.Add(row);
        var card = TrayUi.Pop(TrayUi.PopHead(tone, symbol, heading, App.Title), content, 480);
        card.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Content = TrayUi.Shadowed(card, 30);
        Loaded += (_, _) =>
        {
            if (extra != null) extra.Focus();
            else _default.Focus();
        };
    }

    /// <summary>Ein kurzer erster Absatz mit weiterem Text wird zur Überschrift, sonst eine Überschrift passend zur Art; eine einzelne kurze Frage steht ganz oben.</summary>
    internal static (string Heading, string Body) Split(string text, DialogKind kind)
    {
        text = text.Trim();
        var cut = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (cut > 0 && cut <= 120 && text[..cut].IndexOf('\n') < 0)
            return (text[..cut], text[(cut + 2)..].Trim());
        if (kind == DialogKind.Question && text.Length <= 80 && text.EndsWith('?') && text.IndexOf('\n') < 0) return (text, "");
        var heading = kind switch
        {
            DialogKind.Warning => L.T("Achtung", "Attention"),
            DialogKind.Question => L.T("Bitte bestätigen", "Please confirm"),
            _ => L.T("Hinweis", "Note"),
        };
        return (heading, text);
    }

    private static void MakeRed(Wpf.Ui.Controls.Button b)
    {
        var red = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
        red.Freeze();
        b.Background = b.BorderBrush = b.MouseOverBackground = b.MouseOverBorderBrush = red;
        b.Foreground = Brushes.White;
        b.FontWeight = FontWeights.SemiBold;
    }

    private Wpf.Ui.Controls.Button NewButton(string text, bool result)
    {
        // Als TextBlock, damit ein Unterstrich im Text nicht als Zugriffstaste verschluckt wird.
        var b = new Wpf.Ui.Controls.Button { Content = new TextBlock { Text = text }, MinWidth = 96, Margin = new Thickness(10, 8, 0, 0) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => DialogResult = result;
        return b;
    }
}

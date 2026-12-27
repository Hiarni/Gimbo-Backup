using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Controls;

/// <summary>Symbol in der Farbe eines Tons (siehe <see cref="UiTheme"/>); neutral = grau wie Nebentext.</summary>
public sealed class UiIcon : Border
{
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(UiIcon),
        new PropertyMetadata(SymbolRegular.Empty, (d, _) => ((UiIcon)d).Update()));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiIcon),
        new PropertyMetadata(UiTone.Neutral, (d, _) => ((UiIcon)d).Update()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(UiIcon),
        new PropertyMetadata(20d, (d, _) => ((UiIcon)d).Update()));

    private readonly SymbolIcon _icon = new();

    public UiIcon()
    {
        Child = _icon;
        VerticalAlignment = VerticalAlignment.Center;
        Focusable = false;
        Update();
    }

    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }

    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    private void Update()
    {
        _icon.Symbol = Symbol;
        _icon.FontSize = Size;
        _icon.SetResourceReference(IconElement.ForegroundProperty, Tone == UiTone.Neutral ? "Text2" : UiTheme.Key(Tone));
    }
}

/// <summary>Kleines farbiges Abzeichen mit kurzem Text in Großbuchstaben, z. B. „SICHER“, „VORHANDEN“; ohne Text ausgeblendet.</summary>
public sealed class UiChip : Border
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(UiChip),
        new PropertyMetadata("", (d, _) => ((UiChip)d).Update()));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiChip),
        new PropertyMetadata(UiTone.Neutral, (d, _) => ((UiChip)d).Update()));

    // Ohne Text unsichtbar, sonst wie von der Seite vorgegeben (auch per Bindung).
    static UiChip() => VisibilityProperty.OverrideMetadata(typeof(UiChip), new PropertyMetadata { CoerceValueCallback = (d, v) => string.IsNullOrEmpty(((UiChip)d).Text) ? Visibility.Collapsed : v });

    private readonly System.Windows.Controls.TextBlock _text = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    public UiChip()
    {
        Padding = new Thickness(7, 2, 7, 2);
        CornerRadius = new CornerRadius(5);
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;
        SnapsToDevicePixels = true;
        _text.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "NumFont");
        Child = _text;
        Update();
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    private void Update()
    {
        _text.Text = Text?.ToUpperInvariant();
        CoerceValue(VisibilityProperty);
        SetResourceReference(BackgroundProperty, UiTheme.FillKey(Tone));
        _text.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, UiTheme.Key(Tone));
    }
}

/// <summary>Seitenkopf: kleine Zeile, Titel, Unterzeile; der Inhalt (z. B. Knöpfe) steht rechts.</summary>
public sealed class UiPageHeader : ContentControl
{
    public static readonly DependencyProperty KickerProperty = DependencyProperty.Register(nameof(Kicker), typeof(string), typeof(UiPageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(UiPageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(UiPageHeader), new PropertyMetadata(""));

    public string Kicker { get => (string)GetValue(KickerProperty); set => SetValue(KickerProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
}

/// <summary>Hinweisband mit optionalem Knopf rechts; ohne Text ausgeblendet, damit eine Bindung an eine leere Meldung genügt.</summary>
[System.Windows.Markup.ContentProperty(nameof(Action))]
public sealed class UiInfoBar : Border
{
    // Ohne Inhalt immer zugeklappt; eine gebundene Sichtbarkeit (z. B. „nur wenn nicht beschäftigt“) bleibt dabei erhalten.
    static UiInfoBar() => VisibilityProperty.OverrideMetadata(typeof(UiInfoBar), new FrameworkPropertyMetadata(Visibility.Visible, null,
        (d, v) => ((UiInfoBar)d).HasContent ? v : Visibility.Collapsed));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(UiInfoBar),
        new PropertyMetadata("", (d, _) => ((UiInfoBar)d).Update()));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiInfoBar),
        new PropertyMetadata(UiTone.Info, (d, _) => ((UiInfoBar)d).Update()));

    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(UiInfoBar),
        new PropertyMetadata(SymbolRegular.Empty, (d, _) => ((UiInfoBar)d).Update()));

    public static readonly DependencyProperty ActionProperty = DependencyProperty.Register(nameof(Action), typeof(object), typeof(UiInfoBar),
        new PropertyMetadata(null, (d, _) => ((UiInfoBar)d).Update()));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(UiInfoBar),
        new PropertyMetadata("", (d, _) => ((UiInfoBar)d).Update()));

    private readonly UiIcon _icon = new() { Margin = new Thickness(0, 4, 14, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly System.Windows.Controls.TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
    private readonly System.Windows.Controls.TextBlock _title = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 10, 4) };
    private readonly ContentPresenter _action = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    public UiInfoBar()
    {
        Padding = new Thickness(18, 9, 14, 9);
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        SnapsToDevicePixels = true;
        _text.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Text1");
        _title.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Text1");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(_title);
        body.Children.Add(_text);
        Grid.SetColumn(body, 1);
        Grid.SetColumn(_action, 2);
        grid.Children.Add(_icon);
        grid.Children.Add(body);
        grid.Children.Add(_action);
        Child = grid;
        Update();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true || !SystemParameters.ClientAreaAnimation) return;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase() });
        };
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Eigenes Symbol; leer = passend zum Ton (Info, Häkchen, Warnung, Fehler).</summary>
    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }

    /// <summary>Rechts neben dem Text, z. B. ein Knopf.</summary>
    public object? Action { get => GetValue(ActionProperty); set => SetValue(ActionProperty, value); }

    /// <summary>Steht fett über dem Text.</summary>
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    private bool HasContent => !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Text);

    private void Update()
    {
        bool rich = !string.IsNullOrWhiteSpace(Title);
        CoerceValue(VisibilityProperty);
        _text.Text = Text;
        _text.Visibility = !string.IsNullOrWhiteSpace(Text) ? Visibility.Visible : Visibility.Collapsed;
        _text.Margin = rich ? new Thickness(0, 0, 0, 4) : new Thickness(0, 4, 0, 4);
        _title.Text = Title;
        _title.Visibility = rich ? Visibility.Visible : Visibility.Collapsed;
        _action.Content = Action;
        _action.Visibility = Action is null ? Visibility.Collapsed : Visibility.Visible;
        _icon.Tone = Tone;
        _icon.Symbol = Symbol != SymbolRegular.Empty ? Symbol : Tone switch
        {
            UiTone.Ok => SymbolRegular.CheckmarkCircle24,
            UiTone.Warn => SymbolRegular.Warning24,
            UiTone.Error => SymbolRegular.ErrorCircle24,
            _ => SymbolRegular.Info24,
        };
        // Hinweise ohne Dringlichkeit sehen aus wie eine Karte, nur Warnung und Fehler sind getönt
        var (fill, stroke) = Tone switch { UiTone.Warn => ("WarnFill", "WarnStroke"), UiTone.Error => ("StopFill", "StopStroke"), _ => ("Bg2", "Stroke") };
        SetResourceReference(BackgroundProperty, fill);
        SetResourceReference(BorderBrushProperty, stroke);
    }
}

/// <summary>Farbiger Punkt im Ton, z. B. in Filter-Chips.</summary>
public sealed class UiDot : Border
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiDot),
        new PropertyMetadata(UiTone.Neutral, (d, _) => ((UiDot)d).Update()));

    public UiDot()
    {
        Width = 8;
        Height = 8;
        CornerRadius = new CornerRadius(4);
        VerticalAlignment = VerticalAlignment.Center;
        Update();
    }

    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    private void Update() => SetResourceReference(BackgroundProperty, UiTheme.Key(Tone));
}

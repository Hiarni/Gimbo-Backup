using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Controls;

/// <summary>Symbol in einem getönten Kreis (oder einer abgerundeten Kachel). Farben folgen dem Design (siehe <see cref="UiTheme"/>).</summary>
public sealed class UiIconBadge : Border
{
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(UiIconBadge),
        new PropertyMetadata(SymbolRegular.Empty, (d, _) => ((UiIconBadge)d).Update()));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiIconBadge),
        new PropertyMetadata(UiTone.Accent, (d, _) => ((UiIconBadge)d).Update()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(UiIconBadge),
        new PropertyMetadata(32d, (d, _) => ((UiIconBadge)d).Update()));

    public static readonly DependencyProperty SquareProperty = DependencyProperty.Register(nameof(Square), typeof(bool), typeof(UiIconBadge),
        new PropertyMetadata(false, (d, _) => ((UiIconBadge)d).Update()));

    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(nameof(Filled), typeof(bool), typeof(UiIconBadge),
        new PropertyMetadata(false, (d, _) => ((UiIconBadge)d).Update()));

    private readonly SymbolIcon _icon = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    public UiIconBadge()
    {
        UiTheme.Ensure();
        Child = _icon;
        SnapsToDevicePixels = true;
        Focusable = false;
        Update();
    }

    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }

    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Kantenlänge in Pixeln, das Symbol ist etwa halb so groß.</summary>
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>Abgerundete Kachel statt Kreis.</summary>
    public bool Square { get => (bool)GetValue(SquareProperty); set => SetValue(SquareProperty, value); }

    public bool Filled { get => (bool)GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    private void Update()
    {
        var size = Math.Max(12, Size);
        Width = size;
        Height = size;
        CornerRadius = new CornerRadius(Square ? Math.Round(size * 0.28) : size / 2);
        _icon.Symbol = Symbol;
        _icon.Filled = Filled;
        _icon.FontSize = Math.Round(size * 0.52);
        SetResourceReference(BackgroundProperty, UiTheme.FillKey(Tone));
        _icon.SetResourceReference(Control.ForegroundProperty, UiTheme.Key(Tone));
    }
}

/// <summary>Kleines farbiges Abzeichen mit Punkt oder Symbol und kurzem Text, z. B. „sicher“, „vorhanden“, „NVIDIA“.</summary>
public sealed class UiChip : Border
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(UiChip),
        new PropertyMetadata("", (d, _) => ((UiChip)d).Update()));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiChip),
        new PropertyMetadata(UiTone.Neutral, (d, _) => ((UiChip)d).Update()));

    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(UiChip),
        new PropertyMetadata(SymbolRegular.Empty, (d, _) => ((UiChip)d).Update()));

    public static readonly DependencyProperty ShowDotProperty = DependencyProperty.Register(nameof(ShowDot), typeof(bool), typeof(UiChip),
        new PropertyMetadata(true, (d, _) => ((UiChip)d).Update()));

    private readonly Ellipse _dot = new() { Width = 6, Height = 6, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly SymbolIcon _icon = new() { FontSize = 13, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Controls.TextBlock _text = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    public UiChip()
    {
        UiTheme.Ensure();
        Padding = new Thickness(8, 2, 9, 3);
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(1);
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;
        SnapsToDevicePixels = true;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(_icon);
        row.Children.Add(_text);
        Child = row;
        Update();
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Statt des Punkts ein kleines Symbol.</summary>
    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }

    public bool ShowDot { get => (bool)GetValue(ShowDotProperty); set => SetValue(ShowDotProperty, value); }

    private void Update()
    {
        _text.Text = Text;
        var hasSymbol = Symbol != SymbolRegular.Empty;
        _icon.Symbol = Symbol;
        _icon.Visibility = hasSymbol ? Visibility.Visible : Visibility.Collapsed;
        _dot.Visibility = !hasSymbol && ShowDot ? Visibility.Visible : Visibility.Collapsed;
        Visibility = string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;
        SetResourceReference(BackgroundProperty, UiTheme.FillKey(Tone));
        SetResourceReference(BorderBrushProperty, UiTheme.StrokeKey(Tone));
        _text.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, UiTheme.Key(Tone));
        _icon.SetResourceReference(Control.ForegroundProperty, UiTheme.Key(Tone));
        _dot.SetResourceReference(Shape.FillProperty, UiTheme.Key(Tone));
    }
}

/// <summary>Seitenkopf: Symbol in einer getönten Kachel, Titel, Untertitel; rechts optional eigener Inhalt (z. B. eine Auswahl).</summary>
public sealed class UiPageHeader : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(UiPageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(UiPageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(UiPageHeader), new PropertyMetadata(SymbolRegular.Empty));
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiPageHeader), new PropertyMetadata(UiTone.Accent));

    public UiPageHeader()
    {
        UiTheme.Ensure();
        Focusable = false;
    }

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
}

/// <summary>Karte mit Kopf (Symbol im farbigen Kreis, Titel, optional Beschreibung und Inhalt rechts im Kopf).</summary>
public sealed class UiSection : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(string), typeof(UiSection), new PropertyMetadata(""));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(UiSection), new PropertyMetadata(""));
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(UiSection), new PropertyMetadata(SymbolRegular.Empty));
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiSection), new PropertyMetadata(UiTone.Accent));
    public static readonly DependencyProperty HeaderContentProperty = DependencyProperty.Register(nameof(HeaderContent), typeof(object), typeof(UiSection), new PropertyMetadata(null));

    public UiSection()
    {
        UiTheme.Ensure();
        Focusable = false;
    }

    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public object? HeaderContent { get => GetValue(HeaderContentProperty); set => SetValue(HeaderContentProperty, value); }
}

/// <summary>
/// Hinweisband: getönter Grund, Symbol im Kreis, Text; rechts optional ein Knopf (Inhalt des Elements). Blendet beim Erscheinen sanft ein.
/// Ohne Text (und ohne <see cref="AlwaysVisible"/>) ist es ausgeblendet, damit eine Bindung an eine leere Meldung genügt.
/// </summary>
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

    public static readonly DependencyProperty AlwaysVisibleProperty = DependencyProperty.Register(nameof(AlwaysVisible), typeof(bool), typeof(UiInfoBar),
        new PropertyMetadata(false, (d, _) => ((UiInfoBar)d).Update()));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(UiInfoBar),
        new PropertyMetadata("", (d, _) => ((UiInfoBar)d).Update()));

    public static readonly DependencyProperty PartsProperty = DependencyProperty.Register(nameof(Parts), typeof(IReadOnlyList<string>), typeof(UiInfoBar),
        new PropertyMetadata(null, (d, _) => ((UiInfoBar)d).Update()));

    private readonly UiIconBadge _badge = new() { Size = 28, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly System.Windows.Controls.TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
    private readonly WrapPanel _rich = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
    private readonly ContentPresenter _action = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    public UiInfoBar()
    {
        UiTheme.Ensure();
        Padding = new Thickness(12, 8, 12, 8);
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        SnapsToDevicePixels = true;
        _text.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(_rich);
        body.Children.Add(_text);
        Grid.SetColumn(body, 1);
        Grid.SetColumn(_action, 2);
        grid.Children.Add(_badge);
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

    public bool AlwaysVisible { get => (bool)GetValue(AlwaysVisibleProperty); set => SetValue(AlwaysVisibleProperty, value); }

    /// <summary>Kurzes Ergebnis fett vorn (z. B. „Fertig“); ist es gesetzt, ersetzt es zusammen mit <see cref="Parts"/> den Text.</summary>
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Zahlen und Einzelheiten hinter dem Titel als ruhige Chips (brechen bei wenig Platz um).</summary>
    public IReadOnlyList<string>? Parts { get => (IReadOnlyList<string>?)GetValue(PartsProperty); set => SetValue(PartsProperty, value); }

    private bool HasContent => AlwaysVisible || !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Text);

    private void Update()
    {
        bool rich = !string.IsNullOrWhiteSpace(Title);
        bool parts = Parts?.Any(p => !string.IsNullOrWhiteSpace(p)) == true;
        CoerceValue(VisibilityProperty);
        _text.Text = Text;
        // Titel mit Chips ersetzt den Text; Titel ohne Chips steht fett über dem Text
        _text.Visibility = !string.IsNullOrWhiteSpace(Text) && (!rich || !parts) ? Visibility.Visible : Visibility.Collapsed;
        _text.Margin = rich ? new Thickness(0, 0, 0, 4) : new Thickness(0, 4, 0, 4);
        _rich.Visibility = rich ? Visibility.Visible : Visibility.Collapsed;
        _rich.Children.Clear();
        if (rich)
        {
            var title = new System.Windows.Controls.TextBlock { Text = Title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 10, 2) };
            title.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            _rich.Children.Add(title);
            foreach (var p in Parts ?? [])
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                var t = new System.Windows.Controls.TextBlock { Text = p, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                t.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                var chip = new Border { Padding = new Thickness(8, 2, 8, 3), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 2, 6, 2), Child = t, VerticalAlignment = VerticalAlignment.Center };
                chip.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
                _rich.Children.Add(chip);
            }
        }
        _action.Content = Action;
        _action.Visibility = Action is null ? Visibility.Collapsed : Visibility.Visible;
        _badge.Tone = Tone;
        _badge.Symbol = Symbol != SymbolRegular.Empty ? Symbol : Tone switch
        {
            UiTone.Ok => SymbolRegular.CheckmarkCircle24,
            UiTone.Warn => SymbolRegular.Warning24,
            UiTone.Error => SymbolRegular.ErrorCircle24,
            _ => SymbolRegular.Info24,
        };
        SetResourceReference(BackgroundProperty, UiTheme.FillKey(Tone));
        SetResourceReference(BorderBrushProperty, UiTheme.StrokeKey(Tone));
    }
}

/// <summary>Farbiger Punkt im Ton, z. B. in Filter-Chips.</summary>
public sealed class UiDot : Border
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(UiDot),
        new PropertyMetadata(UiTone.Neutral, (d, _) => ((UiDot)d).Update()));

    public UiDot()
    {
        UiTheme.Ensure();
        Width = 8;
        Height = 8;
        CornerRadius = new CornerRadius(4);
        VerticalAlignment = VerticalAlignment.Center;
        Update();
    }

    public UiTone Tone { get => (UiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    private void Update() => SetResourceReference(BackgroundProperty, UiTheme.Key(Tone));
}

/// <summary>Leerzustand zum Hineinziehen: gestrichelter Rahmen, großes Symbol, Titel, Untertitel; Content z. B. Knöpfe.
/// <see cref="IsActive"/> hebt die Fläche hervor, solange etwas darübergezogen wird.</summary>
public sealed class UiDropZone : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(UiDropZone), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(UiDropZone), new PropertyMetadata(""));
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(UiDropZone), new PropertyMetadata(SymbolRegular.ArrowDownload24));
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(UiDropZone), new PropertyMetadata(false));
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(UiDropZone), new PropertyMetadata(false));

    public UiDropZone()
    {
        UiTheme.Ensure();
        Focusable = false;
    }

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    /// <summary>Wenig Höhe (kleines Fenster): ohne großes Symbol und Untertitel, damit nichts abgeschnitten wird.</summary>
    public bool Compact { get => (bool)GetValue(CompactProperty); private set => SetValue(CompactProperty, value); }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (sizeInfo.HeightChanged) Compact = sizeInfo.NewSize.Height < 300;
    }
}

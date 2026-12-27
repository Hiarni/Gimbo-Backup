using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Farbtafel des Programms (dunkel und hell, wie Gimbo Bench). <see cref="Apply"/> legt sie als ein Wörterbuch über WPF-UI: eigene Namen (Bg2, Text1 …) und die Schlüssel, die die Vorlagen von WPF-UI lesen.</summary>
public static class Design
{
    /// <summary>Schrift in Bildlaufbereichen so scharf wie im übrigen Fenster: WPF schaltet dort sonst auf graue Kanten um.</summary>
    public static void SharpText() => EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
    {
        if (e.OriginalSource is ScrollViewer { Content: UIElement content } && RenderOptions.GetClearTypeHint(content) != ClearTypeHint.Enabled)
            RenderOptions.SetClearTypeHint(content, ClearTypeHint.Enabled);
    }));

    // Name, hell, dunkel
    private static readonly (string Key, string Light, string Dark)[] Colors_ =
    [
        ("Bg0", "#E8EBF0", "#07080C"),
        ("Bg1", "#F1F3F7", "#0C0E14"),
        ("Bg2", "#FCFDFE", "#12151E"),
        ("Bg3", "#EDF0F5", "#1A1E2A"),
        ("Stroke", "#D3D9E3", "#1F2433"),
        ("Stroke2", "#BFC7D5", "#2C3346"),
        ("Text1", "#12161F", "#F2F4F8"),
        ("Text2", "#414A5C", "#AEB5C6"),
        ("Text3", "#5B6478", "#7E879F"),
        ("TextOff", "#8F97A6", "#5A6275"),
        ("GoFill", "#1C2232", "#E4E8F0"),
        ("GoText", "#F5F7FB", "#111520"),
        ("SelectFill", "#D9DFEA", "#2A3142"),
        ("SelectStroke", "#6B7690", "#6B7690"),
        ("Accent", "#77829A", "#8E99B0"),
        ("AccentHi", "#2A3142", "#D5DAE4"),
        ("Track", "#2112161F", "#24FFFFFF"),
        ("Hover", "#0D12161F", "#0FFFFFFF"),
        ("NavSel", "#1412161F", "#14FFFFFF"),
        ("ChipFill", "#0D12161F", "#14FFFFFF"),
        ("ChipStroke", "#1F12161F", "#21FFFFFF"),
        ("HoverFill", "#E3E8F0", "#232A3A"),
        ("HoverStroke", "#98A2B6", "#46506A"),
        ("StopFill", "#FBE6E8", "#3A1A20"),
        ("StopStroke", "#E3A9AF", "#6B2A33"),
        ("StopText", "#8E1F2B", "#FFD6D9"),
        ("WarnFill", "#FBF3E1", "#1B170D"),
        ("WarnStroke", "#DDBB76", "#6A4D14"),
        ("Thumb", "#4012161F", "#33FFFFFF"),
        ("ThumbHover", "#6612161F", "#55FFFFFF"),
        ("Dots", "#1212161F", "#0FFFFFFF"),
        ("Clear", "#00FFFFFF", "#00FFFFFF"),
    ];

    // Farbe: Schlüssel von WPF-UI, die sie bekommen
    private const string Map = """
        Bg0: ApplicationBackgroundBrush WindowBackground SolidBackgroundFillColorBaseBrush
        Bg1: CardBackgroundFillColorSecondaryBrush ExpanderContentBackground
        Bg2: CardBackgroundFillColorDefaultBrush CardBackground CardBackgroundPointerOver CardBackgroundPressed CardBackgroundDisabled ExpanderHeaderBackground ComboBoxDropDownBackground FlyoutBackground ContextMenuBackground
        Bg3: ControlFillColorDefaultBrush ControlFillColorInputActiveBrush TextControlBackground TextControlBackgroundFocused TextControlBackgroundDisabled ComboBoxBackground ComboBoxBackgroundFocused ComboBoxBackgroundDisabled ToolTipBackground ControlSolidFillColorDefaultBrush SliderOuterThumbBackground
        HoverFill: ControlFillColorSecondaryBrush TextControlBackgroundPointerOver ComboBoxBackgroundPointerOver
        Stroke: CardStrokeColorDefaultBrush CardStrokeColorDefaultSolidBrush CardBorderBrush CardBorderBrushDisabled CardBorderBrushPressed DividerStrokeColorDefaultBrush SeparatorBorderBrush ExpanderHeaderBorderBrush ExpanderHeaderBorderPointerOverBrush ExpanderHeaderDisabledBorderBrush
        Stroke2: ControlStrokeColorDefaultBrush ControlStrokeColorSecondaryBrush ControlElevationBorderBrush TextControlElevationBorderBrush TextControlBorderBrushDisabled ComboBoxBorderBrushDisabled ComboBoxDropDownBorderBrush FlyoutBorderBrush ContextMenuBorderBrush ToolTipBorderBrush SurfaceStrokeColorFlyoutBrush
        Text1: TextFillColorPrimaryBrush TextControlForeground ComboBoxForeground ComboBoxItemForeground ComboBoxItemForegroundSelected CheckBoxForeground ToggleSwitchContentForeground RadioButtonForeground CardForeground CardForegroundPointerOver ExpanderHeaderForeground ContextMenuForeground ToolTipForeground WindowForeground ListBoxItemForeground
        Text2: TextFillColorSecondaryBrush CardForegroundPressed ComboBoxDropDownGlyphForeground TextControlButtonForeground LabelForeground ToggleSwitchKnobFillOff ToggleSwitchKnobFillOffPointerOver ToggleSwitchKnobFillOffPressed
        Text3: TextFillColorTertiaryBrush TextControlPlaceholderForeground TextPlaceholderColorBrush CheckBoxBorderBrush ControlStrongStrokeColorDefaultBrush ControlStrongFillColorDefaultBrush ToggleSwitchStrokeOff ToggleSwitchStrokeOffPointerOver ToggleSwitchStrokeOffPressed RadioButtonOuterEllipseStroke SliderTickBarFill
        TextOff: TextFillColorDisabledBrush TextControlForegroundDisabled ComboBoxForegroundDisabled CheckBoxForegroundUncheckedDisabled ToggleSwitchContentForegroundDisabled ToggleSwitchKnobFillOffDisabled RadioButtonForegroundDisabled ToggleSwitchStrokeOffDisabled CardForegroundDisabled ExpanderHeaderDisabledForeground CheckBoxCheckBackgroundStrokeUncheckedDisabled ControlStrongStrokeColorDisabledBrush
        Accent: AccentFillColorDefaultBrush AccentFillColorSecondaryBrush AccentFillColorTertiaryBrush CheckBoxCheckBackgroundFillChecked CheckBoxCheckBackgroundFillCheckedPointerOver CheckBoxCheckBackgroundFillCheckedPressed ToggleSwitchFillOn ToggleSwitchFillOnPointerOver ToggleSwitchFillOnPressed ToggleSwitchStrokeOn ToggleSwitchStrokeOnPointerOver ToggleSwitchStrokeOnPressed SliderThumbBackground SliderThumbBackgroundPointerOver ProgressBarForeground RadioButtonOuterEllipseCheckedStroke RadioButtonOuterEllipseCheckedStrokePointerOver ComboBoxItemPillFillBrush TextControlFocusedBorderBrush ComboBoxBorderBrushFocused SystemFillColorAttentionBrush AccentFillColorSelectedTextBackgroundBrush ProgressRingForegroundThemeBrush
        AccentHi: AccentTextFillColorPrimaryBrush AccentTextFillColorSecondaryBrush AccentTextFillColorTertiaryBrush HyperlinkButtonForeground HyperlinkButtonForegroundPointerOver HyperlinkButtonForegroundPressed FocusStrokeColorOuterBrush KeyboardFocusBorderColorBrush
        Bg1: TextOnAccentFillColorPrimaryBrush CheckBoxCheckGlyphForeground ToggleSwitchKnobFillOn ToggleSwitchKnobFillOnPointerOver ToggleSwitchKnobFillOnPressed RadioButtonCheckGlyphFill
        SelectStroke: ToggleSwitchFillOnDisabled ToggleSwitchStrokeOnDisabled AccentFillColorDisabledBrush
        SelectFill: ComboBoxItemBackgroundSelected
        Hover: SubtleFillColorSecondaryBrush SubtleFillColorTertiaryBrush CheckBoxCheckBackgroundFillUncheckedPointerOver CheckBoxCheckBackgroundFillUncheckedPressed ToggleSwitchFillOffPointerOver ToggleSwitchFillOffPressed HyperlinkButtonBackgroundPointerOver HyperlinkButtonBackgroundPressed
        Track: ProgressBarBackground SliderTrackFill SliderTrackFillPointerOver
        Clear: ControlFillColorTransparentBrush SubtleFillColorTransparentBrush CheckBoxBackground ToggleSwitchFillOff ProgressBarBorderBrush
        """;

    private static ResourceDictionary? _current;

    public static bool IsLight { get; private set; }

    /// <summary>Farbe der Tafel im aktuellen Design, z. B. <c>Design.Color("Bg2")</c>.</summary>
    public static Color Color(string key) => Color(key, IsLight);

    public static Color Color(string key, bool light)
    {
        foreach (var c in Colors_)
            if (c.Key == key) return (Color)ColorConverter.ConvertFromString(light ? c.Light : c.Dark);
        throw new ArgumentException(key);
    }

    private static readonly Dictionary<(string, bool), SolidColorBrush> Brushes_ = [];

    /// <summary>Fester Pinsel des aktuellen Designs, für Code, der bei jedem Aufbau neu zeichnet.</summary>
    public static SolidColorBrush Brush(string key)
    {
        if (Brushes_.TryGetValue((key, IsLight), out var b)) return b;
        b = new SolidColorBrush(Color(key));
        b.Freeze();
        return Brushes_[(key, IsLight)] = b;
    }

    /// <summary>Wechselt das Design; Steuerelemente mit DynamicResource ziehen nach, danach folgen die Pinsel in <see cref="ThemeBrushes"/>.</summary>
    public static void Apply(bool light)
    {
        IsLight = light;
        if (Application.Current is { } app)
        {
            var merged = app.Resources.MergedDictionaries;
            if (merged.OfType<Wpf.Ui.Markup.ThemesDictionary>().FirstOrDefault() is { } themes)
                themes.Theme = light ? Wpf.Ui.Appearance.ApplicationTheme.Light : Wpf.Ui.Appearance.ApplicationTheme.Dark;
            ThemeBrushes.UpdateColors();
            var next = Build(light);
            if (_current is not null) merged.Remove(_current);
            merged.Add(_current = next);
        }
        ThemeBrushes.NotifyChanged();
    }

    private static ResourceDictionary Build(bool light)
    {
        var d = new ResourceDictionary();
        foreach (var c in Colors_) d[c.Key] = Brush(c.Key);
        foreach (var line in Map.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = line.IndexOf(':');
            var brush = Brush(line[..at]);
            foreach (var key in line[(at + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)) d[key] = brush;
        }
        // Vorlagen von WPF-UI lesen einige Akzentfarben als Farbe statt als Pinsel
        var accent = Color("Accent");
        foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorPrimary", "SystemAccentColorSecondary", "SystemAccentColorTertiary" }) d[key] = accent;

        d["Glow1"] = Glow(light ? "#4F8BEF" : "#7C4DDB", light ? 0.10 : 0.22);
        d["Glow2"] = Glow("#19B3C4", light ? 0.10 : 0.12);
        var dots = new DrawingBrush(new GeometryDrawing(Brush("Dots"), null, new RectangleGeometry(new Rect(0, 0, 1.2, 1.2))))
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 24, 24), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
        };
        dots.Freeze();
        d["DotGrid"] = dots;
        UiTheme.Fill(d, light);
        return d;
    }

    private static RadialGradientBrush Glow(string hex, double opacity)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new RadialGradientBrush(c, Contrast.WithAlpha(c, 0)) { Opacity = opacity };
        b.Freeze();
        return b;
    }
}

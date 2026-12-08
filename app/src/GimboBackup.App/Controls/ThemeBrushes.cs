using System.Windows;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Kontrast nach WCAG 2.x: relative Leuchtdichte, Kontrastverhältnis, Mischen mit Deckkraft, lesbar machen.</summary>
public static class Contrast
{
    public static double Luminance(Color c)
    {
        static double Lin(byte v) { var s = v / 255d; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>Kontrastverhältnis (1 bis 21) zweier deckender Farben.</summary>
    public static double Ratio(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Legt <paramref name="top"/> mit seiner Deckkraft auf die deckende Farbe <paramref name="bottom"/>.</summary>
    public static Color Over(Color top, Color bottom)
    {
        var a = top.A / 255d;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    public static Color WithAlpha(Color c, double opacity) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B);

    /// <summary>
    /// Dieselbe Farbe, so weit abgedunkelt (heller Grund) bzw. aufgehellt (dunkler Grund), dass sie auf <paramref name="background"/>
    /// mindestens <paramref name="min"/>:1 erreicht. Der Farbton bleibt erkennbar; ist die Farbe schon kräftig genug, bleibt sie unverändert.
    /// </summary>
    public static Color Readable(Color color, Color background, double min) => Readable(color, _ => background, min);

    /// <summary>
    /// Wie oben, aber der Hintergrund hängt von der Farbe selbst ab (z. B. Chip: Tönung derselben Farbe auf der Karte);
    /// jede Stufe wird gegen ihren eigenen Hintergrund geprüft.
    /// </summary>
    public static Color Readable(Color color, Func<Color, Color> background, double min)
    {
        var c = Color.FromRgb(color.R, color.G, color.B);
        if (Ratio(c, background(c)) >= min) return c;
        var toward = Luminance(background(c)) > 0.18 ? Colors.Black : Colors.White;
        for (var t = 0.02; t <= 1.0001; t += 0.02)
        {
            byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * t);
            var x = Color.FromRgb(Mix(c.R, toward.R), Mix(c.G, toward.G), Mix(c.B, toward.B));
            if (Ratio(x, background(x)) >= min) return x;
        }
        return toward;
    }
}

/// <summary>
/// Alle Farben, die vom Design (hell/dunkel) und der Akzentfarbe abhängen, an einer Stelle.
/// Die Pinsel sind feste Objekte, deren Farbe beim Designwechsel umgestellt wird: wer einen davon hält (Seiten, Listenzeilen,
/// Ansichtsmodelle, Diagramme), zeigt sofort die neue Farbe, ohne neu gebunden zu werden. Abgeleitete Pinsel (getönte Flächen,
/// lesbare Schrift auf getönter Fläche) merkt sich die Klasse schwach und rechnet sie beim Wechsel mit um.
/// Regeln: Textfarben erreichen mindestens 4,5:1 (WCAG AA) gegen Karte, Seitengrund und ihre eigene Tönung;
/// Flächen- und Symbolfarben mindestens 3:1.
/// </summary>
public static class ThemeBrushes
{
    // Ungünstigste Unterlagen je Design: heller Seitengrund/Mica (#F3F3F3) bzw. hellere Zeilen und Pillen im Dunklen (#333333).
    // Karten sind im Hellen fast weiß, im Dunklen #2B2B2B; gegen beide Unterlagen wird gerechnet.
    private static readonly Color LightBase = Color.FromRgb(0xF3, 0xF3, 0xF3), LightCard = Color.FromRgb(0xFE, 0xFE, 0xFE);
    private static readonly Color DarkBase = Color.FromRgb(0x33, 0x33, 0x33), DarkCard = Color.FromRgb(0x2B, 0x2B, 0x2B);

    /// <summary>Mindestkontrast für Text (etwas über 4,5:1, damit Rundung und Untergrund-Schwankungen nicht darunter fallen).</summary>
    public const double TextMin = 4.6;

    /// <summary>Mindestkontrast für Symbole, Balken, Ringe (WCAG 1.4.11: 3:1).</summary>
    public const double GraphicMin = 3.0;

    /// <summary>Deckkraft der getönten Flächen hinter Text (Chips, Abzeichen), gegen die Textfarben geprüft werden.</summary>
    public const double ChipTint = 0.18;

    // Textfarben (hell, dunkel): je Bedeutung ein Ton, der auf Karte und eigener Tönung lesbar ist.
    private static readonly (string Light, string Dark) OkHex = ("#116329", "#56D364");
    private static readonly (string Light, string Dark) WarnHex = ("#7D4E00", "#E3B341");
    private static readonly (string Light, string Dark) ErrHex = ("#B42318", "#FF7B72");
    private static readonly (string Light, string Dark) InfoHex = ("#0550AE", "#79B8FF");
    private static readonly (string Light, string Dark) PurpleHex = ("#6639BA", "#C297FF");
    private static readonly (string Light, string Dark) NeutralHex = ("#4B535D", "#AEB7C1");
    private static readonly (string Light, string Dark) OrangeHex = ("#953800", "#FFA657");
    private static readonly (string Light, string Dark) AccentTextHex = ("#006B73", "#6BE6EE");

    // Flächenfarben für Diagramme, Ringe, Balken und Symbolkreise. Index 0 ist die Akzentfarbe der App.
    private static readonly (string Light, string Dark)[] SeriesHex =
    [
        ("#007C85", "#60CDFF"), // Akzent (Ersatz, falls die App-Ressource fehlt)
        ("#7C3AED", "#A78BFA"), // Violett
        ("#B45309", "#FBBF24"), // Bernstein
        ("#DB2777", "#F472B6"), // Rosa
        ("#15803D", "#4ADE80"), // Grün
        ("#0F766E", "#2DD4BF"), // Türkis
        ("#64748B", "#94A3B8"), // Schiefer
        ("#DC2626", "#F87171"), // Rot
    ];

    private static SolidColorBrush New() => new(Colors.Gray);

    // Textfarben
    public static readonly SolidColorBrush Ok = New(), Warn = New(), Err = New(), Info = New(), Purple = New(), Neutral = New(), Orange = New(), AccentText = New();

    // Schriftfarben von WPF-UI als feste Pinsel (für Code, der Pinsel speichert, z. B. Listenzeilen)
    public static readonly SolidColorBrush TextPrimary = New(), TextSecondary = New(), TextTertiary = New();

    // Flächenfarben
    public static readonly SolidColorBrush[] Series = SeriesHex.Select(_ => New()).ToArray();

    private static bool _hooked;
    private static int _sinceSweep;
    private static readonly List<(WeakReference<SolidColorBrush> Target, SolidColorBrush Source, Func<Color, Color> Make)> Derived = [];

    /// <summary>Nach dem Umstellen aller Farben (für Steuerelemente, die ihre Formen selbst zeichnen).</summary>
    public static event Action? Changed;

    public static bool IsLight =>
        Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() == Wpf.Ui.Appearance.ApplicationTheme.Light;

    /// <summary>Unterlage, gegen die Text geprüft wird (ungünstigster Fall des aktuellen Designs).</summary>
    public static Color Base => IsLight ? LightBase : DarkBase;

    /// <summary>Kartenfarbe des aktuellen Designs (deckend gerechnet).</summary>
    public static Color Card => IsLight ? LightCard : DarkCard;

    static ThemeBrushes() => Refresh();

    /// <summary>Hängt sich (einmal) an den Designwechsel von WPF-UI; danach ist alles aktuell.</summary>
    public static void Ensure()
    {
        if (_hooked) return;
        _hooked = true;
        Wpf.Ui.Appearance.ApplicationThemeManager.Changed += (_, _) => Refresh();
        Refresh();
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color Res(string key, Color fallback) =>
        Application.Current?.TryFindResource(key) switch
        {
            SolidColorBrush b => b.Color,
            Color c => c,
            _ => fallback,
        };

    /// <summary>Textfarbe, die auf Karte, Seitengrund und auf ihrer eigenen Tönung (Chip) mindestens 4,5:1 erreicht.</summary>
    public static Color TextOn(Color c) => Contrast.Readable(c, x => Contrast.Over(Contrast.WithAlpha(x, ChipTint), Base), TextMin);

    /// <summary>Symbol- oder Flächenfarbe, die auf ihrer eigenen Tönung (Symbolkreis) mindestens 3:1 erreicht.</summary>
    public static Color GraphicOn(Color c) => Contrast.Readable(c, x => Contrast.Over(Contrast.WithAlpha(x, ChipTint), Card), GraphicMin);

    /// <summary>Stellt alle Pinsel auf das aktuelle Design um und meldet den Wechsel.</summary>
    public static void Refresh()
    {
        var light = IsLight;
        Color Pick((string Light, string Dark) p) => C(light ? p.Light : p.Dark);

        if (Application.Current is { } app) AdjustResources(app, light);

        Ok.Color = TextOn(Pick(OkHex));
        Warn.Color = TextOn(Pick(WarnHex));
        Err.Color = TextOn(Pick(ErrHex));
        Info.Color = TextOn(Pick(InfoHex));
        Purple.Color = TextOn(Pick(PurpleHex));
        Neutral.Color = TextOn(Pick(NeutralHex));
        Orange.Color = TextOn(Pick(OrangeHex));
        AccentText.Color = TextOn(Res("AccentTextFillColorPrimaryBrush", Pick(AccentTextHex)));

        TextPrimary.Color = Res("TextFillColorPrimaryBrush", light ? Color.FromArgb(0xE4, 0, 0, 0) : Colors.White);
        TextSecondary.Color = Res("TextFillColorSecondaryBrush", light ? Color.FromArgb(0x9E, 0, 0, 0) : Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));
        TextTertiary.Color = Res("TextFillColorTertiaryBrush", TertiaryText(light));

        for (var i = 0; i < Series.Length; i++)
            Series[i].Color = GraphicOn(i == 0 ? Res("AccentFillColorDefaultBrush", Pick(SeriesHex[0])) : Pick(SeriesHex[i]));

        lock (Derived)
        {
            Derived.RemoveAll(d => !d.Target.TryGetTarget(out _));
            foreach (var (target, source, make) in Derived)
                if (target.TryGetTarget(out var t)) t.Color = make(source.Color);
        }

        UiTheme.Apply();
        Changed?.Invoke();
    }

    /// <summary>
    /// Schriftfarbe „tertiär“ von WPF-UI ist im hellen Design zu blass (#72000000 ≈ 3,3:1). Ersatz: mindestens 4,5:1 auf
    /// Seitengrund, Karten und grauen Pillen; im Dunklen etwas kräftiger als WPF-UI (#87FFFFFF).
    /// </summary>
    private static Color TertiaryText(bool light) => light ? Color.FromArgb(0xAC, 0, 0, 0) : Color.FromArgb(0x96, 0xFF, 0xFF, 0xFF);

    /// <summary>
    /// Helles Design: WPF-UI setzt Schrift und Ränder sehr zart (Sekundärschrift #9E000000, Kartenrand #0F000000). Auf dem hellen
    /// Mica-Grund wirkt die Schrift dadurch blass und die Karten verschwimmen. Kräftiger: Hauptschrift fast schwarz, Beschreibungen
    /// dunkelgrau (≈ 10:1), Hinweise mittelgrau (≈ 6,5:1), Ränder und Trennlinien sichtbar. Im Dunklen bleibt WPF-UI unverändert.
    /// </summary>
    private static readonly (string Key, Color Color)[] LightText =
    [
        ("TextFillColorPrimaryBrush", Color.FromArgb(0xF5, 0, 0, 0)),
        ("TextFillColorSecondaryBrush", Color.FromArgb(0xCC, 0, 0, 0)),
        ("CardStrokeColorDefaultBrush", Color.FromArgb(0x1E, 0, 0, 0)),
        ("CardStrokeColorDefaultSolidBrush", Color.FromRgb(0xDC, 0xDC, 0xDC)),
        ("DividerStrokeColorDefaultBrush", Color.FromArgb(0x1E, 0, 0, 0)),
        ("ControlStrokeColorDefaultBrush", Color.FromArgb(0x1C, 0, 0, 0)),
        ("ControlStrokeColorSecondaryBrush", Color.FromArgb(0x3A, 0, 0, 0)),
        ("SurfaceStrokeColorDefaultBrush", Color.FromArgb(0x30, 0, 0, 0)),
    ];

    private static readonly List<(string Key, Brush Brush)> LightOverrides = [];

    /// <summary>
    /// Ressourcen von WPF-UI nachbessern: tertiäre Schrift lesbarer, und im hellen Design die Akzentfläche so weit abdunkeln,
    /// dass weiße Schrift auf Akzentknöpfen mindestens 4,5:1 erreicht (die Windows-Akzentfarbe ist oft zu hell, z. B. #009FAA ≈ 3:1).
    /// WPF-UI schreibt diese Schlüssel bei jedem Designwechsel neu; diese Methode läuft danach.
    /// </summary>
    private static void AdjustResources(Application app, bool light)
    {
        var tertiary = new SolidColorBrush(TertiaryText(light));
        tertiary.Freeze();
        app.Resources["TextFillColorTertiaryBrush"] = tertiary;

        // Kräftigere Schrift und Ränder im Hellen; beim Wechsel ins Dunkle wieder die Werte von WPF-UI.
        foreach (var (key, brush) in LightOverrides)
            if (ReferenceEquals(app.Resources[key], brush)) app.Resources.Remove(key);
        LightOverrides.Clear();
        if (light)
        {
            foreach (var (key, color) in LightText)
            {
                var b = new SolidColorBrush(color);
                b.Freeze();
                app.Resources[key] = b;
                LightOverrides.Add((key, b));
            }
        }

        // Eigene Akzentflächen vom letzten Mal entfernen, falls WPF-UI sie nicht selbst ersetzt hat (sonst blieben sie im Dunklen stehen).
        foreach (var (key, brush) in AccentOverrides)
            if (ReferenceEquals(app.Resources[key], brush)) app.Resources.Remove(key);
        AccentOverrides.Clear();
        if (!light) return;
        if (app.TryFindResource("AccentFillColorDefaultBrush") is not SolidColorBrush fill) return;
        var onAccent = (app.TryFindResource("TextOnAccentFillColorPrimaryBrush") as SolidColorBrush)?.Color ?? Colors.White;
        if (Contrast.Ratio(onAccent, fill.Color) >= TextMin) return;
        var dark = Contrast.Readable(fill.Color, onAccent, TextMin);
        void Set(string key, double opacity)
        {
            var b = new SolidColorBrush(Contrast.WithAlpha(dark, opacity));
            b.Freeze();
            app.Resources[key] = b;
            AccentOverrides.Add((key, b));
        }
        Set("AccentFillColorDefaultBrush", 1);
        Set("AccentFillColorSecondaryBrush", 0.9);
        Set("AccentFillColorTertiaryBrush", 0.8);
        // Akzentknöpfe (Appearance="Primary") haben eigene Schlüssel.
        Set("AccentButtonBackground", 1);
        Set("AccentButtonBackgroundPointerOver", 0.9);
        Set("AccentButtonBackgroundPressed", 0.8);
    }

    private static readonly List<(string Key, Brush Brush)> AccentOverrides = [];

    /// <summary>
    /// Pinsel, dessen Farbe aus <paramref name="source"/> berechnet wird und beim Designwechsel neu berechnet wird
    /// (z. B. getönte Fläche oder lesbare Schrift). Wird nur schwach gehalten.
    /// </summary>
    public static SolidColorBrush Derive(Brush? source, Func<Color, Color> make)
    {
        var src = source as SolidColorBrush ?? new SolidColorBrush(Colors.Gray);
        var b = new SolidColorBrush(make(src.Color));
        if (Application.Current?.Dispatcher.CheckAccess() != true)
        {
            b.Freeze();
            return b;
        }
        lock (Derived)
        {
            if (++_sinceSweep >= 256)
            {
                _sinceSweep = 0;
                Derived.RemoveAll(d => !d.Target.TryGetTarget(out _));
            }
            Derived.Add((new WeakReference<SolidColorBrush>(b), src, make));
        }
        return b;
    }

    /// <summary>Gleiche Farbe mit geringerer Deckkraft (getönter Grund), folgt dem Design.</summary>
    public static SolidColorBrush Tint(Brush? source, double opacity) => Derive(source, c => Contrast.WithAlpha(c, opacity));

    /// <summary>Schrift in der Farbe von <paramref name="source"/>, auf deren Tönung (Deckkraft <paramref name="tint"/>) mindestens 4,5:1.</summary>
    public static SolidColorBrush ReadableText(Brush? source, double tint) =>
        Derive(source, c => Contrast.Readable(c, Contrast.Over(Contrast.WithAlpha(c, tint), Base), TextMin));

    /// <summary>Symbol in der Farbe von <paramref name="source"/>, auf deren Tönung mindestens 3:1.</summary>
    public static SolidColorBrush ReadableGraphic(Brush? source, double tint) =>
        Derive(source, c => Contrast.Readable(c, Contrast.Over(Contrast.WithAlpha(c, tint), Card), GraphicMin));
}

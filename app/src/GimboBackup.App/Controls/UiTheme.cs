using System.Windows;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Farbton eines Bausteins: Akzent der App, Status (ok, Info, Warnung, Fehler), neutral oder eine Zusatzfarbe.</summary>
public enum UiTone
{
    Accent,
    Ok,
    Info,
    Warn,
    Error,
    Neutral,
    Purple,
    Orange,
}

/// <summary>Farben der Ui-Bausteine als Ressourcen: „Ui.{Ton}“ (Text, auf Karte, Seitengrund und „Ui.{Ton}.Fill“ mindestens 4,5:1), „Ui.{Ton}.Fill“ (Tönung), „Ui.{Ton}.Stroke“ (Rahmen). Nutzung per DynamicResource, damit der Designwechsel nachzieht.</summary>
public static class UiTheme
{
    public static string Key(UiTone tone) => "Ui." + tone;

    public static string FillKey(UiTone tone) => "Ui." + tone + ".Fill";

    public static string StrokeKey(UiTone tone) => "Ui." + tone + ".Stroke";

    /// <summary>Textfarbe des Tons im aktuellen Design.</summary>
    public static Color ToneColor(UiTone tone) => tone switch
    {
        UiTone.Accent => ThemeBrushes.AccentText.Color,
        UiTone.Ok => ThemeBrushes.Ok.Color,
        UiTone.Info => ThemeBrushes.Info.Color,
        UiTone.Warn => ThemeBrushes.Warn.Color,
        UiTone.Error => ThemeBrushes.Err.Color,
        UiTone.Purple => ThemeBrushes.Purple.Color,
        UiTone.Orange => ThemeBrushes.Orange.Color,
        _ => ThemeBrushes.Neutral.Color,
    };

    private static SolidColorBrush Brush(Color c, byte alpha)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    /// <summary>Trägt die Farben des Designs in das Wörterbuch von <see cref="Design"/> ein.</summary>
    internal static void Fill(ResourceDictionary d, bool light)
    {
        // Getönter Grund: im Hellen etwas kräftiger (sonst kaum vom Weiß der Karte zu unterscheiden), Rahmen deutlich sichtbar.
        var fill = (byte)Math.Round(255 * (light ? 0.13 : 0.16));
        var stroke = light ? (byte)0x66 : (byte)0x5C;
        foreach (var tone in Enum.GetValues<UiTone>())
        {
            var c = ToneColor(tone);
            d[Key(tone)] = Brush(c, 0xFF);
            d[FillKey(tone)] = Brush(c, fill);
            d[StrokeKey(tone)] = Brush(c, stroke);
        }
    }
}

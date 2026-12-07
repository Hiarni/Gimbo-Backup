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

/// <summary>
/// Farben der Ui-Bausteine als Anwendungs-Ressourcen, passend zum hellen oder dunklen Design und zur Akzentfarbe.
/// Schlüssel je Ton: „Ui.{Ton}“ (Text und Symbol), „Ui.{Ton}.Fill“ (getönter Grund), „Ui.{Ton}.Stroke“ (Rahmen).
/// Text in „Ui.{Ton}“ erreicht auf Karte, Seitengrund und auf „Ui.{Ton}.Fill“ mindestens 4,5:1 (siehe <see cref="ThemeBrushes"/>).
/// Dazu „Ui.Overlay“ (Fläche über dem Inhalt, z. B. beim Hineinziehen) und „Ui.OverlayText“.
/// In XAML über {DynamicResource Ui.Ok} usw., im Code über SetResourceReference; beim Designwechsel stellt
/// <see cref="Apply"/> die Pinsel neu ein, alles mit DynamicResource zieht nach.
/// </summary>
public static class UiTheme
{
    public static string Key(UiTone tone) => "Ui." + tone;

    public static string FillKey(UiTone tone) => "Ui." + tone + ".Fill";

    public static string StrokeKey(UiTone tone) => "Ui." + tone + ".Stroke";

    /// <summary>Legt die Pinsel an (einmal) und hält sie beim Wechsel von Design oder Akzentfarbe aktuell.</summary>
    public static void Ensure() => ThemeBrushes.Ensure();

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

    /// <summary>Von <see cref="ThemeBrushes.Refresh"/> aufgerufen, nachdem die Grundfarben umgestellt sind.</summary>
    internal static void Apply()
    {
        if (Application.Current is not { } app) return;
        var light = ThemeBrushes.IsLight;
        // Getönter Grund: im Hellen etwas kräftiger (sonst kaum vom Weiß der Karte zu unterscheiden), Rahmen deutlich sichtbar.
        var fill = (byte)Math.Round(255 * (light ? 0.13 : 0.16));
        var stroke = light ? (byte)0x66 : (byte)0x5C;
        foreach (var tone in Enum.GetValues<UiTone>())
        {
            var c = ToneColor(tone);
            app.Resources[Key(tone)] = Brush(c, 0xFF);
            app.Resources[FillKey(tone)] = Brush(c, fill);
            app.Resources[StrokeKey(tone)] = Brush(c, stroke);
        }
        // Roter Knopf („Abbrechen“): WPF-UI nimmt für Appearance="Danger" #F44336, weiße Schrift darauf nur 3,7:1.
        // Windows-Rot #C42B1C erreicht 5,7:1, beim Darüberfahren/Drücken etwas heller bzw. dunkler (weiterhin über 4,5:1).
        app.Resources["Ui.DangerButton"] = Brush(Color.FromRgb(0xC4, 0x2B, 0x1C), 0xFF);
        app.Resources["Ui.DangerButtonHover"] = Brush(Color.FromRgb(0xB7, 0x28, 0x1A), 0xFF);
        app.Resources["Ui.DangerButtonPressed"] = Brush(Color.FromRgb(0xA4, 0x24, 0x18), 0xFF);
        app.Resources["Ui.Overlay"] = Brush(light ? Color.FromRgb(0xF7, 0xF9, 0xFB) : Color.FromRgb(0x1B, 0x1F, 0x27), 0xE6);
        app.Resources["Ui.OverlayText"] = Brush(light ? Color.FromRgb(0x1F, 0x23, 0x28) : Color.FromRgb(0xF0, 0xF3, 0xF6), 0xFF);
        app.Resources["Ui.OverlaySubtext"] = Brush(light ? Color.FromRgb(0x4B, 0x53, 0x5D) : Color.FromRgb(0xC9, 0xD1, 0xD9), 0xFF);
    }
}

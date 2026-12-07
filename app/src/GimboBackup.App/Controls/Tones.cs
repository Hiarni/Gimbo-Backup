using System.ComponentModel;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>
/// Flächenfarben für Diagramme, Ringe und Symbolkreise. Im dunklen Design hellere, im hellen dunklere Töne,
/// damit Flächen auf beiden Hintergründen gut sichtbar sind (mindestens 3:1). Die Pinsel kommen aus <see cref="ThemeBrushes"/>
/// und ändern beim Designwechsel ihre Farbe selbst. In XAML: Fill="{Binding Path=(c:Tones.Accent)}".
/// </summary>
public static class Tones
{
    static Tones()
    {
        ThemeBrushes.Changed += () =>
        {
            foreach (var name in new[] { nameof(Accent), nameof(Purple), nameof(Amber), nameof(Pink), nameof(Green), nameof(Teal), nameof(Slate), nameof(Red), nameof(Neutral) })
                StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(name));
            Changed?.Invoke();
        };
        ThemeBrushes.Ensure();
    }

    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    /// <summary>Für Steuerelemente, die ihre Formen selbst zeichnen und beim Designwechsel neu aufbauen.</summary>
    public static event Action? Changed;

    public static bool IsLight => ThemeBrushes.IsLight;

    /// <summary>Akzentfarbe der App (folgt Design und Windows-Akzent), als Fläche/Symbol mindestens 3:1.</summary>
    public static SolidColorBrush Accent => ThemeBrushes.Series[0];

    public static SolidColorBrush Purple => ThemeBrushes.Series[1];
    public static SolidColorBrush Amber => ThemeBrushes.Series[2];
    public static SolidColorBrush Pink => ThemeBrushes.Series[3];
    public static SolidColorBrush Green => ThemeBrushes.Series[4];
    public static SolidColorBrush Teal => ThemeBrushes.Series[5];
    public static SolidColorBrush Slate => ThemeBrushes.Series[6];
    public static SolidColorBrush Red => ThemeBrushes.Series[7];

    /// <summary>Grau für „bereits vorhanden“, „andere PCs“ u. ä., als Text auf beiden Designs lesbar.</summary>
    public static SolidColorBrush Neutral => ThemeBrushes.Neutral;

    /// <summary>Reihenfarbe für Diagramme (Index läuft über die Palette).</summary>
    public static SolidColorBrush SeriesAt(int index)
    {
        var n = ThemeBrushes.Series.Length;
        return ThemeBrushes.Series[((index % n) + n) % n];
    }

    /// <summary>Gleiche Farbe mit geringerer Deckkraft (für getönte Hintergründe), folgt dem Design.</summary>
    public static SolidColorBrush Tint(Brush? brush, double opacity) => ThemeBrushes.Tint(brush, opacity);
}

using System.ComponentModel;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Flächenfarben (mindestens 3:1 auf beiden Designs) aus <see cref="ThemeBrushes"/>, ändern beim Designwechsel selbst die Farbe. In XAML: Fill="{Binding Path=(c:Tones.Accent)}".</summary>
public static class Tones
{
    static Tones()
    {
        ThemeBrushes.Changed += () => StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(nameof(Accent)));
        ThemeBrushes.Ensure();
    }

    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    /// <summary>Akzentfarbe der App (folgt Design und Windows-Akzent), als Fläche/Symbol mindestens 3:1.</summary>
    public static SolidColorBrush Accent => ThemeBrushes.Series[0];

    /// <summary>Gleiche Farbe mit geringerer Deckkraft (für getönte Hintergründe), folgt dem Design.</summary>
    public static SolidColorBrush Tint(Brush? brush, double opacity) => ThemeBrushes.Tint(brush, opacity);
}

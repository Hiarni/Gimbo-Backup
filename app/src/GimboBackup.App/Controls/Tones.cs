using System.ComponentModel;
using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Flächenfarben, auf beiden Designs mindestens 3:1; die Pinsel kommen aus <see cref="ThemeBrushes"/> und folgen dem Design. In XAML: Fill="{Binding Path=(c:Tones.Accent)}".</summary>
public static class Tones
{
    static Tones()
    {
        ThemeBrushes.Changed += () =>
        {
            foreach (var name in new[] { nameof(Accent), nameof(Purple), nameof(Amber), nameof(Green), nameof(Teal), nameof(Neutral) })
                StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(name));
            Changed?.Invoke();
        };
    }

    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    /// <summary>Für Steuerelemente, die ihre Formen selbst zeichnen und beim Designwechsel neu aufbauen.</summary>
    public static event Action? Changed;

    /// <summary>Hauptfarbe für Balken und Diagramme (Blau), als Fläche/Symbol mindestens 3:1.</summary>
    public static SolidColorBrush Accent => ThemeBrushes.Series[0];

    public static SolidColorBrush Purple => ThemeBrushes.Series[1];
    public static SolidColorBrush Amber => ThemeBrushes.Series[2];
    public static SolidColorBrush Green => ThemeBrushes.Series[4];
    public static SolidColorBrush Teal => ThemeBrushes.Series[5];

    /// <summary>Grau für „bereits vorhanden“, „andere PCs“ u. ä., als Text auf beiden Designs lesbar.</summary>
    public static SolidColorBrush Neutral => ThemeBrushes.Neutral;

}

using System.Windows.Media;

namespace GimboBackup.App.Controls;

/// <summary>Feste Farben für Hinweisbilder und Infobereich (unabhängig vom Design).</summary>
internal static class Palette
{
    public static SolidColorBrush B(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush BadgeGreen = B("#238636");
    public static readonly SolidColorBrush BadgeBlue = B("#1F6FEB");
    public static readonly SolidColorBrush BadgeAmber = B("#9A6700");
    public static readonly SolidColorBrush BadgeRed = B("#CF222E");
}

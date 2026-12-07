using System.Windows.Media;
using GimboBackup.Core.Model;

namespace GimboBackup.App.Controls;

/// <summary>
/// Farben der Kartenkategorien für helles und dunkles Design (Bedeutung wie überall: Blau Dateien, Rot fragmentiert,
/// Gelb Ordner, Türkis groß, Violett Start, Magenta MFT, Gelbgrün optimiert), wahlweise farbenblind-freundlich, und feste
/// Abzeichenfarben.
/// </summary>
public static class Palette
{
    public static SolidColorBrush B(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    // Abzeichen mit weißem Symbol (Hinweisfenster, Bild der Windows-Benachrichtigung): mindestens 4,5:1 gegen Weiß.
    public static readonly SolidColorBrush BadgeGreen = B("#238636");
    public static readonly SolidColorBrush BadgeBlue = B("#1F6FEB");
    public static readonly SolidColorBrush BadgeAmber = B("#9A6700");
    public static readonly SolidColorBrush BadgeRed = B("#CF222E");

    public static readonly Color Busy = Color.FromRgb(0xFF, 0xFF, 0xFF);

    public static bool Light => ThemeBrushes.IsLight;

    public static Color Of(ClusterKind k) => Of(k, Light);

    /// <summary>
    /// Farbenblind-freundliche Kartenfarben (nach Okabe-Ito: Blau, Orange, Gelb, Himmelblau, Blaugrün, Rotviolett) statt
    /// Rot/Grün. Einstellung „Kartenfarben“; gilt für Karte, Legende, Tooltip und Berichte.
    /// </summary>
    public static bool ColorBlind { get; set; }

    public static Color Of(ClusterKind k, bool light) => ColorBlind ? Accessible(k, light) : Standard(k, light);

    private static Color Accessible(ClusterKind k, bool light) => (k, light) switch
    {
        (ClusterKind.Free, false) => Color.FromRgb(0x3A, 0x3D, 0x45),
        (ClusterKind.Free, true) => Color.FromRgb(0xE1, 0xE4, 0xEA),
        (ClusterKind.MftZone, false) => Color.FromRgb(0x4A, 0x45, 0x60),
        (ClusterKind.MftZone, true) => Color.FromRgb(0xDC, 0xD6, 0xEC),
        (ClusterKind.File, false) => Color.FromRgb(0x3D, 0x8F, 0xD6),
        (ClusterKind.File, true) => Color.FromRgb(0x00, 0x72, 0xB2),
        (ClusterKind.Fragmented, false) => Color.FromRgb(0xFF, 0x8A, 0x1F),
        (ClusterKind.Fragmented, true) => Color.FromRgb(0xD5, 0x5E, 0x00),
        (ClusterKind.Directory, false) => Color.FromRgb(0xF0, 0xE4, 0x42),
        (ClusterKind.Directory, true) => Color.FromRgb(0xC9, 0xB8, 0x00),
        (ClusterKind.Large, false) => Color.FromRgb(0x8F, 0xD3, 0xF7),
        (ClusterKind.Large, true) => Color.FromRgb(0x56, 0xB4, 0xE9),
        (ClusterKind.Boot, _) => Color.FromRgb(0xCC, 0x79, 0xA7),
        (ClusterKind.Mft, false) => Color.FromRgb(0xE0, 0xA0, 0xC8),
        (ClusterKind.Mft, true) => Color.FromRgb(0xA0, 0x50, 0x7F),
        (ClusterKind.System, false) => Color.FromRgb(0x7A, 0x80, 0x92),
        (ClusterKind.System, true) => Color.FromRgb(0x8E, 0x96, 0xA8),
        (ClusterKind.Optimized, false) => Color.FromRgb(0x14, 0xB8, 0x8A),
        (ClusterKind.Optimized, true) => Color.FromRgb(0x00, 0x9E, 0x73),
        _ => Colors.Gray,
    };

    private static Color Standard(ClusterKind k, bool light) => (k, light) switch
    {
        (ClusterKind.Free, false) => Color.FromRgb(0x3A, 0x3D, 0x45),
        (ClusterKind.Free, true) => Color.FromRgb(0xE1, 0xE4, 0xEA),
        (ClusterKind.MftZone, false) => Color.FromRgb(0x4A, 0x3F, 0x6B),
        (ClusterKind.MftZone, true) => Color.FromRgb(0xD9, 0xD0, 0xF2),
        (ClusterKind.File, false) => Color.FromRgb(0x4C, 0x8D, 0xF0),
        (ClusterKind.File, true) => Color.FromRgb(0x2F, 0x6F, 0xE0),
        (ClusterKind.Fragmented, false) => Color.FromRgb(0xF2, 0x4E, 0x5E),
        (ClusterKind.Fragmented, true) => Color.FromRgb(0xDC, 0x2E, 0x45),
        (ClusterKind.Directory, false) => Color.FromRgb(0xF5, 0xB8, 0x3D),
        (ClusterKind.Directory, true) => Color.FromRgb(0xD9, 0x96, 0x14),
        (ClusterKind.Large, false) => Color.FromRgb(0x2D, 0xC2, 0xB4),
        (ClusterKind.Large, true) => Color.FromRgb(0x0E, 0x9A, 0x8F),
        (ClusterKind.Boot, false) => Color.FromRgb(0xA7, 0x8B, 0xFA),
        (ClusterKind.Boot, true) => Color.FromRgb(0x83, 0x63, 0xEE),
        (ClusterKind.Mft, false) => Color.FromRgb(0xE0, 0x6C, 0xF0),
        (ClusterKind.Mft, true) => Color.FromRgb(0xC1, 0x3F, 0xD4),
        (ClusterKind.System, false) => Color.FromRgb(0x7A, 0x80, 0x92),
        (ClusterKind.System, true) => Color.FromRgb(0x8E, 0x96, 0xA8),
        // Gelbgrün: deutlich weg vom Türkis der großen Dateien (vorher lagen beide nur rund 25° auseinander)
        (ClusterKind.Optimized, false) => Color.FromRgb(0x8A, 0xDB, 0x5A),
        (ClusterKind.Optimized, true) => Color.FromRgb(0x4E, 0x9E, 0x1E),
        _ => Colors.Gray,
    };

    private static readonly Dictionary<(ClusterKind, bool, bool), SolidColorBrush> Brushes = new();

    public static SolidColorBrush BrushOf(ClusterKind k)
    {
        var key = (k, Light, ColorBlind);
        if (!Brushes.TryGetValue(key, out var b))
        {
            b = new SolidColorBrush(Of(k, key.Item2));
            b.Freeze();
            Brushes[key] = b;
        }
        return b;
    }

    public static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    /// <summary>Kategorien in Legendenreihenfolge.</summary>
    public static readonly ClusterKind[] Legend =
    [
        ClusterKind.File, ClusterKind.Fragmented, ClusterKind.Directory, ClusterKind.Large, ClusterKind.Boot,
        ClusterKind.Mft, ClusterKind.MftZone, ClusterKind.System, ClusterKind.Optimized, ClusterKind.Free,
    ];
}

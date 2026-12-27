using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace GimboBackup.App;

/// <summary>Textfarben nach Bedeutung im aktuellen Design (lesbar nach WCAG AA).</summary>
public static class ThemeColors
{
    public static SolidColorBrush Warn => Controls.ThemeBrushes.Warn;
    public static SolidColorBrush Err => Controls.ThemeBrushes.Err;
    public static SolidColorBrush Info => Controls.ThemeBrushes.Info;
}

public sealed class BoolVisConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value switch
        {
            bool v => v,
            string s => s.Length > 0,
            int i => i > 0,
            null => false,
            _ => true,
        };
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class NotConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
}


public sealed class UpperConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value as string ?? "").ToUpperInvariant();

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Auswahlknöpfe an eine Zahl binden.</summary>
public sealed class EqualsConverter : IValueConverter
{
    /// <summary>Sichtbar/zugeklappt statt wahr/falsch (für Visibility, etwa die Schritte im Editor).</summary>
    public bool AsVisibility { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool eq = value?.ToString() == parameter?.ToString();
        return AsVisibility ? (eq ? Visibility.Visible : Visibility.Collapsed) : eq;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not true || parameter is not string p) return Binding.DoNothing;
        if (targetType == typeof(int) && int.TryParse(p, out int i)) return i;
        if (targetType.IsEnum) return Enum.Parse(targetType, p);
        return p;
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace GimboBackup.App;

/// <summary>Textfarben nach Bedeutung im aktuellen Design (lesbar nach WCAG AA), wie beim Gimbo Converter.</summary>
public static class ThemeColors
{
    static ThemeColors()
    {
        Controls.ThemeBrushes.Changed += () =>
        {
            foreach (var name in new[] { nameof(Ok), nameof(Warn), nameof(Err), nameof(Info), nameof(Purple), nameof(Neutral), nameof(Accent) })
                StaticPropertyChanged?.Invoke(null, new System.ComponentModel.PropertyChangedEventArgs(name));
        };
        Controls.ThemeBrushes.Ensure();
    }

    public static event EventHandler<System.ComponentModel.PropertyChangedEventArgs>? StaticPropertyChanged;

    public static SolidColorBrush Ok => Controls.ThemeBrushes.Ok;
    public static SolidColorBrush Warn => Controls.ThemeBrushes.Warn;
    public static SolidColorBrush Err => Controls.ThemeBrushes.Err;
    public static SolidColorBrush Info => Controls.ThemeBrushes.Info;
    public static SolidColorBrush Purple => Controls.ThemeBrushes.Purple;
    public static SolidColorBrush Neutral => Controls.ThemeBrushes.Neutral;
    public static SolidColorBrush Accent => Controls.ThemeBrushes.AccentText;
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

/// <summary>Text vorhanden → sichtbar (für die übernommenen Ui-Vorlagen).</summary>
public sealed class TextVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s && s.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Prozent (0–100) mal Breite des Elternelements.</summary>
public sealed class PercentWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[1] is not double w) return 0.0;
        double p = values[0] switch { double d => d, int i => i, _ => 0 };
        return Math.Max(0, Math.Min(100, double.IsNaN(p) ? 0 : p)) / 100 * w;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Anteil 0…1 mal Breite des Elternelements (Balken).</summary>
public sealed class FractionWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not double f || values[1] is not double w) return 0.0;
        return Math.Max(0, Math.Min(1, double.IsNaN(f) ? 0 : f)) * w;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Auswahlknöpfe an eine Zahl binden (z. B. Kästchengröße 7, 10, 15).</summary>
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

/// <summary>Sichtbar, wenn eine Aufzählung leer ist (Hinweis über einer leeren, gefilterten Liste).</summary>
public static class EmptyConverters
{
    public static readonly IValueConverter EmptyVisible = new Fn(v => v is System.Collections.IEnumerable e && !e.GetEnumerator().MoveNext() ? Visibility.Visible : Visibility.Collapsed);

    private sealed class Fn(Func<object?, object> f) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => f(value);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}

/// <summary>Wahr bei 0 (z. B. Fortschritt noch unbekannt: Balken läuft unbestimmt).</summary>
public static class ZeroConverters
{
    public static readonly IValueConverter IsZero = new Fn(v => v switch { double d => d <= 0, int i => i == 0, _ => true });

    private sealed class Fn(Func<object?, object> f) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => f(value);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}

using System.Globalization;
using System.Windows.Data;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Controls;

/// <summary>Umrechnungen für die Ui-Bausteine (Ton, Sichtbarkeit). In XAML: {x:Static c:UiConverters.ToneBrush} usw.</summary>
public static class UiConverters
{
    /// <summary>Textfarbe zu einem UiTone (folgt dem Design).</summary>
    public static readonly IValueConverter ToneBrush = new Fn((v, _) => v switch
    {
        UiTone.Ok => ThemeBrushes.Ok,
        UiTone.Warn => ThemeBrushes.Warn,
        UiTone.Error => ThemeBrushes.Err,
        UiTone.Info => ThemeBrushes.Info,
        UiTone.Purple => ThemeBrushes.Purple,
        UiTone.Orange => ThemeBrushes.Orange,
        UiTone.Accent => ThemeBrushes.AccentText,
        _ => ThemeBrushes.TextPrimary,
    });

    /// <summary>Getönter Grund zu einem UiTone (folgt dem Design beim nächsten Neuzeichnen der Bindung).</summary>
    public static readonly IValueConverter ToneFill = new Fn((v, _) => v is UiTone t ? System.Windows.Application.Current.TryFindResource(UiTheme.FillKey(t)) ?? Binding.DoNothing : Binding.DoNothing);

    public static readonly IValueConverter ToneStroke = new Fn((v, _) => v is UiTone t ? System.Windows.Application.Current.TryFindResource(UiTheme.StrokeKey(t)) ?? Binding.DoNothing : Binding.DoNothing);



    /// <summary>Sichtbar bei 0 (z. B. Hinweis „noch nichts da“ über einer leeren Liste), sonst ausgeblendet.</summary>
    public static readonly IValueConverter ZeroVisible = new Fn((v, _) => v is 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    /// <summary>Sichtbar ab 1 (z. B. eine Gruppe der Legende nur, wenn sie Einträge hat).</summary>
    public static readonly IValueConverter NonZeroVisible = new Fn((v, _) => v is int n && n > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    public static readonly IValueConverter NotEmptyVisible = new Fn((v, _) => v is string { Length: > 0 } ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    /// <summary>Sichtbar, wenn eine Aufzählung leer ist (Hinweis über einer leeren, gefilterten Liste).</summary>
    public static readonly IValueConverter EmptyVisible = new Fn((v, _) => v is System.Collections.IEnumerable e && !e.GetEnumerator().MoveNext() ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    /// <summary>Wahr bei 0 (z. B. Fortschritt noch unbekannt: Balken läuft unbestimmt).</summary>
    public static readonly IValueConverter IsZero = new Fn((v, _) => v switch { double d => d <= 0, int i => i == 0, _ => true });

    public static UiTone ToneOf(object? value) => value switch
    {
        JobState.Idle => UiTone.Neutral,
        JobState.Queued => UiTone.Purple,
        JobState.Running => UiTone.Accent,
        JobState.Paused => UiTone.Warn,
        JobState.Done => UiTone.Ok,
        JobState.Warning => UiTone.Warn,
        JobState.Failed => UiTone.Error,
        _ => UiTone.Neutral,
    };

    public static SymbolRegular SymbolOf(object? value) => value switch
    {
        JobState.Queued => SymbolRegular.Clock24,
        JobState.Running => SymbolRegular.ArrowSync24,
        JobState.Paused => SymbolRegular.Pause24,
        JobState.Done => SymbolRegular.CheckmarkCircle24,
        JobState.Warning => SymbolRegular.Warning24,
        JobState.Failed => SymbolRegular.ErrorCircle24,
        UiTone.Ok => SymbolRegular.CheckmarkCircle24,
        UiTone.Warn => SymbolRegular.Warning24,
        UiTone.Error => SymbolRegular.ErrorCircle24,
        UiTone.Info => SymbolRegular.Info24,
        _ => SymbolRegular.Circle24,
    };

    public static string TextOf(object? value) => value switch
    {
        JobState.Idle => L.T("bereit", "ready"),
        JobState.Queued => L.T("wartet", "queued"),
        JobState.Running => L.T("läuft", "running"),
        JobState.Paused => L.T("pausiert", "paused"),
        JobState.Done => L.T("erfolgreich", "succeeded"),
        JobState.Warning => L.T("mit Hinweisen", "with warnings"),
        JobState.Failed => L.T("fehlgeschlagen", "failed"),
        _ => value?.ToString() ?? "",
    };



    /// <summary>Zahlenfelder: die Umwandlung von WPF nähme Tausenderpunkte an („1.5“ wird 15). Ungültiges markiert das Feld wie bisher.</summary>
    public static IValueConverter Whole { get; } = new WholeNumber();

    private sealed class WholeNumber : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Fmt.TryWhole(value as string, out int n) ? n : System.Windows.DependencyProperty.UnsetValue;
    }

    private sealed class Fn(Func<object?, object?, object> convert) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => convert(value, parameter);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}

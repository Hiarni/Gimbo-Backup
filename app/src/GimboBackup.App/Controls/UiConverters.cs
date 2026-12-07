using System.Globalization;
using System.Windows.Data;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Controls;

/// <summary>Umrechnungen für die Ui-Bausteine (Ton, Symbol, kurzer Text). In XAML: {x:Static c:UiConverters.Tone} usw.</summary>
public static class UiConverters
{
    /// <summary>Farbton zu Aufgabenzustand oder Ja/Nein (Parameter „Ton wahr|Ton falsch“).</summary>
    public static readonly IValueConverter Tone = new Fn((v, p) => ToneOf(v, p as string));

    /// <summary>Symbol zu Aufgabenzustand oder Ton.</summary>
    public static readonly IValueConverter Symbol = new Fn((v, _) => SymbolOf(v));

    /// <summary>Kurzer Text zum Aufgabenzustand.</summary>
    public static readonly IValueConverter Text = new Fn((v, _) => TextOf(v));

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

    /// <summary>Rahmenfarbe zu einem UiTone.</summary>
    public static readonly IValueConverter ToneStroke = new Fn((v, _) => v is UiTone t ? System.Windows.Application.Current.TryFindResource(UiTheme.StrokeKey(t)) ?? Binding.DoNothing : Binding.DoNothing);

    /// <summary>Anteil 0–1 als Prozent 0–100 (Ringanzeige, Fortschrittsbalken).</summary>
    public static readonly IValueConverter Percent = new Fn((v, _) => v is double d ? d * 100 : 0d);

    /// <summary>Symbol nach Ja/Nein, Parameter „SymbolWahr|SymbolFalsch“ (Namen aus SymbolRegular).</summary>
    public static readonly IValueConverter BoolSymbol = new Fn((v, p) =>
        p is string s && s.Split('|') is [var t, var f] && Enum.TryParse<SymbolRegular>(v is true ? t : f, out var sym) ? sym : SymbolRegular.Empty);

    /// <summary>Sichtbar bei 0 (z. B. Hinweis „noch nichts da“ über einer leeren Liste), sonst ausgeblendet.</summary>
    public static readonly IValueConverter ZeroVisible = new Fn((v, _) => v is 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    /// <summary>Sichtbar ab 1 (z. B. eine Gruppe der Legende nur, wenn sie Einträge hat).</summary>
    public static readonly IValueConverter NonZeroVisible = new Fn((v, _) => v is int n && n > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    /// <summary>Wahr, wenn alle Werte gleich sind (z. B. Legendeneintrag = festgehaltene Kategorie).</summary>
    public static readonly IMultiValueConverter Same = new MultiFn(v => v.Length >= 2 && v.Skip(1).All(x => Equals(x, v[0])));

    /// <summary>Sichtbar, wenn ein Text da ist.</summary>
    public static readonly IValueConverter NotEmptyVisible = new Fn((v, _) => v is string { Length: > 0 } ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    public static UiTone ToneOf(object? value, string? parameter = null) => value switch
    {
        JobState.Idle => UiTone.Neutral,
        JobState.Queued => UiTone.Purple,
        JobState.Running => UiTone.Accent,
        JobState.Paused => UiTone.Warn,
        JobState.Done => UiTone.Ok,
        JobState.Warning => UiTone.Warn,
        JobState.Failed => UiTone.Error,
        bool b when parameter is not null => Enum.TryParse<UiTone>(parameter.Split('|')[b ? 0 : 1], out var t) ? t : UiTone.Neutral,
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

    private sealed class MultiFn(Func<object?[], object> convert) : IMultiValueConverter
    {
        public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) => convert(values);

        public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
    }

    private sealed class Fn(Func<object?, object?, object> convert) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => convert(value, parameter);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}

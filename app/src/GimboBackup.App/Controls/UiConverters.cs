using System.Globalization;
using System.Windows.Data;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Health;
using GimboBackup.Core.Model;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Controls;

/// <summary>Umrechnungen für die Ui-Bausteine (Ton, Symbol, kurzer Text). In XAML: {x:Static c:UiConverters.Tone} usw.</summary>
public static class UiConverters
{
    /// <summary>Farbton zu Laufwerkszustand, Gesundheit, Medium oder Ja/Nein (Parameter „Ton wahr|Ton falsch“).</summary>
    public static readonly IValueConverter Tone = new Fn((v, p) => ToneOf(v, p as string));

    /// <summary>Symbol zu Laufwerkszustand oder Gesundheit.</summary>
    public static readonly IValueConverter Symbol = new Fn((v, _) => SymbolOf(v));

    /// <summary>Kurzer Text zu Laufwerkszustand oder Gesundheit.</summary>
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

    /// <summary>Symbol nach Ja/Nein, Parameter „SymbolWahr|SymbolFalsch“ (Namen aus SymbolRegular).</summary>
    public static readonly IValueConverter BoolSymbol = new Fn((v, p) =>
        p is string s && s.Split('|') is [var t, var f] && Enum.TryParse<SymbolRegular>(v is true ? t : f, out var sym) ? sym : SymbolRegular.Empty);

    /// <summary>Sichtbar bei 0 (z. B. Hinweis „noch nichts da“ über einer leeren Liste), sonst ausgeblendet.</summary>
    public static readonly IValueConverter ZeroVisible = new Fn((v, _) => v is 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    /// <summary>Sichtbar ab 1 (z. B. eine Gruppe der Legende nur, wenn sie Einträge hat).</summary>
    public static readonly IValueConverter NonZeroVisible = new Fn((v, _) => v is int n && n > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    /// <summary>Farbe des Gesundheitspunkts am Laufwerkssymbol (unbekannt: durchsichtig; Parameter „text“: normale Schrift).</summary>
    public static readonly IValueConverter HealthBrush = new Fn((v, p) => v switch
    {
        HealthState.Good => ThemeBrushes.Ok,
        HealthState.Warning => ThemeBrushes.Warn,
        HealthState.Bad => ThemeBrushes.Err,
        _ => p is "text" ? ThemeBrushes.TextPrimary : System.Windows.Media.Brushes.Transparent,
    });

    /// <summary>Wahr, wenn alle Werte gleich sind (z. B. Legendeneintrag = festgehaltene Kategorie).</summary>
    public static readonly IMultiValueConverter Same = new MultiFn(v => v.Length >= 2 && v.Skip(1).All(x => Equals(x, v[0])));

    /// <summary>Sichtbar, wenn ein Text da ist.</summary>
    public static readonly IValueConverter NotEmptyVisible = new Fn((v, _) => v is string { Length: > 0 } ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed);

    public static UiTone ToneOf(object? value, string? parameter = null) => value switch
    {
        DriveState.Idle => UiTone.Neutral,
        DriveState.Analyzing => UiTone.Info,
        DriveState.Queued => UiTone.Purple,
        DriveState.Running => UiTone.Accent,
        DriveState.Paused => UiTone.Warn,
        DriveState.Done => UiTone.Ok,
        DriveState.Failed => UiTone.Error,
        HealthState.Good => UiTone.Ok,
        HealthState.Warning => UiTone.Warn,
        HealthState.Bad => UiTone.Error,
        HealthState.Unknown => UiTone.Neutral,
        MediaKind.Hdd => UiTone.Accent,
        MediaKind.Ssd => UiTone.Info,
        MediaKind.Unknown => UiTone.Neutral,
        bool b when parameter is not null => Enum.TryParse<UiTone>(parameter.Split('|')[b ? 0 : 1], out var t) ? t : UiTone.Neutral,
        _ => UiTone.Neutral,
    };

    public static SymbolRegular SymbolOf(object? value) => value switch
    {
        DriveState.Analyzing => SymbolRegular.Search24,
        DriveState.Queued => SymbolRegular.Clock24,
        DriveState.Running => SymbolRegular.ArrowSync24,
        DriveState.Paused => SymbolRegular.Pause24,
        DriveState.Done => SymbolRegular.CheckmarkCircle24,
        DriveState.Failed => SymbolRegular.ErrorCircle24,
        UiTone.Ok => SymbolRegular.CheckmarkCircle24,
        UiTone.Warn => SymbolRegular.Warning24,
        UiTone.Error => SymbolRegular.ErrorCircle24,
        UiTone.Info => SymbolRegular.Info24,
        HealthState.Good => SymbolRegular.HeartPulse24,
        HealthState.Warning => SymbolRegular.Warning24,
        HealthState.Bad => SymbolRegular.ErrorCircle24,
        _ => SymbolRegular.Circle24,
    };

    public static string TextOf(object? value) => value switch
    {
        DriveState.Idle => L.T("bereit", "ready"),
        DriveState.Analyzing => L.T("analysiert", "analysing"),
        DriveState.Queued => L.T("wartet", "queued"),
        DriveState.Running => L.T("läuft", "running"),
        DriveState.Paused => L.T("pausiert", "paused"),
        DriveState.Done => L.T("fertig", "done"),
        DriveState.Failed => L.T("Fehler", "error"),
        HealthState.Good => L.T("gesund", "healthy"),
        HealthState.Warning => L.T("Warnung", "warning"),
        HealthState.Bad => L.T("kritisch", "critical"),
        HealthState.Unknown => L.T("unbekannt", "unknown"),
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

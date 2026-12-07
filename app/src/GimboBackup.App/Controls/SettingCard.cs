using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Controls;

public sealed class SettingCard : ContentControl
{

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(SettingCard), new PropertyMetadata(""));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingCard), new PropertyMetadata(""));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(SymbolRegular), typeof(SettingCard), new PropertyMetadata(SymbolRegular.Empty));

    public static readonly DependencyProperty ToneProperty =
        DependencyProperty.Register(nameof(Tone), typeof(UiTone), typeof(SettingCard), new PropertyMetadata(UiTone.Accent));

    public static readonly DependencyProperty WideProperty =
        DependencyProperty.Register(nameof(Wide), typeof(bool), typeof(SettingCard), new PropertyMetadata(false));

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public SymbolRegular Icon
    {
        get => (SymbolRegular)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Farbe des Symbol-Kreises (nur mit den Ui-Stilen, siehe UiStyles.xaml).</summary>
    public UiTone Tone
    {
        get => (UiTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public bool Wide
    {
        get => (bool)GetValue(WideProperty);
        set => SetValue(WideProperty, value);
    }

    /// <summary>Steht in einer <see cref="SettingGroup"/>: als Zeile mit Trennlinie statt als eigene Karte (geerbt).</summary>
    public static readonly DependencyProperty GroupedProperty =
        SettingGroup.GroupedProperty.AddOwner(typeof(SettingCard),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public bool Grouped
    {
        get => (bool)GetValue(GroupedProperty);
        set => SetValue(GroupedProperty, value);
    }

    /// <summary>Hängt von der Zeile darüber ab: eingerückt, ohne Symbol.</summary>
    public static readonly DependencyProperty SubProperty =
        DependencyProperty.Register(nameof(Sub), typeof(bool), typeof(SettingCard), new PropertyMetadata(false));

    public bool Sub
    {
        get => (bool)GetValue(SubProperty);
        set => SetValue(SubProperty, value);
    }

    /// <summary>Ausführliche Erklärung: erscheint als Tooltip über der ganzen Zeile, ein kleines Info-Symbol zeigt, dass es sie gibt.</summary>
    public static readonly DependencyProperty HelpProperty =
        DependencyProperty.Register(nameof(Help), typeof(string), typeof(SettingCard), new PropertyMetadata("", OnHelpChanged));

    public string Help
    {
        get => (string)GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    private static void OnHelpChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var card = (SettingCard)d;
        if (e.NewValue is string { Length: > 0 } text)
        {
            card.ToolTip = new System.Windows.Controls.ToolTip
            {
                Content = new System.Windows.Controls.TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 },
            };
            ToolTipService.SetShowDuration(card, 60000);
            ToolTipService.SetInitialShowDelay(card, 350);
        }
        else card.ClearValue(ToolTipProperty);
    }
}

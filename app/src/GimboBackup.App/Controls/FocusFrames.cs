using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace GimboBackup.App.Controls;

/// <summary>
/// Fokusrahmen nur dort, wo man wirklich etwas bedient (Knöpfe, Schalter, Felder, Listeneinträge) und dann im runden
/// Windows-11-Stil von WPF-UI. Fenster, Seiten, Bildlaufbereiche, Listen als Ganzes, Karten und Grafiken bekommen keinen
/// Rahmen mehr (vorher erschien z. B. nach Alt+Tab oder einem Klick ins Leere ein gestrichelter Rahmen um den Inhalt).
/// </summary>
public static class FocusFrames
{
    private static Style? _rounded;

    /// <summary>Einmal beim Start: gilt für alle Fenster der App (Hauptfenster, SMART, Lizenzen, Rückfragen, Infobereich).</summary>
    public static void Install()
    {
        EventManager.RegisterClassHandler(typeof(FrameworkElement), Keyboard.PreviewGotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(OnPreviewFocus), handledEventsToo: true);
    }

    private static void OnPreviewFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is FrameworkElement fe) Apply(fe);
    }

    /// <summary>Rahmen für dieses Element festlegen (öffentlich für die Prüfung ohne echten Tastaturfokus).</summary>
    public static void Apply(FrameworkElement fe)
    {
        if (fe.FocusVisualStyle is null) return;
        if (!WantsFocusFrame(fe))
        {
            fe.FocusVisualStyle = null;
            return;
        }
        // eigene Vorlagen (Navigation, Segmente, Wochentage, Listen) hätten sonst den alten gestrichelten Rahmen
        _rounded ??= Application.Current?.TryFindResource("DefaultControlFocusVisualStyle") as Style;
        if (_rounded != null && fe.FocusVisualStyle != _rounded && IsSystemDefault(fe)) fe.FocusVisualStyle = _rounded;
    }

    /// <summary>
    /// Der Rahmen kommt nur von WPF selbst bzw. dem Windows-Design (eigene Vorlagen ohne Rahmen-Angabe). WPF-UI-Steuerelemente
    /// bringen ihren eigenen über ihren Stil mit und bleiben unberührt.
    /// </summary>
    private static bool IsSystemDefault(FrameworkElement fe) =>
        DependencyPropertyHelper.GetValueSource(fe, FrameworkElement.FocusVisualStyleProperty).BaseValueSource
            is BaseValueSource.Default or BaseValueSource.DefaultStyle or BaseValueSource.DefaultStyleTrigger;

    private static bool WantsFocusFrame(FrameworkElement fe) => fe is
        ButtonBase or TextBoxBase or PasswordBox or ComboBox or ComboBoxItem or ListBoxItem or
        TabItem or TreeViewItem or MenuItem or Slider;
}

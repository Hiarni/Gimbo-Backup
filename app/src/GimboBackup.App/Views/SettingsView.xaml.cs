using System.Windows.Controls;

namespace GimboBackup.App.Views;

/// <summary>
/// Einstellungen, dynamisch (siehe <see cref="PageLayout"/>): schmal eine Spalte über die ganze Breite,
/// breit zwei Spalten (links Programm, rechts Laufwerke).
/// </summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        PageLayout.TwoColumns(Scroller, Layout, ColGap, ColRight, RightCol);
        // Viele Schalter und Felder binden direkt an die Einstellungen: nach jeder Änderung sofort sichern
        PageLayout.AutoSave(this);
    }

    /// <summary>Für Screenshots: ans Seitenende scrollen.</summary>
    public void ScrollToEnd() => Scroller.ScrollToEnd();
}

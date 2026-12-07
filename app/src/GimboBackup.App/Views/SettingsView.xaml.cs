using System.Windows.Controls;

namespace GimboBackup.App.Views;

/// <summary>
/// Einstellungen in vier Reitern wie beim Gimbo Converter: Start und Fenster, Arbeitsweise, Hinweise und Darstellung, Updates und Info.
/// </summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // Viele Schalter und Felder binden direkt an die Einstellungen: nach jeder Änderung sofort sichern
        PageLayout.AutoSave(this);
    }
}

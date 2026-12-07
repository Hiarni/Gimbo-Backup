namespace GimboBackup.App.Controls;

/// <summary>Stile der Ui-Bausteine; legt beim Einbinden auch die Farben an (<see cref="UiTheme.Ensure"/>).</summary>
public partial class UiStyles
{
    public UiStyles()
    {
        UiTheme.Ensure();
        InitializeComponent();
    }
}

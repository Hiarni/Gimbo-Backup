using System.Windows.Controls;

namespace GimboBackup.App.Views;

/// <summary>
/// Zeitplan und Automatik, aufgebaut wie die Einstellungen (siehe <see cref="PageLayout"/>):
/// links wann gepflegt wird (Zeitplan, Leerlauf), rechts was die Automatik dabei tut.
/// </summary>
public partial class ScheduleView : UserControl
{
    public ScheduleView()
    {
        InitializeComponent();
        PageLayout.TwoColumns(Scroller, Layout, ColGap, ColRight, RightCol);
        // „Pausieren, solange jemand arbeitet“ und Co. binden direkt an die Einstellungen: sofort sichern
        PageLayout.AutoSave(this);
    }
}

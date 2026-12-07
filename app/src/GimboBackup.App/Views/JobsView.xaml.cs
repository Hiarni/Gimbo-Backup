using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace GimboBackup.App.Views;

public partial class JobsView : UserControl
{
    public JobsView() => InitializeComponent();

    /// <summary>„…“ öffnet das Menü unter dem Knopf (Kopie, Löschen).</summary>
    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement b && b.ContextMenu is { } menu)
        {
            menu.DataContext = b.DataContext;
            menu.PlacementTarget = b;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}

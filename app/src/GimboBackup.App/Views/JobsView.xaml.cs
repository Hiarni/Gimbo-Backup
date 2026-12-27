using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace GimboBackup.App.Views;

public partial class JobsView : UserControl
{
    public JobsView() => InitializeComponent();

    /// <summary>Von einer anderen Seite gewählte Aufgabe in den Blick rollen; beim Klick in die Liste bleibt sie stehen.</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is { } item && !List.IsMouseOver) Dispatcher.BeginInvoke(() => List.ScrollIntoView(item), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Der Pfeil klappt die Karte auf oder zu.</summary>
    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: { } job }) List.SelectedItem = ReferenceEquals(List.SelectedItem, job) ? null : job;
    }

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

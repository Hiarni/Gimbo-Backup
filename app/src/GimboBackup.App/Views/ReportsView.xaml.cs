using System.Windows.Controls;
using System.Windows.Input;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App.Views;

public partial class ReportsView : UserControl
{
    public ReportsView() => InitializeComponent();

    /// <summary>Doppelklick auf einen Bericht öffnet ihn im Browser.</summary>
    private void OnReportDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.DependencyObject src && ItemsControl.ContainerFromElement(ReportList, src) is ListBoxItem { DataContext: ReportRow row }
            && DataContext is MainViewModel vm)
            vm.OpenReportCommand.Execute(row);
    }
}

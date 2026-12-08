using System.Windows.Controls;
using System.Windows.Input;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App.Views;

public partial class ReportsView : UserControl
{
    public ReportsView() => InitializeComponent();

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && List.SelectedItem is ReportRow row) vm.OpenReportCommand.Execute(row);
    }
}

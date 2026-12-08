using System.Windows.Controls;
using System.Windows.Input;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm || List.SelectedItem is not HistoryRow row) return;
        if (row.HasReport) vm.OpenRunReportCommand.Execute(row);
        else vm.OpenRunLogCommand.Execute(row);
    }
}

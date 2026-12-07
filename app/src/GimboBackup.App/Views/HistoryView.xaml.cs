using System.Windows.Controls;
using System.Windows.Input;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && List.SelectedItem is HistoryRow row) vm.OpenRunLogCommand.Execute(row);
    }
}

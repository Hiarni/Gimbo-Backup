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
        // Berichte verfallen eher als der Verlauf: ist der Bericht nicht mehr da, das Protokoll öffnen (wie vor den Berichten).
        // Erst beim Doppelklick nachsehen, nicht je Zeile (Berichtsordner kann auf einem schlafenden NAS liegen)
        if (row.HasReport && ReportWriter.Locate(row.Record.ReportFile) != null) vm.OpenRunReportCommand.Execute(row);
        else vm.OpenRunLogCommand.Execute(row);
    }
}

using System.Windows;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App.Views;

/// <summary>Aufgabe anlegen oder bearbeiten. <see cref="Result"/> ist nach „Speichern“ die fertige Aufgabe.</summary>
public partial class JobEditorWindow
{
    private readonly JobEditorViewModel _vm;

    public JobEditorWindow(JobEditorViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
    }

    public Core.Jobs.BackupJob? Result { get; private set; }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        // Die Prüfung am Ziel kann dauern (schlafendes NAS): Abbrechen bleibt bedienbar, die Eingaben nicht, sonst würde ein
        // während der Prüfung geänderter, ungeprüfter Stand gespeichert
        var button = (UIElement)sender;
        // Eingaben mit LostFocus (Zahlenfelder) übernehmen, solange das Feld noch Fokus hat: Sperren nimmt ihn weg
        FocusManagerHelper.Commit(this);
        var focused = System.Windows.Input.Keyboard.FocusedElement;
        button.IsEnabled = Body.IsEnabled = BackButton.IsEnabled = false;
        try
        {
            // inzwischen abgebrochen: Fenster ist schon zu
            if (await _vm.NextAsync() && IsVisible)
            {
                Result = _vm.Build();
                DialogResult = true;
            }
        }
        finally
        {
            button.IsEnabled = Body.IsEnabled = BackButton.IsEnabled = true;
            // Tastatur bleibt, wo sie war (nach einem Fehler oder neuem Schritt sonst nirgends); ist das Feld nicht mehr sichtbar, der Knopf
            if (Result == null && IsVisible && focused?.Focus() != true) button.Focus();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

internal static class FocusManagerHelper
{
    /// <summary>Schreibt die Bindung des gerade fokussierten Textfelds zurück (für UpdateSourceTrigger=LostFocus).</summary>
    public static bool Commit(DependencyObject scope)
    {
        if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox t)
            t.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        return true;
    }
}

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
        // die Prüfung am Ziel kann dauern (schlafendes NAS): Abbrechen bleibt bedienbar, die Eingaben nicht, sonst würde ein ungeprüfter Stand gespeichert
        var button = (UIElement)sender;
        // Eingaben mit LostFocus (Zahlenfelder) übernehmen, solange das Feld noch Fokus hat: Sperren nimmt ihn weg
        FocusManagerHelper.Commit(this);
        // ungültige Eingabe (etwa „1,5“ in einem Zahlenfeld): die Bindung behielt still den alten Wert, gespeichert würde der
        if (FocusManagerHelper.FirstInvalid(Body) is { } invalid)
        {
            _vm.Error = Core.Util.L.T("Ein Feld enthält keine gültige Zahl. Bitte korrigieren.", "A field does not contain a valid number. Please correct it.");
            if (invalid.IsVisible) invalid.Focus();
            return;
        }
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

    /// <summary>Erstes Eingabefeld, dessen Eingabe die Bindung nicht übernehmen konnte (auch auf anderen Schritten).</summary>
    public static UIElement? FirstInvalid(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is UIElement e && System.Windows.Controls.Validation.GetHasError(e)) return e;
            if (FirstInvalid(d) is { } found) return found;
        }
        return null;
    }
}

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
        Closed += (_, _) => vm.Closed = true;
    }

    public Core.Jobs.BackupJob? Result { get; private set; }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        // die Prüfung am Ziel kann dauern (schlafendes NAS): Abbrechen bleibt bedienbar, die Eingaben nicht, sonst würde ein ungeprüfter Stand gespeichert
        var button = (UIElement)sender;
        // Eingaben mit LostFocus (Zahlenfelder) übernehmen, solange das Feld noch Fokus hat: Sperren nimmt ihn weg
        FocusManagerHelper.Commit(this);
        // ungültige Eingabe (etwa „1,5“ in einem Zahlenfeld): die Bindung behielt still den alten Wert, gespeichert würde der
        if (FocusManagerHelper.FirstInvalid(Body) is var (invalid, step))
        {
            _vm.Error = Core.Util.L.T("Ein Feld enthält keine gültige Zahl. Bitte korrigieren.", "A field does not contain a valid number. Please correct it.");
            // steht es auf einem anderen Schritt: dorthin wechseln, damit es zu sehen ist
            if (step is int s && s != _vm.Step) _vm.Step = s;
            _ = Dispatcher.BeginInvoke(() => invalid.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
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

    /// <summary>Erstes Eingabefeld, dessen Eingabe die Bindung nicht übernehmen konnte, mit seinem Schritt (auch auf anderen Schritten).
    /// Blendet eine Option das Feld aus, gilt es nicht mehr: es zeigt wieder den gespeicherten Wert, sonst sperrte ein unsichtbarer Fehler Weiter und Speichern.</summary>
    public static (UIElement Field, int? Step)? FirstInvalid(DependencyObject root)
    {
        foreach (var field in Invalid(root).ToList())
        {
            int? step = null;
            bool hidden = field.Visibility != Visibility.Visible;
            for (var d = LogicalTreeHelper.GetParent(field); d != null && d != root; d = LogicalTreeHelper.GetParent(d))
            {
                // Schrittseite: ihre Sichtbarkeit hängt an „Step“, die Schrittnummer ist der Parameter
                if (d is FrameworkElement fe && System.Windows.Data.BindingOperations.GetBinding(fe, UIElement.VisibilityProperty) is { ConverterParameter: string p } b
                    && b.Path?.Path == "Step" && int.TryParse(p, out int s))
                {
                    step = s;
                    break;
                }
                if (d is UIElement u && u.Visibility != Visibility.Visible) hidden = true;
            }
            if (hidden)
            {
                System.Windows.Data.BindingOperations.GetBindingExpression(field, System.Windows.Controls.TextBox.TextProperty)?.UpdateTarget();
                continue;
            }
            return (field, step);
        }
        return null;
    }

    private static IEnumerable<UIElement> Invalid(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is UIElement e && System.Windows.Controls.Validation.GetHasError(e)) yield return e;
            foreach (var inner in Invalid(d)) yield return inner;
        }
    }
}

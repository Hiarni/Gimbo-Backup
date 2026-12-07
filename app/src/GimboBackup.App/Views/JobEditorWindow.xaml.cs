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

    private void OnNext(object sender, RoutedEventArgs e)
    {
        // Eingaben mit LostFocus (Zahlenfelder) zuerst übernehmen
        if (FocusManagerHelper.Commit(this) && _vm.Next())
        {
            Result = _vm.Build();
            DialogResult = true;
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

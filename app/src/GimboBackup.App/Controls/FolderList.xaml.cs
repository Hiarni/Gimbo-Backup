using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GimboBackup.App.Controls;

/// <summary>Ordnerpfade untereinander, je mit Knopf zum Entfernen (Aufgaben-Editor und Einstellungen).</summary>
public partial class FolderList : UserControl
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(IEnumerable), typeof(FolderList));
    public static readonly DependencyProperty RemoveCommandProperty = DependencyProperty.Register(nameof(RemoveCommand), typeof(ICommand), typeof(FolderList));

    public FolderList() => InitializeComponent();

    public IEnumerable? Items { get => (IEnumerable?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }

    public ICommand? RemoveCommand { get => (ICommand?)GetValue(RemoveCommandProperty); set => SetValue(RemoveCommandProperty, value); }
}

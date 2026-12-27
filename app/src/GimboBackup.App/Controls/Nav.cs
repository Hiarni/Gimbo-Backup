using System.Windows;

namespace GimboBackup.App.Controls;

/// <summary>Zustand der Seitenleiste, vererbt an ihre Einträge (Stil „NavItem“): mit Namen oder nur Symbole, Höhe je Eintrag, enger Abstand bei wenig Platz.</summary>
public static class Nav
{
    public static readonly DependencyProperty LabelsProperty = DependencyProperty.RegisterAttached("Labels", typeof(bool), typeof(Nav), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty TightProperty = DependencyProperty.RegisterAttached("Tight", typeof(bool), typeof(Nav), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.RegisterAttached("ItemHeight", typeof(double), typeof(Nav), new FrameworkPropertyMetadata(62d, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetLabels(DependencyObject o) => (bool)o.GetValue(LabelsProperty);
    public static void SetLabels(DependencyObject o, bool value) => o.SetValue(LabelsProperty, value);
    public static bool GetTight(DependencyObject o) => (bool)o.GetValue(TightProperty);
    public static void SetTight(DependencyObject o, bool value) => o.SetValue(TightProperty, value);
    public static double GetItemHeight(DependencyObject o) => (double)o.GetValue(ItemHeightProperty);
    public static void SetItemHeight(DependencyObject o, double value) => o.SetValue(ItemHeightProperty, value);
}

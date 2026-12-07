using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GimboBackup.App.Controls;

/// <summary>
/// Ein Kasten, in dem mehrere Einstellungen als Zeilen mit Trennlinie untereinander stehen (wie in den Windows-Einstellungen).
/// Jede SettingCard darin, auch in einer verschachtelten Liste, erbt <see cref="GroupedProperty"/> und zeichnet sich als Zeile.
/// Die Gruppe beobachtet, welche Zeilen gerade sichtbar sind: Die erste sichtbare bekommt keine Trennlinie
/// (<see cref="IsFirstRowProperty"/>), und ohne sichtbare Zeile verschwindet der Rahmen (<see cref="HasRows"/>).
/// So bleiben Kästen mit ein- und ausgeblendeten Zeilen (etwa je nach Zeitplan) ohne doppelte Linie und ohne leeren Rahmen.
/// </summary>
public sealed class SettingGroup : ItemsControl
{
    public static readonly DependencyProperty GroupedProperty =
        DependencyProperty.RegisterAttached("Grouped", typeof(bool), typeof(SettingGroup),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetGrouped(DependencyObject o) => (bool)o.GetValue(GroupedProperty);
    public static void SetGrouped(DependencyObject o, bool value) => o.SetValue(GroupedProperty, value);

    /// <summary>Erste sichtbare Zeile ihres Kastens (ohne Trennlinie darüber).</summary>
    public static readonly DependencyProperty IsFirstRowProperty =
        DependencyProperty.RegisterAttached("IsFirstRow", typeof(bool), typeof(SettingGroup), new PropertyMetadata(false));

    public static bool GetIsFirstRow(DependencyObject o) => (bool)o.GetValue(IsFirstRowProperty);
    public static void SetIsFirstRow(DependencyObject o, bool value) => o.SetValue(IsFirstRowProperty, value);

    public static readonly DependencyProperty HasRowsProperty =
        DependencyProperty.Register(nameof(HasRows), typeof(bool), typeof(SettingGroup), new PropertyMetadata(true));

    /// <summary>Mindestens eine Zeile ist sichtbar; sonst blendet der Stil den Rahmen aus.</summary>
    public bool HasRows
    {
        get => (bool)GetValue(HasRowsProperty);
        private set => SetValue(HasRowsProperty, value);
    }

    private static readonly DependencyPropertyDescriptor VisibilityDescriptor =
        DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(UIElement));

    private readonly List<SettingCard> _rows = [];
    private readonly List<UIElement> _watched = [];
    private bool _pending;

    public SettingGroup()
    {
        SetValue(GroupedProperty, true);
        Loaded += (_, _) => Watch();
        Unloaded += (_, _) => Unwatch();
    }

    /// <summary>Alle Zeilen und die Elemente zwischen ihnen und der Gruppe beobachten (deren Sichtbarkeit zählt mit).</summary>
    private void Watch()
    {
        Unwatch();
        foreach (var item in Items)
            if (item is DependencyObject d) Collect(d);
        foreach (var e in _watched) VisibilityDescriptor.AddValueChanged(e, OnVisibilityChanged);
        Update();
    }

    private void Unwatch()
    {
        foreach (var e in _watched) VisibilityDescriptor.RemoveValueChanged(e, OnVisibilityChanged);
        _watched.Clear();
        _rows.Clear();
    }

    private void Collect(DependencyObject d)
    {
        if (d is UIElement u && !_watched.Contains(u)) _watched.Add(u);
        if (d is SettingCard card)
        {
            _rows.Add(card);
            return; // Inhalt einer Zeile (Schalter, Felder) gehört nicht mehr zur Gliederung
        }
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject c) Collect(c);
    }

    private void OnVisibilityChanged(object? sender, EventArgs e)
    {
        if (_pending) return;
        _pending = true;
        Dispatcher.BeginInvoke(() => { _pending = false; Update(); }, DispatcherPriority.Render);
    }

    private void Update()
    {
        bool first = true;
        foreach (var row in _rows)
        {
            bool visible = ShownInGroup(row);
            SetIsFirstRow(row, visible && first);
            if (visible) first = false;
        }
        HasRows = !first;
    }

    /// <summary>Sichtbar innerhalb der Gruppe: die Zeile und alle Elemente bis zur Gruppe sind nicht ausgeblendet.</summary>
    private bool ShownInGroup(FrameworkElement row)
    {
        for (DependencyObject? d = row; d != null && d != this; d = LogicalTreeHelper.GetParent(d))
            if (d is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }
}

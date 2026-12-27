using System.Windows;
using System.Windows.Controls;
using GimboBackup.App.ViewModels;

namespace GimboBackup.App.Controls;

/// <summary>Lauf-Feld für Übersicht und Aufgaben (DataContext <see cref="JobViewModel"/>); Compact ohne Restzeit, die steht in der Übersicht schon im Kopf.</summary>
public partial class RunDetails : UserControl
{
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(RunDetails),
        new PropertyMetadata(false, (d, _) => ((RunDetails)d).ApplyCompact()));

    public RunDetails()
    {
        InitializeComponent();
        ApplyCompact();
    }

    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    private void ApplyCompact()
    {
        FullOnly.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible;
        Bar.Height = Compact ? 6 : 8;
        Curve.Height = Compact ? 32 : 44;
    }
}

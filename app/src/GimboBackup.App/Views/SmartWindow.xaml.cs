using System.Globalization;
using System.Windows;
using System.Windows.Data;
using GimboBackup.App.Controls;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Health;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Views;

/// <summary>Alle SMART-Werte eines Laufwerks: NVMe-Health-Protokoll oder ATA-Attributtabelle.</summary>
public partial class SmartWindow
{
    public SmartWindow(DriveViewModel drive)
    {
        InitializeComponent();
        var h = drive.Health ?? new DriveHealth();
        Title = L.T($"SMART · {drive.Name}", $"SMART · {drive.Name}");
        Bar.Title = Title;
        Head.Title = L.T("Alle SMART-Werte", "All SMART values");
        Head.Subtitle = $"{drive.Name} · {drive.Info.Model} · {h.Summary}";
        Head.Tone = h.State switch { HealthState.Good => UiTone.Ok, HealthState.Warning => UiTone.Warn, HealthState.Bad => UiTone.Error, _ => UiTone.Neutral };
        if (h.NvmeValues.Count > 0)
        {
            NvmeList.ItemsSource = h.NvmeValues;
            NvmeList.Visibility = Visibility.Visible;
        }
        else if (h.Attributes.Count > 0)
        {
            AtaList.ItemsSource = h.Attributes;
            AtaPanel.Visibility = Visibility.Visible;
        }
        else
        {
            Empty.Visibility = Visibility.Visible;
        }
    }
}


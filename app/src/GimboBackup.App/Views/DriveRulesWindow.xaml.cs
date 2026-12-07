using System.Windows;
using System.Windows.Controls;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Views;

/// <summary>Eigene Regeln eines Laufwerks: was beim Optimieren passiert und was dort zusätzlich ausgeschlossen ist.</summary>
public partial class DriveRulesWindow
{
    private readonly AppSettings _s;
    private readonly string _letter;

    public DriveRulesWindow(AppSettings settings, DriveViewModel drive)
    {
        InitializeComponent();
        _s = settings;
        _letter = drive.Letter;
        Title = L.T($"Regeln · {drive.Name}", $"Rules · {drive.Name}");
        Bar.Title = Title;
        Head.Title = L.T($"Regeln für {drive.Name}", $"Rules for {drive.Name}");
        Head.Subtitle = L.T("Was hier anders sein soll als in den allgemeinen Einstellungen. Gilt für Optimieren, Zeitplan und Leerlauf.",
                            "What should differ here from the general settings. Applies to optimizing, schedule and idle.");
        var r = settings.DriveRules.GetValueOrDefault(_letter) ?? new DriveRule();
        Fill(BootBox, settings.HddBootFilesFront, r.BootFilesFront);
        Fill(LargeBox, settings.HddLargeToEnd, r.LargeToEnd);
        Fill(GapsBox, settings.HddConsolidate, r.Consolidate);
        ExclusionsBox.Text = string.Join(Environment.NewLine, r.Exclusions);
        Note.Text = drive.IsSsd
            ? L.T("Diese Schritte betreffen nur Festplatten (HDD). Auf SSDs zählen nur die Ausschlüsse.", "These steps only apply to hard disks (HDD). On SSDs only the exclusions count.")
            : drive.Shadows is { Any: true } sh && settings.ShadowCopyGentle
                ? L.T($"Hinweis: Wegen {sh.Text} fügt Optimieren hier ohnehin nur zersplitterte Dateien zusammen und lässt diese Schritte aus (Einstellungen › Wiederherstellungspunkte schonen).",
                      $"Note: because of {sh.Text}, optimizing only joins fragmented files here anyway and skips these steps (Settings › spare restore points).")
                : "";
    }

    private static void Fill(ComboBox box, bool general, bool? value)
    {
        box.Items.Clear();
        box.Items.Add(L.T($"Wie allgemein ({(general ? "an" : "aus")})", $"Like general ({(general ? "on" : "off")})"));
        box.Items.Add(L.T("An", "On"));
        box.Items.Add(L.T("Aus", "Off"));
        box.SelectedIndex = value switch { true => 1, false => 2, _ => 0 };
    }

    private static bool? Read(ComboBox box) => box.SelectedIndex switch { 1 => true, 2 => false, _ => null };

    private void OnReset(object sender, RoutedEventArgs e)
    {
        BootBox.SelectedIndex = LargeBox.SelectedIndex = GapsBox.SelectedIndex = 0;
        ExclusionsBox.Text = "";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var r = new DriveRule
        {
            BootFilesFront = Read(BootBox),
            LargeToEnd = Read(LargeBox),
            Consolidate = Read(GapsBox),
            // einheitliche Form wie in den Einstellungen (ohne abschließenden „\“, „\“ statt „/“)
            Exclusions = MainViewModel.NormalizePaths(ExclusionsBox.Text),
        };
        if (r.IsEmpty) _s.DriveRules.Remove(_letter);
        else _s.DriveRules[_letter] = r;
        DialogResult = true;
    }
}

using System.Reflection;
using System.Windows;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Views;

/// <summary>Lizenz des Programms und Hinweise zu den enthaltenen Bibliotheken, aus der EXE gelesen (auch offline).</summary>
public partial class LicensesWindow
{
    public LicensesWindow()
    {
        InitializeComponent();
        Title = L.T("Lizenzen", "Licenses");
        Bar.Title = Title;
        Head.Title = L.T("Lizenzen und Hinweise", "Licenses and notices");
        Head.Subtitle = L.T("Gimbo Backup steht unter der MIT-Lizenz und wird ohne Gewähr bereitgestellt.",
            "Gimbo Backup is licensed under the MIT License and provided without warranty.");
        BtnNotices.Content = L.T("Drittanbieter", "Third parties");
        BtnLicense.Content = L.T("Lizenz", "License");
        OnNotices(null, null);
    }

    public static string Read(string name)
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (s == null) return "";
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
        catch { return ""; }
    }

    private void Show(string name, bool primaryNotices)
    {
        Body.Text = Read(name);
        Body.ScrollToHome();
        BtnNotices.Appearance = primaryNotices ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
        BtnLicense.Appearance = primaryNotices ? Wpf.Ui.Controls.ControlAppearance.Secondary : Wpf.Ui.Controls.ControlAppearance.Primary;
    }

    private void OnNotices(object? sender, RoutedEventArgs? e) => Show("THIRD-PARTY-NOTICES.txt", true);
    private void OnLicense(object sender, RoutedEventArgs e) => Show("LICENSE.txt", false);
}

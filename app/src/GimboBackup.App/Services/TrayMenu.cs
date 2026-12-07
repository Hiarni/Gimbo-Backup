using System.Windows;
using System.Windows.Controls;
using GimboBackup.App.Controls;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;

namespace GimboBackup.App.Services;

/// <summary>Rechtsklick-Menü am Infobereich im Stil des Programms (WPF-UI), wie beim Gimbo Converter.</summary>
internal static class TrayMenu
{
    public static readonly (AfterRunAction Value, string De, string En)[] AfterRunTexts =
    [
        (AfterRunAction.Nothing, "Nichts", "Nothing"),
        (AfterRunAction.CloseApp, "Programm beenden", "Exit program"),
        (AfterRunAction.Sleep, "Energie sparen (Standby)", "Sleep"),
        (AfterRunAction.Hibernate, "Ruhezustand", "Hibernate"),
        (AfterRunAction.Shutdown, "Herunterfahren", "Shut down"),
    ];

    public static string AfterRunText(AfterRunAction a) =>
        AfterRunTexts.Where(x => x.Value == a).Select(x => L.T(x.De, x.En)).FirstOrDefault() ?? a.ToString();

    private static string Plain(string s) => s.Replace("_", "__");

    public static ContextMenu Build(TrayState s, ITrayHost host)
    {
        var menu = new ContextMenu { MinWidth = 280 };
        menu.Items.Add(StatusItem(s));
        menu.Items.Add(new Separator());

        var open = Item(L.T("Gimbo Backup öffnen", "Open Gimbo Backup"), SymbolRegular.Open24, host.Open);
        open.FontWeight = FontWeights.SemiBold;
        menu.Items.Add(open);
        if (!s.Active)
        {
            // wie „Jetzt automatisch pflegen“ im Fenster: nur die Laufwerke der Automatik und nur, was nötig ist
            var start = Item(L.T("Jetzt automatisch pflegen", "Maintain automatically now"), SymbolRegular.Flash24, host.Start, s.CanStart);
            start.ToolTip = L.T("Was nötig ist: HDDs optimieren, SSDs TRIM, nur auf den gewählten Laufwerken", "What is needed: optimize HDDs, TRIM SSDs, on the chosen drives only");
            menu.Items.Add(start);
        }
        else
        {
            // Text und Symbol nach derselben Regel wie die Wirkung (PauseAll), nicht nach der Phase der Karte
            menu.Items.Add(Item(s.PauseIsResume ? L.T("Fortsetzen", "Resume") : "Pause",
                s.PauseIsResume ? SymbolRegular.Play24 : SymbolRegular.Pause24, host.PauseResume, s.CanPause));
            var cancel = Item(L.T("Alle stoppen", "Stop all"), SymbolRegular.Stop24, host.Cancel, s.CanCancel);
            if (s.CanCancel && cancel.Icon is SymbolIcon ci) ci.Foreground = ThemeColors.Err;
            menu.Items.Add(cancel);
        }
        menu.Items.Add(new Separator());

        var pause = Item(L.T("Pause bei PC-Nutzung", "Pause while the PC is in use"), null, () => host.SetPauseOnUse(!s.PauseOnUse));
        pause.IsCheckable = true;
        pause.IsChecked = s.PauseOnUse;
        menu.Items.Add(pause);

        var after = Item(L.T("Danach: ", "Afterwards: ") + AfterRunText(s.AfterRun), SymbolRegular.WeatherMoon24, null);
        foreach (var (value, de, en) in AfterRunTexts)
        {
            var v = value;
            after.Items.Add(Choice(L.T(de, en), value == s.AfterRun, () => host.SetAfterRun(v)));
        }
        menu.Items.Add(after);
        menu.Items.Add(new Separator());

        menu.Items.Add(Item(L.T("Zeitplan …", "Schedule …"), SymbolRegular.CalendarClock24, host.OpenTargetFolder));
        menu.Items.Add(Item(L.T("Verlauf …", "History …"), SymbolRegular.History24, host.OpenLog));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("Beenden", "Exit"), SymbolRegular.Power24, host.Exit));
        return menu;
    }

    private static MenuItem Item(string text, SymbolRegular? icon, Action? click, bool enabled = true)
    {
        var item = new MenuItem { Header = Plain(text), IsEnabled = enabled };
        if (icon is { } i) item.Icon = new SymbolIcon { Symbol = i, FontSize = 16 };
        if (click is not null) item.Click += (_, _) => click();
        return item;
    }

    private static MenuItem Choice(string text, bool chosen, Action click)
    {
        var item = Item(text, chosen ? SymbolRegular.Checkmark24 : null, click);
        if (chosen) item.FontWeight = FontWeights.SemiBold;
        return item;
    }

    /// <summary>Oberste Zeile: Zustand mit kleinem Fortschrittsbalken, nicht anklickbar.</summary>
    private static MenuItem StatusItem(TrayState s)
    {
        var panel = new StackPanel { Width = 236, Margin = new Thickness(0, 2, 0, 2) };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var status = TrayUi.Text(s.MenuStatus, 12, s.Active ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush", s.Active ? FontWeights.SemiBold : FontWeights.Normal);
        row.Children.Add(status);
        if (s.Active)
        {
            var pct = TrayUi.Text(Math.Floor(Math.Clamp(s.ListPercent, 0, 100)).ToString("0", L.Culture) + " %", 12, "TextFillColorSecondaryBrush");
            pct.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(pct, 1);
            row.Children.Add(pct);
        }
        panel.Children.Add(row);
        if (s.Active)
        {
            var bar = TrayUi.Bar(s.ListPercent, false, 4);
            bar.Margin = new Thickness(0, 6, 0, 2);
            panel.Children.Add(bar);
        }
        var icon = new SymbolIcon
        {
            Symbol = s.Phase switch
            {
                TrayPhase.Paused => SymbolRegular.Pause24,
                TrayPhase.Ready => SymbolRegular.Checkmark24,
                _ => SymbolRegular.ArrowSync24,
            },
            FontSize = 16,
        };
        if (s.Phase == TrayPhase.Paused) icon.Foreground = ThemeColors.Warn;
        else if (s.Active) icon.Foreground = ThemeColors.Info;
        return new MenuItem
        {
            Header = panel,
            Icon = icon,
            Focusable = false,
            IsHitTestVisible = false,
            StaysOpenOnClick = true,
        };
    }
}

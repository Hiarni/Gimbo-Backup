using System.Windows;
using System.Windows.Controls;
using GimboBackup.App.Services;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Controls;

/// <summary>Benachrichtigung unten rechts: getönter Kopf mit Symbol, darunter Text und Knöpfe.</summary>
internal static class NoticeCard
{
    public static Border Build(Notice n, Action<string> act, Action close)
    {
        var (tone, symbol) = n.Kind switch
        {
            NoticeKind.Done => (UiTone.Ok, SymbolRegular.Checkmark24),
            NoticeKind.Warning => (UiTone.Warn, SymbolRegular.Warning24),
            NoticeKind.Error => (UiTone.Error, SymbolRegular.ErrorCircle24),
            NoticeKind.Update => (UiTone.Info, SymbolRegular.ArrowDownload24),
            _ => (UiTone.Info, SymbolRegular.Info24),
        };
        // Mehrzeilig (Aufgabe, dann Ergebnis): die erste Zeile gehört in den Kopf; ein einzelner Satz steht darunter
        var lines = n.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool named = lines.Length > 1 && lines[0].Length <= 60;
        var text = string.Join("\n", named ? lines[1..] : lines);

        var x = new Wpf.Ui.Controls.Button
        {
            Icon = new SymbolIcon { Symbol = SymbolRegular.Dismiss24, FontSize = 13 },
            Appearance = ControlAppearance.Transparent,
            Margin = new Thickness(4, 0, -8, 0),
            Focusable = false,
            ToolTip = L.T("Schließen", "Close"),
        };
        System.Windows.Automation.AutomationProperties.SetName(x, L.T("Schließen", "Close"));
        x.Click += (_, _) => close();
        var time = TrayUi.Styled(n.Time.ToString("HH:mm", L.Culture), "Num", 12);
        time.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Text2");

        var body = new StackPanel();
        if (text.Length > 0)
        {
            var t = TrayUi.Text(text, 13, "Text2", wrap: true);
            t.MaxHeight = 92;
            t.LineHeight = 19;
            t.ToolTip = text.Length > 160 ? text : null;
            body.Children.Add(t);
        }
        var buttons = Notifier.Buttons(n);
        if (buttons.Count > 0)
            body.Children.Add(TrayUi.ButtonRow(buttons.Select((b, i) => (b.Label, (SymbolRegular?)null, i == buttons.Count - 1, true, (Action)(() => act(b.Action)))).ToList()));
        return TrayUi.Pop(TrayUi.PopHead(tone, symbol, n.Title, named ? lines[0] : App.Title, time, x), body, TrayUi.CardWidth);
    }
}

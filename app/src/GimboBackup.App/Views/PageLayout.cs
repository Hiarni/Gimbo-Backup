using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace GimboBackup.App.Views;

public static class PageLayout
{
    /// <summary>Textfelder „beim Verlassen übernehmen“ auch bei Enter und Fokusverlust übernehmen (sonst ging etwa eine getippte Uhrzeit beim Schließen verloren); mehrzeilige nur beim Fokusverlust.</summary>
    private static void CommitTextBoxes(FrameworkElement page, Action<TextBox> committed)
    {
        void Commit(object source, bool enter)
        {
            if (source is TextBox tb && !(enter && tb.AcceptsReturn)
                && BindingOperations.GetBindingExpression(tb, TextBox.TextProperty) is { IsDirty: true } be)
            {
                be.UpdateSource();
                committed(tb);
            }
        }
        page.AddHandler(UIElement.PreviewKeyDownEvent, new System.Windows.Input.KeyEventHandler((_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Commit(e.OriginalSource, true);
        }));
        page.AddHandler(UIElement.LostKeyboardFocusEvent, new System.Windows.Input.KeyboardFocusChangedEventHandler((_, e) => Commit(e.OriginalSource, false)));
    }

    /// <summary>Direkt an die Einstellungen gebundene Schalter und Felder nach jeder Änderung sichern, gebündelt und erst nach dem Zurückschreiben der Bindung.</summary>
    public static void AutoSave(FrameworkElement page)
    {
        bool pending = false;
        // Save() begrenzt die Werte (Normalize) ohne Änderungsmeldung: danach neu einlesen, damit das Feld zeigt, was gilt
        var refresh = new List<TextBox>();
        // per Enter oder Fensterwechsel übernommen: wie beim Verlassen des Felds speichern
        CommitTextBoxes(page, tb => Queue(tb));
        void Soon(object? sender, RoutedEventArgs e) => Queue(e.RoutedEvent == UIElement.LostFocusEvent ? e.OriginalSource as TextBox : null);
        void Queue(TextBox? tb)
        {
            if (!page.IsLoaded) return;
            if (tb != null && !refresh.Contains(tb)
                && BindingOperations.GetBinding(tb, TextBox.TextProperty)?.Path?.Path is { } path
                && path.StartsWith("Settings.", StringComparison.Ordinal))
                refresh.Add(tb);
            if (pending) return;
            pending = true;
            page.Dispatcher.BeginInvoke(() =>
            {
                pending = false;
                if (page.DataContext is ViewModels.MainViewModel vm)
                {
                    vm.Settings.Save();
                    // Hinweise, die von den Schaltern abhängen (Wiederherstellungspunkte, Empfehlung), neu berechnen
                    vm.SettingsChanged();
                }
                foreach (var t in refresh)
                    BindingOperations.GetBindingExpression(t, TextBox.TextProperty)?.UpdateTarget();
                refresh.Clear();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
        page.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(Soon));
        page.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(Soon));
        page.AddHandler(UIElement.LostFocusEvent, new RoutedEventHandler(Soon));
        // ein Reiterwechsel ändert keine Einstellung: nicht speichern
        page.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((s, e) => { if (e.OriginalSource is not TabControl) Soon(s, e); }));
    }
}

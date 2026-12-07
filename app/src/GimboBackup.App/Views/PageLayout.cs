using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace GimboBackup.App.Views;

/// <summary>
/// Gemeinsames Verhalten der Einstellungsseiten (Einstellungen, Zeitplan):
/// dynamisch eine oder zwei Spalten über die ganze Breite und sofortiges Speichern.
/// </summary>
public static class PageLayout
{
    /// <summary>
    /// Textfelder mit „beim Verlassen übernehmen“ auch bei Enter und beim Verlust des Tastaturfokus übernehmen (Fenster in den
    /// Infobereich, anderes Programm). Sonst ging z. B. eine neu getippte Uhrzeit des Zeitplans verloren, wenn das Fenster
    /// geschlossen wurde, ohne das Feld vorher zu verlassen. Mehrzeilige Felder nur beim Fokusverlust (Enter ist dort eine
    /// neue Zeile). <paramref name="committed"/>: nach dem Übernehmen (zum Speichern).
    /// </summary>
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

    /// <summary>Ab dieser Breite der Seite zwei Spalten (jede Spalte hat dann mindestens rund 560 px).</summary>
    public const double TwoColumnWidth = 1160;

    /// <summary>Breiter wird der Inhalt nicht, darüber steht er mittig.</summary>
    public const double MaxContentWidth = 1480;

    /// <summary>
    /// Schmal: eine Spalte über die ganze Breite, die rechte Spalte rutscht darunter (Zeile 2).
    /// Breit: zwei gleich breite Spalten. Über <see cref="MaxContentWidth"/> bleibt der Inhalt mittig.
    /// </summary>
    public static void TwoColumns(ScrollViewer scroller, Grid layout, ColumnDefinition gap, ColumnDefinition right, FrameworkElement rightCol)
    {
        bool? current = null;
        void Apply()
        {
            // Platz ohne Bildlaufleiste und Rand rechts (Margin des Layouts)
            double avail = Math.Max(0, scroller.ViewportWidth - layout.Margin.Left - layout.Margin.Right);
            if (avail <= 0) return;
            bool wide = avail >= TwoColumnWidth;
            layout.Width = Math.Min(avail, MaxContentWidth);
            // links bündig wie die anderen Seiten; erst wenn der Inhalt nicht mehr breiter wird, mittig
            layout.HorizontalAlignment = avail > MaxContentWidth ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            if (current == wide) return;
            current = wide;
            gap.Width = new GridLength(wide ? 20 : 0);
            right.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetRow(rightCol, wide ? 1 : 2);
            Grid.SetColumn(rightCol, wide ? 2 : 0);
        }
        scroller.SizeChanged += (_, _) => Apply();
        scroller.ScrollChanged += (_, e) => { if (e.ViewportWidthChange != 0) Apply(); };
        scroller.Loaded += (_, _) => Apply();
    }

    /// <summary>
    /// Schalter und Felder, die direkt an die Einstellungen binden, nach jeder Änderung sofort sichern
    /// (gebündelt, erst nachdem die Bindung den Wert zurückgeschrieben hat).
    /// </summary>
    public static void AutoSave(FrameworkElement page)
    {
        bool pending = false;
        // Textfelder, die direkt an die Einstellungen binden: Save() begrenzt die Werte (Normalize), das Feld erfährt davon
        // nichts (keine Änderungsmeldung). Nach dem Sichern neu einlesen, damit es den Wert zeigt, der wirklich gilt.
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

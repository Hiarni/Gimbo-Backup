using System.Windows;
using System.Windows.Controls;
using GimboBackup.App.Controls;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Model;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Views;

public partial class DrivesView : UserControl
{
    private MainViewModel? _vm;

    public DrivesView()
    {
        InitializeComponent();
        Map.MapRequested += cells => _vm?.RequestMap(cells);
        Map.Describe = DescribeCell;
        Map.CellClicked += OnCellClicked;
        DataContextChanged += (_, _) => Attach(DataContext as MainViewModel);
        ThemeBrushes.Changed += () => Map.Redraw();
    }

    private void Attach(MainViewModel? vm)
    {
        // Kästchengröße und -stil kommen über die Bindungen der Karte (BlockSize/MapStyle), kein eigenes Neuaufteilen hier,
        // sonst würde die Karte bei jedem Wechsel doppelt aufgebaut
        if (_vm != null)
        {
            _vm.MapChanged -= Map.SetMap;
            _vm.PaletteChanged -= Map.Redraw;
            _vm.PropertyChanged -= OnVmChanged;
        }
        _vm = vm;
        if (vm == null) return;
        vm.MapChanged += Map.SetMap;
        vm.PaletteChanged += Map.Redraw;
        vm.PropertyChanged += OnVmChanged;
        Map.SetMap(vm.Selected?.Model?.Map);
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // festgehaltene Kategorie losgelassen (anderes Laufwerk, Kategorie verschwunden): Karte wieder normal
        if (e.PropertyName == nameof(MainViewModel.LegendPin) && _hoverKind == null) Map.HighlightKind = _vm?.LegendPin;
    }

    // ================= Legende =================

    private ClusterKind? _hoverKind;

    private void OnLegendEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ClusterKind k) return;
        _hoverKind = k;
        Map.HighlightKind = k;
    }

    private void OnLegendLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverKind = null;
        Map.HighlightKind = _vm?.LegendPin;
    }

    /// <summary>Klick hält die Kategorie fest (noch einmal: loslassen).</summary>
    private void OnLegendClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.Tag is not ClusterKind k) return;
        _vm.LegendPin = _vm.LegendPin == k ? null : k;
        Map.HighlightKind = _hoverKind ?? _vm.LegendPin;
        e.Handled = true;
    }

    /// <summary>Menü „Weitere Aktionen“ unter dem Knopf.</summary>
    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (_vm?.Selected is not { } d) return;
        var menu = new ContextMenu { PlacementTarget = MoreButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MinWidth = 300 };
        MenuItem Item(string text, string tip, Wpf.Ui.Controls.SymbolRegular icon, System.Windows.Input.ICommand cmd, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = text,
                ToolTip = tip,
                Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = icon, FontSize = 16 },
                Command = cmd,
                IsEnabled = enabled,
            };
            return mi;
        }
        bool hdd = !d.IsSsd;
        menu.Items.Add(Item(L.T("Freien Platz zusammenfassen", "Consolidate free space"),
            L.T("Nur Lücken schließen, ohne den Rest neu zu ordnen", "Only close gaps without reordering the rest"),
            Wpf.Ui.Controls.SymbolRegular.ArrowMinimizeVertical24, _vm.ConsolidateCommand, !d.Blocked));
        menu.Items.Add(Item(L.T("Boot-Optimierung", "Boot optimization"),
            L.T("Windows erstellt das Start-Layout neu, danach kommen die Startdateien in Ladereihenfolge nach vorn (nur Windows-Laufwerk)", "Windows rebuilds the boot layout, then boot files move to the front in load order (Windows drive only)"),
            Wpf.Ui.Controls.SymbolRegular.Rocket24, _vm.BootOptimizeCommand, d.Info.IsSystem && !d.Blocked));
        menu.Items.Add(Item(L.T("MFT optimieren", "Optimize the MFT"),
            L.T("Fügt die Master File Table (Inhaltsverzeichnis von NTFS) zu einem Stück zusammen", "Joins the Master File Table (the NTFS index) into one piece"),
            Wpf.Ui.Controls.SymbolRegular.Database24, _vm.MftOptimizeCommand, d.Info.IsNtfs && !d.Blocked));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(hdd ? L.T("Defragmentieren (nur zersplitterte Dateien)", "Defragment (split files only)") : L.T("Defragmentieren (sehr zersplitterte Dateien)", "Defragment (heavily split files)"),
            L.T("Fügt zersplitterte Dateien zusammen, ohne sonst etwas umzuordnen", "Joins split files without reordering anything else"),
            Wpf.Ui.Controls.SymbolRegular.PuzzlePiece24, _vm.DefragmentCommand));
        if (d.IsSsd)
            menu.Items.Add(Item(L.T("TRIM ausführen", "Run TRIM"), L.T("Meldet der SSD alle freien Bereiche", "Tells the SSD about all free areas"), Wpf.Ui.Controls.SymbolRegular.Flash24, _vm.TrimCommand, d.CanTrim));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("Laufwerk prüfen", "Check drive"),
            L.T("Windows prüft das Dateisystem im laufenden Betrieb (chkdsk /scan). Es wird nichts verändert, bei Problemen steht hier, wie man repariert.",
                "Windows checks the file system while running (chkdsk /scan). Nothing is changed; if there are problems, you are told how to repair."),
            Wpf.Ui.Controls.SymbolRegular.ShieldCheckmark24, _vm.CheckDriveCommand));
        menu.Items.Add(Item(L.T("Regeln für dieses Laufwerk …", "Rules for this drive …"),
            L.T("Was hier anders sein soll: Lücken schließen, große Dateien nach hinten, eigene Ausschlüsse", "What should differ here: close gaps, large files to the end, own exclusions"),
            Wpf.Ui.Controls.SymbolRegular.Options24, _vm.ShowRulesCommand));
        menu.IsOpen = true;
    }

    /// <summary>Gesundheits-Chip beim Ring: zur SMART-Karte rollen.</summary>
    private void OnHealthChip(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        HealthCard.BringIntoView();
        e.Handled = true;
    }

    /// <summary>Für Screenshots: rechte Spalte nach unten bzw. oben rollen.</summary>
    public void ScrollSide(bool end)
    {
        if (end) SideScroll.ScrollToEnd(); else SideScroll.ScrollToHome();
    }

    // ================= Klick auf ein Kästchen =================

    /// <summary>Menü mit den Dateien im angeklickten Kästchen: zeigen, zusammenfügen, schnell machen, ausschließen.</summary>
    private void OnCellClicked(ClusterMap map, int cell)
    {
        var vm = _vm;
        var d = vm?.Selected;
        var model = d?.Model;
        if (vm == null || d == null || model == null) return;
        long start = map.CellStart(cell), len = map.CellLength(cell);
        // nur frei oder MFT-Reserve: keine Dateisuche über das ganze Modell
        var files = Occupied(map, cell, len) ? model.FilesIn(start, len, 40) : [];
        var menu = new ContextMenu { PlacementTarget = Map, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, MinWidth = 320, MaxWidth = 560 };
        menu.Items.Add(new MenuItem
        {
            Header = L.T($"Kästchen {cell + 1:N0} · {Fmt.Bytes(len * model.Info.ClusterSize)} · {(files.Count >= 40 ? "40+" : files.Count.ToString())} Dateien",
                         $"Block {cell + 1:N0} · {Fmt.Bytes(len * model.Info.ClusterSize)} · {(files.Count >= 40 ? "40+" : files.Count.ToString())} files"),
            IsEnabled = false,
        });
        if (files.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = L.T("Hier liegen keine Dateien (frei oder Systembereich)", "No files here (free or system area)"), IsEnabled = false });
            menu.IsOpen = true;
            return;
        }
        menu.Items.Add(new Separator());
        bool busy = d.IsWorking || !vm.CanWork;
        foreach (var f in files.OrderByDescending(f => f.Fragments).ThenByDescending(f => f.Clusters).Take(15))
        {
            string path = model.PathOf(f);
            string name = f.IsDirectory ? path.TrimEnd('\\') + "\\" : f.Name;
            var item = new MenuItem
            {
                Header = f.Fragments > 1 ? L.T($"{name}  ·  {f.Fragments} Teile", $"{name}  ·  {f.Fragments} pieces") : name,
                ToolTip = path,
                Icon = new Wpf.Ui.Controls.SymbolIcon
                {
                    Symbol = f.IsDirectory ? Wpf.Ui.Controls.SymbolRegular.Folder24 : f.Fragments > 1 ? Wpf.Ui.Controls.SymbolRegular.PuzzlePiece24 : Wpf.Ui.Controls.SymbolRegular.Document24,
                    FontSize = 16,
                },
            };
            MenuItem Sub(string text, Wpf.Ui.Controls.SymbolRegular icon, Action act, bool enabled = true)
            {
                var mi = new MenuItem { Header = text, Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = icon, FontSize = 16 }, IsEnabled = enabled };
                mi.Click += (_, _) => act();
                return mi;
            }
            item.Items.Add(Sub(L.T("Im Explorer zeigen", "Show in Explorer"), Wpf.Ui.Controls.SymbolRegular.FolderOpen24, () => ShowInExplorer(path)));
            if (!f.IsDirectory)
                item.Items.Add(Sub(L.T("Diese Datei zusammenfügen", "Join this file"), Wpf.Ui.Controls.SymbolRegular.PuzzlePiece24,
                    () => _ = vm.DefragFilesAsync([path]), f.Fragments > 1 && f.Movable && !busy));
            if ((f.Flags & FileFlags.Unmovable) != 0)
                item.Items.Add(new MenuItem { Header = L.T("Systemdatei (Bootlader), wird nicht verschoben", "System file (boot loader), not moved"), IsEnabled = false });
            string? folder = f.IsDirectory ? path : System.IO.Path.GetDirectoryName(path);
            if (d.IsHdd && folder != null && folder.Length > 3)
                item.Items.Add(Sub(L.T($"Ordner nach vorn holen (schnell): {System.IO.Path.GetFileName(folder.TrimEnd('\\'))}", $"Move folder to the front (fast): {System.IO.Path.GetFileName(folder.TrimEnd('\\'))}"),
                    Wpf.Ui.Controls.SymbolRegular.ArrowUp24, () => vm.AddFastFolder(folder), !busy));
            item.Items.Add(Sub(L.T("Nie verschieben (ausschließen)", "Never move (exclude)"), Wpf.Ui.Controls.SymbolRegular.Prohibited24, () => vm.AddExclusion(path), !busy));
            menu.Items.Add(item);
        }
        if (files.Count > 15)
            menu.Items.Add(new MenuItem { Header = L.T($"… und {(files.Count >= 40 ? "viele" : (files.Count - 15).ToString())} weitere", $"… and {(files.Count >= 40 ? "many" : (files.Count - 15).ToString())} more"), IsEnabled = false });
        menu.IsOpen = true;
    }

    private static void ShowInExplorer(string path)
    {
        try
        {
            // explorer.exe gibt den Auftrag an den laufenden Explorer des Nutzers weiter (nicht mit Administratorrechten)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // Explorer nicht erreichbar
        }
    }

    /// <summary>Liegt im Kästchen laut Karte überhaupt etwas außer freiem Platz und MFT-Reserve?</summary>
    private static bool Occupied(ClusterMap map, int cell, long len)
    {
        lock (map.Sync) return len - map.Count(cell, ClusterKind.Free) - map.Count(cell, ClusterKind.MftZone) > 0;
    }

    /// <summary>Inhalt beim Darüberfahren über ein Kästchen: Bereich, Anteile, Dateien darin.</summary>
    private object? DescribeCell(ClusterMap map, int cell)
    {
        var model = _vm?.Selected?.Model;
        if (model == null) return null;
        long start = map.CellStart(cell), len = map.CellLength(cell);
        long cs = model.Info.ClusterSize;
        var panel = new StackPanel { MaxWidth = 440 };
        panel.Children.Add(new TextBlock { Text = L.T($"Kästchen {cell + 1:N0}", $"Block {cell + 1:N0}"), FontWeight = FontWeights.SemiBold, FontSize = 13 });
        panel.Children.Add(new TextBlock
        {
            Text = L.T($"Cluster {start:N0} bis {start + len - 1:N0} · {Fmt.Bytes(len * cs)} · bei {Fmt.Percent((double)start / model.TotalClusters, 0)} der Platte",
                       $"clusters {start:N0} to {start + len - 1:N0} · {Fmt.Bytes(len * cs)} · at {Fmt.Percent((double)start / model.TotalClusters, 0)} of the disk"),
            FontSize = 11.5,
            Opacity = 0.8,
            Margin = new Thickness(0, 0, 0, 6),
        });
        bool occupied;
        lock (map.Sync)
        {
            occupied = Occupied(map, cell, len);
            foreach (var k in Palette.Legend)
            {
                long c = map.Count(cell, k);
                if (c <= 0) continue;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
                row.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = Palette.BrushOf(k), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = $"{ClusterKinds.Name(k)}  {Fmt.Percent((double)c / len, 0)}", FontSize = 12 });
                panel.Children.Add(row);
            }
        }
        // leeres Kästchen (frei, MFT-Reserve): die Suche durch alle Dateien sparen
        var files = occupied ? model.FilesIn(start, len, 7) : [];
        if (files.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = L.T("Dateien darin", "Files in it"), FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 8, 0, 2) });
            foreach (var f in files.Take(6))
            {
                string text = model.PathOf(f);
                if (f.Fragments > 1) text += L.T($"  ({f.Fragments} Teile)", $"  ({f.Fragments} pieces)");
                panel.Children.Add(new TextBlock { Text = text, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
            }
            if (files.Count > 6) panel.Children.Add(new TextBlock { Text = "…", FontSize = 11.5 });
            panel.Children.Add(new TextBlock
            {
                Text = L.T("Klicken: Dateien zeigen, zusammenfügen, nach vorn holen", "Click: show, join or move files to the front"),
                FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 6, 0, 0),
            });
        }
        return panel;
    }
}

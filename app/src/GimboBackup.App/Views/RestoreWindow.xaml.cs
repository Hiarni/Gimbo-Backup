using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.App.ViewModels;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Views;

/// <summary>Ziel fürs Wiederherstellen wählen: eine Partition auf ein Laufwerk, eine ganze Platte auf eine Platte oder als VHDX.</summary>
public partial class RestoreWindow
{
    private readonly RestoreTargetModel _vm;

    public RestoreWindow(RestoreTargetModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
    }

    public RestoreRequest? Result { get; private set; }

    private async void OnBrowseVhdx(object sender, RoutedEventArgs e)
    {
        string dir = Path.GetDirectoryName(_vm.VhdxPath) ?? "";
        bool reachable = await Explorer.ReachableAsync(dir);
        if (!IsVisible) return; // inzwischen geschlossen
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("VHDX speichern unter", "Save VHDX as"),
            Filter = L.T("Virtuelle Festplatte (*.vhdx)|*.vhdx", "Virtual hard disk (*.vhdx)|*.vhdx"),
            FileName = Path.GetFileName(_vm.VhdxPath),
            InitialDirectory = reachable ? dir : "",
        };
        if (dlg.ShowDialog(this) == true) _vm.VhdxPath = dlg.FileName;
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_vm.Build() is not { } r) return;
        Result = r;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed partial class TargetRow : ObservableObject
{
    public required string Target { get; init; }

    public required string Title { get; init; }

    public required string Detail { get; init; }

    public SymbolRegular Symbol { get; init; } = SymbolRegular.Storage24;

    public bool Allowed { get; init; } = true;

    public string Badge { get; init; } = "";

    public UiTone BadgeTone { get; init; } = UiTone.Neutral;

    /// <summary>Merkmale der Platte (bzw. der Platte unter dem Laufwerk), wie sie bei der Auswahl angezeigt wurde.</summary>
    public DiskIdentity? Identity { get; init; }

    [ObservableProperty] private bool _isChecked;
}

public sealed partial class RestoreTargetModel : ObservableObject
{
    private readonly DiskImage _disk;
    private readonly PartitionImage? _part;

    /// <param name="storeTarget">Ziel der Sicherung, schon über die Volume-ID aufgelöst.</param>
    public RestoreTargetModel(JobViewModel job, SnapshotRow snap, SnapshotManifest manifest, PartitionRow? part, IReadOnlyList<DiskChoice> disks, string storeTarget, string vhdxFolder)
    {
        _part = part?.Partition;
        _disk = part?.Disk ?? manifest.Disks.FirstOrDefault(d => d.IsSystem) ?? manifest.Disks.First();
        string? storeRoot = Root(storeTarget);

        WhatSymbol = part?.Symbol ?? SymbolRegular.HardDrive20;
        WhatTitle = part != null
            ? L.T($"Partition {part.Display} zurückschreiben", $"Restore partition {part.Display}")
            : L.T($"Ganze Platte zurückschreiben ({_disk.Model})", $"Restore the whole disk ({_disk.Model})");
        WhatDetail = $"{job.Name} · {snap.DateText} · " + (part != null ? part.Detail : $"{Fmt.Bytes(_disk.Size)} · {_disk.Style} · " + L.T($"{_disk.Partitions.Count} Partitionen", $"{_disk.Partitions.Count} partitions"));

        // Dieselben Regeln wie die Sicherheitsprüfung vor dem Schreiben (RestoreSafety): was dort abgelehnt würde, ist hier nicht wählbar
        if (_part is { } p)
        {
            foreach (var v in disks.SelectMany(d => d.Volumes).OrderBy(v => v.Letter))
            {
                bool original = p.Letter is { Length: > 0 } l && v.Letter.TrimEnd('\\').Equals(l.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                bool holdsStore = storeRoot != null && v.Root.Equals(storeRoot, StringComparison.OrdinalIgnoreCase);
                // die Zielpartition wird ganz geschrieben, nicht verkleinert; Partitionslänge unbekannt: grob über das Dateisystem, genau prüft es das Schreiben
                bool tooSmall = v.PartitionLength > 0 ? v.PartitionLength < p.Length : v.Size < Math.Max(p.UsedBytes, 1);
                var (allowed, badge, tone) = v.IsSystem ? (false, L.T("Windows läuft darauf", "Windows is running on it"), UiTone.Neutral)
                    : v.HasPageFile ? (false, L.T("Auslagerungsdatei liegt darauf", "holds the page file"), UiTone.Neutral)
                    : holdsStore ? (false, L.T("hier liegt die Sicherung", "holds the backup"), UiTone.Neutral)
                    : v.HoldsProgram ? (false, L.T("Gimbo Backup liegt darauf", "holds Gimbo Backup"), UiTone.Neutral)
                    : tooSmall ? (false, L.T("zu klein", "too small"), UiTone.Neutral)
                    : original ? (true, L.T("ursprünglicher Ort", "original location"), UiTone.Ok)
                    : (true, "", UiTone.Neutral);
                VolumeTargets.Add(new TargetRow
                {
                    Target = v.Id, Title = v.Display, Detail = v.Detail, Allowed = allowed, Badge = badge, BadgeTone = tone,
                    IsChecked = allowed && original,
                    Identity = disks.FirstOrDefault(d => d.Number == v.Disk && v.Disk >= 0)?.Identity,
                });
            }
        }
        else
        {
            // Partitionen werden an ihren ursprünglichen Stellen angelegt (nicht verkleinert): die Platte muss bis zum Ende der letzten reichen
            long need = RestoreLayout.RequiredSize(_disk);
            foreach (var d in disks.OrderBy(d => d.Number))
            {
                bool holdsStore = storeRoot != null && d.Volumes.Any(v => v.Root.Equals(storeRoot, StringComparison.OrdinalIgnoreCase));
                var (allowed, badge, tone) = d.IsSystem ? (false, L.T("Windows läuft darauf", "Windows is running on it"), UiTone.Neutral)
                    : d.HoldsBoot ? (false, L.T("Windows startet von hier", "Windows boots from it"), UiTone.Neutral)
                    : d.HasPageFile ? (false, L.T("Auslagerungsdatei liegt darauf", "holds the page file"), UiTone.Neutral)
                    : holdsStore ? (false, L.T("hier liegt die Sicherung", "holds the backup"), UiTone.Neutral)
                    : d.HoldsProgram ? (false, L.T("Gimbo Backup liegt darauf", "holds Gimbo Backup"), UiTone.Neutral)
                    : d.Unsupported is { Length: > 0 } why ? (false, why, UiTone.Neutral)
                    : d.Size < need ? (false, L.T("zu klein", "too small"), UiTone.Neutral)
                    : (true, "", UiTone.Neutral);
                DiskTargets.Add(new TargetRow
                {
                    Target = @"\\.\PhysicalDrive" + d.Number, Title = d.Display, Detail = d.Detail, Allowed = allowed, Badge = badge, BadgeTone = tone,
                    Symbol = d.IsRemovable ? SymbolRegular.UsbStick24 : SymbolRegular.HardDrive20,
                    Identity = d.Identity,
                });
            }
            _vhdxPath = Path.Combine(vhdxFolder, $"{Safe(job.Name)} {snap.Info.Created:yyyy-MM-dd HH-mm}.vhdx");
        }

        if (manifest.Disks.Any(d => d.IsSystem) && (part == null || part.Partition.IsWindows))
            SystemHint = L.T("Windows selbst lässt sich nicht im laufenden Betrieb zurückschreiben. Dafür vom Rettungsstick oder über den Starteintrag „Gimbo Backup Rettung“ starten (Seite Rettung).",
                "Windows itself cannot be restored while it is running. For that, boot from the rescue stick or via the boot entry “Gimbo Backup Rescue” (Rescue page).");

        foreach (var r in VolumeTargets.Concat(DiskTargets))
            r.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TargetRow.IsChecked)) Confirmed = false; // bestätigt wurde ein anderes Ziel
                Changed();
            };
    }

    public SymbolRegular WhatSymbol { get; }

    public string WhatTitle { get; }

    public string WhatDetail { get; }

    public string SystemHint { get; } = "";

    public bool IsPartition => _part != null;

    public ObservableCollection<TargetRow> VolumeTargets { get; } = new();

    public ObservableCollection<TargetRow> DiskTargets { get; } = new();

    [ObservableProperty] private bool _asVhdx;
    [ObservableProperty] private string _vhdxPath = "";
    [ObservableProperty] private bool _confirmed;

    partial void OnAsVhdxChanged(bool value) => Changed();
    partial void OnVhdxPathChanged(string value) => Changed();
    partial void OnConfirmedChanged(bool value) => Changed();

    private TargetRow? Chosen => VolumeTargets.Concat(DiskTargets).FirstOrDefault(r => r.IsChecked && r.Allowed);

    public bool Overwrites => !AsVhdx && Chosen != null;

    public string OverwriteText => Chosen is { } c
        ? L.T($"Alles auf „{c.Title}“ wird durch den gesicherten Stand ersetzt. Das lässt sich nicht rückgängig machen.",
              $"Everything on “{c.Title}” will be replaced by the backed-up state. This cannot be undone.")
        : "";

    public string GoText => AsVhdx ? L.T("VHDX erstellen", "Create VHDX") : L.T("Wiederherstellen", "Restore");

    public bool CanGo => AsVhdx ? IsValidFile(VhdxPath) : Chosen != null && Confirmed;

    private void Changed()
    {
        OnPropertyChanged(nameof(Overwrites));
        OnPropertyChanged(nameof(OverwriteText));
        OnPropertyChanged(nameof(GoText));
        OnPropertyChanged(nameof(CanGo));
    }

    public RestoreRequest? Build()
    {
        if (!CanGo) return null;
        int part = _part?.Number ?? 0;
        if (AsVhdx)
        {
            string path = Path.GetFullPath(VhdxPath.Trim());
            if (!path.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase)) path += ".vhdx";
            return new RestoreRequest(RestoreKind.Vhdx, _disk.Number, 0, path);
        }
        // Die bestätigte Platte samt Merkmalen mitgeben: geschrieben wird nur, wenn beim Schreiben genau sie wieder gefunden wird
        return Chosen is { } c ? new RestoreRequest(_part != null ? RestoreKind.Volume : RestoreKind.Disk, _disk.Number, part, c.Target, c.Identity) : null;
    }

    private static bool IsValidFile(string p)
    {
        // Netzwerkordner nicht bei jeder Eingabe abfragen (schlafendes NAS hielte das Fenster an); fehlt er, scheitert das Anlegen mit Meldung
        try { return Path.IsPathFullyQualified(p.Trim()) && Path.GetFileName(p.Trim()).Length > 0 && (p.Trim().StartsWith(@"\\", StringComparison.Ordinal) || Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(p.Trim())))); }
        catch { return false; }
    }

    /// <summary>Vorschlag für die VHDX: Wurzel des Speichers, sonst Dokumente. Fragt das Laufwerk ab, also nicht im UI-Thread.</summary>
    public static string VhdxFolder(string storeTarget) =>
        Root(storeTarget) is { } r && Directory.Exists(r) ? r : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    private static string? Root(string p)
    {
        try { return p.Length == 0 ? null : Path.GetPathRoot(Path.GetFullPath(p)); }
        catch { return null; }
    }

    private static string Safe(string name) => string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
}

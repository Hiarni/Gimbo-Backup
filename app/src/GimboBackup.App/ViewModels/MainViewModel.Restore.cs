using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.ViewModels;

// Der Starteintrag wird nach dem Abfragen still gesetzt (ohne erneut anzulegen oder zu entfernen).
#pragma warning disable MVVMTK0034

public sealed class SnapshotRow(SnapshotInfo info, bool newest)
{
    public SnapshotInfo Info { get; } = info;

    public string Id => Info.Id;

    public bool IsNewest { get; } = newest;

    public string DateText => Info.Created.ToString(L.German ? "ddd, d. MMM yyyy · HH:mm" : "ddd, MMM d, yyyy · HH:mm", L.Culture);

    public string AgeText => JobViewModel.Relative(Info.Created);

    public string SizeText => L.T($"{Fmt.Bytes(Info.TotalBytes)} gesichert · {Fmt.Bytes(Info.StoredBytes)} neu gespeichert", $"{Fmt.Bytes(Info.TotalBytes)} backed up · {Fmt.Bytes(Info.StoredBytes)} newly stored");

    public bool Pinned => Info.Pinned;

    public string Note => Info.Note ?? "";

    public UiTone DotTone => Note.Length > 0 ? UiTone.Warn : IsNewest ? UiTone.Ok : UiTone.Neutral;
}

public sealed class PartitionRow(DiskImage disk, PartitionImage p)
{
    public DiskImage Disk { get; } = disk;

    public PartitionImage Partition { get; } = p;

    public string Display => (Partition.Letter is { Length: > 0 } l ? l + " " : "") + (Partition.Label is { Length: > 0 } n ? n : Partition.Role switch
    {
        "Efi" => L.T("EFI-Systempartition", "EFI system partition"),
        "Msr" => L.T("Reserviert (MSR)", "Reserved (MSR)"),
        "Recovery" => L.T("Wiederherstellung", "Recovery"),
        _ => L.T($"Partition {Partition.Number}", $"Partition {Partition.Number}"),
    });

    public string Detail => $"{Partition.FileSystem ?? L.T("roh", "raw")} · {Fmt.Bytes(Partition.Length)} · " + L.T($"{Fmt.Bytes(Partition.UsedBytes)} belegt", $"{Fmt.Bytes(Partition.UsedBytes)} used");

    /// <summary>Ausgelassene Ordner, leer ohne: beim Durchsuchen und Zurückschreiben fehlen sie.</summary>
    public string SkippedText => Partition.SkippedFolders is { Count: > 0 } f
        ? f.Count == 1
            ? L.T($"1 Ordner ausgelassen ({Fmt.Bytes(f[0].Bytes)})", $"1 folder skipped ({Fmt.Bytes(f[0].Bytes)})")
            : L.T($"{f.Count} Ordner ausgelassen ({Fmt.Bytes(f.Sum(x => x.Bytes))})", $"{f.Count} folders skipped ({Fmt.Bytes(f.Sum(x => x.Bytes))})")
        : "";

    public string SkippedList => string.Join(Environment.NewLine, Core.Imaging.ImageFolders.Names([Partition]));

    public double UsedFraction => Partition.Length <= 0 ? 0 : Math.Clamp(Partition.UsedBytes / (double)Partition.Length, 0, 1);

    public SymbolRegular Symbol => Partition.IsWindows ? SymbolRegular.Desktop24 : Partition.Role switch
    {
        "Efi" or "Msr" => SymbolRegular.Key24,
        "Recovery" => SymbolRegular.ArrowCounterclockwise24,
        _ => SymbolRegular.Storage24,
    };


    public bool CanBrowse => Partition.FileSystem is "NTFS" or "FAT32" or "exFAT" or "ReFS";
}

/// <summary>Eine gesicherte Platte eines Stands (Auswahl, wenn der Stand mehrere enthält).</summary>
public sealed class SourceDiskRow(DiskImage disk)
{
    public DiskImage Disk { get; } = disk;

    public string Display => $"{L.T("Platte", "Disk")} {Disk.Number} · {(Disk.Model.Length > 0 ? Disk.Model : L.T("unbekannt", "unknown"))} · {Fmt.Bytes(Disk.Size)}"
                             + (Disk.IsSystem ? " · Windows" : "");
}

/// <summary>Wiederherstellen: Stände der Abbild-Aufgaben, Dateien durchsuchen, Laufwerke zurückschreiben, Versionen der Ordner.</summary>
public sealed partial class MainViewModel
{
    public IEnumerable<JobViewModel> ImageJobs => Jobs.Where(j => j.IsImage);

    // „In den Papierkorb“ weicht auf Netz- und Wechsellaufwerken in den Versionsordner aus, bei zwei Wegen auf beiden Seiten; dort kommt auch die ältere Fassung eines Konflikts immer in die Versionen
    public IEnumerable<JobViewModel> VersionJobs => Jobs.Where(j => j.IsSync && (j.Job.Sync.Deletion == DeletionHandling.Versioning
        || (j.Job.Sync.Mode == SyncMode.TwoWay && j.Job.Sync.Conflicts != ConflictPolicy.KeepBoth)
        || (j.Job.Sync.Deletion == DeletionHandling.RecycleBin && j.Job.Sync.Pairs.Any(p => !GimboBackup.Core.Sync.SyncPaths.OnFixedDrive(p.Target)
            || (j.Job.Sync.Mode == SyncMode.TwoWay && !GimboBackup.Core.Sync.SyncPaths.OnFixedDrive(p.Source))))));

    public ObservableCollection<SnapshotRow> Snapshots { get; } = new();

    public ObservableCollection<PartitionRow> Partitions { get; } = new();

    /// <summary>Gesicherte Platten des gewählten Stands; die Seite zeigt immer genau eine davon (<see cref="SourceDisk"/>).</summary>
    public ObservableCollection<SourceDiskRow> SourceDisks { get; } = new();

    /// <summary>0: Sicherungsstände, 1: ältere Fassungen von Ordnern.</summary>
    [ObservableProperty] private int _restoreTab;

    [ObservableProperty] private SourceDiskRow? _sourceDisk;

    public bool HasManySourceDisks => SourceDisks.Count > 1;

    [ObservableProperty] private JobViewModel? _restoreJob;
    [ObservableProperty] private SnapshotRow? _selectedSnapshot;
    [ObservableProperty] private SnapshotManifest? _manifest;
    [ObservableProperty] private string _restoreStatus = "";
    [ObservableProperty] private bool _snapshotsLoading;

    // laufende Aktion auf der Seite (Prüfen, Einbinden, Wiederherstellen)
    [ObservableProperty] private bool _restoreBusy;
    [ObservableProperty] private string _restoreBusyText = "";
    [ObservableProperty] private double _restoreProgress;
    [ObservableProperty] private string _restoreProgressText = "";
    private CancellationTokenSource? _restoreCts;
    private readonly PauseGate _restorePause = new();

    /// <summary>Öffnet den Dialog zum Wiederherstellen. Rückgabe: Auftrag oder null (abgebrochen).</summary>
    public Func<JobViewModel, SnapshotRow, SnapshotManifest, PartitionRow?, Task<RestoreRequest?>>? RestoreDialog { get; set; }

    public string ManifestText => Manifest == null ? "" : L.T(
        $"{Manifest.Machine} · {Manifest.OsVersion} · gesichert in {Fmt.Duration(TimeSpan.FromSeconds(Manifest.Seconds))}",
        $"{Manifest.Machine} · {Manifest.OsVersion} · backed up in {Fmt.Duration(TimeSpan.FromSeconds(Manifest.Seconds))}");

    public string DiskText => SourceDisk?.Disk is { } d
        ? $"{L.T("Platte", "Disk")} {d.Number} · {d.Model} · {Fmt.Bytes(d.Size)} · {d.Style}" + (d.Partial ? L.T(" · nur ausgewählte Partitionen", " · selected partitions only") : "")
        : "";

    public bool HasSnapshot => SelectedSnapshot != null;

    public bool IsSystemSnapshot => Manifest?.Disks.Any(d => d.IsSystem) == true;

    partial void OnRestoreJobChanged(JobViewModel? value) => _ = LoadSnapshotsAsync();

    partial void OnSelectedSnapshotChanged(SnapshotRow? value)
    {
        OnPropertyChanged(nameof(HasSnapshot));
        _ = LoadManifestAsync(value);
    }

    partial void OnManifestChanged(SnapshotManifest? value)
    {
        SourceDisks.Clear();
        if (value != null)
            foreach (var d in value.Disks)
                SourceDisks.Add(new SourceDiskRow(d));
        // Vorgabe: die Windows-Platte, sonst die erste
        SourceDisk = SourceDisks.FirstOrDefault(r => r.Disk.IsSystem) ?? SourceDisks.FirstOrDefault();
        OnPropertyChanged(nameof(HasManySourceDisks));
        OnPropertyChanged(nameof(ManifestText));
        OnPropertyChanged(nameof(DiskText));
        OnPropertyChanged(nameof(IsSystemSnapshot));
    }

    /// <summary>Andere Quellplatte gewählt: ihre Partitionen zeigen; Durchsuchen und „Ganze Platte“ beziehen sich auf sie.</summary>
    partial void OnSourceDiskChanged(SourceDiskRow? value)
    {
        Partitions.Clear();
        if (value != null)
            foreach (var p in value.Disk.Partitions)
                Partitions.Add(new PartitionRow(value.Disk, p));
        OnPropertyChanged(nameof(DiskText));
    }

    /// <summary>Stand nur mit der betroffenen Platte für den Zieldialog: so stellt er genau sie wieder her und nennt das laufende Windows nur, wenn es darauf liegt.</summary>
    private static SnapshotManifest ForDisk(SnapshotManifest m, DiskImage disk) => new()
    {
        Format = m.Format, Id = m.Id, Created = m.Created, Seconds = m.Seconds, JobId = m.JobId, JobName = m.JobName, Machine = m.Machine,
        OsVersion = m.OsVersion, Note = m.Note, Pinned = m.Pinned, Disks = [disk], TotalBytes = m.TotalBytes, NewBytes = m.NewBytes,
        StoredBytes = m.StoredBytes, Meta = m.Meta,
    };

    /// <summary>Seite geöffnet: Liste der Aufgaben auffrischen, erste Abbild-Aufgabe wählen.</summary>
    public void OpenRestorePage()
    {
        OnPropertyChanged(nameof(ImageJobs));
        OnPropertyChanged(nameof(VersionJobs));
        if (RestoreJob == null || !Jobs.Contains(RestoreJob)) RestoreJob = ImageJobs.FirstOrDefault();
        else _ = LoadSnapshotsAsync();
    }

    /// <summary>Zählt die Ladevorgänge: nur der jüngste füllt die Liste (sonst stünde jeder Stand doppelt darin).</summary>
    private int _snapLoads;

    /// <summary>Laufendes Laden der Stände und für welche Aufgabe.</summary>
    private (JobViewModel Job, Task<IReadOnlyList<SnapshotInfo>> List)? _snapPending;

    /// <param name="fresh">Nach Ändern (Anheften, Löschen): neu lesen statt ein noch laufendes Laden abzuwarten.</param>
    private async Task LoadSnapshotsAsync(bool fresh = false)
    {
        int n = ++_snapLoads;
        var job = RestoreJob;
        Snapshots.Clear();
        Partitions.Clear();
        Manifest = null;
        SelectedSnapshot = null;
        RestoreStatus = "";
        if (job == null)
        {
            SnapshotsLoading = false;
            return;
        }
        SnapshotsLoading = true;
        try
        {
            // zuerst das Ziel: weckt ein schlafendes NAS, und ein ausgeschaltetes heißt nicht „noch keine Sicherung“
            var img = job.Job.Image;
            bool present = Demo || await Task.Run(() => ScheduleMath.PathReady(img.Target, img.TargetVolumeId, Directory.Exists));
            if (n != _snapLoads || job != RestoreJob) return;
            // auch dann suchen: nach einer Neuinstallation kann dieselbe Platte eine andere Volume-Kennung haben
            // Seite gleich wieder geöffnet: das laufende Laden derselben Aufgabe abwarten, ein zweites fragte erneut nach dem Kennwort
            var pending = !fresh && _snapPending is { } p && p.Job == job && !p.List.IsCompleted ? p.List : null;
            if (pending == null)
            {
                pending = Catalog.ListAsync(job.Job);
                _snapPending = (job, pending);
            }
            var list = await pending;
            if (n != _snapLoads || job != RestoreJob) return;
            bool first = true;
            foreach (var s in list)
            {
                Snapshots.Add(new SnapshotRow(s, first));
                first = false;
            }
            SelectedSnapshot = Snapshots.FirstOrDefault();
            // jetzt lesbar (Platte da, Kennwort eingegeben): auch die Zahlen der Aufgabe nachholen
            if (job.StatsProblem != null) _ = LoadStatsAsync(job);
            if (Snapshots.Count == 0)
                RestoreStatus = present
                    ? L.T("Für diese Aufgabe gibt es noch keinen Sicherungsstand.", "There is no backup for this task yet.")
                    : L.T($"Das Ziel {img.Target} ist nicht erreichbar. Schließe die Platte an oder schalte das NAS ein.", $"The target {img.Target} is not reachable. Connect the drive or turn on the NAS.");
        }
        catch (Exception ex)
        {
            if (n != _snapLoads) return;
            RestoreStatus = ex is WrongPasswordException
                ? L.T("Das Passwort passt nicht zu diesem Sicherungsspeicher.", "The password does not match this backup store.")
                : ex.Message;
        }
        finally
        {
            if (n == _snapLoads) SnapshotsLoading = false;
        }
    }

    private async Task LoadManifestAsync(SnapshotRow? row)
    {
        Partitions.Clear();
        Manifest = null;
        if (row == null || RestoreJob == null) return;
        try
        {
            var m = await Catalog.ManifestAsync(RestoreJob.Job, row.Id);
            if (row != SelectedSnapshot) return;
            Manifest = m; // füllt Plattenauswahl und Partitionen der gewählten Platte
        }
        catch (Exception ex)
        {
            RestoreStatus = ex.Message;
        }
    }

    /// <summary>Gerade wird eine Platte oder Partition beschrieben: nur das sperrt Beenden, Abmelden, Updates und automatische Läufe (halb beschrieben wäre sie unbrauchbar).</summary>
    public bool RestoreWriting { get; private set; }

    /// <summary>Lässt eine Aktion mit Fortschritt auf der Seite laufen (eine zur Zeit). writesDisk: siehe <see cref="RestoreWriting"/>.</summary>
    private async Task<RunResult?> RestoreActionAsync(string text, Func<IProgress<RunProgress>, CancellationToken, Task<RunResult>> action, bool writesDisk = false)
    {
        // Beenden oder Neustart läuft schon: eine jetzt noch bestätigte Wiederherstellung bräche mittendrin ab
        if (ShuttingDown || RefuseWhileRestoreBusy()) return null;
        RestoreBusy = true;
        RestoreWriting = writesDisk;
        RestoreBusyText = text;
        RestoreProgress = 0;
        RestoreProgressText = "";
        _restoreCts = new CancellationTokenSource();
        _restorePause.Resume();
        var progress = new Progress<RunProgress>(p =>
        {
            RestoreProgress = p.Fraction;
            RestoreProgressText = $"{PhaseName(p.Phase)}" + (p.Total > 0 ? $" · {Fmt.Percent(p.Fraction, 0)}" : "") + (p.Speed > 0 ? $" · {Fmt.Speed(p.Speed)}" : "");
        });
        try
        {
            var r = await action(progress, _restoreCts.Token);
            RestoreStatus = r.Summary;
            return r;
        }
        catch (GimboBackup.Core.Imaging.RestoreUntouchedException ex)
        {
            RestoreStatus = ex.Message;
            return null;
        }
        catch (OperationCanceledException)
        {
            RestoreStatus = RestoreWriting
                ? L.T("Abgebrochen. Das Ziel ist nur teilweise beschrieben und so unbrauchbar: bitte noch einmal wiederherstellen.", "Cancelled. The target is only partly written and unusable like this: please restore it again.")
                : L.T("Abgebrochen", "Cancelled");
            return null;
        }
        catch (Exception ex)
        {
            RestoreStatus = ex.Message;
            Dialog.Info(ex.Message, DialogKind.Warning);
            return null;
        }
        finally
        {
            RestoreBusy = false;
            RestoreWriting = false;
            _restoreCts.Dispose();
            _restoreCts = null;
        }
    }

    /// <summary>Läuft schon eine Aktion, das sagen und true; fängt ab, was trotz gesperrter Knöpfe in der Zwischenzeit (Zieldialog, Rückfrage) gestartet wurde.</summary>
    private bool RefuseWhileRestoreBusy()
    {
        if (!RestoreBusy) return false;
        Dialog.Info(L.T("Auf dieser Seite läuft schon eine Aktion. Bitte warten, bis sie fertig ist, oder sie abbrechen.",
                        "An action is already running on this page. Please wait until it has finished, or cancel it."));
        return true;
    }

    [RelayCommand]
    private void CancelRestoreAction()
    {
        if (RestoreWriting && !Dialog.Ask(L.T("Die Wiederherstellung schreibt gerade auf das Ziel. Abbrechen macht die Platte bzw. Partition unbrauchbar, bis sie noch einmal vollständig wiederhergestellt wird.\n\nTrotzdem abbrechen?",
                                              "The restore is writing to the target right now. Cancelling leaves the disk or partition unusable until it is fully restored again.\n\nCancel anyway?"),
                                          DialogKind.Warning, defaultNo: true)) return;
        _restoreCts?.Cancel();
    }

    /// <summary>Beim Beenden: eine Aktion, die keine Platte beschreibt (VHDX-Ausgabe, Prüfen, Einbinden), abbrechen; ihr Aufräumen läuft danach selbst.</summary>
    public void StopRestoreAction()
    {
        if (!RestoreWriting) _restoreCts?.Cancel();
    }

    /// <summary>Rückfrage vor dem Abbrechen laufender Sicherungen oder einer Aktion auf der Seite „Zurückholen“; what: „beenden“, „neu starten“ …</summary>
    public string StopQuestion(string what, string whatEn) => AnyRunning
        ? L.T($"Es laufen noch Sicherungen. Abbrechen und {what}?", $"Backups are still running. Cancel and {whatEn}?")
        : L.T($"Auf der Seite „Zurückholen“ läuft noch eine Aktion (etwa eine VHDX-Ausgabe). Abbrechen und {what}?",
              $"An action is still running on the “Restore” page (such as a VHDX export). Cancel it and {whatEn}?");

    partial void OnRestoreBusyChanged(bool value) => RunsChanged();

    partial void OnRescueBusyChanged(bool value) => RunsChanged();

    [RelayCommand]
    private async Task BrowseSnapshotAsync(PartitionRow? part)
    {
        if (RestoreJob is not { } job || SelectedSnapshot is not { } snap) return;
        int disk = part?.Disk.Number ?? SourceDisk?.Disk.Number ?? 0;
        IReadOnlyList<string> paths = [];
        await RestoreActionAsync(L.T("Sicherungsstand wird eingebunden …", "Mounting backup …"), async (p, ct) =>
        {
            // Das Laufwerk der gewählten Partition kommt zuerst zurück: der Explorer öffnet genau sie
            paths = await Catalog.MountAsync(job.Job, snap.Id, disk, part?.Partition.Offset, p, ct);
            return new RunResult(RunOutcome.Success, paths.Count == 0
                ? L.T("Keine lesbare Partition gefunden.", "No readable partition found.")
                : L.T($"Eingebunden als {string.Join(", ", paths)} (nur lesen). Dateien einfach herauskopieren.", $"Mounted as {string.Join(", ", paths)} (read-only). Simply copy files out."));
        });
        string? open = paths.FirstOrDefault();
        if (open != null && !Demo)
        {
            try { Services.Explorer.Open(open); } catch { }
        }
    }

    [RelayCommand]
    private async Task UnmountAllAsync()
    {
        await Catalog.UnmountAllAsync();
        RestoreStatus = L.T("Alle eingebundenen Sicherungen wurden getrennt.", "All mounted backups were detached.");
    }

    [RelayCommand]
    private async Task RestorePartitionAsync(PartitionRow? part)
    {
        if (RestoreJob is not { } job || SelectedSnapshot is not { } snap || Manifest is not { } m) return;
        if (RefuseWhileRestoreBusy()) return;
        // Ganze Platte: die oben gewählte Quellplatte (bei mehreren gesicherten Platten), sonst die Platte der Partition
        if ((part?.Disk ?? SourceDisk?.Disk) is not { } disk) return;
        if (RestoreDialog == null || await RestoreDialog(job, snap, ForDisk(m, disk), part) is not { } request) return;
        var notes = await Catalog.CheckRestoreAsync(job.Job, snap.Id, request);
        var stop = notes.FirstOrDefault(n => n.StartsWith('!'));
        if (stop != null)
        {
            Dialog.Info(stop[1..], DialogKind.Warning);
            return;
        }
        // Letzte Bestätigung mit allem, was die Prüfung festgestellt hat (welche Partitionen und Daten überschrieben werden …)
        if (request.Kind == RestoreKind.Vhdx)
        {
            if (notes.Count > 0 && !Dialog.Ask(string.Join("\n\n", notes) + "\n\n" + L.T("Trotzdem ausgeben?", "Export anyway?"), DialogKind.Question)) return;
        }
        else if (notes.Count > 0
            && !Dialog.Ask(string.Join("\n\n", notes) + "\n\n" + L.T("Jetzt wiederherstellen? Das lässt sich nicht rückgängig machen.", "Restore now? This cannot be undone."),
                           DialogKind.Warning, defaultNo: true))
            return;
        // ein laufender Lauf kann die Zielplatte lesen oder beschreiben (erst nach allen Rückfragen geprüft, so kommt keiner dazwischen)
        if (request.Kind != RestoreKind.Vhdx && AnyRunning)
        {
            Dialog.Info(L.T("Es laufen noch Sicherungen. Bitte warten, bis sie fertig sind, oder sie abbrechen, und dann wiederherstellen.",
                            "Backups are still running. Please wait until they have finished, or cancel them, and then restore."), DialogKind.Warning);
            return;
        }
        var r = await RestoreActionAsync(request.Kind == RestoreKind.Vhdx ? L.T("Wird als VHDX ausgegeben …", "Exporting as VHDX …") : L.T("Wird wiederhergestellt …", "Restoring …"),
            (p, ct) => Catalog.RestoreAsync(job.Job, snap.Id, request, p, _restorePause, ct), writesDisk: request.Kind != RestoreKind.Vhdx);
        if (r != null) Raise(new Notice(r.Outcome switch { RunOutcome.Success => NoticeKind.Done, RunOutcome.Failed => NoticeKind.Error, _ => NoticeKind.Warning }, L.T("Wiederherstellen", "Restore"), r.Summary));
    }

    [RelayCommand]
    private async Task VerifySnapshotAsync()
    {
        if (RestoreJob is not { } job || SelectedSnapshot is not { } snap) return;
        var r = await RestoreActionAsync(L.T("Sicherungsstand wird geprüft …", "Verifying backup …"), (p, ct) => Catalog.VerifyAsync(job.Job, snap.Id, true, p, ct));
        if (r != null) Raise(new Notice(r.Outcome == RunOutcome.Success ? NoticeKind.Done : NoticeKind.Error, L.T("Prüfung", "Verification"), r.Summary));
    }

    [RelayCommand]
    private async Task TogglePinAsync()
    {
        if (RestoreJob is not { } job || SelectedSnapshot is not { } snap) return;
        try
        {
            await Catalog.PinAsync(job.Job, snap.Id, !snap.Pinned);
        }
        catch (Exception ex)
        {
            RestoreStatus = ex.Message;
            return;
        }
        string id = snap.Id;
        await LoadSnapshotsAsync(fresh: true);
        SelectedSnapshot = Snapshots.FirstOrDefault(s => s.Id == id) ?? Snapshots.FirstOrDefault();
    }

    /// <summary>Aufgaben, deren Stand gerade gelöscht wird (samt Aufräumen); nur im UI-Thread.</summary>
    private readonly HashSet<JobViewModel> _snapshotDeletes = new();

    public bool IsDeletingSnapshot(JobViewModel j) => _snapshotDeletes.Contains(j);

    [RelayCommand]
    private async Task DeleteSnapshotAsync()
    {
        if (RestoreJob is not { } job || SelectedSnapshot is not { } snap) return;
        if (!Dialog.Ask(L.T($"Sicherungsstand vom {snap.DateText} endgültig löschen?\n\nDaten, die nur in diesem Stand stecken, sind danach weg. Andere Stände bleiben vollständig.",
                            $"Permanently delete the backup from {snap.DateText}?\n\nData that only exists in this backup will be gone. Other backups stay complete."), DialogKind.Warning, defaultNo: true)) return;
        // eine laufende Sicherung derselben Aufgabe hält den Speicher: das Aufräumen danach scheiterte an der Sperre
        if (job.IsBusy)
        {
            Dialog.Info(L.T("Die Aufgabe läuft gerade. Bitte warten, bis sie fertig ist.", "The task is running. Please wait until it has finished."));
            return;
        }
        string? error = null;
        _snapshotDeletes.Add(job);
        try
        {
            error = await Catalog.DeleteAsync(job.Job, snap.Id);
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            _snapshotDeletes.Remove(job);
        }
        // auch nach einem Fehler: der Stand kann schon gelöscht sein, nur das Aufräumen danach scheiterte
        await LoadSnapshotsAsync(fresh: true);
        if (error != null) RestoreStatus = error;
        _ = LoadStatsAsync(job);
    }

    [RelayCommand]
    private async Task OpenVersionsAsync(JobViewModel? job)
    {
        if (job == null) return;
        var s = job.Job.Sync;
        if (s.Pairs.Count == 0) return;
        // wie der Abgleich: Laufwerk über die Volume-ID, relative Ordner je Seite; ein absoluter Ordner wird als Ganzes geöffnet (darin „1“, „2“ bzw. „left“/„right“)
        bool twoWay = s.Mode == GimboBackup.Core.Jobs.SyncMode.TwoWay;
        // nicht im UI-Thread: ein ausgeschaltetes NAS hielte das Fenster an
        var (folder, first, missing) = await Task.Run(() => FindVersions(s, twoWay));
        if (folder == null)
        {
            if (missing != null)
                Dialog.Info(L.T($"{missing} ist nicht erreichbar. Schließe die Platte an oder schalte das NAS ein.", $"{missing} is not reachable. Connect the drive or turn on the NAS."));
            else if (first != null)
                Dialog.Info(L.T($"Es gibt noch keine älteren Fassungen.\n\n{first}", $"There are no older versions yet.\n\n{first}"));
            return;
        }
        try { Services.Explorer.Open(folder); } catch { }
    }

    /// <summary>Erster vorhandener Versionsordner, sonst wo er läge (First) und welches Laufwerk oder welche Freigabe fehlt (Missing).</summary>
    private static (string? Folder, string? First, string? Missing) FindVersions(GimboBackup.Core.Jobs.SyncSettings s, bool twoWay)
    {
        var candidates = new List<string>();
        string? missing = null;
        bool Ready(string path, string? volumeId)
        {
            if (ScheduleMath.PathReady(path, volumeId, Directory.Exists)) return true;
            missing ??= path;
            return false;
        }
        try
        {
            if (s.VersionFolder.Length > 0 && Path.IsPathFullyQualified(s.VersionFolder) && Ready(s.VersionFolder, null))
                candidates.Add(GimboBackup.Core.Sync.SyncPaths.NormalizeRoot(s.VersionFolder));
            for (int i = 0; i < s.Pairs.Count; i++)
            {
                var p = s.Pairs[i];
                if (Ready(p.Target, p.TargetVolumeId))
                    candidates.Add(GimboBackup.Core.Sync.SyncVersions.RootFor(GimboBackup.Core.Sync.SyncPaths.NormalizeRoot(JobPaths.Resolve(p.Target, p.TargetVolumeId)),
                    s.VersionFolder, i, s.Pairs.Count, twoWay, leftSide: false));
                if (twoWay && Ready(p.Source, p.SourceVolumeId))
                    candidates.Add(GimboBackup.Core.Sync.SyncVersions.RootFor(GimboBackup.Core.Sync.SyncPaths.NormalizeRoot(JobPaths.Resolve(p.Source, p.SourceVolumeId)),
                        s.VersionFolder, i, s.Pairs.Count, true, leftSide: true));
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            // ungültiger Pfad in der Aufgabe: unten mit dem, was sich bestimmen ließ
        }
        return (candidates.FirstOrDefault(Directory.Exists), candidates.FirstOrDefault(), missing);
    }

    public IRescueBuilder RescueBuilder { get; init; } = new DemoRescue();

    [ObservableProperty] private bool _rescueBootEntry;
    [ObservableProperty] private string _rescueNote = "";
    [ObservableProperty] private bool _winReAvailable = true;
    [ObservableProperty] private RescueStickChoice? _rescueStick;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RescueCanAct), nameof(RescueBootCanAct))]
    private bool _rescueBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RescueCanAct), nameof(RescueBootCanAct))]
    private string _rescueUnsupported = "";
    /// <summary>USB-Platten, die wegen Sicherungen darauf nicht angeboten werden, mit Grund (leer = keine).</summary>
    [ObservableProperty] private string _rescueStickRefused = "";
    [ObservableProperty] private string _rescueBusyText = "";
    [ObservableProperty] private double _rescueProgress;
    [ObservableProperty] private string _rescueStatus = "";

    /// <summary>Farbe des Hinweisbands: Fehler rot, Erfolg grün, alles andere (Bitte wählen …) blau.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RescueStatusSymbol))] private UiTone _rescueStatusTone = UiTone.Info;

    public SymbolRegular RescueStatusSymbol => RescueStatusTone switch
    {
        UiTone.Error => SymbolRegular.ErrorCircle24,
        UiTone.Ok => SymbolRegular.CheckmarkCircle24,
        UiTone.Warn => SymbolRegular.Warning24,
        _ => SymbolRegular.Info24,
    };

    partial void OnRescueStatusChanged(string value) => RescueStatusTone = UiTone.Info;

    public ObservableCollection<RescueStickChoice> RescueSticks { get; } = new();

    private string? _rescueSource;
    private string? _rescueTool;
    private string? _rescueBootWarning;

    /// <summary>Zuletzt vom Benutzer gewählter Stick: nur er wird wieder ausgewählt, wenn er neu eingesteckt wird.</summary>
    private RescueStickChoice? _rescueStickChosen;

    /// <summary>Stick erstellen geht: nichts läuft gerade und dieser PC kann eine Rettung bauen.</summary>
    public bool RescueCanAct => !RescueBusy && RescueUnsupported.Length == 0;

    /// <summary>Starteintrag schalten geht; ausschalten auch dann, wenn dieser PC keine Rettung mehr bauen kann.</summary>
    public bool RescueBootCanAct => !RescueBusy && (RescueUnsupported.Length == 0 || RescueBootEntry);

    public string RescueCreatedText => Settings.RescueCreated == default
        ? L.T("Noch kein Rettungsstick erstellt", "No rescue stick created yet")
        : L.T($"Zuletzt erstellt {JobViewModel.Relative(Settings.RescueCreated)}", $"Last created {JobViewModel.Relative(Settings.RescueCreated)}")
          + (RescueStickOutdated ? L.T(" · Windows hat seine Wiederherstellungsumgebung seitdem erneuert, bitte neu erstellen", " · Windows has renewed its recovery environment since, please create it again")
             : RescueStickToolOutdated ? L.T(" · Gimbo Backup hat seitdem ein neueres Rettungswerkzeug, bitte neu erstellen", " · Gimbo Backup has a newer rescue tool since, please create it again") : "");

    /// <summary>Die Wiederherstellungsumgebung von Windows hat sich seit dem Erstellen des Sticks geändert.</summary>
    public bool RescueStickOutdated => Settings.RescueCreated != default && Settings.RescueSource != null && _rescueSource != null && Settings.RescueSource != _rescueSource;

    /// <summary>Auf dem Stick steckt ein älteres Rettungswerkzeug als in diesem Gimbo Backup (ohne Vermerk: vor dieser Version erstellt).</summary>
    public bool RescueStickToolOutdated => Settings.RescueCreated != default && _rescueTool != null && Settings.RescueStickTool != _rescueTool;

    /// <summary>Der Starteintrag wurde mit einem älteren Rettungswerkzeug gebaut: aus- und wieder einschalten baut ihn neu.</summary>
    public bool RescueBootOutdated => RescueBootEntry && _rescueTool != null && Settings.RescueBootTool != _rescueTool;

    public string RescueBootText =>
        L.T("Eintrag „Gimbo Backup Rettung“ beim Einschalten, etwa 1–2 GB auf der Systemplatte.", "Entry “Gimbo Backup Rescue” at startup, about 1–2 GB on the system disk.")
        + (RescueBootOutdated ? L.T(" · Gimbo Backup hat seitdem ein neueres Rettungswerkzeug, bitte einmal aus- und wieder einschalten", " · Gimbo Backup has a newer rescue tool since, please switch it off and on again") : "")
        + (RescueBootEntry && _rescueBootWarning != null ? " · " + _rescueBootWarning : "");

    public async Task OpenRescuePageAsync()
    {
        // die Stickliste durchsucht jede Platte nach Sicherungen und kann dauern: der Starteintrag soll nicht darauf warten
        var sticks = RefreshRescueSticksAsync();
        try
        {
            var st = await RescueBuilder.StateAsync();
            _rescueBootEntry = st.BootEntry;
            OnPropertyChanged(nameof(RescueBootEntry));
            WinReAvailable = st.WinReAvailable;
            RescueNote = st.WinReNote;
            _rescueSource = st.Source;
            _rescueTool = st.Tool;
            _rescueBootWarning = st.BootWarning;
            RescueUnsupported = st.Unsupported ?? "";
            OnPropertyChanged(nameof(RescueBootCanAct));
        }
        catch (Exception ex)
        {
            RescueNote = ex.Message;
        }
        OnPropertyChanged(nameof(RescueCreatedText));
        OnPropertyChanged(nameof(RescueBootText));
        await sticks;
    }

    private CancellationTokenSource? _stickScan;

    /// <summary>Stickliste neu lesen (Seite geöffnet, Stick ein- oder ausgesteckt, nach dem Erstellen); die Auswahl bleibt beim selben Stick.</summary>
    public async Task RefreshRescueSticksAsync()
    {
        if (RescueBusy) return;
        // eine neuere Suche (Stick ein- oder ausgesteckt) ersetzt die laufende
        _stickScan?.Cancel();
        var scan = _stickScan = new CancellationTokenSource();
        RescueStickList list;
        try { list = await RescueBuilder.SticksAsync(scan.Token); }
        catch (OperationCanceledException) { return; }
        catch { list = new RescueStickList([], []); }
        finally
        {
            if (_stickScan == scan) _stickScan = null;
        }
        if (RescueBusy || scan.IsCancellationRequested) return;
        var keep = _rescueStickChosen;
        RescueSticks.Clear();
        foreach (var s in list.Sticks) RescueSticks.Add(s);
        // Nie von selbst einen Stick vorwählen (der Knopf löscht ihn): nur die frühere Wahl, wenn genau dieser Stick wieder da ist
        RescueStick = keep != null ? RescueSticks.FirstOrDefault(s => s.SameStick(keep)) : null;
        RescueStickRefused = list.Refused.Count == 0 ? ""
            : L.T("Nicht angeboten: ", "Not offered: ") + string.Join(" · ", list.Refused);
    }

    partial void OnRescueStickChanged(RescueStickChoice? value)
    {
        // Abgezogen heißt nicht abgewählt: steckt derselbe Stick wieder, ist er wieder gewählt
        if (value != null) _rescueStickChosen = value;
    }

    partial void OnRescueBootEntryChanged(bool value) => _ = SetBootEntryAsync(value);

    private async Task SetBootEntryAsync(bool on)
    {
        if (RescueBusy) return;
        var r = await RescueActionAsync(on ? L.T("Starteintrag wird angelegt …", "Creating boot entry …") : L.T("Starteintrag wird entfernt …", "Removing boot entry …"),
            (p, ct) => RescueBuilder.SetBootEntryAsync(on, p, ct));
        var st = await RescueBuilder.StateAsync();
        _rescueBootEntry = st.BootEntry;
        _rescueTool = st.Tool;
        _rescueBootWarning = st.BootWarning;
        Settings.RescueBootEntry = st.BootEntry;
        // Mit welchem Rettungswerkzeug der Eintrag gebaut wurde: nach einem Update zeigt die Seite, dass er neu gebaut werden sollte
        if (!st.BootEntry) Settings.RescueBootTool = null;
        else if (on && r?.Outcome == RunOutcome.Success) Settings.RescueBootTool = st.Tool;
        Settings.Save();
        OnPropertyChanged(nameof(RescueBootEntry));
        OnPropertyChanged(nameof(RescueBootText));
        OnPropertyChanged(nameof(RescueBootCanAct));
    }

    [RelayCommand]
    private async Task CreateRescueUsbAsync()
    {
        if (RescueBusy || RescueUnsupported.Length > 0) return;
        if (RescueStick is not { } chosen)
        {
            RescueStatus = L.T("Bitte zuerst den Stick wählen, der gelöscht und als Rettungsstick eingerichtet werden soll.", "Please first choose the stick to be erased and set up as a rescue stick.");
            return;
        }
        // Liste frisch lesen: die Rückfrage nennt den Stick, wie er jetzt heißt, und ein gewechselter Stick fällt auf;
        // eigene Suche, die gemeinsame bricht ein Laufwerksereignis ab
        RescueStickList fresh;
        try { fresh = await RescueBuilder.SticksAsync(); }
        catch { fresh = new RescueStickList([], []); }
        if (fresh.Sticks.FirstOrDefault(s => s.SameStick(chosen)) is not { } stick)
        {
            RescueStatus = L.T("Der gewählte Stick ist nicht mehr da. Bitte einen Stick aus der Liste wählen.", "The chosen stick is no longer there. Please choose a stick from the list.");
            return;
        }
        string unreadable = stick.Unreadable.Length == 0 ? "" : L.T($"\n\nNicht lesbar: {stick.Unreadable}. Dort kann etwas liegen, das Windows nicht anzeigt, etwa von Linux oder einem Mac. Gimbo Backup kann das nicht prüfen.",
                                                                    $"\n\nNot readable: {stick.Unreadable}. It may hold something Windows does not show, for example from Linux or a Mac. Gimbo Backup cannot check this.");
        if (!Dialog.Ask(L.T($"Der Stick {stick.ConfirmText} wird gelöscht und als Rettungsstick eingerichtet. Alle Daten darauf gehen verloren.{unreadable}\n\nFortfahren?",
                            $"The stick {stick.ConfirmText} will be erased and set up as a rescue stick. All data on it will be lost.{unreadable}\n\nContinue?"), DialogKind.Warning, defaultNo: true)) return;
        // während der Suche oder der Rückfrage gestartet (Starteintrag): sonst gäbe dessen Ende die Sperre mitten im Stickbau frei
        if (RescueBusy)
        {
            RescueStatus = L.T("Gerade wird der Starteintrag geändert. Bitte danach den Rettungsstick erstellen.", "The boot entry is being changed. Please create the rescue stick afterwards.");
            return;
        }
        var r = await RescueActionAsync(L.T("Rettungsstick wird erstellt …", "Creating rescue stick …"), (p, ct) => RescueBuilder.CreateUsbAsync(stick, p, ct));
        if (r?.Outcome == RunOutcome.Success)
        {
            var st = await RescueBuilder.StateAsync();
            Settings.RescueCreated = DateTime.Now;
            Settings.RescueSource = _rescueSource ?? st.Source;
            Settings.RescueStickTool = st.Tool;
            _rescueTool = st.Tool;
            Settings.Save();
            OnPropertyChanged(nameof(RescueCreatedText));
        }
        // Der Stick hat jetzt einen neuen Namen und Buchstaben
        await RefreshRescueSticksAsync();
        if (r != null) Raise(new Notice(r.Outcome == RunOutcome.Success ? NoticeKind.Done : NoticeKind.Error, L.T("Rettungsstick", "Rescue stick"), r.Summary));
    }

    private async Task<RunResult?> RescueActionAsync(string text, Func<IProgress<RunProgress>, CancellationToken, Task<RunResult>> action)
    {
        RescueBusy = true;
        RescueBusyText = text;
        RescueProgress = 0;
        try
        {
            var r = await action(new Progress<RunProgress>(p => RescueProgress = p.Fraction), CancellationToken.None);
            RescueStatus = r.Summary;
            RescueStatusTone = r.Outcome == RunOutcome.Success ? UiTone.Ok : r.Outcome == RunOutcome.Failed ? UiTone.Error : UiTone.Warn;
            return r;
        }
        catch (Exception ex)
        {
            RescueStatus = ex.Message;
            RescueStatusTone = UiTone.Error;
            return null;
        }
        finally
        {
            RescueBusy = false;
        }
    }
}

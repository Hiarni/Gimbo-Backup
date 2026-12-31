using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Services;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.App.ViewModels;

// Laden setzt Felder direkt, damit keine Vorgaben (OnKindIndexChanged) und kein „Name geändert“ ausgelöst werden.
#pragma warning disable MVVMTK0034

public sealed partial class PairRow : ObservableObject
{
    [ObservableProperty] private string _source = "";
    [ObservableProperty] private string _target = "";

    /// <summary>Das Paar wie geladen (null bei neuen): bei unverändertem Pfad bleibt seine Volume-Kennung.</summary>
    public FolderPair? Loaded { get; init; }

    /// <summary>In diesem Editor per „Durchsuchen“ gewählt: dann zählt das Laufwerk, das jetzt dort steckt.</summary>
    public bool SourcePicked { get; set; }

    public bool TargetPicked { get; set; }

    // von Hand getippt zählt wieder der Pfad, sonst bände „E:\Fotos“ an den fremden Stick in E:; Durchsuchen setzt erst den Pfad, dann das Kennzeichen
    partial void OnSourceChanged(string value)
    {
        SourcePicked = false;
        if (Pasted(value) is { } clean) Source = clean;
    }

    partial void OnTargetChanged(string value)
    {
        TargetPicked = false;
        if (Pasted(value) is { } clean) Target = clean;
    }

    /// <summary>„Als Pfad kopieren“ setzt Anführungszeichen, damit wäre der Pfad ungültig. null: nichts zu tun (Leerzeichen am Rand bleiben beim Tippen stehen).</summary>
    internal static string? Pasted(string value)
    {
        string clean = GimboBackup.Core.Sync.SyncPaths.CleanInput(value);
        return clean == value.Trim() ? null : clean;
    }
}

/// <summary>Ein Laufwerk zum Ankreuzen als Abbild-Quelle.</summary>
public sealed partial class SourceRow(VolumeChoice volume, DiskChoice disk) : ObservableObject
{
    public VolumeChoice Volume { get; } = volume;

    public DiskChoice Disk { get; } = disk;

    [ObservableProperty] private bool _isChecked;

    /// <summary>Gewählte Quelle, die gerade fehlt (abgesteckt, BitLocker gesperrt): bleibt in der Aufgabe, bis sie abgewählt wird.</summary>
    public bool Missing { get; init; }

    public string Display => Volume.Display;

    public string Detail => Missing
        ? L.T("Gerade nicht angeschlossen oder gesperrt · bleibt in der Sicherung, solange angehakt", "Not connected or locked right now · stays in the backup while checked")
        : $"{Disk.Model} · {Volume.Detail}";

    public double UsedFraction => Volume.UsedFraction;
}

/// <summary>Vier Schritte (Art, Was und wohin, Wann, Optionen): beim Anlegen der Reihe nach mit „Weiter“, beim Bearbeiten frei wählbar.</summary>
public sealed partial class JobEditorViewModel : ObservableObject
{
    private readonly IMachine _machine;
    private readonly BackupJob _job;

    public JobEditorViewModel(BackupJob? job, string? preset, IMachine machine, IReadOnlyList<BackupJob> jobs, IReadOnlyList<string>? globalExcluded = null)
    {
        _globalExcluded = globalExcluded ?? [];
        _machine = machine;
        IsNew = job == null;
        _job = job ?? new BackupJob();
        _others = jobs.Where(o => o.Id != _job.Id).ToList();
        Volumes = machine.Volumes();
        Load(_job);
        if (IsNew)
        {
            Step = 0;
            KindIndex = preset switch { "drive" => 1, "mirror" => 2, "versions" => 3, _ => 0 };
            if (preset != null) Step = 1;
        }
        else
        {
            Step = 1;
        }
        _disksLoaded = LoadDisksAsync();
    }

    private readonly Task _disksLoaded;

    /// <summary>Die übrigen Aufgaben: Name und Ordner dürfen sich nicht mit dieser überschneiden.</summary>
    private readonly List<BackupJob> _others;

    public bool IsNew { get; }

    public string Title => IsNew ? L.T("Neue Aufgabe", "New task") : L.T($"Aufgabe bearbeiten: {_job.Name}", $"Edit task: {_job.Name}");

    public IReadOnlyList<VolumeChoice> Volumes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstStep), nameof(IsLastStep), nameof(NextText))]
    private int _step;

    public bool IsFirstStep => Step == 0 || (!IsNew && Step == 1);

    public bool IsLastStep => Step == 3;

    public string NextText => IsLastStep ? (IsNew ? L.T("Aufgabe anlegen", "Create task") : L.T("Speichern", "Save")) : L.T("Weiter", "Next");

    [ObservableProperty] private string _error = "";

    /// <summary>Art: 0 System-Abbild, 1 Laufwerk-Abbild, 2 Ordner spiegeln, 3 Ordner mit Versionen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsImage), nameof(IsSync), nameof(IsSystem), nameof(KindTitle), nameof(KindHint), nameof(CanRealTime), nameof(BitLockerWarning), nameof(ImageFoldersHint))]
    private int _kindIndex;

    partial void OnKindIndexChanged(int value)
    {
        if (!IsNew) return;
        // sinnvolle Vorgaben je Art (nur beim Anlegen)
        switch (value)
        {
            case 0:
                DefaultName(L.T("Windows-System", "Windows system"));
                TriggerIndex = (int)TriggerKind.Weekly;
                Time = "12:30";
                break;
            case 1:
                DefaultName(L.T("Laufwerk sichern", "Back up drive"));
                TriggerIndex = (int)TriggerKind.Weekly;
                break;
            case 2:
                DefaultName(L.T("Ordner spiegeln", "Mirror folders"));
                ModeIndex = 0;
                DeletionIndex = (int)DeletionHandling.Versioning;
                TriggerIndex = (int)TriggerKind.Interval;
                break;
            default:
                DefaultName(L.T("Ordner mit Versionen", "Folders with versions"));
                ModeIndex = 1;
                DeletionIndex = (int)DeletionHandling.Versioning;
                VersionKeepDays = 90;
                TriggerIndex = (int)TriggerKind.RealTime;
                break;
        }
        if (value is 0 or 1 && TriggerIndex == (int)TriggerKind.RealTime) TriggerIndex = (int)TriggerKind.Weekly;
    }

    private void DefaultName(string name)
    {
        if (_nameTouched) return;
        _name = name;
        OnPropertyChanged(nameof(Name));
    }

    public bool IsImage => KindIndex <= 1;

    public bool IsSync => KindIndex >= 2;

    public bool IsSystem => KindIndex == 0;

    public bool CanRealTime => IsSync;

    public string KindTitle => KindIndex switch
    {
        0 => L.T("Windows-System sichern", "Back up the Windows system"),
        1 => L.T("Laufwerk oder Platte sichern", "Back up a drive or disk"),
        2 => L.T("Ordner spiegeln", "Mirror folders"),
        _ => L.T("Ordner mit Versionen sichern", "Back up folders with versions"),
    };

    public string KindHint => KindIndex switch
    {
        0 => L.T("Ein Abbild von allem, was Windows zum Starten braucht. Nach einem Plattendefekt oder Totalausfall ist der PC damit in wenigen Minuten wieder wie vorher.",
                 "An image of everything Windows needs to boot. After a disk failure or total loss, the PC is back to how it was in minutes."),
        1 => L.T("Ein Abbild ausgewählter Laufwerke, mit allen Dateien, Rechten und Freigaben. Jede weitere Sicherung speichert nur, was sich geändert hat.",
                 "An image of selected drives, with all files, permissions and shares. Each further backup stores only what has changed."),
        // nach der gewählten Richtung, nicht nach der Karte: sonst verspräche der Hinweis nach dem Umstellen das Falsche
        _ => (SyncMode)ModeIndex switch
        {
            SyncMode.Mirror => L.T("Das Ziel wird eine genaue Kopie der Quelle. ", "The target becomes an exact copy of the source. ") + OldFilesHint,
            SyncMode.TwoWay => L.T("Beide Ordner werden auf denselben Stand gebracht, Änderungen gehen in beide Richtungen. ", "Both folders are brought to the same state, changes go both ways. ") + OldFilesHint,
            _ when DeletionIndex == (int)DeletionHandling.Versioning =>
                L.T("Neue und geänderte Dateien kommen ins Ziel, ältere Fassungen bleiben erhalten. Im Ziel wird nie etwas gelöscht.",
                    "New and changed files go to the target, older versions are kept. Nothing is ever deleted in the target."),
            _ => L.T("Neue und geänderte Dateien kommen ins Ziel. Im Ziel wird nie etwas gelöscht, ", "New and changed files go to the target. Nothing is ever deleted in the target, ")
                 + (DeletionIndex == (int)DeletionHandling.RecycleBin
                     ? L.T("überschriebene Fassungen landen im Papierkorb.", "overwritten versions go to the recycle bin.")
                     : L.T("überschriebene Fassungen sind endgültig weg.", "overwritten versions are gone for good.")),
        },
    };

    private string OldFilesHint => (DeletionHandling)DeletionIndex switch
    {
        DeletionHandling.Versioning => L.T("Gelöschte und überschriebene Dateien landen vorher im Versionsordner.", "Deleted and overwritten files go to the versions folder first."),
        DeletionHandling.RecycleBin => L.T("Gelöschte und überschriebene Dateien landen vorher im Papierkorb.", "Deleted and overwritten files go to the recycle bin first."),
        _ => L.T("Gelöschte und überschriebene Dateien sind endgültig weg.", "Deleted and overwritten files are gone for good."),
    };

    [RelayCommand]
    private void ChooseKind(string index)
    {
        KindIndex = int.Parse(index, CultureInfo.InvariantCulture);
        Step = 1;
    }

    [RelayCommand]
    private void GoTo(string step)
    {
        int s = int.Parse(step, CultureInfo.InvariantCulture);
        if (IsNew && s > Step && Validate(Step) is { } e)
        {
            Error = e;
            OnPropertyChanged(nameof(Step)); // Schrittknopf links zurück auf den aktuellen Schritt
            return;
        }
        Error = "";
        Step = s;
    }

    [RelayCommand]
    private void Back()
    {
        Error = "";
        if (Step > 0) Step--;
    }

    /// <summary>Weiter bzw. Speichern; true, wenn das Fenster mit Speichern schließen soll.</summary>
    public async Task<bool> NextAsync()
    {
        if (await ValidateAsync(Step) is { } e)
        {
            Error = e;
            return false;
        }
        Error = "";
        if (!IsLastStep)
        {
            Step++;
            return false;
        }
        for (int s = 1; s <= 3; s++)
        {
            // den aktuellen Schritt nicht zweimal: am Ziel hieße das zweimal Netz und Schlüsselableitung
            if (s != Step && await ValidateAsync(s) is { } err)
            {
                Error = err;
                Step = s;
                return false;
            }
        }
        return true;
    }

    private bool _nameTouched;

    [ObservableProperty] private string _name = "";

    partial void OnNameChanged(string value) => _nameTouched = true;

    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private string _beforeCommand = "";
    [ObservableProperty] private string _afterCommand = "";
    [ObservableProperty] private int _warnAfterDays = 7;

    /// <summary>Hinweis, wenn ein Befehl ein ungeschützt liegendes Programm oder Skript startet; leer, wenn nichts zu sagen ist.</summary>
    [ObservableProperty] private string _commandWarning = "";

    private int _commandChecks;

    partial void OnBeforeCommandChanged(string value) => _ = CheckCommandsAsync();

    partial void OnAfterCommandChanged(string value) => _ = CheckCommandsAsync();

    /// <summary>Die Befehle laufen mit vollen Rechten: startet einer eine für Konten ohne Adminrechte änderbare Datei, starten automatische Läufe nicht; im Hintergrund (schlafendes NAS).</summary>
    private async Task CheckCommandsAsync()
    {
        int n = ++_commandChecks;
        string before = BeforeCommand, after = AfterCommand;
        string?[] found;
        try
        {
            found = await Task.Run(() => new[] { HookCommand.Unsafe(before, AppContext.BaseDirectory), HookCommand.Unsafe(after, AppContext.BaseDirectory) });
        }
        catch
        {
            return; // Prüfung selbst gescheitert: der Lauf prüft noch einmal
        }
        if (n != _commandChecks) return;
        var files = found.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        CommandWarning = files.Count == 0 ? "" : L.T(
            $"{string.Join(", ", files)} liegt dort, wo auch Konten ohne Administratorrechte Dateien ändern können (oder ließ sich nicht prüfen). Der Befehl läuft mit vollen Rechten, darum führen geplante und andere automatische Läufe ihn nicht aus (beim Befehl davor starten sie gar nicht); nur von Hand gestartete Läufe führen ihn aus. {MainViewModel.FixHint(files[0], true)}",
            $"{string.Join(", ", files)} is located where accounts without administrator rights can change files (or could not be checked). The command runs with full rights, so scheduled and other automatic runs do not run it (for the command before, they do not start at all); only runs started by hand run it. {MainViewModel.FixHint(files[0], false)}");
    }

    public ObservableCollection<SourceRow> ImageSources { get; } = new();

    [ObservableProperty] private string _imageTarget = "";
    [ObservableProperty] private int _compressionIndex = 1;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BitLockerWarning))] private bool _encrypt;
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _passwordRepeat = "";
    [ObservableProperty] private bool _savePassword = true;
    [ObservableProperty] private bool _verifyAfterBackup = true;
    [ObservableProperty] private bool _skipPageFiles = true;
    [ObservableProperty] private int _deepVerifyWeeks = 4;
    [ObservableProperty] private int _keepLast = 3;
    [ObservableProperty] private int _keepDaily = 7;
    [ObservableProperty] private int _keepWeekly = 4;
    [ObservableProperty] private int _keepMonthly = 6;
    [ObservableProperty] private int _keepYearly = 1;

    /// <summary>Beim Bearbeiten ist schon ein Kennwort gespeichert (Feld leer lassen = beibehalten).</summary>
    public bool HasStoredPassword { get; private set; }

    public string SystemDiskText { get; private set; } = "";

    private async Task LoadDisksAsync()
    {
        var disks = await _machine.DisksAsync();
        var chosen = _job.Image.Sources.Where(s => s.Kind == ImageSourceKind.Volume).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ImageSources.Clear();
        foreach (var d in disks)
            foreach (var v in d.Volumes)
                ImageSources.Add(new SourceRow(v, d) { IsChecked = chosen.Contains(v.Id) });
        // fehlende gewählte Laufwerke nicht still entfernen, sonst würden sie nach dem Speichern nie mehr gesichert
        var none = new DiskChoice(-1, "", "", 0, false, false, "", []);
        foreach (var s in _job.Image.Sources.Where(s => s.Kind == ImageSourceKind.Volume && s.Id.Length > 0))
            if (!ImageSources.Any(r => r.Volume.Id.Equals(s.Id, StringComparison.OrdinalIgnoreCase)))
                ImageSources.Add(new SourceRow(new VolumeChoice(s.Id, "", s.Label, "", 0, 0, false, false, -1), none) { IsChecked = true, Missing = true });
        var sys = disks.FirstOrDefault(d => d.IsSystem);
        SystemDiskText = sys == null ? "" : $"{sys.Model} · {Fmt.Bytes(sys.Size)} · " + L.T("EFI, Windows und Wiederherstellung", "EFI, Windows and recovery");
        OnPropertyChanged(nameof(SystemDiskText));
        foreach (var r in ImageSources) r.PropertyChanged += (_, _) => OnPropertyChanged(nameof(BitLockerWarning));
        // liest den Startsektor jeder Partition von der Platte: einmal je Editor und nicht im Oberflächen-Thread
        var ids = Volumes.Select(v => v.Id).Concat(ImageSources.Select(r => r.Volume.Id)).ToList();
        _bitLocker = await Task.Run(() => BitLockerVolumes(ids));
        OnPropertyChanged(nameof(BitLockerWarning));
    }

    private HashSet<string> _bitLocker = [];

    private static HashSet<string> BitLockerVolumes(IEnumerable<string> ids)
    {
        try
        {
            var snap = GimboBackup.Core.Disks.DiskCatalog.Read();
            return ids.Where(id => snap.FindVolume(id)?.Extents is [var e, ..] && GimboBackup.Core.Rescue.RescueBootEntry.IsBitLocker(e.Disk, e.Offset))
                      .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return []; // Platten nicht lesbar: dann ohne Hinweis
        }
    }

    /// <summary>Das Abbild liest entschlüsselt durch die Schattenkopie: ohne eigene Verschlüsselung läge ein BitLocker-Laufwerk im Klartext am Ziel.</summary>
    public string BitLockerWarning
    {
        get
        {
            if (!IsImage || Encrypt || _bitLocker.Count == 0) return "";
            var sources = IsSystem ? Volumes.Where(v => v.IsSystem) : ImageSources.Where(s => s.IsChecked).Select(s => s.Volume);
            var hit = sources.Where(v => _bitLocker.Contains(v.Id)).Select(v => v.Letter.Length > 0 ? v.Letter : v.Display).Distinct().ToList();
            if (hit.Count == 0) return "";
            string list = string.Join(", ", hit);
            return L.T($"Laufwerk {list} ist mit BitLocker verschlüsselt – das Abbild ist es nur mit eingeschalteter Verschlüsselung.",
                       $"Drive {list} is encrypted with BitLocker – the image is only encrypted with encryption switched on.");
        }
    }

    public ObservableCollection<PairRow> Pairs { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTwoWay), nameof(KindHint))]
    private int _modeIndex;

    public bool IsTwoWay => ModeIndex == (int)SyncMode.TwoWay;
    [ObservableProperty] private int _compareIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesVersions), nameof(KindHint))]
    private int _deletionIndex = (int)DeletionHandling.Versioning;

    public bool UsesVersions => DeletionIndex == (int)DeletionHandling.Versioning;

    [ObservableProperty] private int _versionKeepDays = 30;
    [ObservableProperty] private int _versionKeepCount = 10;
    [ObservableProperty] private int _conflictIndex = (int)ConflictPolicy.KeepBoth;
    [ObservableProperty] private bool _detectMoves = true;
    [ObservableProperty] private bool _useShadowCopy = true;
    [ObservableProperty] private bool _verifyCopies;
    [ObservableProperty] private bool _copyPermissions;
    [ObservableProperty] private int _maxDeletePercent = 50;
    [ObservableProperty] private int _bandwidthMb;
    [ObservableProperty] private string _excludeText = "";
    [ObservableProperty] private string _includeText = "";
    [ObservableProperty] private bool _skipHidden;
    [ObservableProperty] private bool _skipSystem = true;
    [ObservableProperty] private bool _skipJunk = true;

    [RelayCommand]
    private void AddPair() => Pairs.Add(new PairRow());

    [RelayCommand]
    private void RemovePair(PairRow? p)
    {
        if (p != null && Pairs.Count > 1) Pairs.Remove(p);
    }

    [RelayCommand]
    private async Task BrowseSourceAsync(PairRow? p)
    {
        if (p != null && await PickFolderAsync(p.Source) is { } f) (p.Source, p.SourcePicked) = (f, true);
    }

    [RelayCommand]
    private async Task BrowseTargetAsync(PairRow? p)
    {
        if (p != null && await PickFolderAsync(p.Target) is { } f) (p.Target, p.TargetPicked) = (f, true);
    }

    /// <summary>Ausgelassene Ordner dieser Aufgabe (vollständige Pfade).</summary>
    public ObservableCollection<string> ExcludedFolders { get; } = new();

    private readonly IReadOnlyList<string> _globalExcluded;

    /// <summary>Hinweis auf die Ordner aus den Einstellungen, leer ohne.</summary>
    public string GlobalExcludedText => _globalExcluded.Count switch
    {
        0 => "",
        1 => L.T("Dazu 1 Ordner aus den Einstellungen, gilt für alle Aufgaben", "Plus 1 folder from the settings, applies to all tasks"),
        var n => L.T($"Dazu {n} Ordner aus den Einstellungen, gelten für alle Aufgaben", $"Plus {n} folders from the settings, apply to all tasks"),
    };

    public string GlobalExcludedList => string.Join(Environment.NewLine, _globalExcluded);

    [RelayCommand]
    private async Task AddExcludedFolderAsync()
    {
        string start = Pairs.FirstOrDefault(p => p.Source.Trim().Length > 0)?.Source.Trim() ?? "";
        if (start.Length == 0)
        {
            Error = L.T("Bitte zuerst den Quellordner wählen.", "Please choose the source folder first.");
            return;
        }
        if (!Pairs.Any(p => IsValidPath(p.Source)))
        {
            Error = L.T("Bitte zuerst die Quelle als vollständigen Ordner angeben, z. B. C:\\Users\\Name\\Documents.", "Please enter the source as a full folder path first, e.g. C:\\Users\\Name\\Documents.");
            return;
        }
        if (await PickFolderAsync(start) is not { } picked) return;
        var pairs = ValidPairs();
        bool twoWay = IsTwoWay;
        // die Quelle kann über eine Verknüpfung oder Freigabe zum selben Ordner führen; das fragt das Laufwerk
        string folder = await Task.Run(() => GimboBackup.Core.Sync.FolderExclusions.Within(picked, twoWay, pairs)) ?? picked;
        if (Closed) return;
        Error = ExclusionProblem(folder) ?? "";
        if (Error.Length == 0 && !ExcludedFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) ExcludedFolders.Add(folder);
    }

    /// <summary>Im Abbild ausgelassene Ordner (vollständige Pfade).</summary>
    public ObservableCollection<string> ImageFolders { get; } = new();

    public string ImageFoldersHint => IsSystem
        ? L.T("Samt allen Unterordnern. Windows bleibt vollständig, diese Ordner sind nach dem Wiederherstellen leer.", "Including all subfolders. Windows stays complete, these folders are empty after a restore.")
        : L.T("Samt allen Unterordnern. Nach dem Wiederherstellen sind diese Ordner leer.", "Including all subfolders. These folders are empty after a restore.");

    /// <summary>Volume-Kennung je Eintrag, gemerkt beim Wählen: der Buchstabe kann sich ändern.</summary>
    private readonly Dictionary<string, string?> _imageFolderVolumes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _imageFolderInVolume = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Laufwerke, die dieses Abbild enthält; beim Windows-System die ganze Systemplatte. Aus der Plattenliste: nur dort steht, auf welcher Platte ein Laufwerk liegt.</summary>
    private List<VolumeChoice> ImageVolumes()
    {
        if (!IsSystem) return ImageSources.Where(s => s.IsChecked).Select(s => s.Volume).ToList();
        var all = ImageSources.Where(s => !s.Missing).Select(s => s.Volume).ToList();
        int disk = all.FirstOrDefault(v => v.IsSystem)?.Disk ?? -1;
        return all.Where(v => v.IsSystem || (disk >= 0 && v.Disk == disk)).ToList();
    }

    [RelayCommand]
    private async Task AddImageFolderAsync()
    {
        await _disksLoaded;
        if (Closed) return;
        if (ImageVolumes().FirstOrDefault(v => v.Letter.Length > 0) is not { } first)
        {
            Error = L.T("Bitte zuerst das Laufwerk zum Sichern wählen.", "Please choose the drive to back up first.");
            return;
        }
        if (await PickFolderAsync(first.Root) is not { } picked) return;
        // „C:\Programme“ und andere Verknüpfungen: gemeint ist der wirkliche Ordner, nur der liegt im Abbild
        var (folder, id, inVolume, cloud) = await Task.Run(() =>
        {
            string real = GimboBackup.Core.Imaging.ImageFolders.RealPath(picked);
            return (real, GimboBackup.Core.Imaging.ImageFolders.VolumeOf(real), GimboBackup.Core.Imaging.ImageFolders.InVolume(real), GimboBackup.Core.Imaging.ImageFolders.IsCloudFolder(real));
        });
        if (Closed) return;
        // im Ordner eingehängtes Laufwerk: gehört nicht zu dem mit dem Buchstaben davor
        Error = (id != null && !ImageVolumes().Exists(v => v.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ? NotOnSource(folder) : ImageFolderProblem(folder, id))
                ?? (cloud ? GimboBackup.Core.Imaging.ImageFolders.Problem(folder, GimboBackup.Core.Imaging.ImageFolders.Verdict.Cloud) : null) ?? "";
        if (Error.Length > 0) return;
        if (ImageFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            if (_imageFolderVolumes.GetValueOrDefault(folder) is { } other && id != null && !other.Equals(id, StringComparison.OrdinalIgnoreCase))
                Error = L.T($"„{folder}“ steht schon für ein anderes, gerade nicht angeschlossenes Laufwerk in der Liste. Bitte den alten Eintrag zuerst entfernen.",
                            $"“{folder}” is already in the list for another drive that is not connected right now. Please remove the old entry first.");
            return;
        }
        _imageFolderVolumes[folder] = id ?? VolumeOfFolder(folder, null)?.Id;
        _imageFolderInVolume[folder] = inVolume;
        ImageFolders.Add(folder);
    }

    [RelayCommand]
    private void RemoveImageFolder(string? folder)
    {
        if (folder != null) ImageFolders.Remove(folder);
        Error = "";
    }

    /// <summary>Wie <see cref="GimboBackup.Core.Imaging.ImageFolders.Locate"/>: über den Buchstaben nur ohne Kennung oder beim Windows-System.</summary>
    private VolumeChoice? VolumeOfFolder(string folder, string? id)
    {
        var all = ImageSources.Select(s => s.Volume).ToList();
        return all.Find(v => id != null && v.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? (id == null || IsSystem ? all.Find(v => v.Letter.Length > 0 && v.Root.Equals(Root(folder), StringComparison.OrdinalIgnoreCase)) : null);
    }

    private static string NotOnSource(string folder) =>
        L.T($"„{folder}“ liegt auf keinem Laufwerk, das diese Aufgabe sichert.", $"“{folder}” is not on a drive this task backs up.");

    private string? ImageFolderProblem(string folder, string? id)
    {
        if (ImageSources.Count == 0) return null; // Plattenliste lädt noch; der Lauf prüft dasselbe noch einmal
        var volume = VolumeOfFolder(folder, id);
        if (volume == null || !ImageVolumes().Exists(v => v.Id.Equals(volume.Id, StringComparison.OrdinalIgnoreCase))) return NotOnSource(folder);
        if (volume.FileSystem.Length > 0 && !volume.FileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            return L.T($"Ordner auslassen geht nur auf NTFS-Laufwerken. {volume.Display} ist mit {volume.FileSystem} formatiert.", $"Skipping folders only works on NTFS drives. {volume.Display} is formatted with {volume.FileSystem}.");
        if (volume.NoShadowCopy)
            return L.T($"Auf USB-Sticks und Speicherkarten wie {volume.Display} lassen sich keine Ordner auslassen.", $"Folders cannot be skipped on USB sticks and memory cards such as {volume.Display}.");
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return GimboBackup.Core.Imaging.ImageFolders.Problem(folder, GimboBackup.Core.Imaging.ImageFolders.Judge(Below(folder), volume.IsSystem ? Below(windows) : null));
    }

    private static string Below(string path) => path[(Root(path)?.Length ?? 0)..];

    private List<(string Source, string Target)> ValidPairs() =>
        Pairs.Where(p => IsValidPath(p.Source)).Select(p => (Source: Full(p.Source), Target: IsValidPath(p.Target) ? Full(p.Target) : "")).ToList();

    [RelayCommand]
    private void RemoveExcludedFolder(string? folder)
    {
        if (folder != null) ExcludedFolders.Remove(folder);
        Error = "";
    }

    /// <summary>Ein Ordner, der in keiner Quelle liegt, würde still nichts bewirken.</summary>
    private string? ExclusionProblem(string folder)
    {
        var pairs = ValidPairs();
        if (pairs.Any(p => GimboBackup.Core.Sync.FolderExclusions.For([folder], IsTwoWay, new FolderPair { Source = p.Source, Target = p.Target }, p.Source, p.Target).Count > 0)) return null;
        if (pairs.Any(p => p.Source.TrimEnd('\\').Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            return L.T($"„{folder}“ ist der Quellordner selbst. Auslassen geht nur mit einem Ordner darin.", $"“{folder}” is the source folder itself. Only a folder inside it can be skipped.");
        return IsTwoWay
            ? L.T($"„{folder}“ liegt in keinem Ordner dieser Aufgabe und kann nicht ausgelassen werden.", $"“{folder}” is not inside any folder of this task and cannot be skipped.")
            : pairs.Count == 1
            ? L.T($"„{folder}“ liegt nicht in der Quelle „{pairs[0].Source}“. Auslassen geht nur mit einem Ordner darin.", $"“{folder}” is not inside the source “{pairs[0].Source}”. Only a folder inside it can be skipped.")
            : L.T($"„{folder}“ liegt in keiner Quelle dieser Aufgabe. Auslassen geht nur mit einem Ordner darin.", $"“{folder}” is not inside any source of this task. Only a folder inside one can be skipped.");
    }

    [RelayCommand]
    private async Task BrowseImageTargetAsync()
    {
        if (await PickFolderAsync(ImageTarget) is { } f) (ImageTarget, _imageTargetPicked) = (f, true);
    }

    [RelayCommand]
    private void PickTargetVolume(VolumeChoice? v)
    {
        if (v != null) (ImageTarget, _imageTargetPicked) = (Path.Combine(v.Root, "Gimbo Backup"), true);
    }

    // Ziel des Abbilds in diesem Editor ausdrücklich gewählt (Durchsuchen oder Laufwerk): dann zählt das jetzt gesteckte Laufwerk
    private bool _imageTargetPicked;

    // von Hand getippt: wie bei PairRow wieder der Pfad
    partial void OnImageTargetChanged(string value)
    {
        _imageTargetPicked = false;
        if (PairRow.Pasted(value) is { } clean) ImageTarget = clean;
    }

    /// <summary>Fenster ist zu: ein noch auf das NAS wartendes „Durchsuchen“ öffnet dann keinen Dialog mehr.</summary>
    public bool Closed { get; set; }

    private async Task<string?> PickFolderAsync(string current)
    {
        bool reachable = await Services.Explorer.ReachableAsync(current);
        if (Closed) return null;
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L.T("Ordner wählen", "Choose folder"),
            InitialDirectory = reachable ? current : "",
        };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTime), nameof(ShowDays), nameof(ShowMonthDay), nameof(ShowInterval), nameof(ShowIdle), nameof(ShowGap),
        nameof(ShowRealTime), nameof(ShowTimedOptions), nameof(ScheduleHint), nameof(SchedulePreview))]
    private int _triggerIndex = (int)TriggerKind.Weekly;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SchedulePreview))] private string _time = "20:00";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SchedulePreview))] private int _monthDay = 1;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SchedulePreview))] private int _intervalHours = 4;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SchedulePreview))] private int _idleMinutes = 10;
    [ObservableProperty] private int _minHoursBetween = 12;
    [ObservableProperty] private int _realTimeDelaySeconds = 10;
    [ObservableProperty] private bool _wakeToRun;
    [ObservableProperty] private bool _catchUp = true;
    [ObservableProperty] private bool _notOnBattery = true;

    /// <summary>Wochentage Mo–So (Index 0 = Montag).</summary>
    public ObservableCollection<DayToggle> Days { get; } = new();

    private TriggerKind Trigger => (TriggerKind)TriggerIndex;

    public bool ShowTime => Trigger is TriggerKind.Daily or TriggerKind.Weekly or TriggerKind.Monthly or TriggerKind.Interval;

    public bool ShowDays => Trigger == TriggerKind.Weekly;

    public bool ShowMonthDay => Trigger == TriggerKind.Monthly;

    public bool ShowInterval => Trigger == TriggerKind.Interval;

    public bool ShowIdle => Trigger == TriggerKind.Idle;

    public bool ShowGap => Trigger is TriggerKind.Idle or TriggerKind.DriveConnected or TriggerKind.Logon;

    public bool ShowRealTime => Trigger == TriggerKind.RealTime;

    public bool ShowTimedOptions => ShowTime;

    public string ScheduleHint => Trigger switch
    {
        TriggerKind.Manual => L.T("Läuft nur, wenn du sie startest (Knopf, Infobereich oder Befehlszeile).", "Runs only when you start it (button, tray or command line)."),
        TriggerKind.Logon => L.T("Läuft eine Minute nach dem Anmelden bei Windows.", "Runs one minute after signing in to Windows."),
        TriggerKind.Idle => L.T("Läuft, wenn der PC so lange nicht benutzt wurde. Gimbo Backup muss dafür laufen (Infobereich).", "Runs when the PC has not been used for this long. Gimbo Backup must be running (tray)."),
        TriggerKind.DriveConnected => L.T("Läuft, sobald die Zielplatte angeschlossen wird, ideal für externe USB-Platten. Gimbo Backup muss dafür laufen.", "Runs as soon as the target drive is connected, ideal for external USB drives. Gimbo Backup must be running."),
        TriggerKind.RealTime => L.T("Gleicht Änderungen kurz nach dem Speichern ab. Gimbo Backup muss dafür laufen (Infobereich).", "Syncs changes shortly after saving. Gimbo Backup must be running (tray)."),
        _ => L.T("Die Windows-Aufgabenplanung startet die Aufgabe, auch wenn Gimbo Backup geschlossen ist.", "Windows Task Scheduler starts the task, even when Gimbo Backup is closed."),
    };

    public string SchedulePreview
    {
        get
        {
            var s = BuildSchedule();
            var next = ScheduleMath.Next(s, DateTime.Now);
            return next == null ? ScheduleMath.Describe(s) : ScheduleMath.Describe(s) + " · " + L.T("nächster Lauf ", "next run ") + JobViewModel.Relative(next.Value);
        }
    }

    private void Load(BackupJob j)
    {
        _name = j.Name;
        Enabled = j.Enabled;
        BeforeCommand = j.BeforeCommand;
        AfterCommand = j.AfterCommand;
        WarnAfterDays = j.WarnAfterDays;
        if (j.Kind == JobKind.Image)
        {
            _kindIndex = j.Image.Sources.Any(s => s.Kind == ImageSourceKind.System) || !IsNew && j.Image.Sources.Count == 0 ? 0 : 1;
            if (IsNew) _kindIndex = 0;
        }
        else
        {
            _kindIndex = j.Sync.Mode == SyncMode.Update ? 3 : 2;
        }
        var i = j.Image;
        ImageTarget = i.Target;
        CompressionIndex = i.Compression;
        Encrypt = i.Encrypt;
        HasStoredPassword = i.ProtectedPassword != null;
        SavePassword = !i.Encrypt || i.ProtectedPassword != null;
        VerifyAfterBackup = i.VerifyAfterBackup;
        SkipPageFiles = i.SkipPageFiles;
        // Laufwerk hat inzwischen einen anderen Buchstaben: den heutigen zeigen, außer er macht zwei Einträge gleich (das andere Laufwerk ist gerade nicht da)
        var paths = i.SkipFolders.Select(f => Volumes.FirstOrDefault(v => v.Letter.Length > 0 && v.Id.Equals(f.VolumeId, StringComparison.OrdinalIgnoreCase)) is { } now ? now.Root + (f.InVolume ?? Below(f.Path)) : f.Path).ToList();
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() < paths.Count) paths = i.SkipFolders.Select(f => f.Path).ToList();
        foreach (var (f, path) in i.SkipFolders.Zip(paths))
            if (_imageFolderVolumes.TryAdd(path, f.VolumeId))
            {
                _imageFolderInVolume[path] = f.InVolume;
                ImageFolders.Add(path);
            }
        DeepVerifyWeeks = i.DeepVerifyWeeks;
        (KeepLast, KeepDaily, KeepWeekly, KeepMonthly, KeepYearly) = (i.Retention.KeepLast, i.Retention.KeepDaily, i.Retention.KeepWeekly, i.Retention.KeepMonthly, i.Retention.KeepYearly);

        var s = j.Sync;
        foreach (var p in s.Pairs) Pairs.Add(new PairRow { Source = p.Source, Target = p.Target, Loaded = p });
        if (Pairs.Count == 0) Pairs.Add(new PairRow());
        _modeIndex = (int)s.Mode;
        CompareIndex = (int)s.Compare;
        DeletionIndex = (int)s.Deletion;
        VersionKeepDays = s.VersionKeepDays;
        VersionKeepCount = s.VersionKeepCount;
        ConflictIndex = (int)s.Conflicts;
        DetectMoves = s.DetectMoves;
        UseShadowCopy = s.UseShadowCopy;
        VerifyCopies = s.VerifyCopies;
        CopyPermissions = s.CopyPermissions;
        MaxDeletePercent = s.MaxDeletePercent;
        BandwidthMb = (int)(s.BandwidthLimit / (1 << 20));
        ExcludeText = string.Join(Environment.NewLine, s.Filter.Exclude);
        IncludeText = string.Join(Environment.NewLine, s.Filter.Include);
        foreach (var f in s.Filter.ExcludeFolders) ExcludedFolders.Add(f);
        SkipHidden = s.Filter.SkipHidden;
        SkipSystem = s.Filter.SkipSystem;
        SkipJunk = s.Filter.SkipJunk;

        var sc = j.Schedule;
        _triggerIndex = (int)sc.Kind;
        _time = sc.Time;
        _monthDay = sc.MonthDay;
        _intervalHours = sc.IntervalHours;
        _idleMinutes = sc.IdleMinutes;
        MinHoursBetween = sc.MinHoursBetween;
        RealTimeDelaySeconds = sc.RealTimeDelaySeconds;
        WakeToRun = sc.WakeToRun;
        CatchUp = sc.CatchUp;
        NotOnBattery = sc.NotOnBattery;
        // Montag zuerst; DayOfWeek: 0 = Sonntag
        string[] names = L.German ? ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"] : ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        for (int d = 0; d < 7; d++)
        {
            int dow = (d + 1) % 7;
            var t = new DayToggle(names[d], dow, sc.Days.Contains(dow));
            t.PropertyChanged += (_, _) => OnPropertyChanged(nameof(SchedulePreview));
            Days.Add(t);
        }
        if (IsNew) OnKindIndexChanged(_kindIndex);
        _nameTouched = !IsNew;
    }

    private JobSchedule BuildSchedule() => new()
    {
        Kind = (TriggerKind)TriggerIndex,
        Time = ScheduleMath.TimeOf(new JobSchedule { Time = Time }).ToString("HH:mm", CultureInfo.InvariantCulture),
        Days = Days.Where(d => d.IsChecked).Select(d => d.DayOfWeek).Order().ToList(),
        MonthDay = Math.Clamp(MonthDay, 1, 28),
        IntervalHours = Math.Clamp(IntervalHours, ScheduleMath.MinIntervalHours, ScheduleMath.MaxIntervalHours),
        IdleMinutes = Math.Clamp(IdleMinutes, 1, 240),
        MinHoursBetween = Math.Clamp(MinHoursBetween, 0, 744),
        RealTimeDelaySeconds = Math.Clamp(RealTimeDelaySeconds, 2, 3600),
        WakeToRun = WakeToRun,
        CatchUp = CatchUp,
        NotOnBattery = NotOnBattery,
    };

    /// <summary>Fehler im Schritt oder null.</summary>
    private string? Validate(int step)
    {
        switch (step)
        {
            case 1:
                if (Name.Trim().Length == 0) return L.T("Bitte gib der Aufgabe einen Namen.", "Please give the task a name.");
                if (_others.Any(o => o.Name.Equals(Name.Trim(), StringComparison.CurrentCultureIgnoreCase))) return L.T("Es gibt schon eine Aufgabe mit diesem Namen.", "A task with this name already exists.");
                if (IsImage)
                {
                    if (!IsSystem && !ImageSources.Any(s => s.IsChecked)) return L.T("Bitte mindestens ein Laufwerk zum Sichern wählen.", "Please choose at least one drive to back up.");
                    if (ImageTarget.Trim().Length == 0) return L.T("Bitte ein Ziel für die Sicherung wählen.", "Please choose a target for the backup.");
                    if (!IsValidPath(ImageTarget)) return L.T("Das Ziel ist kein gültiger Ordner.", "The target is not a valid folder.");
                    if (RunOverlap.MappedDriveProblem(ImageTarget) is { } mapped) return mapped;
                    string? targetRoot = Root(ImageTarget);
                    var sources = IsSystem ? Volumes.Where(v => v.IsSystem) : ImageSources.Where(s => s.IsChecked).Select(s => s.Volume);
                    // über die Volume-Kennung: subst-Laufwerke, „\\?\C:\…“ und „\\localhost\C$\…“ sind auch dasselbe Laufwerk
                    string? targetVolume = RunOverlap.VolumeOf(ImageTarget);
                    if (sources.Any(v => targetRoot != null && v.Root.Equals(targetRoot, StringComparison.OrdinalIgnoreCase) || v.Id.Equals(targetVolume, StringComparison.OrdinalIgnoreCase)))
                        return L.T("Das Ziel darf nicht auf einem Laufwerk liegen, das gesichert wird. Nimm am besten eine zweite oder externe Platte.", "The target must not be on a drive that is being backed up. Ideally use a second or external drive.");
                    if (ImageFolders.Select(f => ImageFolderProblem(f, _imageFolderVolumes.GetValueOrDefault(f))).FirstOrDefault(e => e != null) is { } folder) return folder;
                    return Clash([(RunOverlap.ImageFolder(Full(ImageTarget), Name), ImageTargetVolume(Volumes))]);
                }
                else
                {
                    var pairs = Pairs.Where(p => p.Source.Trim().Length + p.Target.Trim().Length > 0).ToList();
                    if (pairs.Count == 0) return L.T("Bitte mindestens einen Quell- und Zielordner angeben.", "Please enter at least one source and target folder.");
                    foreach (var p in pairs)
                    {
                        if (!IsValidPath(p.Source) || !IsValidPath(p.Target)) return L.T("Bitte bei jedem Paar Quelle und Ziel als vollständigen Ordner angeben.", "Please enter source and target of every pair as a full folder path.");
                        if ((RunOverlap.MappedDriveProblem(p.Source) ?? RunOverlap.MappedDriveProblem(p.Target)) is { } mapped) return mapped;
                        string a = Full(p.Source), b = Full(p.Target);
                        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return L.T("Quelle und Ziel sind derselbe Ordner.", "Source and target are the same folder.");
                        if (RunOverlap.Touches([a], [b]))
                            return L.T("Quelle und Ziel dürfen nicht ineinander liegen.", "Source and target must not be inside each other.");
                        if (ModeIndex != (int)SyncMode.Update && (RunOverlap.ProtectedTarget(b) ?? (IsTwoWay ? RunOverlap.ProtectedTarget(a) : null)) is { } blocked)
                            return blocked;
                        if (GimboBackup.Core.Sync.FolderExclusions.WriteProblem(_globalExcluded, IsTwoWay, a, b) is { } forbidden) return forbidden;
                    }
                    // zwei Paare in denselben Ordner: Spiegeln des einen löschte, was das andere dort ablegt (bei Zwei-Wege jede Seite)
                    var written = pairs.SelectMany(p => IsTwoWay ? new[] { Full(p.Source), Full(p.Target) } : new[] { Full(p.Target) }).ToList();
                    if (written.Distinct(StringComparer.OrdinalIgnoreCase).Count() < written.Count)
                        return L.T("Zwei Paare nutzen denselben Ordner. Jedes Paar braucht einen eigenen Zielordner.", "Two pairs use the same folder. Every pair needs its own target folder.");
                    // Ziel eines Paars im Zielordner eines anderen: Spiegeln löschte dort Fremdes; eine Einweg-Quelle darin wird nur gelesen, daher nicht geprüft
                    var all = pairs.SelectMany((p, i) => IsTwoWay ? new[] { (i, Full(p.Source)), (i, Full(p.Target)) } : new[] { (i, Full(p.Target)) }).ToList();
                    foreach (var (i, w) in all)
                        if (all.Any(o => o.Item1 != i && o.Item2.StartsWith(w.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                            return L.T("Die Ordner der Paare dürfen nicht ineinander liegen.", "The folders of the pairs must not be inside each other.");
                    if (ExcludedFolders.Select(ExclusionProblem).FirstOrDefault(e => e != null) is { } skip) return skip;
                    return Clash([.. pairs.Select(p => (Full(p.Target), TargetVolume(p, Volumes))), .. IsTwoWay ? pairs.Select(p => (Full(p.Source), SourceVolume(p, Volumes))) : [],
                                  (_job.Sync.VersionFolder, null)]);
                }
            case 2:
                if (Trigger == TriggerKind.Weekly && !Days.Any(d => d.IsChecked)) return L.T("Bitte mindestens einen Wochentag wählen.", "Please choose at least one weekday.");
                if (ShowTime && !TimeOnly.TryParse(Time, CultureInfo.InvariantCulture, out _)) return L.T("Bitte die Uhrzeit als SS:MM angeben, z. B. 20:00.", "Please enter the time as HH:MM, e.g. 20:00.");
                if (Trigger == TriggerKind.RealTime && IsImage) return L.T("Echtzeit gibt es nur für Ordner.", "Real time is only available for folders.");
                // Netzwerkziele sind immer „da“: der Auslöser käme nie
                if (Trigger == TriggerKind.DriveConnected && RunOverlap.LocalForm((IsImage ? ImageTarget : Pairs.FirstOrDefault()?.Target ?? "").Trim()).StartsWith(@"\\", StringComparison.Ordinal))
                    return L.T("„Ziel angeschlossen“ geht nur mit einem Laufwerk, nicht mit einem Netzwerkziel. Bitte einen Zeitplan wählen.",
                               "“Target connected” only works with a drive, not with a network target. Please choose a schedule.");
                return null;
            case 3:
                if (IsImage && Encrypt)
                {
                    bool keep = HasStoredPassword && Password.Length == 0;
                    if (!keep && Password.Length < 8) return L.T("Das Kennwort braucht mindestens 8 Zeichen.", "The password needs at least 8 characters.");
                    if (!keep && Password != PasswordRepeat) return L.T("Die beiden Kennwörter sind verschieden.", "The two passwords differ.");
                }
                return null;
            default:
                return null;
        }
    }

    /// <summary><see cref="Validate"/> und bei Abbildern die Prüfungen am Speicher: lesen am Ziel (schlafendes NAS 20–60 s) und leiten den Schlüssel ab, darum im Hintergrund und höchstens 10 s.</summary>
    private async Task<string?> ValidateAsync(int step)
    {
        string? error = Validate(step);
        if (error != null || step != 3 || !IsImage) return error;
        string target = ImageTarget, name = Name.Trim(), password = Password;
        string? volume = ImageTargetVolume(Volumes);
        bool encrypt = Encrypt;
        // An Verschlüsselung und Kennwort nichts geändert: speichern geht auch ohne erreichbares Ziel, der Lauf prüft am Speicher selbst
        bool unchanged = !IsNew && encrypt == _job.Image.Encrypt && password.Length == 0;
        try
        {
            return await Task.Run(() =>
            {
                string at = JobPaths.Resolve(Full(target), volume);
                // Platte abgezogen: „kein Speicher gefunden“ hieße sonst „nichts zu prüfen“, und das gespeicherte Kennwort ginge still verloren
                if (!IsNew && !unchanged && !(JobPaths.OnExpectedVolume(at, volume) && Directory.Exists(Root(at))))
                    return L.T("Das Ziel ist gerade nicht erreichbar. Verschlüsselung und Kennwort lassen sich nur ändern, wenn das Laufwerk angeschlossen bzw. der Netzwerkordner da ist.",
                               "The target cannot be reached right now. Encryption and password can only be changed while the drive is connected or the network folder is available.");
                return StoreProblem(at, name, encrypt, password);
            }).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
            if (unchanged) return null;
            return L.T("Das Ziel antwortet nicht (Netzwerkspeicher im Ruhezustand?). Bitte gleich noch einmal versuchen.",
                       "The target does not respond (network storage asleep?). Please try again in a moment.");
        }
    }

    /// <summary>Passen Verschlüsselung und Kennwort zum vorhandenen Sicherungsspeicher am Ziel? Fehler oder null; liest am Ziel.</summary>
    private string? StoreProblem(string target, string name, bool encrypt, string password)
    {
        if (ExistingStore(target, name) is { } store)
        {
            // Verschlüsselung und Kennwort gehören dem Sicherungsspeicher: hier nur das bisherige Kennwort, kein Wechsel
            bool encrypted = GimboBackup.Core.Rescue.StoreFinder.IsEncrypted(store);
            if (encrypted && !encrypt)
                return L.T("Die vorhandenen Sicherungen dieser Aufgabe sind verschlüsselt. Ausschalten geht nur mit einem neuen Ziel, sonst wären sie ohne Kennwort nicht mehr lesbar.",
                           "The existing backups of this task are encrypted. Turning this off needs a new target, otherwise they could no longer be read without the password.");
            if (!encrypted && encrypt)
                return L.T("Die vorhandenen Sicherungen dieser Aufgabe sind nicht verschlüsselt. Für verschlüsselte Sicherungen bitte ein neues Ziel wählen.",
                           "The existing backups of this task are not encrypted. Please choose a new target for encrypted backups.");
            if (encrypted && password.Length > 0)
            {
                try
                {
                    using var _ = Repository.Open(store, password);
                }
                catch (WrongPasswordException)
                {
                    return L.T("Das Kennwort passt nicht zu den vorhandenen Sicherungen. Bitte das bisherige Kennwort eingeben (ein Wechsel ist hier nicht möglich).",
                               "The password does not match the existing backups. Please enter the previous password (it cannot be changed here).");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RepoException or InvalidDataException)
                {
                    // Speicher gerade nicht lesbar: dann prüft der nächste Lauf das Kennwort
                }
            }
        }
        return null;
    }

    /// <summary>Schreibt diese Aufgabe in Ordner, die eine andere beschreibt? Dann löschte die eine beim Spiegeln, was die andere ablegt.</summary>
    private string? Clash(IEnumerable<(string Path, string? VolumeId)> written) => RunOverlap.Clash(IsImage, written.Where(w => Path.IsPathFullyQualified(w.Path)), _others) is { } o
        ? L.T($"Die Aufgabe „{o.Name}“ schreibt schon in diese Ordner (oder darüber bzw. darin). Bitte für jede Aufgabe ein eigenes Ziel wählen.",
              $"The task “{o.Name}” already writes to these folders (or above or inside them). Please choose a separate target for each task.")
        : null;

    private string? ImageTargetVolume(IReadOnlyList<VolumeChoice> now) =>
        RunOverlap.KeepVolumeId(_job.Image.Target, _job.Image.TargetVolumeId, Full(ImageTarget), VolumeIdFor(Full(ImageTarget), now), _imageTargetPicked);

    private string? TargetVolume(PairRow p, IReadOnlyList<VolumeChoice> now) =>
        RunOverlap.KeepVolumeId(p.Loaded?.Target, p.Loaded?.TargetVolumeId, Full(p.Target), VolumeIdFor(Full(p.Target), now), p.TargetPicked);

    private string? SourceVolume(PairRow p, IReadOnlyList<VolumeChoice> now) =>
        RunOverlap.KeepVolumeId(p.Loaded?.Source, p.Loaded?.SourceVolumeId, Full(p.Source), VolumeIdFor(Full(p.Source), now), p.SourcePicked);

    /// <summary>Vorhandener Sicherungsspeicher dieser Aufgabe am gewählten Ziel (ohne etwas umzubenennen), sonst null.</summary>
    private string? ExistingStore(string imageTarget, string name)
    {
        try
        {
            if (!IsValidPath(imageTarget)) return null;
            string target = Full(imageTarget);
            if (!Directory.Exists(target)) return null;
            var probe = new BackupJob { Id = _job.Id, Name = name, Kind = JobKind.Image };
            string folder = JobPaths.StoreFolder(probe, target, rename: false);
            return Repository.Exists(folder) ? folder : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsValidPath(string p)
    {
        try { return Path.IsPathFullyQualified(p.Trim()) && p.IndexOfAny(Path.GetInvalidPathChars()) < 0; }
        catch { return false; }
    }

    // Laufwerkswurzel bleibt „E:\“: „E:“ wäre der aktuelle Ordner auf E:
    private static string Full(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Trim()));

    private static string? Root(string p)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(p.Trim())); }
        catch { return null; }
    }

    /// <summary>Die fertige Aufgabe (nach erfolgreichem <see cref="Next"/>).</summary>
    public BackupJob Build()
    {
        var j = _job;
        // frisch lesen: ein erst nach dem Öffnen angesteckter Stick bliebe sonst ohne Kennung, und ein anderer mit seinem Buchstaben würde beschrieben
        var now = _machine.Volumes();
        j.Name = Name.Trim();
        j.Enabled = Enabled;
        j.BeforeCommand = BeforeCommand.Trim();
        j.AfterCommand = AfterCommand.Trim();
        j.WarnAfterDays = Math.Clamp(WarnAfterDays, 0, 365);
        j.Schedule = BuildSchedule();
        if (IsImage)
        {
            j.Kind = JobKind.Image;
            var i = j.Image;
            i.Sources = IsSystem
                ? [new ImageSource { Kind = ImageSourceKind.System, Label = Volumes.FirstOrDefault(v => v.IsSystem)?.Display ?? "Windows" }]
                : ImageSources.Where(s => s.IsChecked).Select(s => new ImageSource { Kind = ImageSourceKind.Volume, Id = s.Volume.Id, Label = s.Volume.Display }).ToList();
            i.TargetVolumeId = ImageTargetVolume(now); // braucht noch das alte Ziel
            i.Target = Full(ImageTarget);
            i.Compression = Math.Clamp(CompressionIndex, 0, 2);
            i.Encrypt = Encrypt;
            if (!Encrypt) i.ProtectedPassword = null;
            else if (Password.Length > 0) i.ProtectedPassword = SavePassword ? Dpapi.Protect(Password) : null;
            else if (!SavePassword) i.ProtectedPassword = null;
            i.VerifyAfterBackup = VerifyAfterBackup;
            i.SkipPageFiles = SkipPageFiles;
            i.SkipFolders = ImageFolders.Select(f => new ImageFolder { Path = f, VolumeId = _imageFolderVolumes.GetValueOrDefault(f), InVolume = _imageFolderInVolume.GetValueOrDefault(f) }).ToList();
            i.DeepVerifyWeeks = Math.Clamp(DeepVerifyWeeks, 0, 52);
            i.Retention = new RetentionPolicy
            {
                KeepLast = Math.Clamp(KeepLast, 0, 100), KeepDaily = Math.Clamp(KeepDaily, 0, 365), KeepWeekly = Math.Clamp(KeepWeekly, 0, 260),
                KeepMonthly = Math.Clamp(KeepMonthly, 0, 240), KeepYearly = Math.Clamp(KeepYearly, 0, 50),
            };
        }
        else
        {
            j.Kind = JobKind.Sync;
            var s = j.Sync;
            s.Pairs = Pairs.Where(p => p.Source.Trim().Length > 0).Select(p =>
            {
                string source = Full(p.Source), target = Full(p.Target);
                return new FolderPair
                {
                    Source = source, Target = target,
                    TargetVolumeId = TargetVolume(p, now),
                    SourceVolumeId = SourceVolume(p, now),
                };
            }).ToList();
            s.Mode = (SyncMode)Math.Clamp(ModeIndex, 0, 2);
            s.Compare = (CompareMethod)Math.Clamp(CompareIndex, 0, 1);
            s.Deletion = (DeletionHandling)Math.Clamp(DeletionIndex, 0, 2);
            s.VersionKeepDays = Math.Clamp(VersionKeepDays, 0, 3650);
            s.VersionKeepCount = Math.Clamp(VersionKeepCount, 0, 1000);
            s.Conflicts = (ConflictPolicy)Math.Clamp(ConflictIndex, 0, 3);
            s.DetectMoves = DetectMoves;
            s.UseShadowCopy = UseShadowCopy;
            s.VerifyCopies = VerifyCopies;
            s.CopyPermissions = CopyPermissions;
            s.MaxDeletePercent = Math.Clamp(MaxDeletePercent, 0, 100);
            s.BandwidthLimit = Math.Max(0, BandwidthMb) * (1L << 20);
            s.Filter.Exclude = Lines(ExcludeText);
            s.Filter.Include = Lines(IncludeText);
            s.Filter.ExcludeFolders = ExcludedFolders.ToList();
            s.Filter.SkipHidden = SkipHidden;
            s.Filter.SkipSystem = SkipSystem;
            s.Filter.SkipJunk = SkipJunk;
        }
        JobStore.Normalize(j);
        return j;
    }

    /// <summary>Volume-Kennung nur für Wechseldatenträger (deren Buchstabe sich ändern kann); feste Platten behalten den Pfad.</summary>
    private string? VolumeIdFor(string path, IReadOnlyList<VolumeChoice> now)
    {
        string? root = Root(path);
        if (root == null || root.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        // inzwischen abgezogen: Kennung vom Öffnen
        var v = now.Concat(Volumes).FirstOrDefault(x => x.Root.Equals(root, StringComparison.OrdinalIgnoreCase));
        return v is { IsRemovable: true } && v.Id.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase) ? v.Id : null;
    }

    private static List<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim().Trim('"')).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public sealed partial class DayToggle(string label, int dayOfWeek, bool isChecked) : ObservableObject
{
    public string Label { get; } = label;

    public int DayOfWeek { get; } = dayOfWeek;

    [ObservableProperty] private bool _isChecked = isChecked;
}

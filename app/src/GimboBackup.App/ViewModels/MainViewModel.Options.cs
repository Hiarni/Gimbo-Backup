using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GimboBackup.App.Controls;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Engine;
using GimboBackup.Core.Model;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.ViewModels;

public sealed record HistoryRow(HistoryEntry Entry)
{
    public string Time => Entry.Time.ToString(L.German ? "dd.MM. HH:mm" : "MMM dd, HH:mm", L.Culture);
    public string Drive => string.IsNullOrEmpty(Entry.Label) ? Entry.Drive : $"{Entry.Drive} {Entry.Label}";
    public string Job => Entry.Job switch
    {
        JobKind.Optimize => L.T("Optimieren", "Optimize"),
        JobKind.Defragment => L.T("Defragmentieren", "Defragment"),
        JobKind.Retrim => "TRIM",
        JobKind.BootOptimize => L.T("Startdateien", "Boot files"),
        JobKind.Consolidate => L.T("Lücken schließen", "Close gaps"),
        JobKind.MftOptimize => L.T("MFT zusammenfügen", "Join MFT"),
        JobKind.Files => L.T("Dateien zusammenfügen", "Join files"),
        JobKind.Check => L.T("Laufwerk prüfen", "Drive check"),
        _ => L.T("Analyse", "Analysis"),
    };
    /// <summary>Spalte „Fragmentierung“: vorher → nachher (leer bei TRIM, Prüfen, Fehlern und ohne Messung).</summary>
    public string FragBefore => ShowsFrag ? Fmt.Percent(Entry.FragmentationBefore) + " →" : "";

    public string FragAfter => ShowsFrag ? Fmt.Percent(Entry.FragmentationAfter) : "–";

    /// <summary>Nachher-Wert grün, wenn gut (unter 2 %), sonst gelb; ohne Messung neutral.</summary>
    public UiTone FragTone => !ShowsFrag ? UiTone.Neutral : Entry.FragmentationAfter < 0.02 ? UiTone.Ok : UiTone.Warn;

    private bool ShowsFrag => Entry.Job is not (JobKind.Retrim or JobKind.Check) && !Entry.Failed && Entry.FragMeasured;

    /// <summary>Spalte „Verschoben“: „1 639 · 57,7 GB“.</summary>
    public string Moved => Entry.FilesMoved > 0 ? $"{Fmt.Number(Entry.FilesMoved)} · {Fmt.Bytes(Entry.BytesMoved)}" : "–";

    public string DurationText => Entry.Duration > TimeSpan.Zero ? Fmt.Duration(Entry.Duration) : "–";

    /// <summary>Spalte „Hinweis“: automatisch gestartet, Prüfergebnis, Bemerkungen des Laufs.</summary>
    public string Note
    {
        get
        {
            var parts = new List<string>();
            if (Entry.Automatic) parts.Add(L.T("automatisch", "automatic"));
            if (Entry.Job == JobKind.Check && !Entry.Failed && !Entry.Cancelled && (Entry.Text.Length == 0 || IsPhrase(Entry.Text, NoProblems)))
                parts.Add(L.T(NoProblems.De, NoProblems.En));
            else if (Entry.Text.Length > 0) parts.Add(Localize(Entry.Text));
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Gehört zum Filter „Probleme“: Fehler oder gestoppt.</summary>
    public bool IsProblem => Entry.Failed || Entry.Cancelled;

    public string Outcome => Entry.Failed ? L.T("Fehler", "Error") : Entry.Cancelled ? L.T("gestoppt", "stopped") : Entry.DryRun ? L.T("Probelauf", "dry run") : L.T("fertig", "done");
    public UiTone Tone => Entry.Failed ? UiTone.Error : Entry.Cancelled ? UiTone.Warn : Entry.DryRun ? UiTone.Purple : UiTone.Ok;
    public string Detail
    {
        get
        {
            var parts = new List<string>();
            // TRIM und Prüfen ändern die Fragmentierung nicht (ältere Einträge haben dort 0 % → 0 % stehen)
            // ohne Messung vorher oder nachher (Windows-Optimierung) kein „x % → x %“
            if (Entry.Job is not (JobKind.Retrim or JobKind.Check) && !Entry.Failed && Entry.FragMeasured)
                parts.Add($"{Fmt.Percent(Entry.FragmentationBefore)} → {Fmt.Percent(Entry.FragmentationAfter)}");
            if (Entry.FilesMoved > 0)
            {
                // Einzahl/Mehrzahl: „1 Datei“, „3 Dateien“
                string files = Fmt.Number(Entry.FilesMoved) + " " + (Entry.FilesMoved == 1 ? L.T("Datei", "file") : L.T("Dateien", "files"));
                parts.Add($"{files}, {Fmt.Bytes(Entry.BytesMoved)}");
            }
            if (Entry.Duration > TimeSpan.Zero) parts.Add(Fmt.Duration(Entry.Duration));
            if (Entry.Automatic) parts.Add(L.T("automatisch", "automatic"));
            if (Entry.Job == JobKind.Check && !Entry.Failed && !Entry.Cancelled && (Entry.Text.Length == 0 || IsPhrase(Entry.Text, NoProblems)))
                parts.Add(L.T(NoProblems.De, NoProblems.En));
            else if (Entry.Text.Length > 0) parts.Add(Localize(Entry.Text));
            return string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// Zählt der Eintrag für Auswertungen der Fragmentierung (vorher → nachher)? Nicht bei TRIM und Prüfen, nicht bei
    /// abgebrochenen, fehlgeschlagenen und Probeläufen und nicht ohne Messung vorher oder nachher.
    /// </summary>
    public static bool HasFragDelta(HistoryEntry e) =>
        e.Job is not (JobKind.Retrim or JobKind.Check) && !e.Cancelled && !e.Failed && !e.DryRun && e.FragMeasured;

    // Feste Wendungen, die ältere Einträge in der damals eingestellten Sprache gespeichert haben
    private static readonly (string De, string En) NoProblems = ("Keine Probleme im Dateisystem gefunden", "No problems found in the file system");
    private static readonly (string De, string En) ViaWindows = ("über die Windows-Laufwerksoptimierung", "via the Windows drive optimizer");

    // weitere feste Wendungen ohne Zahlen darin (Texte mit Zahlen bleiben in der gespeicherten Sprache)
    private static readonly (string De, string En)[] Phrases =
    [
        ViaWindows,
        ("Wiederherstellungspunkte kaum gewachsen", "restore points barely grew"),
        ("Schonend, weil sich die Wiederherstellungspunkte nicht abfragen ließen: nur zersplitterte Dateien zusammengefügt, nichts umsortiert",
         "Gentle because restore points could not be queried: only fragmented files joined, nothing rearranged"),
    ];

    private static bool IsPhrase(string text, (string De, string En) p) => text == p.De || text == p.En;

    /// <summary>Gespeicherte feste Wendungen in der jetzt eingestellten Sprache zeigen.</summary>
    private static string Localize(string text)
    {
        foreach (var p in Phrases)
        {
            string now = L.T(p.De, p.En);
            text = text.Replace(p.De, now).Replace(p.En, now);
        }
        return text;
    }
}

/// <summary>Ein anderer Defragmentierer mit Schalter (an = darf laufen).</summary>
public sealed partial class ForeignToggle : ObservableObject
{
    private readonly Func<ForeignDefragger, bool, string?> _set;
    private bool _busy;

    public ForeignToggle(ForeignDefragger item, Func<ForeignDefragger, bool, string?> set)
    {
        Item = item;
        _set = set;
        _enabled = item.Enabled;
    }

    public ForeignDefragger Item { get; }

    public string Display => Item.Display;

    public string Kind => Item.Kind == "service" ? L.T("Dienst", "Service") : L.T("Geplante Aufgabe", "Scheduled task");

    /// <summary>Art und was der Schalter gerade bewirkt (die Windows-Laufwerksoptimierung steht unter Zeitplan, nicht in dieser Liste).</summary>
    public string Hint => Kind + " · " + (Enabled
        ? L.T("startet nach eigenem Plan", "starts on its own schedule")
        : L.T("startet nicht mehr von selbst", "no longer starts by itself"));

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _error = "";

    partial void OnEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(Hint));
        if (_busy) return;
        var err = _set(Item, value);
        if (err == null) { Error = ""; return; }
        Error = err;
        SetSilently(!value);
    }

    /// <summary>Nur die Anzeige angleichen (der Zustand wurde schon anderswo umgeschaltet), ohne schtasks ein zweites Mal.</summary>
    public void SetSilently(bool value)
    {
        _busy = true;
        Enabled = value;
        _busy = false;
    }
}

/// <summary>Ein Laufwerk zum Ankreuzen für die Automatik.</summary>
public sealed partial class AutoDriveChoice(string letter, string name, Action<AutoDriveChoice> changed) : ObservableObject
{
    public string Letter { get; } = letter;
    public string Name { get; } = name;

    [ObservableProperty] private bool _isOn;

    partial void OnIsOnChanged(bool value) => changed(this);
}

public sealed partial class MainViewModel
{
    public ObservableCollection<HistoryRow> History { get; } = new();

    public ObservableCollection<AutoDriveChoice> AutoDriveChoices { get; } = new();

    /// <summary>Design, Sprache und Start-Optionen sofort anwenden (setzt die App).</summary>
    public Action? ApplyTheme { get; set; }

    public Action? ApplyStartOptions { get; set; }

    public Func<bool, Task>? CheckUpdate { get; set; }

    public Func<Task>? InstallUpdate { get; set; }

    public Action? RestartApp { get; set; }

    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private string _scheduleStatus = "";
    [ObservableProperty] private bool _languageChanged;

    public string VersionText => "Version " + AppVersion;

    /// <summary>"1.1.0" oder "1.2.0-beta" (aus der InformationalVersion, ohne Commit-Kennung).</summary>
    public static string AppVersion =>
        (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(App).Assembly)?.InformationalVersion ?? typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?").Split('+')[0];

    // ---------------- Darstellung ----------------

    public int ThemeIndex
    {
        get => (int)Settings.Theme;
        set
        {
            Settings.Theme = (ThemeChoice)Math.Clamp(value, 0, 2);
            Settings.Save();
            ApplyTheme?.Invoke();
            OnPropertyChanged();
        }
    }

    public int LanguageIndex
    {
        get => (int)Settings.Language;
        set
        {
            if ((int)Settings.Language == value) return;
            Settings.Language = (UiLanguage)Math.Clamp(value, 0, 2);
            Settings.Save();
            LanguageChanged = true;
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void Restart() => RestartApp?.Invoke();

    // ---------------- Start und Infobereich ----------------

    public bool StartWithWindows
    {
        get => Settings.StartWithWindows;
        set { Settings.StartWithWindows = value; Settings.Save(); ApplyStartOptions?.Invoke(); OnPropertyChanged(); }
    }

    public bool StartMinimized
    {
        get => Settings.StartMinimized;
        set { Settings.StartMinimized = value; Settings.Save(); ApplyStartOptions?.Invoke(); OnPropertyChanged(); }
    }

    public bool CloseToTray
    {
        get => Settings.CloseToTray;
        set { Settings.CloseToTray = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool TrayIcon
    {
        get => Settings.TrayIcon;
        set { Settings.TrayIcon = value; Settings.Save(); ApplyStartOptions?.Invoke(); OnPropertyChanged(); }
    }

    /// <summary>Gespeicherte Danach-Aktion (Einstellungen; gilt für Zeitplan-Läufe und wenn für den Durchgang nichts gewählt ist).</summary>
    public int AfterRunIndex
    {
        get => (int)Settings.After;
        set
        {
            Settings.After = (AfterRunAction)Math.Clamp(value, 0, 4);
            Settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(AfterThisRunIndex));
        }
    }

    /// <summary>
    /// Danach-Aktion nur für den laufenden Durchgang (Leiste „Danach:“, Infobereich); zeigt ohne eigene Wahl die gespeicherte.
    /// Wird mit dem Ende des Durchgangs vergessen, ändert die Einstellung nicht.
    /// </summary>
    public int AfterThisRunIndex
    {
        get => (int)(AfterThisRun ?? AfterDefault);
        set => AfterThisRun = (AfterRunAction)Math.Clamp(value, 0, 4);
    }

    /// <summary>
    /// Pfadliste aus einem Textfeld (eine Angabe je Zeile) einheitlich machen: ohne Anführungszeichen, „\“ statt „/“, ohne
    /// abschließenden „\“ (außer bei Mustern mit * oder ? und bei der Laufwerkswurzel „D:\“), ohne Doppelte. So zeigt die
    /// Oberfläche dieselbe Form, die auch wirkt.
    /// </summary>
    public static List<string> NormalizePaths(string text)
    {
        var list = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            string p = raw.Trim().Trim('"').Trim().Replace('/', '\\');
            if (!(p.Contains('*') || p.Contains('?'))) p = p.TrimEnd('\\');
            if (p.Length == 2 && p[1] == ':') p += "\\";
            if (p.Length == 0 || list.Contains(p, StringComparer.OrdinalIgnoreCase)) continue;
            list.Add(p);
        }
        return list;
    }

    public string ExclusionsText
    {
        get => string.Join(Environment.NewLine, Settings.Exclusions);
        set
        {
            // immer speichern, auch während ein Laufwerk arbeitet: laufende Läufe arbeiten mit ihrer eigenen Kopie
            var list = NormalizePaths(value);
            if (!list.SequenceEqual(Settings.Exclusions))
            {
                Settings.Exclusions = list;
                Settings.Save();
                Reclassify();
            }
            // vereinheitlichte Form zeigen
            if (value.ReplaceLineEndings() != ExclusionsText.ReplaceLineEndings()) OnPropertyChanged();
        }
    }

    /// <summary>
    /// Ausschlüsse oder schnelle Ordner geändert: eingelesene Laufwerke vor ihrem nächsten Lauf im Speicher neu einordnen.
    /// Kein neues Einlesen (die Kennzeichen hängen nur an den Pfaden), kein Wecken schlafender Platten; ein laufender Lauf
    /// bleibt beim alten Stand, die neuen Ausschlüsse gelten ab dem nächsten.
    /// </summary>
    private void Reclassify()
    {
        foreach (var d in Drives) d.NeedsReclassify = true;
    }

    public string FastFoldersText
    {
        get => string.Join(Environment.NewLine, Settings.FastFolders);
        set
        {
            var list = NormalizePaths(value);
            if (!list.SequenceEqual(Settings.FastFolders))
            {
                Settings.FastFolders = list;
                Settings.Save();
                Reclassify();
            }
            if (value.ReplaceLineEndings() != FastFoldersText.ReplaceLineEndings()) OnPropertyChanged();
        }
    }

    /// <summary>Ordner zu den schnellen Ordnern (aus der Karte).</summary>
    public void AddFastFolder(string folder)
    {
        if (Settings.FastFolders.Any(f => f.TrimEnd('\\').Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return;
        FastFoldersText = string.Join(Environment.NewLine, Settings.FastFolders.Append(folder));
        OnPropertyChanged(nameof(FastFoldersText));
    }

    /// <summary>Pfad ausschließen (aus der Karte).</summary>
    public void AddExclusion(string path)
    {
        if (Settings.Exclusions.Any(f => f.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        ExclusionsText = string.Join(Environment.NewLine, Settings.Exclusions.Append(path));
        OnPropertyChanged(nameof(ExclusionsText));
    }

    /// <summary>
    /// Ab welcher Größe eine Datei als groß gilt. Ändert die Kennzeichen der schon eingelesenen Laufwerke gleich mit (Karte,
    /// Legende und nächste Optimierung), ohne neu einzulesen. Nicht während eines Laufs, der arbeitet mit diesen Kennzeichen.
    /// </summary>
    public int LargeFileMb
    {
        get => Settings.LargeFileMb;
        set
        {
            int v = Math.Clamp(value, 1, 1024 * 1024);
            if (v != Settings.LargeFileMb && Drives.Any(d => d.IsWorking))
            {
                Dialog.Info(L.T("„Große Dateien ab“ lässt sich während eines Laufs nicht ändern.", "“Large files from” cannot be changed during a run."));
                v = Settings.LargeFileMb;
            }
            if (v != Settings.LargeFileMb)
            {
                Settings.LargeFileMb = v;
                Settings.Save();
                ApplyLargeFiles();
            }
            // nach dem laufenden Binding-Update melden, damit das Feld den Wert zeigt, der wirklich gilt
            if (System.Windows.Application.Current?.Dispatcher is { } disp)
                disp.BeginInvoke(() => OnPropertyChanged(nameof(LargeFileMb)));
            else
                OnPropertyChanged();
        }
    }

    /// <summary>Kennzeichen „groß“ in allen eingelesenen Modellen nach der neuen Grenze setzen (wie Classifier.Apply).</summary>
    private void ApplyLargeFiles()
    {
        foreach (var d in Drives)
        {
            if (d.Model is not { } m || d.IsWorking) continue;
            // über das Modell (sperrt selbst), damit die Karte die Farbe nachzieht
            Classifier.ApplyLarge(m, Settings.ForDrive(d.Letter));
        }
        if (Selected?.Model != null) RefreshSelected();
    }

    public bool ExplorerMenuEnabled
    {
        get => Settings.ExplorerMenu;
        set
        {
            if (Settings.ExplorerMenu == value) return;
            // erst in Windows eintragen, nur bei Erfolg merken; sonst springt der Schalter zurück
            string? err = !Demo && ExePath.Length > 0 ? ExplorerMenu.Set(value, ExePath) : null;
            if (err == null)
            {
                Settings.ExplorerMenu = value;
                Settings.Save();
                OnPropertyChanged();
                return;
            }
            Dialog.Info(L.T("Kontextmenü nicht änderbar: ", "Could not change the context menu: ") + err, DialogKind.Warning);
            // nach dem laufenden Binding-Update melden, damit der Schalter den alten Wert sicher übernimmt
            if (System.Windows.Application.Current?.Dispatcher is { } disp)
                disp.BeginInvoke(() => OnPropertyChanged(nameof(ExplorerMenuEnabled)));
            else
                OnPropertyChanged();
        }
    }

    /// <summary>Pfad der EXE (von der App gesetzt).</summary>
    public string ExePath { get; set; } = "";

    // ---------------- Leistung ----------------

    public int ProcessPriorityIndex
    {
        get => Math.Clamp(Settings.ProcessPriority, 0, 3);
        set
        {
            Settings.ProcessPriority = Math.Clamp(value, 0, 3);
            Settings.Save();
            ApplyProcessPriority(Settings);
            OnPropertyChanged();
        }
    }

    public static void ApplyProcessPriority(AppSettings s)
    {
        try
        {
            System.Diagnostics.Process.GetCurrentProcess().PriorityClass = s.ProcessPriority switch
            {
                0 => System.Diagnostics.ProcessPriorityClass.Idle,
                1 => System.Diagnostics.ProcessPriorityClass.BelowNormal,
                3 => System.Diagnostics.ProcessPriorityClass.AboveNormal,
                _ => System.Diagnostics.ProcessPriorityClass.Normal,
            };
        }
        catch
        {
            // nicht kritisch
        }
    }

    // ---------------- Andere Defragmentierer ----------------

    public ObservableCollection<ForeignToggle> Others { get; } = new();

    [ObservableProperty] private bool _othersLoading;
    [ObservableProperty] private string _othersStatus = "";

    public async Task LoadOthersAsync()
    {
        if (OthersLoading) return;
        OthersLoading = true;
        OthersStatus = L.T("Suche nach Defragmentier-Aufgaben …", "Looking for defragmentation tasks …");
        List<ForeignDefragger> found;
        if (Demo)
        {
            await Task.Delay(300);
            found = [new ForeignDefragger("task", SystemTools.WindowsDefragTask, L.T("Windows: Laufwerke optimieren (Zeitplan)", "Windows: Optimize drives (schedule)"), true),
                     new ForeignDefragger("task", @"\Beispiel Defrag\Täglich", @"Beispiel Defrag\Täglich", true)];
        }
        else
        {
            // schtasks im Hintergrund, damit die Seite beim Öffnen nicht hängt
            bool? winOn;
            (found, winOn) = await Task.Run(() =>
            {
                var list = SystemTools.FindOthers();
                return (list, list.Any(f => f.IsWindows) ? null : SystemTools.WindowsDefragEnabled());
            });
            if (winOn is { } on)
                found.Insert(0, new ForeignDefragger("task", SystemTools.WindowsDefragTask, L.T("Windows: Laufwerke optimieren (Zeitplan)", "Windows: Optimize drives (schedule)"), on));
        }
        // die Windows-Laufwerksoptimierung hat ihren Schalter unter Zeitplan (Text hängt an Gimbos Automatik)
        var winItem = found.FirstOrDefault(f => f.IsWindows);
        if (winItem != null && _winDefragChanged == 0 && _winDefrag != winItem.Enabled)
        {
            _winDefrag = winItem.Enabled;
            OnPropertyChanged(nameof(WindowsDefragOn));
        }
        found.RemoveAll(f => f.IsWindows);
        Others.Clear();
        foreach (var f in found) Others.Add(new ForeignToggle(f, SetForeign));
        OthersStatus = found.Count == 0 ? L.T("Keine anderen Defragmentierer gefunden.", "No other defragmenters found.") : "";
        OthersLoading = false;
        _ = LoadSystemStateAsync();
    }

    private string? SetForeign(ForeignDefragger f, bool enabled)
    {
        string? err;
        if (Demo) err = null;
        else if (f.Kind == "service")
        {
            // Starttyp von vor dem Abschalten merken (in den Einstellungen, übersteht also auch einen Neustart), damit der Dienst
            // beim Wiedereinschalten wieder so startet wie vorher statt nur noch manuell
            var saved = Settings.ForeignServiceStart;
            string? before;
            lock (saved) before = saved.GetValueOrDefault(f.Name);
            if (!enabled && SystemTools.ServiceStartType(f.Name) is { } st && st != "disabled")
            {
                lock (saved) saved[f.Name] = st;
                Settings.Save();
                before = st;
            }
            err = SystemTools.SetService(f.Name, enabled, enabled ? before : null);
            if (err == null && enabled && before != null)
            {
                lock (saved) saved.Remove(f.Name);
                Settings.Save();
            }
        }
        else err = SystemTools.SetTask(f.Name, enabled);
        if (err == null && f.IsWindows)
        {
            // derselbe Schalter steht auch auf der Seite Zeitplan
            _winDefrag = enabled;
            _winDefragChanged++;
            OnPropertyChanged(nameof(WindowsDefragOn));
        }
        return err;
    }

    private bool _loadingSystem;

    /// <summary>
    /// Zustand von Windows (geplante Laufwerksoptimierung, MFT-Reserve) im Hintergrund lesen; schtasks und fsutil sollen die
    /// Oberfläche nicht anhalten. Aktualisiert nur die Anzeige, schaltet nichts um.
    /// </summary>
    private async Task LoadSystemStateAsync()
    {
        if (Demo || _loadingSystem) return;
        _loadingSystem = true;
        try
        {
            int changed = _winDefragChanged;
            var (win, zone) = await Task.Run(() => (SystemTools.WindowsDefragEnabled(), SystemTools.MftZone()));
            // inzwischen vom Nutzer umgeschaltet: dessen Stand gilt
            if (win is { } w && changed == _winDefragChanged && _winDefrag != w)
            {
                _winDefrag = w;
                OnPropertyChanged(nameof(WindowsDefragOn));
                foreach (var o in Others.Where(o => o.Item.IsWindows)) o.SetSilently(w);
            }
            if (zone is { } z && _mftZone == null)
            {
                _mftZone = Math.Clamp(z, 1, 4);
                OnPropertyChanged(nameof(MftZoneIndex));
                OnPropertyChanged(nameof(MftZoneUi));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex); // nur Anzeige
        }
        finally
        {
            _loadingSystem = false;
        }
    }

    public int MftZoneIndex
    {
        // ohne Prozessstart: der echte Wert kommt aus LoadSystemStateAsync
        get => _mftZone ?? 1;
        set
        {
            int v = Math.Clamp(value, 1, 4);
            if (_mftZone == v) return;
            int? old = _mftZone;
            _mftZone = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MftZoneUi));
            _ = ApplyMftZoneAsync(v, old);
        }
    }

    /// <summary>MFT-Reserve in Windows setzen (fsutil im Hintergrund); scheitert es, springt die Auswahl zurück.</summary>
    private async Task ApplyMftZoneAsync(int v, int? old)
    {
        string? err = null;
        if (!Demo)
        {
            await _systemGate.WaitAsync();
            try { err = await Task.Run(() => SystemTools.SetMftZone(v)); }
            catch (Exception ex) { err = ex.Message; }
            finally { _systemGate.Release(); }
        }
        if (err == null)
        {
            MftZoneNote = MftZoneExplain + " " + L.T("Geändert: gilt nach dem nächsten Neustart von Windows.", "Changed: applies after the next Windows restart.");
            return;
        }
        Dialog.Info(err, DialogKind.Warning);
        if (_mftZone != v) return; // inzwischen anders gewählt
        _mftZone = old;
        OnPropertyChanged(nameof(MftZoneIndex));
        OnPropertyChanged(nameof(MftZoneUi));
    }

    /// <summary>fsutil und schtasks zum Umschalten nacheinander (sonst kann ein älterer Wunsch einen neueren überholen).</summary>
    private readonly SemaphoreSlim _systemGate = new(1, 1);

    private int? _mftZone;

    [ObservableProperty] private string _mftZoneNote = MftZoneExplain;

    private static string MftZoneExplain => L.T(
        "Platz, den Windows auf jedem Laufwerk für das Wachsen seines Inhaltsverzeichnisses (MFT) freihält. Mehr Reserve hilft nur bei sehr vielen Dateien.",
        "Space Windows keeps free on every drive for its file index (MFT) to grow. More reserve only helps with very many files.");

    /// <summary>Für die Auswahlliste: 0 = etwa 200 MB (Standard) … 3 = etwa 800 MB (MFT plus Reserve beim Einbinden).</summary>
    public int MftZoneUi
    {
        get => MftZoneIndex - 1;
        set => MftZoneIndex = value + 1;
    }

    /// <summary>Geplante Laufwerksoptimierung von Windows an/aus (null = unbekannt).</summary>
    public bool WindowsDefragOn
    {
        // ohne Prozessstart: der echte Stand kommt aus LoadSystemStateAsync
        get => _winDefrag ?? true;
        set
        {
            _winDefrag = value;
            int seq = ++_winDefragChanged;
            OnPropertyChanged();
            // die Anzeige unter „Andere Defragmentierer“ angleichen, ohne schtasks ein zweites Mal
            foreach (var o in Others.Where(o => o.Item.IsWindows)) o.SetSilently(value);
            if (!Demo) _ = ApplyWindowsDefragAsync(value, seq);
        }
    }

    /// <summary>Windows-Laufwerksoptimierung umschalten (schtasks im Hintergrund); scheitert es, springt der Schalter zurück.</summary>
    private async Task ApplyWindowsDefragAsync(bool on, int seq)
    {
        string? err;
        await _systemGate.WaitAsync();
        try { err = await Task.Run(() => SystemTools.SetTask(SystemTools.WindowsDefragTask, on)); }
        catch (Exception ex) { err = ex.Message; }
        finally { _systemGate.Release(); }
        if (err == null) return;
        Dialog.Info(err, DialogKind.Warning);
        if (seq != _winDefragChanged) return; // inzwischen erneut umgeschaltet: dessen Stand gilt
        _winDefrag = !on;
        OnPropertyChanged(nameof(WindowsDefragOn));
        foreach (var o in Others.Where(o => o.Item.IsWindows)) o.SetSilently(!on);
    }

    private bool? _winDefrag;

    // zählt Umschaltungen durch den Nutzer, damit ein langsames Nachlesen sie nicht überschreibt
    private int _winDefragChanged;

    /// <summary>Pflegt Gimbo selbst automatisch (Zeitplan oder Leerlauf)?</summary>
    private bool GimboAutomatic => Settings.ScheduleEnabled || Settings.IdleAutomation;

    /// <summary>Wort neben dem Schalter der Windows-Laufwerksoptimierung.</summary>
    public string WindowsDefragState => WindowsDefragOn ? L.T("läuft", "running") : L.T("abgeschaltet", "turned off");

    /// <summary>Beschreibung der Windows-Laufwerksoptimierung, passend zum Zustand von Windows und Gimbos Automatik.</summary>
    public string WindowsDefragHint => (WindowsDefragOn, GimboAutomatic) switch
    {
        (true, true) => L.T("Im Moment pflegen Windows und Gimbo beide. Abschalten, damit nicht doppelt geschrieben wird; Gimbo erledigt dann auch TRIM für SSDs. Wieder einschalten geht jederzeit.",
                            "Right now Windows and Gimbo both maintain your drives. Turn it off so nothing is written twice; Gimbo then also handles TRIM for SSDs. You can turn it back on any time."),
        (true, false) => L.T("Im Moment pflegt nur Windows. Das passt, solange du Gimbo nur von Hand nutzt. Schaltest du oben den Zeitplan oder unten den Leerlauf ein, kannst du Windows hier abschalten.",
                             "Right now only Windows maintains your drives. That is fine as long as you use Gimbo by hand. Once you turn on the schedule above or idle maintenance below, you can turn Windows off here."),
        (false, true) => Settings.AutoTrimSsd
            ? L.T("Gimbo pflegt allein: HDDs optimieren, SSDs per TRIM. Wieder einschalten geht jederzeit.",
                  "Gimbo maintains your drives on its own: optimizing HDDs, TRIM for SSDs. You can turn it back on any time.")
            : L.T("Gimbo pflegt allein, aber nur die HDDs. Wieder einschalten geht jederzeit.",
                  "Gimbo maintains your drives on its own, but only the HDDs. You can turn it back on any time."),
        (false, false) => L.T("Windows pflegt deine Laufwerke nicht mehr nach eigenem Plan. Wieder einschalten geht jederzeit.",
                              "Windows no longer maintains your drives on its own schedule. You can turn it back on any time."),
    };

    /// <summary>Warnung, wenn niemand mehr automatisch pflegt (sonst leer, dann ist die Leiste ausgeblendet).</summary>
    public string MaintenanceGapText => WindowsDefragOn ? ""
        : !GimboAutomatic
            ? L.T("Kein Laufwerk wird mehr automatisch gepflegt. Schalte den Zeitplan oder den Leerlauf von Gimbo ein, oder die Windows-Laufwerksoptimierung wieder an.",
                  "No drive is maintained automatically any more. Turn on Gimbo's schedule or idle maintenance, or turn the Windows drive optimizer back on.")
            : !Settings.AutoTrimSsd
                ? L.T("SSDs bekommen kein regelmäßiges TRIM mehr. Unter „Was die Automatik tut“ „SSDs per TRIM pflegen“ einschalten.",
                      "SSDs no longer get regular TRIM. Turn on “Maintain SSDs with TRIM” under “What automation does”.")
                : "";

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // Text und Warnung zur Windows-Laufwerksoptimierung hängen auch an Gimbos eigener Automatik
        if (e.PropertyName is nameof(WindowsDefragOn) or nameof(ScheduleEnabled) or nameof(IdleAutomation) or nameof(AutoTrimSsd))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(WindowsDefragState)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(WindowsDefragHint)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(MaintenanceGapText)));
        }
    }

    // ---------------- Zeitplan ----------------

    public bool ScheduleEnabled
    {
        get => Settings.ScheduleEnabled;
        set { Settings.ScheduleEnabled = value; OnPropertyChanged(); SaveSchedule(); }
    }

    public int ScheduleFrequencyIndex
    {
        get => (int)Settings.ScheduleFrequency;
        set
        {
            Settings.ScheduleFrequency = (ScheduleFrequency)Math.Clamp(value, 0, 2);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsWeekly));
            OnPropertyChanged(nameof(IsMonthly));
            SaveSchedule();
        }
    }

    public bool IsWeekly => Settings.ScheduleFrequency == ScheduleFrequency.Weekly;

    public bool IsMonthly => Settings.ScheduleFrequency == ScheduleFrequency.Monthly;

    public string ScheduleTime
    {
        get => Settings.ScheduleTime;
        set
        {
            if (!TimeOnly.TryParse(value, L.Culture, out var t)) { OnPropertyChanged(); return; }
            Settings.ScheduleTime = t.ToString("HH:mm");
            OnPropertyChanged();
            SaveSchedule();
        }
    }

    public int ScheduleMonthDay
    {
        get => Settings.ScheduleMonthDay;
        set { Settings.ScheduleMonthDay = Math.Clamp(value, 1, 28); OnPropertyChanged(); SaveSchedule(); }
    }

    // Wochentage Mo…So (Windows: 0 = Sonntag)
    public bool Mon { get => Day(1); set => SetDay(1, value); }
    public bool Tue { get => Day(2); set => SetDay(2, value); }
    public bool Wed { get => Day(3); set => SetDay(3, value); }
    public bool Thu { get => Day(4); set => SetDay(4, value); }
    public bool Fri { get => Day(5); set => SetDay(5, value); }
    public bool Sat { get => Day(6); set => SetDay(6, value); }
    public bool Sun { get => Day(0); set => SetDay(0, value); }

    private bool Day(int d) => Settings.ScheduleDays.Contains(d);

    private void SetDay(int d, bool on)
    {
        if (on && !Settings.ScheduleDays.Contains(d)) Settings.ScheduleDays.Add(d);
        if (!on) Settings.ScheduleDays.Remove(d);
        if (Settings.ScheduleDays.Count == 0) Settings.ScheduleDays.Add(d); // mindestens ein Tag
        OnPropertyChanged(nameof(Mon)); OnPropertyChanged(nameof(Tue)); OnPropertyChanged(nameof(Wed)); OnPropertyChanged(nameof(Thu));
        OnPropertyChanged(nameof(Fri)); OnPropertyChanged(nameof(Sat)); OnPropertyChanged(nameof(Sun));
        SaveSchedule();
    }

    public double AutoMinFragmentation
    {
        get => Settings.AutoMinFragmentation;
        set { Settings.AutoMinFragmentation = Math.Clamp(value, 0, 50); Settings.Save(); OnPropertyChanged(); }
    }

    /// <summary>Automatik pflegt auch Laufwerke mit auffälligen (nicht kritischen) Gesundheitswerten.</summary>
    public bool AutoDespiteHealthWarning
    {
        get => Settings.AutoDespiteHealthWarning;
        set { Settings.AutoDespiteHealthWarning = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool AutoTrimSsd
    {
        get => Settings.AutoTrimSsd;
        set { Settings.AutoTrimSsd = value; Settings.Save(); OnPropertyChanged(); }
    }

    public bool IdleAutomation
    {
        get => Settings.IdleAutomation;
        set { Settings.IdleAutomation = value; Settings.Save(); OnPropertyChanged(); }
    }

    public int IdleMinutes
    {
        get => Settings.IdleMinutes;
        set { Settings.IdleMinutes = Math.Clamp(value, 1, 240); Settings.Save(); OnPropertyChanged(); }
    }

    public string LastAutoRunText => Settings.LastAutoRun == default
        ? L.T("noch nie", "never")
        : Settings.LastAutoRun.ToString(L.German ? "dd.MM.yyyy HH:mm" : "MMM dd, yyyy HH:mm", L.Culture);

    // Eintragen in die Aufgabenplanung: nacheinander, nur der neueste Stand wird eingetragen und angezeigt
    private int _scheduleSeq;
    private bool _scheduleFailed;
    private readonly SemaphoreSlim _scheduleGate = new(1, 1);

    private static string DemoScheduleText => L.T("Vorführung: Der Zeitplan wird nicht in Windows eingetragen.", "Demo: the schedule is not registered with Windows.");

    private static string RegisteredText(string next) =>
        L.T("In der Windows-Aufgabenplanung eingetragen. Nächster Lauf: ", "Registered with Windows Task Scheduler. Next run: ") + next;

    /// <summary>
    /// Zeitplan speichern und in Windows eintragen. schtasks läuft im Hintergrund (sonst hängt die Oberfläche bei jedem Klick
    /// auf einen Wochentag); schnelle Klicks hintereinander tragen nur den letzten Stand ein.
    /// </summary>
    private async void SaveSchedule()
    {
        Settings.Save();
        if (Demo)
        {
            ScheduleStatus = Settings.ScheduleEnabled ? DemoScheduleText : "";
            return;
        }
        int seq = ++_scheduleSeq;
        await _scheduleGate.WaitAsync();
        try
        {
            if (seq != _scheduleSeq) return; // ein neuerer Stand wartet schon und wird gleich eingetragen
            // Kopie der Zeitplan-Werte, damit weitere Klicks den laufenden Eintrag nicht mittendrin ändern
            var snap = ScheduleSnapshot();
            string exe = App.ExePath;
            var (err, next) = await Task.Run(() =>
            {
                var e = WindowsTasks.SetSchedule(snap, exe);
                return (e, e == null && snap.ScheduleEnabled ? WindowsTasks.NextRun(WindowsTasks.ScheduleName) : "");
            });
            _scheduleFailed = err != null;
            if (seq != _scheduleSeq) return;
            ScheduleStatus = err != null
                ? L.T("Zeitplan konnte nicht eingetragen werden: ", "Could not register the schedule: ") + err
                : snap.ScheduleEnabled ? RegisteredText(next) : "";
        }
        catch (Exception ex)
        {
            _scheduleFailed = true;
            ScheduleStatus = L.T("Zeitplan konnte nicht eingetragen werden: ", "Could not register the schedule: ") + ex.Message;
        }
        finally
        {
            _scheduleGate.Release();
        }
    }

    private AppSettings ScheduleSnapshot() => new()
    {
        ScheduleEnabled = Settings.ScheduleEnabled,
        ScheduleFrequency = Settings.ScheduleFrequency,
        ScheduleTime = Settings.ScheduleTime,
        ScheduleMonthDay = Settings.ScheduleMonthDay,
        ScheduleDays = Settings.ScheduleDays.ToList(),
    };

    /// <summary>
    /// Die Windows-Aufgabe mit den Einstellungen abgleichen und bei Abweichung neu eintragen (z. B. noch täglich und zur ersten
    /// Uhrzeit, obwohl „monatlich“ eingestellt ist, oder ein alter Programmpfad). Läuft im Hintergrund, beim Start und nach
    /// einem nicht fälligen Start der Aufgabe.
    /// </summary>
    public async Task VerifyScheduleAsync()
    {
        // unlesbare Einstellungen: der Abgleich mit Standardwerten (Zeitplan aus) würde die Aufgabe des Nutzers löschen
        if (Demo || Settings.LoadFailed) return;
        await _scheduleGate.WaitAsync();
        try
        {
            var snap = ScheduleSnapshot();
            string exe = App.ExePath;
            var (fixedIt, err) = await Task.Run(() => (ScheduleCheck.Repair(snap, exe, out var e), e));
            if (err != null)
            {
                _scheduleFailed = true;
                ScheduleStatus = L.T("Zeitplan konnte nicht eingetragen werden: ", "Could not register the schedule: ") + err;
            }
            else if (fixedIt && snap.ScheduleEnabled)
            {
                string next = await Task.Run(() => WindowsTasks.NextRun(WindowsTasks.ScheduleName));
                ScheduleStatus = L.T("Die Windows-Aufgabe passte nicht mehr zum Zeitplan und wurde neu eingetragen. Nächster Lauf: ",
                                     "The Windows task no longer matched the schedule and was registered again. Next run: ") + next;
            }
        }
        catch
        {
            // nur eine Absicherung; der eingetragene Zeitplan bleibt wie er ist
        }
        finally
        {
            _scheduleGate.Release();
        }
    }

    /// <summary>Hinweis zum Zeitplan und letzten automatischen Lauf auffrischen, ohne etwas neu in Windows einzutragen.</summary>
    private async Task RefreshScheduleStatusAsync()
    {
        OnPropertyChanged(nameof(LastAutoRunText));
        if (Demo)
        {
            ScheduleStatus = Settings.ScheduleEnabled ? DemoScheduleText : "";
            return;
        }
        // ohne Zeitplan oder nach einem gescheiterten Eintragen bleibt der Hinweis, wie er ist
        if (!Settings.ScheduleEnabled || _scheduleFailed) return;
        int seq = _scheduleSeq;
        string next;
        try { next = await Task.Run(() => WindowsTasks.NextRun(WindowsTasks.ScheduleName)); }
        catch (Exception ex) { Debug.WriteLine(ex); return; }
        // inzwischen neu eingetragen oder ausgeschaltet: der neuere Hinweis gilt
        if (seq != _scheduleSeq || !Settings.ScheduleEnabled || next.Length == 0) return;
        ScheduleStatus = RegisteredText(next);
    }

    private bool _loadingAuto;

    public void LoadAutoDrives()
    {
        _loadingAuto = true;
        AutoDriveChoices.Clear();
        foreach (var d in Drives.Where(d => d.Supported))
        {
            var c = new AutoDriveChoice(d.Letter, d.Name + " · " + d.Info.MediaText, SaveAutoDrives);
            // Wechseldatenträger nur, wenn ausdrücklich angehakt (bei „alle“ zählen sie nicht): so zeigen, wie es wirkt
            c.IsOn = AutoPlan.Includes(Settings, d.Letter) && AutoRemovableOk(d);
            AutoDriveChoices.Add(c);
        }
        _loadingAuto = false;
        // beim Öffnen der Seite Zeitplan: nächster Lauf, letzter Lauf und Schalter der Windows-Optimierung aktuell zeigen
        _ = RefreshScheduleStatusAsync();
        _ = LoadSystemStateAsync();
    }

    private void SaveAutoDrives(AutoDriveChoice changed)
    {
        if (_loadingAuto || AutoDriveChoices.Count == 0) return;
        var on = AutoDriveChoices.Where(c => c.IsOn).Select(c => c.Letter).ToList();
        if (on.Count == 0)
        {
            // keins angekreuzt hieße gespeichert „alle Laufwerke“ (leere Liste): den letzten Haken stehen lassen, nichts speichern
            void Undo()
            {
                _loadingAuto = true;
                changed.IsOn = true;
                _loadingAuto = false;
                Dialog.Info(L.T("Mindestens ein Laufwerk muss gewählt bleiben. Für gar keine Automatik den Zeitplan und die Pflege im Leerlauf ausschalten.",
                                "At least one drive must stay selected. For no automation at all, turn off the schedule and idle maintenance."));
            }
            // nach dem laufenden Binding-Update, damit das Kästchen den Haken sicher wieder zeigt
            if (System.Windows.Application.Current?.Dispatcher is { } disp) disp.BeginInvoke(Undo);
            else Undo();
            return;
        }
        // alle angehakt heißt gespeichert „alle“ (leere Liste, auch künftige Laufwerke); ein angehakter Wechseldatenträger
        // braucht aber die ausdrückliche Liste, sonst würde er still wieder übergangen
        bool removableOn = AutoDriveChoices.Any(c => c.IsOn && Drives.Any(d => d.Letter == c.Letter && d.Info.Removable));
        Settings.AutoDrives = on.Count == AutoDriveChoices.Count && !removableOn ? new() : on;
        Settings.Save();
    }

    // RunAutomaticAsync meldet den neuen Zeitpunkt selbst (LastAutoRunText)
    [RelayCommand]
    private Task RunAutomaticNowAsync() => RunAutomaticAsync("manual");

    // ---------------- Verlauf ----------------

    /// <summary>Gezeigter Zeitraum im Verlauf: alle, 7, 30, 90 oder 365 Tage.</summary>
    [ObservableProperty] private int _historyRangeIndex;

    partial void OnHistoryRangeIndexChanged(int value) => LoadHistory();

    private static readonly int[] HistoryRanges = [0, 7, 30, 90, 365];

    /// <summary>Text, wenn die Liste leer ist: noch nie gelaufen oder nur im gewählten Zeitraum nichts.</summary>
    [ObservableProperty] private string _historyEmptyText = "";

    /// <summary>Neuester Lauf unabhängig vom gewählten Zeitraum des Verlaufs (für den Infobereich).</summary>
    public HistoryRow? LastRun { get; private set; }

    /// <summary>Schnellfilter im Verlauf: 0 alle, 1 nur automatische Läufe, 2 nur Probleme (Fehler, gestoppt).</summary>
    [ObservableProperty] private int _historyKindIndex;

    partial void OnHistoryKindIndexChanged(int value) => LoadHistory();

    /// <summary>Laufwerksfilter im Verlauf: Eintrag 0 „Alle Laufwerke“, danach jeder Laufwerksbuchstabe aus dem Verlauf.</summary>
    public ObservableCollection<string> HistoryDriveOptions { get; } = new();

    [ObservableProperty] private int _historyDriveIndex;

    partial void OnHistoryDriveIndexChanged(int value)
    {
        if (!_loadingHistory) LoadHistory();
    }

    private bool _loadingHistory;

    public void LoadHistory()
    {
        RunHistory.Prune();
        var all = RunHistory.Load();
        int days = HistoryRanges[Math.Clamp(HistoryRangeIndex, 0, HistoryRanges.Length - 1)];
        var since = days > 0 ? DateTime.Now.AddDays(-days) : DateTime.MinValue;
        // Laufwerksauswahl neu aufbauen, die gewählte behalten (gibt es sie nicht mehr: alle)
        string? drive = HistoryDriveIndex > 0 && HistoryDriveIndex < HistoryDriveOptions.Count ? HistoryDriveOptions[HistoryDriveIndex] : null;
        _loadingHistory = true;
        try
        {
            var letters = all.Select(e => e.Drive).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            HistoryDriveOptions.Clear();
            HistoryDriveOptions.Add(L.T("Alle Laufwerke", "All drives"));
            foreach (var l in letters) HistoryDriveOptions.Add(l);
            int idx = drive == null ? 0 : HistoryDriveOptions.IndexOf(drive);
            HistoryDriveIndex = idx < 0 ? 0 : idx;
            // ComboBox setzt beim Leeren der Liste die Auswahl auf -1: Bindung neu melden
            OnPropertyChanged(nameof(HistoryDriveIndex));
            if (idx < 0) drive = null;
        }
        finally
        {
            _loadingHistory = false;
        }
        History.Clear();
        // ohne Obergrenze: der Verlauf hat höchstens 500 Einträge und die Liste virtualisiert, so fehlt nichts stillschweigend
        foreach (var e in all.Where(e => e.Time >= since))
        {
            if (drive != null && !string.Equals(e.Drive, drive, StringComparison.OrdinalIgnoreCase)) continue;
            var row = new HistoryRow(e);
            if (HistoryKindIndex == 1 && !e.Automatic) continue;
            if (HistoryKindIndex == 2 && !row.IsProblem) continue;
            History.Add(row);
        }
        LastRun = all.Count > 0 ? new HistoryRow(all[0]) : null;
        bool filtered = drive != null || HistoryKindIndex != 0;
        HistoryEmptyText = all.Count == 0 ? L.T("Noch keine Läufe", "No runs yet")
            : filtered ? L.T("Keine passenden Läufe", "No matching runs")
            : L.T("Keine Läufe in diesem Zeitraum", "No runs in this period");
    }

    [RelayCommand]
    private void ClearHistory()
    {
        if (!Dialog.Ask(L.T("Den ganzen Verlauf löschen?", "Delete the whole history?"), DialogKind.Question, defaultNo: true)) return;
        RunHistory.Clear();
        LoadHistory();
    }

    // ---------------- Update ----------------

    [RelayCommand]
    private async Task CheckUpdateNowAsync()
    {
        if (CheckUpdate != null) await CheckUpdate(true);
    }

    [RelayCommand]
    private async Task InstallUpdateNowAsync()
    {
        if (InstallUpdate != null) await InstallUpdate();
    }

    [RelayCommand]
    private static void OpenGitHub()
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/" + AppUpdate.Repo) { UseShellExecute = true }); } catch { }
    }

    [RelayCommand]
    private static void ShowLicenses()
    {
        var w = new Views.LicensesWindow { Owner = System.Windows.Application.Current.MainWindow };
        w.ShowDialog();
    }

    public string LegalText => L.T(
        $"© {DateTime.Now.Year:0000} Hiarni · MIT-Lizenz. Bereitgestellt ohne Gewähr: Vor dem Optimieren wichtiger Laufwerke Daten sichern. Microsoft, Windows, Xbox und NTFS sind Marken der Microsoft-Unternehmensgruppe.",
        $"© {DateTime.Now.Year:0000} Hiarni · MIT License. Provided without warranty: back up your data before optimizing important drives. Microsoft, Windows, Xbox and NTFS are trademarks of the Microsoft group of companies.");
}

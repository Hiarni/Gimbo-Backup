using CommunityToolkit.Mvvm.ComponentModel;
using GimboBackup.App.Controls;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Wpf.Ui.Controls;

namespace GimboBackup.App.ViewModels;

/// <summary>Ein Schritt der Schrittanzeige. State: 0 kommt noch, 1 läuft gerade, 2 erledigt.</summary>
public sealed record RunStepItem(int Number, string Name, int State, bool Last)
{
    public bool IsDone => State == 2;

    public bool IsCurrent => State == 1;

    public UiTone Tone => State switch { 2 => UiTone.Ok, 1 => UiTone.Accent, _ => UiTone.Neutral };

    public SymbolRegular Symbol => State switch { 2 => SymbolRegular.Checkmark24, 1 => SymbolRegular.ArrowSync24, _ => SymbolRegular.Circle24 };
}

/// <summary>Farbiger Zähler im Lauf-Feld, z. B. „12 von 340 neu“.</summary>
public sealed record TallyChip(string Text, UiTone Tone, SymbolRegular Symbol, string ToolTip);

/// <summary>Was ein laufender Lauf gerade tut: Schritt, Aktivität, Datei, Ziel, Zähler je Art und was noch bleibt.</summary>
public sealed partial class JobViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivity))]
    private string _activityText = "";

    [ObservableProperty] private UiTone _activityTone = UiTone.Accent;
    [ObservableProperty] private SymbolRegular _activitySymbol = SymbolRegular.ArrowSync24;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTarget))]
    private string _currentTarget = "";

    [ObservableProperty] private string _currentSize = "";
    [ObservableProperty] private string _remainingItemsText = "";
    [ObservableProperty] private string _percentText = "";
    [ObservableProperty] private IReadOnlyList<RunStepItem> _steps = [];
    [ObservableProperty] private IReadOnlyList<TallyChip> _tally = [];

    public bool HasActivity => ActivityText.Length > 0;

    public bool HasTarget => CurrentTarget.Length > 0;

    private int _stepReached;
    private RunTally? _lastTally;

    /// <summary>Vor jedem Lauf: Anzeige leeren.</summary>
    internal void ResetLive()
    {
        _stepReached = 0;
        _lastTally = null;
        ActivityText = "";
        ActivityTone = UiTone.Accent;
        ActivitySymbol = SymbolRegular.ArrowSync24;
        CurrentTarget = "";
        CurrentSize = "";
        RemainingItemsText = "";
        PercentText = "";
        Tally = [];
        Steps = BuildSteps(0);
    }

    /// <summary>Namen der Schritte: Abgleich 5, Abbild 4 oder 5 (mit Prüfen).</summary>
    private string[] StepNames() => IsImage
        ? Job.Image.VerifyAfterBackup || Job.Image.DeepVerifyWeeks > 0
            ? [L.T("Vorbereiten", "Prepare"), L.T("Schattenkopie", "Shadow copy"), L.T("Sichern", "Back up"), L.T("Aufräumen", "Clean up"), L.T("Prüfen", "Verify")]
            : [L.T("Vorbereiten", "Prepare"), L.T("Schattenkopie", "Shadow copy"), L.T("Sichern", "Back up"), L.T("Aufräumen", "Clean up")]
        : [L.T("Vorbereiten", "Prepare"), L.T("Einlesen", "Scan"), L.T("Vergleichen", "Compare"), L.T("Übertragen", "Transfer"), L.T("Abschließen", "Finish")];

    /// <summary>Schritt (1-basiert) zur Phase eines Laufs.</summary>
    internal int StepOf(string phase) => IsImage
        ? phase switch
        {
            RunPhase.Prepare => 1,
            RunPhase.Snapshot => 2,
            RunPhase.Scan or RunPhase.Backup => 3,
            RunPhase.Commit or RunPhase.Cleanup => 4,
            RunPhase.Verify => 5,
            RunPhase.Done => 3,
            _ => 1,
        }
        : phase switch
        {
            RunPhase.Prepare or RunPhase.Snapshot => 1,
            RunPhase.Scan => 2,
            RunPhase.Compare => 3,
            RunPhase.Copy => 4,
            RunPhase.Cleanup or RunPhase.Done => 5,
            _ => 1,
        };

    private IReadOnlyList<RunStepItem> BuildSteps(int current)
    {
        var names = StepNames();
        current = Math.Min(current, names.Length);
        return names.Select((n, i) => new RunStepItem(i + 1, n, i + 1 < current ? 2 : i + 1 == current ? 1 : 0, i == names.Length - 1)).ToList();
    }

    internal void ApplyLive(RunProgress p, bool showFile)
    {
        // Schritte laufen nur vorwärts (der Abgleich meldet beim Start der Übertragung kurz wieder „Vorbereiten“)
        int step = StepOf(p.Phase);
        if (step > _stepReached)
        {
            _stepReached = step;
            Steps = BuildSteps(step);
        }

        PercentText = p.Total > 0 ? Fmt.Percent(p.Fraction, 0) : "";

        var act = p.Activity;
        if (act == RunActivity.None)
            act = p.Phase switch
            {
                RunPhase.Backup => RunActivity.Read,
                RunPhase.Verify => RunActivity.Verify,
                _ => RunActivity.None,
            };
        if (act == RunActivity.None || p.Phase is RunPhase.Done or RunPhase.Cleanup or RunPhase.Commit)
        {
            ActivityText = "";
            CurrentTarget = "";
            CurrentSize = "";
        }
        else
        {
            (ActivityText, ActivityTone, ActivitySymbol) = Describe(act);
            CurrentTarget = p.Target is { Length: > 0 } t ? "→ " + t : "";
            CurrentSize = p.CurrentBytes > 0 ? Fmt.Bytes(p.CurrentBytes) : "";
        }
        if (!showFile)
        {
            CurrentItem = "";
            CurrentTarget = "";
        }

        if (p.Tally is { } tally && tally != _lastTally)
        {
            _lastTally = tally;
            Tally = Chips(tally);
            long left = tally.Total - tally.Done;
            long bytesLeft = Math.Max(0, p.Total - p.Done);
            RemainingItemsText = left <= 0 ? ""
                : L.T($"noch {Fmt.Number(left)} {(left == 1 ? "Änderung" : "Änderungen")}", $"{Fmt.Number(left)} {(left == 1 ? "change" : "changes")} left")
                  + (bytesLeft > 0 ? " · " + Fmt.Bytes(bytesLeft) : "");
        }
        else if (p.Tally == null && IsImage)
        {
            long bytesLeft = p.Phase == RunPhase.Backup ? Math.Max(0, p.Total - p.Done) : 0;
            RemainingItemsText = bytesLeft > 0 ? L.T($"noch {Fmt.Bytes(bytesLeft)} zu lesen", $"{Fmt.Bytes(bytesLeft)} left to read") : "";
        }
    }

    /// <summary>Wort, Farbe und Symbol einer Aktivität.</summary>
    public static (string Text, UiTone Tone, SymbolRegular Symbol) Describe(RunActivity a) => a switch
    {
        RunActivity.Copy => (L.T("Kopiert", "Copying"), UiTone.Accent, SymbolRegular.DocumentAdd24),
        RunActivity.Update => (L.T("Ersetzt", "Replacing"), UiTone.Purple, SymbolRegular.DocumentSync24),
        RunActivity.Move => (L.T("Verschiebt", "Moving"), UiTone.Warn, SymbolRegular.ArrowMove24),
        RunActivity.Rename => (L.T("Benennt um", "Renaming"), UiTone.Orange, SymbolRegular.Rename24),
        RunActivity.Delete => (L.T("Löscht", "Deleting"), UiTone.Error, SymbolRegular.Delete24),
        RunActivity.Folder => (L.T("Ordner", "Folder"), UiTone.Neutral, SymbolRegular.Folder24),
        RunActivity.Conflict => (L.T("Konflikt", "Conflict"), UiTone.Orange, SymbolRegular.BranchFork24),
        RunActivity.Read => (L.T("Sichert", "Backing up"), UiTone.Info, SymbolRegular.Storage24),
        RunActivity.Verify => (L.T("Prüft", "Verifying"), UiTone.Ok, SymbolRegular.ShieldCheckmark24),
        _ => ("", UiTone.Neutral, SymbolRegular.ArrowSync24),
    };

    private static IReadOnlyList<TallyChip> Chips(RunTally t)
    {
        var list = new List<TallyChip>();
        void Add(long done, long total, string word, string wordEn, UiTone tone, SymbolRegular symbol, string tip, string tipEn)
        {
            if (total <= 0) return;
            list.Add(new TallyChip(L.T($"{Fmt.Number(done)} von {Fmt.Number(total)} {word}", $"{Fmt.Number(done)} of {Fmt.Number(total)} {wordEn}"), tone, symbol, L.T(tip, tipEn)));
        }
        Add(t.CopyDone, t.CopyTotal, "neu", "new", UiTone.Accent, SymbolRegular.DocumentAdd24, "Neue Dateien, die kopiert werden", "New files being copied");
        Add(t.UpdateDone, t.UpdateTotal, "ersetzt", "replaced", UiTone.Purple, SymbolRegular.DocumentSync24, "Geänderte Dateien, die ersetzt werden", "Changed files being replaced");
        Add(t.MoveDone, t.MoveTotal, "verschoben", "moved", UiTone.Warn, SymbolRegular.ArrowMove24, "Verschobene oder umbenannte Dateien (statt neu kopiert)", "Moved or renamed files (instead of copied again)");
        Add(t.DeleteDone, t.DeleteTotal, "gelöscht", "deleted", UiTone.Error, SymbolRegular.Delete24, "Dateien, die im Ziel gelöscht werden", "Files being deleted in the target");
        return list;
    }
}

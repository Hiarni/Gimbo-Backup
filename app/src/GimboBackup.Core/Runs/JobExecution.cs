using GimboBackup.Core.Jobs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Runs;

/// <summary>Ergebnis eines Laufs, wie es in Verlauf, Hinweis und Aufgabenkarte erscheint.</summary>
public sealed record RunResult(RunOutcome Outcome, string Summary)
{
    /// <summary>Gelesene bzw. verglichene Bytes.</summary>
    public long BytesTotal { get; init; }

    /// <summary>Übertragene bzw. neu gespeicherte Bytes.</summary>
    public long BytesWritten { get; init; }

    public long Files { get; init; }

    /// <summary>Abbild: Id des neuen Sicherungsstands.</summary>
    public string? SnapshotId { get; init; }

    public static RunResult Cancelled(string? summary = null) =>
        new(RunOutcome.Cancelled, summary ?? L.T("Abgebrochen", "Cancelled"));

    public static RunResult Failed(string reason) => new(RunOutcome.Failed, reason);

    public static RunResult Skipped(string reason) => new(RunOutcome.Skipped, reason);
}

/// <summary>Alles, was ein Lauf von außen bekommt: Fortschritt, Pause, Protokoll, Abbruch.</summary>
public sealed class RunContext
{
    public required IProgress<RunProgress> Progress { get; init; }

    public required PauseGate Pause { get; init; }

    public required IRunLog Log { get; init; }

    public CancellationToken Token { get; init; }

    /// <summary>manual, schedule, logon, idle, drive, realtime, tray, cli.</summary>
    public string Trigger { get; init; } = "manual";

    /// <summary>Schonend im Hintergrund (niedrige E/A-Priorität).</summary>
    public bool Background { get; init; }

    /// <summary>Echtzeit-Abgleich: nur diese geänderten Pfade (null = alles vergleichen).</summary>
    public IReadOnlyCollection<string>? ChangedPaths { get; init; }

    /// <summary>Ordner-Abgleich meldet jede eigene Änderung (vollständiger Pfad), damit die Echtzeit-Beobachtung sie übergeht.</summary>
    public Action<string>? OwnWrite { get; init; }

    /// <summary>Schreibt mit, was der Lauf geändert hat (für den Bericht danach); null = nicht mitschreiben.</summary>
    public RunJournal? Journal { get; init; }

    /// <summary>Probleme, die nicht als Fehler zählen (Ausnahmen aus den Einstellungen).</summary>
    public ProblemKinds IgnoredProblems { get; init; }
}

/// <summary>Führt eine Aufgabe aus. Die App hat eine echte und eine Demo-Ausführung (für Vorschauen und Screenshots).</summary>
public interface IJobExecutor
{
    Task<RunResult> RunAsync(BackupJob job, RunContext context);
}

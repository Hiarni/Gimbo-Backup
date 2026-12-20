namespace GimboBackup.Core.Runs;

/// <summary>Done/Total in Bytes (Total 0 = unbekannt), Items in Dateien oder Blöcken, Current: Dateipfad oder „C: · Block 1234“, Speed in Bytes/s (0 = unbekannt), Activity/Target: was mit Current geschieht und wohin, Tally nur beim Ordner-Abgleich.</summary>
public sealed record RunProgress(string Phase, long Done, long Total, long Items = 0, long ItemsTotal = 0, string? Current = null, double Speed = 0,
    RunActivity Activity = RunActivity.None, string? Target = null, long CurrentBytes = 0, RunTally? Tally = null)
{
    public double Fraction => Total > 0 ? Math.Clamp((double)Done / Total, 0, 1) : 0;
}

/// <summary>Was gerade mit der aktuellen Datei geschieht (bestimmt Wort und Farbe in der Anzeige).</summary>
public enum RunActivity : byte
{
    None,
    Copy,
    Update,
    Move,
    Rename,
    Delete,
    Folder,
    Conflict,
    Read,
    Verify,
}

/// <summary>Erledigte und geplante Änderungen eines Abgleichs je Art (Umbenennen zählt zu Verschieben, Konflikte zu Ersetzen).</summary>
public sealed record RunTally(long CopyDone, long CopyTotal, long UpdateDone, long UpdateTotal, long MoveDone, long MoveTotal, long DeleteDone, long DeleteTotal)
{
    public long Done => CopyDone + UpdateDone + MoveDone + DeleteDone;

    public long Total => CopyTotal + UpdateTotal + MoveTotal + DeleteTotal;
}

/// <summary>Phasen eines Laufs (für Anzeige und Tests einheitlich).</summary>
public static class RunPhase
{
    public const string Prepare = "prepare";
    public const string Snapshot = "snapshot";
    public const string Scan = "scan";
    public const string Compare = "compare";
    public const string Copy = "copy";
    public const string Backup = "backup";
    public const string Commit = "commit";
    public const string Verify = "verify";
    public const string Cleanup = "cleanup";
    public const string Restore = "restore";
    public const string Done = "done";
}

/// <summary>Pause: Arbeiter rufen an sicheren Stellen <see cref="WaitAsync"/> auf; thread-sicher, Pause/Resume von jedem Thread.</summary>
public sealed class PauseGate
{
    private readonly object _lock = new();
    private TaskCompletionSource _open = NewOpen(completed: true);

    public bool IsPaused { get; private set; }

    /// <summary>Wird bei jedem Wechsel gemeldet (true = pausiert).</summary>
    public event Action<bool>? Changed;

    public void Pause()
    {
        lock (_lock)
        {
            if (IsPaused) return;
            IsPaused = true;
            _open = NewOpen(completed: false);
        }
        Changed?.Invoke(true);
    }

    public void Resume()
    {
        TaskCompletionSource open;
        lock (_lock)
        {
            if (!IsPaused) return;
            IsPaused = false;
            open = _open;
        }
        open.TrySetResult();
        Changed?.Invoke(false);
    }

    /// <summary>Kehrt sofort zurück, wenn nicht pausiert; sonst nach Resume oder Abbruch (dann OperationCanceledException).</summary>
    public ValueTask WaitAsync(CancellationToken ct = default)
    {
        Task t;
        lock (_lock) t = _open.Task;
        return t.IsCompleted ? ValueTask.CompletedTask : new ValueTask(t.WaitAsync(ct));
    }

    /// <summary>Für Threads ohne async (Lese-Schleifen): blockiert, solange pausiert ist.</summary>
    public void Wait(CancellationToken ct = default)
    {
        Task t;
        lock (_lock) t = _open.Task;
        if (!t.IsCompleted) t.Wait(ct);
    }

    private static TaskCompletionSource NewOpen(bool completed)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed) tcs.SetResult();
        return tcs;
    }
}

public enum LogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>Protokoll eines Laufs. Muss thread-sicher sein (Kopier- und Lese-Arbeiter schreiben gleichzeitig).</summary>
public interface IRunLog
{
    void Write(LogLevel level, string text);
}

public static class RunLogExtensions
{
    public static void Info(this IRunLog? log, string text) => log?.Write(LogLevel.Info, text);
    public static void Warn(this IRunLog? log, string text) => log?.Write(LogLevel.Warning, text);
    public static void Error(this IRunLog? log, string text) => log?.Write(LogLevel.Error, text);
}

/// <summary>Protokoll im Speicher (Tests, Vorschau). Thread-sicher.</summary>
public sealed class MemoryRunLog : IRunLog
{
    private readonly List<(LogLevel Level, string Text)> _lines = new();

    public void Write(LogLevel level, string text)
    {
        lock (_lines) _lines.Add((level, text));
    }

    public IReadOnlyList<(LogLevel Level, string Text)> Lines
    {
        get { lock (_lines) return _lines.ToList(); }
    }

    public int Count(LogLevel level)
    {
        lock (_lines) return _lines.Count(l => l.Level == level);
    }
}

public enum RunOutcome
{
    Success,
    /// <summary>Fertig, aber einzelne Dateien oder Blöcke ließen sich nicht bearbeiten (stehen im Protokoll).</summary>
    Warning,
    Failed,
    Cancelled,
    /// <summary>Nichts zu tun (z. B. Ziel nicht angeschlossen bei „wenn verfügbar“, keine Änderungen).</summary>
    Skipped,
}

public static class RunOutcomes
{
    /// <summary>Zweck erfüllt (auch mit Warnungen oder ohne Änderungen, denn dann ist alles genauso aktuell); zählt für „zuletzt gesichert“, Exitcode und die Aktion danach.</summary>
    public static bool IsOk(this RunOutcome o) => o is RunOutcome.Success or RunOutcome.Warning or RunOutcome.Skipped;
}

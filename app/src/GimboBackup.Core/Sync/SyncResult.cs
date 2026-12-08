using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

/// <summary>Fehler bei einer einzelnen Datei (Pfad relativ oder vollständig, Meldung zweisprachig über L.T).</summary>
public readonly record struct SyncError(string Path, string Message);

/// <summary>Ergebnis eines Abgleichs (eines Paars oder, zusammengefasst, einer Aufgabe).</summary>
public sealed class SyncResult
{
    public const int MaxErrors = 200;

    private readonly List<SyncError> _errors = new();
    internal int CopiedN, UpdatedN, DeletedN, DirsCreatedN, DirsDeletedN, MovedN, RenamedN, ConflictsN, SkippedN, FailedN, KeptDirsN, IgnoredN;
    internal long BytesN;

    public RunOutcome Outcome { get; internal set; } = RunOutcome.Success;

    public TimeSpan Duration { get; internal set; }

    /// <summary>Neu kopierte Dateien.</summary>
    public int Copied => CopiedN;

    /// <summary>Ersetzte (aktualisierte) Dateien.</summary>
    public int Updated => UpdatedN;

    public int Deleted => DeletedN;

    public int DirsCreated => DirsCreatedN;

    public int DirsDeleted => DirsDeletedN;

    public int Moved => MovedN;

    /// <summary>Nur in der Schreibweise umbenannt.</summary>
    public int Renamed => RenamedN;

    public int Conflicts => ConflictsN;

    /// <summary>Übersprungen, weil sich die Datei seit dem Vergleich geändert hat (wird beim nächsten Lauf erneut verglichen).</summary>
    public int Skipped => SkippedN;

    public int Failed => FailedN;

    /// <summary>Probleme, die als Ausnahme eingestellt sind (zählen nicht als Fehler).</summary>
    public int Ignored => IgnoredN;

    /// <summary>Ordner, die nicht entfernt wurden, weil noch (ausgeschlossene oder neue) Dateien darin liegen.</summary>
    public int KeptDirs => KeptDirsN;

    public long BytesCopied => BytesN;

    public int VersionsRemoved { get; internal set; }

    /// <summary>Ziel-Laufwerk lief voll; der Lauf wurde sauber angehalten.</summary>
    public bool DiskFull { get; internal set; }

    /// <summary>Grund bei Failed/Skipped (zweisprachig über L.T).</summary>
    public string? Message { get; internal set; }

    /// <summary>Die ersten 200 Fehler; Gesamtzahl in <see cref="ErrorCount"/>.</summary>
    public IReadOnlyList<SyncError> Errors
    {
        get { lock (_errors) return _errors.ToList(); }
    }

    public int ErrorCount { get; private set; }

    internal void AddError(string path, string message)
    {
        lock (_errors)
        {
            ErrorCount++;
            if (_errors.Count < MaxErrors) _errors.Add(new SyncError(path, message));
        }
    }

    /// <summary>Ergebnis eines weiteren Paars dazunehmen (das schlechtere Ergebnis zählt).</summary>
    internal void Merge(SyncResult o)
    {
        CopiedN += o.CopiedN; UpdatedN += o.UpdatedN; DeletedN += o.DeletedN; DirsCreatedN += o.DirsCreatedN; DirsDeletedN += o.DirsDeletedN;
        MovedN += o.MovedN; RenamedN += o.RenamedN; ConflictsN += o.ConflictsN; SkippedN += o.SkippedN; FailedN += o.FailedN; KeptDirsN += o.KeptDirsN; IgnoredN += o.IgnoredN;
        BytesN += o.BytesN;
        VersionsRemoved += o.VersionsRemoved;
        DiskFull |= o.DiskFull;
        foreach (var e in o.Errors) AddError(e.Path, e.Message);
        ErrorCount += o.ErrorCount - Math.Min(o.ErrorCount, o.Errors.Count);
        Message ??= o.Message;
        Outcome = Worse(Outcome, o.Outcome);
    }

    internal static RunOutcome Worse(RunOutcome a, RunOutcome b)
    {
        static int Rank(RunOutcome o) => o switch
        {
            RunOutcome.Skipped => 0,
            RunOutcome.Success => 1,
            RunOutcome.Warning => 2,
            RunOutcome.Cancelled => 3,
            _ => 4,
        };
        return Rank(a) >= Rank(b) ? a : b;
    }

    public string Summary()
    {
        string s = L.T(
            $"{CopiedN} neu, {UpdatedN} aktualisiert, {DeletedN} gelöscht, {MovedN} verschoben, {Fmt.Bytes(BytesN)} kopiert in {Fmt.Duration(Duration)}",
            $"{CopiedN} new, {UpdatedN} updated, {DeletedN} deleted, {MovedN} moved, {Fmt.Bytes(BytesN)} copied in {Fmt.Duration(Duration)}");
        if (ConflictsN > 0) s += L.T($", {ConflictsN} Konflikte", $", {ConflictsN} conflicts");
        if (ErrorCount > 0) s += L.T($", {ErrorCount} Fehler", $", {ErrorCount} errors");
        if (IgnoredN > 0) s += L.T($", {IgnoredN} Ausnahmen", $", {IgnoredN} exceptions");
        return s;
    }
}

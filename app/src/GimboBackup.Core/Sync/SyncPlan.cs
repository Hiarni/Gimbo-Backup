using GimboBackup.Core.Jobs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

public enum SyncActionKind : byte
{
    /// <summary>Ordner anlegen.</summary>
    CreateDir,
    /// <summary>Datei neu kopieren (gibt es auf der Zielseite noch nicht).</summary>
    Copy,
    /// <summary>Vorhandene Datei durch die neuere Fassung ersetzen (alte Fassung nach Löschregel).</summary>
    Update,
    /// <summary>Datei löschen (nach Löschregel: Papierkorb, Versionen, endgültig).</summary>
    Delete,
    /// <summary>Ordner entfernen – nur, wenn er danach leer ist (nie rekursiv).</summary>
    DeleteDir,
    /// <summary>Datei auf der Zielseite verschieben/umbenennen statt neu kopieren.</summary>
    Move,
    /// <summary>Nur die Schreibweise des Namens angleichen (Foto.JPG → foto.jpg).</summary>
    RenameCase,
    /// <summary>Zwei-Wege-Konflikt „beide behalten“: rechte Fassung bekommt einen Konflikt-Namen, beide Seiten erhalten beide Fassungen.</summary>
    KeepBoth,
}

/// <summary>Richtung einer Aktion. Links = Quelle (Source), rechts = Ziel (Target).</summary>
public enum SyncDirection : byte
{
    LeftToRight,
    RightToLeft,
}

[Flags]
public enum SyncActionFlags : byte
{
    None = 0,
    /// <summary>Ergebnis einer Konfliktregel (Zwei-Wege).</summary>
    Conflict = 1,
    /// <summary>Verschieben erst nach Inhaltsvergleich (Vergleich nach Inhalt).</summary>
    VerifyContent = 2,
    /// <summary>Wurde vom Planer verworfen (z. B. Löschung, die zur Verschiebung wurde).</summary>
    Dropped = 4,
    /// <summary>Datei ersetzt einen Ordner gleichen Namens: erst nach dessen Entfernen kopieren, nie als Verschiebung.</summary>
    ReplacesFolder = 8,
    /// <summary>Überschriebene Fassung immer in den Versionsordner, egal welche Löschregel gilt (Zwei-Wege ohne Stand).</summary>
    KeepVersion = 16,
    /// <summary>Löschung einer Datei, an deren Stelle ein gleichnamiger Ordner tritt: nie für eine Verschiebung verwenden.</summary>
    ReplacedByFolder = 32,
    /// <summary>Die ersetzte Datei bekommt den Namen der Quellseite (Schreibweise wird im selben Lauf angeglichen).</summary>
    UseSourceName = 64,
}

/// <summary>
/// Eine geplante Aktion. Verweist nur auf Einträge der Scan-Bäume (Indizes), damit ein Plan mit Millionen Aktionen wenig
/// Speicher braucht; Pfade liefert <see cref="SyncPlan.PathOf"/>.
/// </summary>
public readonly record struct SyncAction
{
    public SyncActionKind Kind { get; init; }

    public SyncDirection Direction { get; init; }

    public SyncActionFlags Flags { get; init; }

    public bool IsDirectory { get; init; }

    /// <summary>Tiefe im Baum (für die Reihenfolge: Ordner anlegen von oben, entfernen von unten).</summary>
    public short Depth { get; init; }

    /// <summary>Eintrag auf der Herkunftsseite (Copy, Update, Move-Ziel, CreateDir, RenameCase: neuer Name; -1 = keiner).</summary>
    public int From { get; init; }

    /// <summary>Eintrag auf der Zielseite (Update, Delete, DeleteDir, RenameCase; Move: die verwaiste Datei; -1 = keiner).</summary>
    public int To { get; init; }

    /// <summary>Zu kopierende Bytes.</summary>
    public long Bytes { get; init; }

    internal int StateRecord { get; init; }

    internal int StateRecord2 { get; init; }
}

/// <summary>Summen eines Plans.</summary>
public sealed class SyncPlanTotals
{
    public int CreateDirs { get; internal set; }
    public int Copies { get; internal set; }
    public long CopyBytes { get; internal set; }
    public int Updates { get; internal set; }
    public long UpdateBytes { get; internal set; }
    public int Deletes { get; internal set; }
    public long DeleteBytes { get; internal set; }
    public int DeleteDirs { get; internal set; }
    public int Moves { get; internal set; }
    public int CaseRenames { get; internal set; }
    /// <summary>Zwei-Wege-Konflikte (nach Regel gelöst oder „beide behalten“).</summary>
    public int Conflicts { get; internal set; }
    /// <summary>Aktualisieren: Ziel ist neuer und bleibt unangetastet (Hinweis).</summary>
    public int TargetNewer { get; internal set; }
    /// <summary>Nicht entscheidbar und übersprungen (z. B. Datei gegen Ordner, gleiche Zeit bei anderer Größe).</summary>
    public int Skipped { get; internal set; }

    public long BytesToCopy => CopyBytes + UpdateBytes;

    public int ActionCount => CreateDirs + Copies + Updates + Deletes + DeleteDirs + Moves + CaseRenames;

    internal void Add(SyncPlanTotals o)
    {
        CreateDirs += o.CreateDirs; Copies += o.Copies; CopyBytes += o.CopyBytes; Updates += o.Updates; UpdateBytes += o.UpdateBytes;
        Deletes += o.Deletes; DeleteBytes += o.DeleteBytes; DeleteDirs += o.DeleteDirs; Moves += o.Moves; CaseRenames += o.CaseRenames;
        Conflicts += o.Conflicts; TargetNewer += o.TargetNewer; Skipped += o.Skipped;
    }
}

/// <summary>Eine Aktion lesbar aufbereitet (Vorschau in der App, Tests).</summary>
public readonly record struct SyncActionInfo(SyncActionKind Kind, SyncDirection Direction, string Path, string? NewPath, long Bytes, bool IsDirectory, bool Conflict);

/// <summary>Plan für ein Ordnerpaar: reine Berechnung aus den beiden Scans (und bei Zwei-Wege dem gespeicherten Stand).</summary>
public sealed class SyncPlan
{
    /// <summary>Ab so vielen Löschungen greift die Prozent-Bremse (bei 2 von 3 Dateien wäre sie nur lästig).</summary>
    public const int MinDeletionsForBrake = 10;

    private const int MaxWarnings = 500;
    private readonly List<string> _warnings = new();
    internal readonly List<SyncAction> ActionList = new();

    internal SyncPlan(int pairIndex, SyncMode mode, ScanTree source, ScanTree target)
    {
        PairIndex = pairIndex;
        Mode = mode;
        Source = source;
        Target = target;
    }

    public int PairIndex { get; }

    public SyncMode Mode { get; }

    public CompareMethod Compare { get; internal set; }

    /// <summary>Links (Quelle).</summary>
    public ScanTree Source { get; }

    /// <summary>Rechts (Ziel).</summary>
    public ScanTree Target { get; }

    public IReadOnlyList<SyncAction> Actions => ActionList;

    public SyncPlanTotals Totals { get; } = new();

    /// <summary>Anteil der zu löschenden Dateien an den Dateien der betroffenen Seite (Prozent; bei Zwei-Wege die höhere Seite).</summary>
    public double DeletePercent { get; internal set; }

    /// <summary>Quelle (bei Zwei-Wege: die linke Seite) fehlt oder ist nicht lesbar – Fehler, wird nie als „leer“ behandelt.</summary>
    public bool SourceMissing { get; internal set; }

    /// <summary>Ziel nicht erreichbar (Laufwerk/Freigabe fehlt; bei Zwei-Wege: rechte Seite fehlt). Fehlt bei Spiegeln/Aktualisieren
    /// nur der Ordner, wird er angelegt.</summary>
    public bool TargetMissing { get; internal set; }

    /// <summary>Quelle und Ziel sind derselbe Ordner (oder bei Zwei-Wege ineinander verschachtelt).</summary>
    public bool InvalidPair { get; internal set; }

    /// <summary>Quelle leer, Ziel voll: würde alles löschen.</summary>
    public bool SuspiciousEmptySource { get; internal set; }

    /// <summary>Mehr Löschungen als <see cref="SyncSettings.MaxDeletePercent"/> erlaubt.</summary>
    public bool TooManyDeletions { get; internal set; }

    /// <summary>Zwei-Wege ohne gespeicherten Stand: es wird nur vereinigt, nichts gelöscht.</summary>
    public bool FirstTwoWayRun { get; internal set; }

    /// <summary>Fehlertext (zweisprachig über L.T), wenn der Plan nicht ausgeführt werden darf.</summary>
    public string? Error { get; internal set; }

    public bool HasError => SourceMissing || TargetMissing || InvalidPair || Error != null;

    /// <summary>Bremstext, wenn Spiegeln mehr als <see cref="SyncSettings.MaxDeletePercent"/> eines Unterordners im Ziel löschen
    /// würde, den ein anderes Paar als Quelle liest (Kette). Ob er mitverwaltet wird, hängt am Gegenstück in der Quelle; entsteht
    /// dort zufällig ein gleichnamiger Ordner, wären es Originale. Sonst null.</summary>
    public string? ChainBrake { get; internal set; }

    /// <summary>Vor dem Ausführen fragen (bzw. bei automatischen Läufen abbrechen).</summary>
    public bool NeedsConfirmation => SuspiciousEmptySource || TooManyDeletions || ChainBrake != null;

    /// <summary>Hinweise (übersprungene Links, Konflikte Datei/Ordner …); höchstens 500.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    public int WarningCount { get; private set; }

    /// <summary>Reste abgebrochener Kopien früherer Läufe (werden vor dem Lauf entfernt).</summary>
    public IReadOnlyList<string> StaleTemps { get; internal set; } = [];

    /// <summary>Datei für den Zwei-Wege-Stand (null = keiner).</summary>
    public string? StatePath { get; internal set; }

    internal StateRecord[]? StateRecords { get; set; }

    internal string LeftKey { get; set; } = "";

    internal string RightKey { get; set; } = "";

    internal ScanTree TreeOf(SyncDirection d, bool from) => (d == SyncDirection.LeftToRight) == from ? Source : Target;

    /// <summary>Relativer Pfad einer Aktion (bei Move/RenameCase der bisherige Pfad auf der Zielseite).</summary>
    public string PathOf(in SyncAction a)
    {
        return a.Kind switch
        {
            SyncActionKind.Copy or SyncActionKind.CreateDir => TreeOf(a.Direction, true).RelativePath(a.From),
            SyncActionKind.KeepBoth => Source.RelativePath(a.From),
            _ => TreeOf(a.Direction, false).RelativePath(a.To),
        };
    }

    /// <summary>Neuer relativer Pfad bei Move/RenameCase, sonst null.</summary>
    public string? NewPathOf(in SyncAction a) =>
        a.Kind is SyncActionKind.Move or SyncActionKind.RenameCase ? TreeOf(a.Direction, true).RelativePath(a.From) : null;

    /// <summary>Alle Aktionen lesbar (für Vorschau und Tests; baut Pfade, daher nicht für Millionen Einträge auf einmal gedacht).</summary>
    public IEnumerable<SyncActionInfo> Describe()
    {
        foreach (var a in ActionList)
        {
            if ((a.Flags & SyncActionFlags.Dropped) != 0) continue;
            yield return new SyncActionInfo(a.Kind, a.Direction, PathOf(a), NewPathOf(a), a.Bytes, a.IsDirectory, (a.Flags & SyncActionFlags.Conflict) != 0);
        }
    }

    internal void Warn(string text)
    {
        WarningCount++;
        if (_warnings.Count < MaxWarnings) _warnings.Add(text);
    }

    /// <summary>Kurze Zusammenfassung für Protokoll und Vorschau.</summary>
    public string Summary()
    {
        var t = Totals;
        return L.T(
            $"{t.Copies} neu ({Fmt.Bytes(t.CopyBytes)}), {t.Updates} geändert ({Fmt.Bytes(t.UpdateBytes)}), {t.Deletes} löschen, {t.Moves} verschieben, {t.CreateDirs} Ordner anlegen, {t.DeleteDirs} Ordner entfernen" + (t.Conflicts > 0 ? $", {t.Conflicts} Konflikte" : ""),
            $"{t.Copies} new ({Fmt.Bytes(t.CopyBytes)}), {t.Updates} changed ({Fmt.Bytes(t.UpdateBytes)}), {t.Deletes} to delete, {t.Moves} to move, {t.CreateDirs} folders to create, {t.DeleteDirs} folders to remove" + (t.Conflicts > 0 ? $", {t.Conflicts} conflicts" : ""));
    }
}

/// <summary>Plan für eine ganze Aufgabe (alle Ordnerpaare).</summary>
public sealed class SyncJobPlan
{
    public SyncJobPlan(Guid jobId, IReadOnlyList<SyncPlan> pairs)
    {
        JobId = jobId;
        Pairs = pairs;
        foreach (var p in pairs) Totals.Add(p.Totals);
    }

    public Guid JobId { get; }

    public IReadOnlyList<SyncPlan> Pairs { get; }

    public SyncPlanTotals Totals { get; } = new();

    public DateTime CreatedUtc { get; } = DateTime.UtcNow;

    public bool HasError => Pairs.Any(p => p.HasError);

    public bool NeedsConfirmation => Pairs.Any(p => p.NeedsConfirmation);

    public double DeletePercent => Pairs.Count == 0 ? 0 : Pairs.Max(p => p.DeletePercent);

    /// <summary>Text der Rückfrage: alle Gründe aller Paare, denn „Ja“ gibt den ganzen Plan frei.</summary>
    public string ConfirmText(int maxDeletePercent)
    {
        var reasons = Pairs.Where(p => p.SuspiciousEmptySource)
            .Select(p => L.T($"Die Quelle {p.Source.Root} ist leer. Im Ziel würde dadurch alles gelöscht.",
                             $"The source {p.Source.Root} is empty. This would delete everything in the target.")).ToList();
        var many = Pairs.Where(p => p.TooManyDeletions && !p.SuspiciousEmptySource).ToList();
        if (many.Count > 0)
        {
            double pct = many.Max(p => p.DeletePercent);
            reasons.Add(L.T($"{Fmt.Percent(pct / 100)} des Ziels würden gelöscht oder endgültig überschrieben. Das ist mehr als die eingestellte Grenze von {maxDeletePercent} %.",
                            $"{Fmt.Percent(pct / 100)} of the target would be deleted or permanently overwritten. That is more than the set limit of {maxDeletePercent} %."));
        }
        reasons.AddRange(Pairs.Where(p => p.ChainBrake != null).Select(p => p.ChainBrake!));
        return string.Join("\n\n", reasons) + L.T("\n\nTrotzdem abgleichen?", "\n\nSync anyway?");
    }
}

/// <summary>Zwei-Wege: wie ein Schlüssel nach dem Lauf im Stand steht – bei Erfolg „New“, bei Fehler „Old“.</summary>
internal struct StateRecord
{
    public int Parent;
    public string Name;
    public bool IsDirectory;
    public int Action;

    /// <summary>Schreibweise nicht bestätigt (siehe <see cref="ScanFlags.NameUnconfirmed"/>).</summary>
    public bool NameUnconfirmed;
    /// <summary>Umbenennung (Schreibweise), an der <see cref="Name"/> hängt (-1 = keine); scheitert sie, gilt <see cref="OldName"/>.</summary>
    public int NameAction;
    public string? OldName;

    public bool NewExists;
    public long NewSize;
    public long NewLeft;
    public long NewRight;

    public bool OldExists;
    public bool OldIsDirectory;
    public long OldSize;
    public long OldLeft;
    public long OldRight;
}

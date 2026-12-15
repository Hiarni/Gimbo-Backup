namespace GimboBackup.Core.Repo;

/// <summary>Einstellungen beim Anlegen einer Sicherung.</summary>
public sealed class RepoCreateOptions
{
    /// <summary>0 schnell (zstd 1), 1 normal (zstd 3), 2 stark (zstd 9).</summary>
    public int Compression { get; init; } = 1;

    /// <summary>Kennwort für AES-256-Verschlüsselung; null = unverschlüsselt.</summary>
    public string? Password { get; init; }

    /// <summary>Zielgröße der Pack-Dateien (Standard 128 MiB; erlaubt 64 KiB bis 1 GiB).</summary>
    public long PackSize { get; init; } = 128L << 20;

    /// <summary>PBKDF2-Durchläufe (Standard 600 000; Tests dürfen weniger nehmen).</summary>
    public int KdfIterations { get; init; } = RepoCrypto.DefaultIterations;
}

public enum VerifyLevel
{
    /// <summary>Struktur: Index, Stände, Blocklisten, jeder benötigte Block im Index, Packs vorhanden und lang genug.</summary>
    Quick,

    /// <summary>Zusätzlich jeden benötigten Block lesen, entschlüsseln, entpacken und gegen seinen Schlüssel prüfen.</summary>
    Full,
}

public sealed record VerifyProblem(string Message, string? SnapshotId = null, string? Pack = null, ChunkId? Chunk = null);

public sealed class VerifyResult
{
    public VerifyLevel Level { get; init; }

    public bool Ok => Problems.Count == 0;

    public int SnapshotsChecked { get; set; }

    public long ChunksChecked { get; set; }

    /// <summary>Gelesene Bytes (gespeichert, also komprimiert/verschlüsselt).</summary>
    public long BytesRead { get; set; }

    /// <summary>Bei „nur Neues“: übersprungene, früher schon geprüfte Blöcke.</summary>
    public long ChunksSkipped { get; set; }

    public List<VerifyProblem> Problems { get; } = new();

    /// <summary>Stände, die wegen der Probleme nicht (vollständig) wiederherstellbar sind.</summary>
    public List<string> AffectedSnapshots { get; } = new();

    public TimeSpan Elapsed { get; set; }

    /// <summary>Einträge (Pack, Offset), deren Inhalt gelesen und beschädigt war (nicht bloß unlesbar).</summary>
    internal List<(string Pack, uint Offset)> Corrupt { get; } = new();
}

/// <summary>Entscheidung der Aufbewahrung für einen Stand.</summary>
public sealed record RetentionItem(SnapshotInfo Snapshot, bool Keep, IReadOnlyList<string> Reasons);

public sealed class RetentionPlan
{
    /// <summary>Alle Stände, neueste zuerst.</summary>
    public required IReadOnlyList<RetentionItem> Items { get; init; }

    public IEnumerable<SnapshotInfo> Keep => Items.Where(i => i.Keep).Select(i => i.Snapshot);

    public IEnumerable<SnapshotInfo> Remove => Items.Where(i => !i.Keep).Select(i => i.Snapshot);
}

public sealed class RetentionResult
{
    public required RetentionPlan Plan { get; init; }

    public bool DryRun { get; init; }

    /// <summary>Stände anderer PC-Namen, die die Aufbewahrung nie anfasst.</summary>
    public int ForeignKept { get; init; }

    /// <summary>Zeitpunkt (UTC) des neuesten Stands anderer PC-Namen; null ohne solche Stände.</summary>
    public DateTime? NewestForeign { get; init; }

    /// <summary>Tatsächlich gelöschte Stände (bei DryRun leer).</summary>
    public List<string> Deleted { get; } = new();

    /// <summary>Stände, die zwischen Planung und Löschen angeheftet wurden und deshalb bleiben.</summary>
    public List<string> SkippedPinned { get; } = new();

    /// <summary>Nichts gelöscht, weil gerade ein anderer Vorgang aus der Sicherung liest (nächstes Mal erneut).</summary>
    public bool SkippedForReaders { get; set; }
}

public sealed class PruneOptions
{
    /// <summary>Packs mit weniger als diesem Anteil lebender Daten werden umgepackt (0 = nie umpacken).</summary>
    public double RepackBelow { get; init; } = 0.5;

    /// <summary>Unvollständige Packs (ohne Index) und Temp-Dateien erst ab diesem Alter löschen.</summary>
    public TimeSpan OrphanMinAge { get; init; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Packs abgebrochener Sicherungen (mit Index, aber ohne Stand) bleiben für den nächsten Versuch stehen, solange der letzte
    /// abgebrochene Versuch jünger ist als das und seither kein Stand erfolgreich gespeichert wurde.
    /// </summary>
    public TimeSpan KeepUnfinishedFor { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Ist der Index unlesbar oder fehlen ihm benötigte Blöcke: unter derselben Sperre neu aufbauen und dann aufräumen
    /// (höchstens einmal je <see cref="AutoRebuildEvery"/>, denn der Neuaufbau liest die ganze Sicherung).</summary>
    public bool RebuildDamagedIndex { get; init; }

    public TimeSpan AutoRebuildEvery { get; init; } = TimeSpan.FromDays(7);

    public bool DryRun { get; init; }

    public bool TakeOverForeignLock { get; init; }
}

public sealed class PruneResult
{
    public bool DryRun { get; init; }

    public int PacksDeleted { get; set; }

    public int PacksRepacked { get; set; }

    public int PacksWritten { get; set; }

    public int OrphanPacksDeleted { get; set; }

    public int TempFilesDeleted { get; set; }

    public long ChunksRemoved { get; set; }

    /// <summary>Freigegebener Platz (gelöschte Dateien minus neu geschriebene Packs).</summary>
    public long BytesFreed { get; set; }

    public int IndexFilesWritten { get; set; }

    /// <summary>Packs, die wegen Lesefehlern nicht umgepackt wurden (bleiben unverändert).</summary>
    public List<string> Problems { get; } = new();

    /// <summary>Packs blieben, weil gerade ein anderer Vorgang aus der Sicherung liest (Reste und Temp-Dateien sind trotzdem weg).</summary>
    public bool SkippedForReaders { get; set; }

    /// <summary>Packs abgebrochener Sicherungen, die für den nächsten Versuch stehen blieben.</summary>
    public int PacksKeptForRetry { get; set; }

    /// <summary>Der Index war beschädigt und wurde vor dem Aufräumen neu aufgebaut (Meldungen dazu in <see cref="Problems"/>).</summary>
    public RebuildIndexResult? IndexRebuild { get; set; }
}

public sealed class RebuildIndexResult
{
    public int PacksScanned { get; set; }

    public int PacksIndexed { get; set; }

    public long ChunksIndexed { get; set; }

    public List<string> Problems { get; } = new();

    /// <summary>Jedes Pack ohne Lesefehler bis zum Ende gelesen und keine alte Indexdatei unlesbar: was jetzt nicht im Index steht, ist verloren.</summary>
    public bool Complete { get; set; }
}

/// <summary>Kennzahlen einer Sicherung.</summary>
/// <param name="StoredBytes">Belegter Platz der Packs auf dem Ziel.</param>
/// <param name="TotalOriginalBytes">Summe der gesicherten Bytes aller Stände.</param>
public sealed record RepoStats(int SnapshotCount, int PackCount, long ChunkCount, long StoredBytes, long TotalOriginalBytes)
{
    /// <summary>Originalgröße aller Stände je gespeichertem Byte (Entdoppelung und Kompression zusammen).</summary>
    public double DedupFactor => StoredBytes > 0 ? (double)TotalOriginalBytes / StoredBytes : 0;
}

namespace GimboBackup.Core.Runs;

/// <summary>Was mit einer Datei passiert ist (für den Bericht nach dem Lauf).</summary>
public enum JournalKind : byte
{
    /// <summary>Neu kopiert.</summary>
    Copied,
    /// <summary>Vorhandene Datei durch die neuere Fassung ersetzt.</summary>
    Updated,
    /// <summary>Verschoben oder umbenannt (statt neu kopiert).</summary>
    Moved,
    /// <summary>Nur die Schreibweise angeglichen.</summary>
    Renamed,
    /// <summary>Gelöscht (wohin: <see cref="JournalEntry.Old"/>).</summary>
    Deleted,
    /// <summary>Leerer Ordner entfernt.</summary>
    FolderRemoved,
    /// <summary>Beide Seiten geändert: beide Fassungen behalten.</summary>
    Conflict,
    /// <summary>Übersprungen (Grund in <see cref="JournalEntry.Note"/>).</summary>
    Skipped,
    /// <summary>Fehler (Meldung in <see cref="JournalEntry.Note"/>).</summary>
    Failed,
    /// <summary>Problem, das als Ausnahme eingestellt ist (zählt nicht als Fehler; Art und Meldung in <see cref="JournalEntry.Note"/>).</summary>
    Excepted,
}

/// <summary>Wo eine gelöschte oder ersetzte Fassung geblieben ist.</summary>
public enum OldVersion : byte
{
    None,
    RecycleBin,
    Versions,
    Permanent,
}

/// <summary>
/// Ein Eintrag im Journal. Path ist relativ zum Ordnerpaar (<see cref="Pair"/>); Other ist beim Verschieben der alte Pfad,
/// bei Konflikten der Name der zweiten Fassung und bei Versionen der Pfad im Versionsordner.
/// ToLeft: Ziel ist die linke Seite (nur beim Zwei-Wege-Abgleich).
/// </summary>
public sealed record JournalEntry(JournalKind Kind, string Path, string? Other = null, long Bytes = 0, OldVersion Old = OldVersion.None,
    string? Note = null, int Pair = 0, bool ToLeft = false);

/// <summary>Ein Ordnerpaar eines Abgleichs, wie es im Bericht steht.</summary>
public sealed record JournalPair(int Index, string Left, string Right, bool TwoWay);

/// <summary>Angaben eines Abbild-Laufs für den Bericht.</summary>
public sealed class ImageJournal
{
    public sealed record Part(string Disk, string Name, string? Letter, string? FileSystem, long Size, string? Role);

    public List<Part> Parts { get; } = new();

    public long BytesRead { get; set; }

    public long StoredBytes { get; set; }

    public long UnreadableBytes { get; set; }

    public long UnreadableRanges { get; set; }

    public string? SnapshotId { get; set; }

    public string? Target { get; set; }

    public bool Encrypted { get; set; }

    /// <summary>null = nicht geprüft, true = geprüft ohne Befund, false = Probleme gefunden.</summary>
    public bool? Verified { get; set; }

    public bool DeepVerify { get; set; }

    public int VerifyProblems { get; set; }

    public int RetentionRemoved { get; set; }

    public long BytesFreed { get; set; }
}

/// <summary>
/// Schreibt mit, was ein Lauf geändert hat, für den Bericht danach. Thread-sicher (Kopier-Arbeiter schreiben gleichzeitig).
/// Höchstens <see cref="MaxEntries"/> Einträge; darüber wird nur noch gezählt (<see cref="Count"/> stimmt immer).
/// </summary>
public sealed class RunJournal
{
    public const int DefaultMax = 50_000;

    private readonly object _lock = new();
    private readonly List<JournalEntry> _entries = new();
    private readonly List<JournalPair> _pairs = new();
    private readonly long[] _counts = new long[Enum.GetValues<JournalKind>().Length];
    private readonly long[] _bytes = new long[Enum.GetValues<JournalKind>().Length];

    public RunJournal(int maxEntries = DefaultMax) => MaxEntries = Math.Max(0, maxEntries);

    public int MaxEntries { get; }

    /// <summary>Abbild-Lauf: Angaben für den Bericht (null bei Ordner-Abgleich).</summary>
    public ImageJournal? Image { get; set; }

    public void BeginPair(int index, string left, string right, bool twoWay)
    {
        lock (_lock)
        {
            if (_pairs.All(p => p.Index != index)) _pairs.Add(new JournalPair(index, left, right, twoWay));
        }
    }

    public void Add(JournalEntry e)
    {
        lock (_lock)
        {
            _counts[(int)e.Kind]++;
            _bytes[(int)e.Kind] += e.Bytes;
            if (_entries.Count < MaxEntries) _entries.Add(e);
        }
    }

    public IReadOnlyList<JournalEntry> Entries
    {
        get { lock (_lock) return _entries.ToList(); }
    }

    public IReadOnlyList<JournalPair> Pairs
    {
        get { lock (_lock) return _pairs.OrderBy(p => p.Index).ToList(); }
    }

    /// <summary>Anzahl dieser Art, auch über die Obergrenze hinaus.</summary>
    public long Count(JournalKind kind)
    {
        lock (_lock) return _counts[(int)kind];
    }

    public long Bytes(JournalKind kind)
    {
        lock (_lock) return _bytes[(int)kind];
    }

    /// <summary>Einträge dieser Art im Journal (ohne die nur gezählten).</summary>
    public int Listed(JournalKind kind)
    {
        lock (_lock) return _entries.Count(e => e.Kind == kind);
    }

    /// <summary>Wurde etwas geändert, übersprungen oder schlug etwas fehl?</summary>
    public bool HasChanges
    {
        get
        {
            lock (_lock) return _counts.Any(c => c > 0);
        }
    }

    public bool Truncated
    {
        get
        {
            lock (_lock) return _counts.Sum() > _entries.Count;
        }
    }
}

namespace GimboBackup.Core.Sync;

[Flags]
public enum ScanFlags : byte
{
    None = 0,
    Directory = 1,
    /// <summary>Ordner ließ sich nicht (vollständig) lesen: Inhalt unbekannt, dort wird nichts gelöscht.</summary>
    Unreadable = 2,
    /// <summary>Symbolischer Link oder Verbindungspunkt (Junction): wird nicht verfolgt und nicht angefasst.</summary>
    Link = 4,
    /// <summary>Ordner wegen seiner Attribute ausgeschlossen (z. B. versteckt) und daher nicht durchsucht.</summary>
    Pruned = 8,
    /// <summary>Gehört zu den Einschluss-Mustern (ohne Einschluss-Muster immer gesetzt).</summary>
    InScope = 16,
    /// <summary>Zwei Einträge unterscheiden sich nur in der Groß-/Kleinschreibung (Ordner mit Unterscheidung): nicht anfassen.</summary>
    CaseDuplicate = 32,
    /// <summary>Nur im Zwei-Wege-Stand: die gemerkte Schreibweise ist nicht bestätigt (beide Seiten schrieben den Namen anders,
    /// z. B. beim ersten Lauf) – daran lässt sich nicht erkennen, welche Seite umbenannt hat.</summary>
    NameUnconfirmed = 64,
    /// <summary>Ordner enthält einen Gimbo-Speicher (gimbo-repo.json): im Ziel wird darin nichts gelöscht oder ersetzt.</summary>
    GimboStore = 128,
}

/// <summary>Ein erfasster Eintrag. Kompakt (Struktur, nur der Name als Text), damit auch Millionen Dateien wenig Speicher brauchen.</summary>
public struct ScanEntry
{
    public string Name;
    public long Size;
    /// <summary>Änderungszeit, UTC-Ticks.</summary>
    public long WriteTicks;
    /// <summary>Erstellzeit, UTC-Ticks.</summary>
    public long CreateTicks;
    public FileAttributes Attributes;
    /// <summary>Index des Elternordners (-1 bei der Wurzel).</summary>
    public int Parent;
    /// <summary>Kinder liegen zusammenhängend und nach Namen sortiert ab hier.</summary>
    public int ChildStart;
    public int ChildCount;
    public ScanFlags Flags;

    public readonly bool IsDirectory => (Flags & ScanFlags.Directory) != 0;

    public readonly bool Has(ScanFlags f) => (Flags & f) != 0;
}

public enum ScanRootState
{
    Ok,
    /// <summary>Ordner (oder Laufwerk) gibt es nicht.</summary>
    Missing,
    /// <summary>Ordner da, aber nicht lesbar.</summary>
    Unreadable,
}

/// <summary>
/// Ergebnis eines Scans als Baum in einem flachen Feld: Index 0 ist die Wurzel; die Kinder jedes Ordners liegen
/// zusammenhängend und sortiert (Groß-/Kleinschreibung egal), dadurch kann der Planer beide Seiten ohne Wörterbuch
/// nebeneinander ablaufen.
/// </summary>
public sealed class ScanTree
{
    private const int MaxListed = 1000;

    internal ScanEntry[] Items = new ScanEntry[64];
    internal int ItemCount;
    private readonly List<string> _unreadable = new();
    private readonly List<string> _links = new();
    private readonly List<string> _temps = new();

    public ScanTree(string root)
    {
        Root = root;
        Items[0] = new ScanEntry { Name = "", Parent = -1, Flags = ScanFlags.Directory | ScanFlags.InScope };
        ItemCount = 1;
    }

    /// <summary>Vollständiger Wurzelpfad (bereinigt).</summary>
    public string Root { get; }

    /// <summary>Wirklicher Ort der Wurzel beim Einlesen (\\?\…, Verknüpfungen aufgelöst); null, wenn nicht ermittelbar.</summary>
    internal string? FinalRoot { get; set; }

    public ScanRootState RootState { get; internal set; }

    /// <summary>Dateisystem speichert Ortszeit (FAT/exFAT): Abweichung von genau 1 h gilt als gleich (Sommerzeit).</summary>
    public bool LocalTimes { get; set; }

    /// <summary>Win32-Fehlercode, wenn die Wurzel fehlt oder nicht lesbar ist.</summary>
    public int RootError { get; internal set; }

    public int Count => ItemCount;

    public ref readonly ScanEntry this[int index] => ref Items[index];

    public long FileCount { get; internal set; }

    public long DirectoryCount { get; internal set; }

    public long TotalBytes { get; internal set; }

    public int UnreadableCount { get; internal set; }

    public int LinkCount { get; internal set; }

    public TimeSpan Duration { get; internal set; }

    /// <summary>Nicht lesbare Ordner (relativ; höchstens 1000 aufgeführt, Anzahl in <see cref="UnreadableCount"/>).</summary>
    public IReadOnlyList<string> UnreadablePaths => _unreadable;

    /// <summary>Übersprungene Links/Junctions (relativ; höchstens 1000 aufgeführt).</summary>
    public IReadOnlyList<string> LinkPaths => _links;

    /// <summary>Liegengebliebene eigene Zwischendateien (älter als ein Tag; vollständige Pfade, höchstens 10 000).</summary>
    public IReadOnlyList<string> OwnTemps => _temps;

    public ReadOnlySpan<ScanEntry> Children(int directory)
    {
        ref readonly var d = ref Items[directory];
        return d.ChildCount == 0 ? default : new ReadOnlySpan<ScanEntry>(Items, d.ChildStart, d.ChildCount);
    }

    /// <summary>Pfad relativ zur Wurzel („Ordner\Datei.txt“).</summary>
    public string RelativePath(int index)
    {
        if (index <= 0) return "";
        int len = -1, depth = 0;
        for (int i = index; i > 0; i = Items[i].Parent)
        {
            len += Items[i].Name.Length + 1;
            depth++;
        }
        if (depth == 1) return Items[index].Name;
        return string.Create(len, (this, index), static (span, st) =>
        {
            int pos = span.Length;
            for (int i = st.index; i > 0; i = st.Item1.Items[i].Parent)
            {
                string n = st.Item1.Items[i].Name;
                pos -= n.Length;
                n.AsSpan().CopyTo(span[pos..]);
                if (pos > 0) span[--pos] = '\\';
            }
        });
    }

    public string FullPath(int index) => SyncPaths.Combine(Root, RelativePath(index));

    /// <summary>Tiefe (Wurzel 0, direkte Kinder 1 …).</summary>
    public int Depth(int index)
    {
        int d = 0;
        for (int i = index; i > 0; i = Items[i].Parent) d++;
        return d;
    }

    /// <summary>Eintrag zu einem relativen Pfad suchen (-1 = nicht da). Für Tests und Einzelabfragen.</summary>
    public int Find(string relativePath)
    {
        int cur = 0;
        if (string.IsNullOrEmpty(relativePath)) return 0;
        foreach (var part in relativePath.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            int found = FindChild(cur, part);
            if (found < 0) return -1;
            cur = found;
        }
        return cur;
    }

    internal int FindChild(int directory, string name)
    {
        ref readonly var d = ref Items[directory];
        int lo = d.ChildStart, hi = d.ChildStart + d.ChildCount - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int c = string.Compare(Items[mid].Name, name, StringComparison.OrdinalIgnoreCase);
            if (c == 0) return mid;
            if (c < 0) lo = mid + 1;
            else hi = mid - 1;
        }
        return -1;
    }

    internal void NoteUnreadable(string relative)
    {
        lock (_unreadable)
        {
            UnreadableCount++;
            if (_unreadable.Count < MaxListed) _unreadable.Add(relative);
        }
    }

    internal void NoteTemp(string fullPath)
    {
        lock (_temps)
            if (_temps.Count < 10000) _temps.Add(fullPath);
    }

    internal void NoteLink(string relative)
    {
        lock (_links)
        {
            LinkCount++;
            if (_links.Count < MaxListed) _links.Add(relative);
        }
    }

    /// <summary>Kinder eines Ordners anhängen (Aufrufer hält die Sperre). Liefert den Startindex.</summary>
    internal int AppendChildren(int directory, List<ScanEntry> children)
    {
        int n = children.Count;
        if (ItemCount + n > Items.Length)
        {
            int size = Math.Max(Items.Length * 2, ItemCount + n);
            Array.Resize(ref Items, size);
        }
        int start = ItemCount;
        for (int i = 0; i < n; i++)
        {
            var e = children[i];
            e.Parent = directory;
            Items[start + i] = e;
        }
        ItemCount += n;
        Items[directory].ChildStart = start;
        Items[directory].ChildCount = n;
        return start;
    }

    internal void SetFlag(int index, ScanFlags flag) => Items[index].Flags |= flag;

    /// <summary>Kennung (RepoId) der Gimbo-Speicher je Ordnerindex; null, wenn gimbo-repo.json nicht lesbar ist.</summary>
    internal readonly Dictionary<int, string?> StoreIds = new();

    /// <summary>Kinder sortieren und Namen markieren, die sich nur in der Schreibweise unterscheiden.</summary>
    internal static void SortChildren(List<ScanEntry> children)
    {
        if (children.Count < 2) return;
        children.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(children);
        for (int i = 1; i < span.Length; i++)
        {
            if (string.Equals(span[i - 1].Name, span[i].Name, StringComparison.OrdinalIgnoreCase))
            {
                span[i - 1].Flags |= ScanFlags.CaseDuplicate;
                span[i].Flags |= ScanFlags.CaseDuplicate;
            }
        }
    }

    /// <summary>
    /// Baum aus einer Liste bauen (für Tests und für den Planer ohne Dateisystem). Fehlende Elternordner werden ergänzt.
    /// </summary>
    public static ScanTree FromEntries(string root, IEnumerable<ScanItem> items)
    {
        var tree = new ScanTree(root);
        var byDir = new Dictionary<string, List<ScanEntry>>(SyncPaths.NameComparer) { [""] = new() };
        var dirFlags = new Dictionary<string, ScanEntry>(SyncPaths.NameComparer);
        foreach (var it in items)
        {
            string rel = it.Path.Trim('\\');
            EnsureParents(rel, byDir, dirFlags);
            var e = new ScanEntry
            {
                Name = SyncPaths.NameOf(rel),
                Size = it.IsDirectory ? 0 : it.Size,
                WriteTicks = it.WriteUtc.Ticks,
                CreateTicks = it.WriteUtc.Ticks,
                Attributes = it.Attributes == 0 ? (it.IsDirectory ? FileAttributes.Directory : FileAttributes.Archive) : it.Attributes,
                Flags = (it.IsDirectory ? ScanFlags.Directory : ScanFlags.None) | ScanFlags.InScope | it.Flags,
            };
            if (it.IsDirectory)
            {
                byDir.TryAdd(rel, new());
                dirFlags[rel] = e;
            }
            else
            {
                byDir[SyncPaths.ParentOf(rel)].Add(e);
            }
        }
        foreach (var (rel, e) in dirFlags) byDir[SyncPaths.ParentOf(rel)].Add(e);

        // Breitensuche, damit Kinder je Ordner zusammenhängend liegen
        var queue = new Queue<(int Index, string Rel)>();
        queue.Enqueue((0, ""));
        while (queue.Count > 0)
        {
            var (idx, rel) = queue.Dequeue();
            var kids = byDir.TryGetValue(rel, out var k) ? k : new List<ScanEntry>();
            SortChildren(kids);
            int start = tree.AppendChildren(idx, kids);
            for (int i = 0; i < kids.Count; i++)
            {
                if (kids[i].IsDirectory)
                {
                    tree.DirectoryCount++;
                    queue.Enqueue((start + i, rel.Length == 0 ? kids[i].Name : rel + "\\" + kids[i].Name));
                }
                else
                {
                    tree.FileCount++;
                    tree.TotalBytes += kids[i].Size;
                }
            }
        }
        return tree;
    }

    private static void EnsureParents(string rel, Dictionary<string, List<ScanEntry>> byDir, Dictionary<string, ScanEntry> dirs)
    {
        string parent = SyncPaths.ParentOf(rel);
        if (parent.Length == 0 || dirs.ContainsKey(parent)) return;
        EnsureParents(parent, byDir, dirs);
        byDir.TryAdd(parent, new());
        dirs[parent] = new ScanEntry
        {
            Name = SyncPaths.NameOf(parent),
            Attributes = FileAttributes.Directory,
            Flags = ScanFlags.Directory | ScanFlags.InScope,
        };
    }
}

/// <summary>Eingabe für <see cref="ScanTree.FromEntries"/>.</summary>
public readonly record struct ScanItem(string Path, bool IsDirectory, long Size, DateTime WriteUtc, FileAttributes Attributes = 0, ScanFlags Flags = ScanFlags.None)
{
    public static ScanItem File(string path, long size, DateTime writeUtc, FileAttributes attributes = 0) => new(path, false, size, writeUtc, attributes);

    public static ScanItem Dir(string path, FileAttributes attributes = 0, ScanFlags flags = ScanFlags.None) => new(path, true, 0, default, attributes, flags);
}

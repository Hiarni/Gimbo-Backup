namespace GimboBackup.Core.Repo;

/// <summary>Ort eines Blocks: Pack-Nummer (im Index), Offset des Eintragskopfs, gespeicherte und ursprüngliche Länge.</summary>
internal readonly record struct ChunkLocation(int Pack, uint Offset, int StoredLength, int RawLength)
{
    public long EntryEnd => Offset + (long)RepoFormat.EntryHeaderSize + StoredLength;
}

internal sealed record PackInfo(string Name, long Length);

/// <summary>
/// Index im Speicher, kompakt für Millionen Blöcke: Einträge zu 32 Byte in Segmenten (keine Objekte je Eintrag, kein
/// Umkopieren großer Felder) plus eine offene Hashtabelle aus int. Etwa 40–45 Byte je Block, 2 Mio. Blöcke ≈ 90 MB.
/// Doppelte Einträge (derselbe Block in zwei Packs) sind erlaubt; maßgeblich ist der zuerst eingetragene („kanonisch“).
/// Thread-sicher.
/// </summary>
internal sealed class ChunkIndex
{
    private struct Entry
    {
        public ulong Hi;
        public ulong Lo;
        public uint Offset;
        public int Stored;
        public int Raw;
        public int Pack;
    }

    private const int SegShift = 16;
    private const int SegSize = 1 << SegShift;
    private const int SegMask = SegSize - 1;

    private readonly object _lock = new();
    private readonly List<Entry[]> _segs = new();
    private int _count;
    private int _unique;
    private int[] _slots = new int[1 << 10];
    private readonly List<PackInfo> _packs = new();
    private readonly Dictionary<string, int> _packNo = new(StringComparer.Ordinal);

    public int Count
    {
        get { lock (_lock) return _count; }
    }

    public int UniqueCount
    {
        get { lock (_lock) return _unique; }
    }

    public int PackCount
    {
        get { lock (_lock) return _packs.Count; }
    }

    public int AddPack(string name, long length)
    {
        lock (_lock)
        {
            if (_packNo.TryGetValue(name, out int no)) return no;
            no = _packs.Count;
            _packs.Add(new PackInfo(name, length));
            _packNo[name] = no;
            return no;
        }
    }

    public PackInfo GetPack(int no)
    {
        lock (_lock) return _packs[no];
    }

    public bool TryGetPack(string name, out int no)
    {
        lock (_lock) return _packNo.TryGetValue(name, out no);
    }

    public List<PackInfo> GetPacks()
    {
        lock (_lock) return new List<PackInfo>(_packs);
    }

    public void Add(ChunkId id, ChunkLocation loc)
    {
        lock (_lock)
        {
            if (_count == int.MaxValue - 1) throw new InvalidOperationException("Index voll");
            int seg = _count >> SegShift;
            if (seg == _segs.Count) _segs.Add(new Entry[SegSize]);
            _segs[seg][_count & SegMask] = new Entry
            {
                Hi = id.Hi,
                Lo = id.Lo,
                Offset = loc.Offset,
                Stored = loc.StoredLength,
                Raw = loc.RawLength,
                Pack = loc.Pack,
            };
            int idx = _count++;
            int slot = FindSlot(id.Hi, id.Lo, out bool found);
            if (!found)
            {
                _slots[slot] = idx + 1;
                _unique++;
                // Füllgrad höchstens 60 %: kurze Suchketten beim linearen Sondieren.
                if ((long)_unique * 5 > (long)_slots.Length * 3) Grow();
            }
        }
    }

    public bool Contains(ChunkId id)
    {
        lock (_lock)
        {
            FindSlot(id.Hi, id.Lo, out bool found);
            return found;
        }
    }

    public bool TryGet(ChunkId id, out ChunkLocation loc)
    {
        lock (_lock)
        {
            int slot = FindSlot(id.Hi, id.Lo, out bool found);
            if (!found)
            {
                loc = default;
                return false;
            }
            ref Entry e = ref At(_slots[slot] - 1);
            loc = new ChunkLocation(e.Pack, e.Offset, e.Stored, e.Raw);
            return true;
        }
    }

    /// <summary>Alle Einträge; canonical = dieser Eintrag ist der maßgebliche Ort des Blocks.</summary>
    public void ForEach(Action<ChunkId, ChunkLocation, bool> visit)
    {
        lock (_lock)
        {
            for (int i = 0; i < _count; i++)
            {
                ref Entry e = ref At(i);
                int slot = FindSlot(e.Hi, e.Lo, out _);
                bool canonical = _slots[slot] - 1 == i;
                visit(new ChunkId(e.Hi, e.Lo), new ChunkLocation(e.Pack, e.Offset, e.Stored, e.Raw), canonical);
            }
        }
    }

    private ref Entry At(int i) => ref _segs[i >> SegShift][i & SegMask];

    private static int HashOf(ulong hi, ulong lo) => (int)(lo ^ (lo >> 32) ^ hi ^ (hi >> 29));

    private int FindSlot(ulong hi, ulong lo, out bool found)
    {
        int mask = _slots.Length - 1;
        int i = HashOf(hi, lo) & mask;
        while (true)
        {
            int v = _slots[i];
            if (v == 0)
            {
                found = false;
                return i;
            }
            ref Entry e = ref At(v - 1);
            if (e.Hi == hi && e.Lo == lo)
            {
                found = true;
                return i;
            }
            i = (i + 1) & mask;
        }
    }

    private void Grow()
    {
        var old = _slots;
        _slots = new int[old.Length * 2];
        int mask = _slots.Length - 1;
        foreach (int v in old)
        {
            if (v == 0) continue;
            ref Entry e = ref At(v - 1);
            int i = HashOf(e.Hi, e.Lo) & mask;
            while (_slots[i] != 0) i = (i + 1) & mask;
            _slots[i] = v;
        }
    }
}

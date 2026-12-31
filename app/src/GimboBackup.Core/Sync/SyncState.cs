using System.IO.Compression;
using System.Text;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

/// <summary>Stand des letzten Zwei-Wege-Abgleichs (je Pfad Größe und Änderungszeit links und rechts), daran erkennt der Planer, wo sich etwas geändert hat; intern ein <see cref="ScanTree"/> (WriteTicks = links, CreateTicks = rechts).</summary>
public sealed class SyncState
{
    private const uint Magic = 0x53534247; // „GBSS“
    private const int Version = 1;

    internal SyncState(ScanTree tree, string leftKey, string rightKey, DateTime savedUtc)
    {
        Tree = tree;
        LeftKey = leftKey;
        RightKey = rightKey;
        SavedUtc = savedUtc;
    }

    internal ScanTree Tree { get; }

    /// <summary>Kennung der linken Seite beim Speichern (Pfad bzw. Volume-ID + Pfad ohne Laufwerk).</summary>
    public string LeftKey { get; }

    public string RightKey { get; }

    public DateTime SavedUtc { get; }

    /// <summary>Abstand zur Weltzeit beim Speichern; null: Stand einer Fassung, die ihn noch nicht gemerkt hat.</summary>
    internal TimeSpan? Offset { get; set; } = CurrentOffset();

    /// <summary>Frisch von Windows: nach einer Reise kennt ein lange laufendes Programm sonst nur die alte Zeitzone.</summary>
    internal static TimeSpan CurrentOffset()
    {
        TimeZoneInfo.ClearCachedData();
        return TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
    }

    /// <summary>Gemerkte Zeiten der FAT-Seiten so verschieben, wie Windows sie in der heutigen Zeitzone liest; sonst gälte dort jede Datei als geändert.</summary>
    internal void FollowZone(bool left, bool right, TimeSpan now)
    {
        long shift = ((Offset ?? now) - now).Ticks;
        Offset = now;
        if (shift == 0 || (!left && !right)) return;
        for (int i = 1; i < Tree.Count; i++)
        {
            ref var e = ref Tree.Items[i];
            if (e.IsDirectory) continue;
            if (left) e.WriteTicks += shift;
            if (right) e.CreateTicks += shift;
        }
    }

    public long FileCount => Tree.FileCount;

    /// <summary>Standardordner: state im Datenordner der App (nur Administratoren: der Stand entscheidet über Löschungen).</summary>
    public static string DefaultFolder => Path.Combine(Settings.AppSettings.Folder, "state");

    /// <summary>Datei für Aufgabe und Ordnerpaar: &lt;jobId&gt;-&lt;Hash der Paar-Einstellung&gt;.state. Nach den Ordnern, nicht der Nummer: sonst lüde nach dem Entfernen eines Paars das nächste einen fremden Stand und holte Gelöschtes zurück.</summary>
    public static string PathFor(string folder, Guid jobId, FolderPair pair)
    {
        // Schreibweise zählt nicht (Groß/klein, „\“ am Ende): sonst ginge der Stand nach dem Speichern im Editor verloren
        static string Norm(string? p) => (p ?? "").Trim().TrimEnd('\\').ToUpperInvariant();
        string raw = string.Join("|", Norm(pair.Source), Norm(pair.SourceVolumeId), Norm(pair.Target), Norm(pair.TargetVolumeId));
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16].ToLowerInvariant();
        return Path.Combine(folder, $"{jobId:N}-{hash}.state");
    }

    /// <summary>Bis 2.8.1 nach der Paarnummer benannt; wird einmal übernommen, wenn die Ordner passen.</summary>
    public static string LegacyPathFor(string folder, Guid jobId, int pairIndex) => Path.Combine(folder, $"{jobId:N}-{pairIndex}.state");

    /// <summary>Stände von Paaren löschen, die nicht mehr zur Zwei-Wege-Aufgabe gehören: käme das Paar später wieder, löschte ein veralteter Stand,
    /// was inzwischen auf einer Seite neu ist; ohne Stand vereinigt der erste Lauf nur. Alte Nummern-Dateien bleiben bis zur Übernahme, solange ihre Ordner passen.</summary>
    /// <param name="resolve">Pfad am aktuellen Laufwerksbuchstaben, wie ihn der Abgleich benutzt.</param>
    public static void DeleteOrphans(string folder, BackupJob job, Func<string, string?, string>? resolve = null)
    {
        var pairs = job.Kind == JobKind.Sync && job.Sync.Mode == SyncMode.TwoWay ? job.Sync.Pairs : [];
        var keep = pairs.Select(p => PathFor(folder, job.Id, p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(folder)) return;
            var files = Directory.GetFiles(folder, $"{job.Id:N}-*.state*").GroupBy(MainFile, StringComparer.OrdinalIgnoreCase).ToList();
            // gibt es zu denselben Ordnern schon einen Stand unter neuem Namen, ist die Nummern-Datei veraltet
            var taken = pairs.Count == 0 ? [] : files.Where(g => !IsLegacy(g.Key)).Select(g => ReadKeys(g.Key)).OfType<StateKeys>().ToList();
            foreach (var g in files)
            {
                if (keep.Contains(g.Key)) continue;
                // unlesbar: bleibt, übernommen wird sie ohnehin nie
                if (IsLegacy(g.Key) && pairs.Count > 0 && (ReadKeys(g.Key) is not { } k || !taken.Any(t => t.Fits(k.Left, k.Right)) && pairs.Any(p => Belongs(k, p)))) continue;
                foreach (var f in g)
                {
                    try { File.Delete(f); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        static string MainFile(string f)
        {
            string name = Path.GetFileName(f);
            return Path.Combine(Path.GetDirectoryName(f)!, name[..(name.IndexOf(".state", StringComparison.OrdinalIgnoreCase) + ".state".Length)]);
        }

        bool Belongs(StateKeys k, FolderPair p)
        {
            try { return k.Fits(Key(p.Source, p.SourceVolumeId), Key(p.Target, p.TargetVolumeId)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
        }

        string Key(string path, string? volumeId) => SideKey(SyncPaths.NormalizeRoot(resolve?.Invoke(path, volumeId) ?? path), volumeId);
    }

    private static bool IsLegacy(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        return int.TryParse(name[(name.IndexOf('-') + 1)..], out _);
    }

    /// <summary>Nummern-Dateien, deren Ordner passen, gleich unter welcher Nummer (ein entferntes Paar verschiebt die Nummern der übrigen), die neueste zuerst: ältere sind Reste.</summary>
    private static List<string> LegacyFiles(string folder, Guid jobId, string leftKey, string rightKey)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return Directory.GetFiles(folder, $"{jobId:N}-*.state").Where(IsLegacy).Select(f => (File: f, Keys: ReadKeys(f)))
                .Where(x => x.Keys is { } k && k.Fits(leftKey, rightKey)).OrderByDescending(x => x.Keys!.SavedTicks).Select(x => x.File).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static string? FindLegacy(string folder, Guid jobId, string leftKey, string rightKey) => LegacyFiles(folder, jobId, leftKey, rightKey).FirstOrDefault();

    /// <summary>Nach dem Speichern unter neuem Namen alle Nummern-Dateien derselben Ordner löschen: eine liegengebliebene käme sonst später veraltet zum Zug.</summary>
    internal static void DeleteLegacy(string folder, Guid jobId, string leftKey, string rightKey)
    {
        foreach (var f in LegacyFiles(folder, jobId, leftKey, rightKey).SelectMany(f => new[] { f, f + ".bak" }))
        {
            try { File.Delete(f); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed record StateKeys(string Left, string Right, long SavedTicks)
    {
        public bool Fits(string left, string right) => Left.Equals(left, StringComparison.OrdinalIgnoreCase) && Right.Equals(right, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Nur die Kennungen beider Seiten und der Zeitpunkt; null = nicht lesbar.</summary>
    private static StateKeys? ReadKeys(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var r = OpenBody(fs);
            return new StateKeys(r.ReadString(), r.ReadString(), r.ReadInt64());
        }
        catch (Exception ex) when (IsUnreadable(ex)) { return null; }
    }

    /// <summary>Mit Volume-ID (wechselnde Laufwerksbuchstaben) „Volume-ID|Pfad ohne Laufwerk“, sonst der Pfad; passt der Stand nicht mehr zu den Ordnern, wird er verworfen (dann nur vereinigt).</summary>
    public static string SideKey(string resolvedPath, string? volumeId)
    {
        string p = SyncPaths.Plain(resolvedPath).ToUpperInvariant();
        if (string.IsNullOrEmpty(volumeId)) return p;
        string root = Path.GetPathRoot(p) ?? "";
        return volumeId.ToUpperInvariant() + "|" + p[root.Length..];
    }

    /// <summary>null, wenn es keinen Stand gibt, er beschädigt ist oder zu anderen Ordnern gehört (damaged: Datei da, aber unlesbar).</summary>
    public static SyncState? Load(string path, string leftKey, string rightKey, IRunLog? log, out bool damaged)
    {
        // Nur die Hauptdatei: die .bak ist einen Lauf älter, was der Benutzer seither zurückgeholt hat, sähe darin wie gelöscht aus
        // und würde wieder gelöscht. Fehlt die Hauptdatei neben einer .bak oder ist sie kaputt, wird wie beschädigt nur vereinigt
        damaged = File.Exists(path + ".bak");
        if (!File.Exists(path)) return null;
        try
        {
            var s = Read(path);
            damaged = false;
            if (!s.LeftKey.Equals(leftKey, StringComparison.OrdinalIgnoreCase) || !s.RightKey.Equals(rightKey, StringComparison.OrdinalIgnoreCase))
            {
                log.Info(L.T("Gespeicherter Abgleich-Stand gehört zu anderen Ordnern und wird nicht verwendet (es wird nur vereinigt, nichts gelöscht).",
                             "Saved sync state belongs to different folders and is not used (folders are merged, nothing is deleted)."));
                return null;
            }
            return s;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            log.Warn(L.T($"Abgleich-Stand nicht lesbar ({ex.Message}): {path}", $"Sync state not readable ({ex.Message}): {path}"));
        }
        damaged = true;
        return null;
    }

    // FormatException: kaputtes Längenpräfix eines Namens; OverflowException: unsinnige Zahlen; InvalidOperationException: kaputte Brotli-Daten
    private static bool IsUnreadable(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or FormatException or OverflowException or InvalidOperationException;

    /// <summary>Prüft den Kopf und liefert den entpackten Inhalt; mit dem Leser schließt auch die Datei.</summary>
    private static BinaryReader OpenBody(FileStream fs)
    {
        using (var head = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true))
        {
            if (head.ReadUInt32() != Magic) throw new InvalidDataException("magic");
            if (head.ReadInt32() != Version) throw new InvalidDataException("version");
        }
        return new BinaryReader(new BufferedStream(new BrotliStream(fs, CompressionMode.Decompress), 1 << 16), Encoding.UTF8);
    }

    internal static SyncState Read(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var r = OpenBody(fs);
        string left = r.ReadString();
        string right = r.ReadString();
        var saved = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
        int count = r.ReadInt32();
        if (count < 1 || count > 200_000_000) throw new InvalidDataException("count");
        var tree = new ScanTree("");
        tree.Items = new ScanEntry[count];
        long files = 0;
        for (int i = 0; i < count; i++)
        {
            var e = new ScanEntry
            {
                Name = r.ReadString(),
                Flags = (ScanFlags)r.ReadByte(),
                Size = r.ReadInt64(),
                WriteTicks = r.ReadInt64(),
                CreateTicks = r.ReadInt64(),
                Parent = r.ReadInt32(),
                ChildStart = r.ReadInt32(),
                ChildCount = r.ReadInt32(),
            };
            // Verweise prüfen: ein kaputter Stand darf nie zu falschen Löschungen führen
            if (i == 0 ? e.Parent != -1 : e.Parent < 0 || e.Parent >= i) throw new InvalidDataException("parent");
            if (e.ChildCount < 0 || e.ChildStart < 0 || (long)e.ChildStart + e.ChildCount > count) throw new InvalidDataException("children");
            if (e.ChildCount > 0 && (e.ChildStart <= i || !e.IsDirectory)) throw new InvalidDataException("children");
            if (!e.IsDirectory) files++;
            tree.Items[i] = e;
        }
        if (r.ReadUInt32() != Magic) throw new InvalidDataException("end");
        // hinter der Endmarke, ältere Fassungen lesen nicht so weit
        TimeSpan? offset = null;
        try
        {
            int minutes = r.ReadInt32();
            if (Math.Abs((long)minutes) <= 24 * 60) offset = TimeSpan.FromMinutes(minutes);
        }
        catch (EndOfStreamException)
        {
            // Stand einer älteren Fassung
        }
        tree.ItemCount = count;
        tree.FileCount = files;
        return new SyncState(tree, left, right, saved) { Offset = offset };
    }

    /// <summary>Atomar speichern (erst vollständig schreiben, dann ersetzen; die vorige Fassung bleibt als „.bak“).</summary>
    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        {
            using (var head = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true))
            {
                head.Write(Magic);
                head.Write(Version);
            }
            using (var z = new BrotliStream(fs, CompressionLevel.Fastest, leaveOpen: true))
            using (var w = new BinaryWriter(new BufferedStream(z, 1 << 16), Encoding.UTF8))
            {
                w.Write(LeftKey);
                w.Write(RightKey);
                w.Write(SavedUtc.Ticks);
                w.Write(Tree.Count);
                for (int i = 0; i < Tree.Count; i++)
                {
                    ref readonly var e = ref Tree[i];
                    w.Write(e.Name);
                    // ältere Fassungen lesen das Bit NameUnconfirmed mit und werten es nicht aus, ältere Stände haben es nie
                    w.Write((byte)(e.Flags & (ScanFlags.Directory | ScanFlags.NameUnconfirmed)));
                    w.Write(e.Size);
                    w.Write(e.WriteTicks);
                    w.Write(e.CreateTicks);
                    w.Write(e.Parent);
                    w.Write(e.ChildStart);
                    w.Write(e.ChildCount);
                }
                w.Write(Magic);
                w.Write((int)(Offset ?? CurrentOffset()).TotalMinutes);
            }
            fs.Flush(true);
        }
        if (File.Exists(path))
        {
            try
            {
                File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                try { File.Copy(path, path + ".bak", true); } catch { }
            }
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Für erfolgreiche (oder unnötige) Aktionen der neue Zustand, für fehlgeschlagene der alte: so erkennt der nächste Lauf genau das Fehlgeschlagene erneut.</summary>
    internal static SyncState Build(StateRecord[] records, Func<int, bool> actionSucceeded, string leftKey, string rightKey)
    {
        int n = records.Length;
        var keep = new bool[n];
        var useNew = new bool[n];
        for (int i = 1; i < n; i++)
        {
            ref var r = ref records[i];
            bool ok = r.Action < 0 || actionSucceeded(r.Action);
            useNew[i] = ok;
            keep[i] = ok ? r.NewExists : r.OldExists;
        }
        keep[0] = true;
        // Eltern vor Kindern erzeugt (Parent < Index): rückwärts reicht ein Durchgang, damit Vorfahren behaltener Einträge bleiben
        for (int i = n - 1; i > 0; i--)
            if (keep[i]) keep[records[i].Parent] = true;

        var childCount = new int[n];
        int kept = 0;
        for (int i = 1; i < n; i++)
        {
            if (!keep[i]) continue;
            childCount[records[i].Parent]++;
            kept++;
        }
        var kids = new int[n][];
        for (int i = 0; i < n; i++)
            if (childCount[i] > 0) kids[i] = new int[childCount[i]];
        var fill = new int[n];
        for (int i = 1; i < n; i++)
        {
            if (!keep[i]) continue;
            int p = records[i].Parent;
            kids[p][fill[p]++] = i;
        }

        var tree = new ScanTree("");
        tree.Items = new ScanEntry[kept + 1];
        tree.Items[0] = new ScanEntry { Name = "", Parent = -1, Flags = ScanFlags.Directory };
        tree.ItemCount = 1;
        var queue = new Queue<(int Record, int Index)>();
        queue.Enqueue((0, 0));
        var list = new List<ScanEntry>();
        var order = new List<int>();
        long files = 0;
        while (queue.Count > 0)
        {
            var (rec, idx) = queue.Dequeue();
            var k = kids[rec];
            if (k == null) continue;
            list.Clear();
            order.Clear();
            Array.Sort(k, (a, b) => string.Compare(records[a].Name, records[b].Name, StringComparison.OrdinalIgnoreCase));
            foreach (int c in k)
            {
                ref var r = ref records[c];
                bool dir;
                long size, left, right;
                if (useNew[c] && r.NewExists) { dir = r.IsDirectory; size = r.NewSize; left = r.NewLeft; right = r.NewRight; }
                else if (!useNew[c] && r.OldExists) { dir = r.OldIsDirectory; size = r.OldSize; left = r.OldLeft; right = r.OldRight; }
                else { dir = true; size = 0; left = 0; right = 0; } // nur als Vorfahr behalten
                if (kids[c] != null) dir = true;
                if (!dir) files++;
                // Schreibweise: neuer Name nur, wenn die Umbenennung gelungen ist – sonst machte der nächste Lauf die Umbenennung
                // des Benutzers rückgängig
                string name = r.NameAction >= 0 && r.OldName != null && !actionSucceeded(r.NameAction) ? r.OldName : r.Name;
                var flags = (dir ? ScanFlags.Directory : ScanFlags.None) | (r.NameUnconfirmed ? ScanFlags.NameUnconfirmed : ScanFlags.None);
                list.Add(new ScanEntry { Name = name, Size = dir ? 0 : size, WriteTicks = left, CreateTicks = right, Flags = flags });
                order.Add(c);
            }
            int start = tree.AppendChildren(idx, list);
            for (int i = 0; i < order.Count; i++)
                if (kids[order[i]] != null) queue.Enqueue((order[i], start + i));
        }
        tree.FileCount = files;
        return new SyncState(tree, leftKey, rightKey, DateTime.UtcNow);
    }
}

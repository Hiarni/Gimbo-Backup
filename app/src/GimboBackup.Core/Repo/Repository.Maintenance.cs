using System.Buffers;
using System.Diagnostics;
using System.Text.Json;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

public sealed partial class Repository
{
    public RepoStats GetStats()
    {
        ThrowIfDisposed();
        var snaps = ListSnapshots();
        var idx = Index;
        long stored = 0;
        var packs = idx.GetPacks();
        foreach (var p in packs) stored += p.Length;
        long original = 0;
        foreach (var s in snaps) original += s.TotalBytes;
        return new RepoStats(snaps.Count, packs.Count, idx.UniqueCount, stored, original);
    }

    /// <summary>Löscht nach den Aufbewahrungsregeln Stände dieses PCs (Tage in Ortszeit); jeder wird vorher neu gelesen, inzwischen angeheftete bleiben. Platz gibt erst <see cref="PruneAsync"/> frei; liest gerade jemand, nichts.</summary>
    public Task<RetentionResult> ApplyRetentionAsync(RetentionPolicy policy, IProgress<RunProgress>? progress = null,
        CancellationToken ct = default, bool dryRun = false, TimeZoneInfo? zone = null)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(policy);
        // Nur Stände dieses PCs (und namenlose): ein PC darf nie den Verlauf eines anderen ausdünnen; eine Altersregel für „verlassene PCs“ kippt, weil die Aufbewahrung selbst die ältesten verschiebt.
        var all = ListSnapshots();
        var mine = all.Where(s => s.Machine.Length == 0 || s.Machine.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)).ToList();
        var plan = Retention.Select(mine, policy, DateTime.UtcNow, zone ?? TimeZoneInfo.Local);
        var result = new RetentionResult { Plan = plan, DryRun = dryRun, ForeignKept = all.Count - mine.Count,
            NewestForeign = all.Except(mine).Select(s => (DateTime?)s.Created).Max() };
        var remove = plan.Remove.ToList();
        if (dryRun || remove.Count == 0) return Task.FromResult(result);

        return Task.Run(() =>
        {
            using var guard = MetadataGuard(L.T("Aufbewahrung", "retention"));
            // Liest gerade jemand (Wiederherstellen, Durchsuchen, Prüfen)? Dann keinen Stand wegnehmen: das nächste Mal.
            if (LiveReaders() > 0)
            {
                result.SkippedForReaders = true;
                return result;
            }
            int done = 0;
            foreach (var s in remove)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new RunProgress(RunPhase.Cleanup, done, remove.Count, done, remove.Count, s.Id));
                lock (RepoLock.Monitor(Folder))
                {
                    string path = RepoFormat.SnapshotPath(Folder, s.Id);
                    if (!File.Exists(path)) continue;
                    SnapshotManifest m;
                    try
                    {
                        m = ParseManifest(File.ReadAllBytes(path), s.Id);
                    }
                    catch (InvalidDataException)
                    {
                        continue; // beschädigt: nie automatisch löschen
                    }
                    if (m.Pinned) continue;
                    File.Delete(path);
                    result.Deleted.Add(s.Id);
                }
                done++;
            }
            progress?.Report(new RunProgress(RunPhase.Cleanup, remove.Count, remove.Count, remove.Count, remove.Count));
            return result;
        }, ct);
    }

    /// <summary>Alle Manifeste frisch von der Platte; unlesbare als (Id, null, Fehler).</summary>
    private List<(string Id, SnapshotManifest? Manifest, string? Error)> ReadAllManifests(string? only = null)
    {
        var result = new List<(string, SnapshotManifest?, string?)>();
        foreach (var (id, path) in ListSnapshotFiles())
        {
            if (only != null && id != only) continue;
            try
            {
                result.Add((id, ParseManifest(File.ReadAllBytes(path), id), null));
            }
            catch (FileNotFoundException)
            {
                // gerade gelöscht
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                result.Add((id, null, ex.Message));
            }
        }
        return result;
    }

    private static IEnumerable<PartitionImage> Partitions(SnapshotManifest m) => m.Disks.SelectMany(d => d.Partitions);

    private string[] AllPackFiles()
    {
        string dir = Path.Combine(Folder, RepoFormat.PacksDir);
        // ohne Exists-Abkürzer: ein unerreichbarer Ordner darf beim Neuaufbau nicht als „keine Packs“ gelten
        return Directory.EnumerateFiles(dir, "*" + RepoFormat.PackExt, SearchOption.AllDirectories)
            .Where(f => f.EndsWith(RepoFormat.PackExt, StringComparison.OrdinalIgnoreCase)
                        && RepoFormat.IsName(Path.GetFileNameWithoutExtension(f)))
            .ToArray();
    }

    /// <summary>Neue Indexdateien dauerhaft schreiben, dann die alten löschen. true nur, wenn alle alten weg sind: erst dann dürfen Packs verschwinden, die nur dort standen.</summary>
    /// <param name="newPacks">Eben geschriebene Packs, die bei einem Fehler wieder weg sollen.</param>
    private bool RewriteIndex(IEnumerable<IndexPack> packs, IEnumerable<string> oldFiles, ref int filesWritten, IReadOnlyCollection<IndexPack>? newPacks = null)
    {
        var written = new List<string>();
        try
        {
            foreach (var g in IndexFile.Group(packs))
            {
                string name = RepoFormat.NewName();
                string path = RepoFormat.IndexPath(Folder, name);
                // vorher merken: geht nur die Antwort auf das Umbenennen verloren (NAS), steht die Datei trotzdem da
                written.Add(path);
                Durable.WriteAtomic(path, IndexFile.Build(g, Keys), overwrite: false);
                AfterIndexWritten?.Invoke(path);
            }
        }
        catch
        {
            // Die alten Dateien sind noch da und vollständig: die neuen (Doppel) wieder weg.
            bool takenBack = true;
            foreach (var w in written) takenBack &= Durable.TryDelete(w);
            // bleibt eine neue Indexdatei liegen, zeigt sie auf die neuen Packs: dann bleiben auch die
            if (takenBack)
                foreach (var np in newPacks ?? []) Durable.TryDelete(RepoFormat.PackPath(Folder, np.Name));
            throw;
        }
        filesWritten += written.Count;
        var newNames = new HashSet<string>(written.Select(w => Path.GetFileName(w)), StringComparer.OrdinalIgnoreCase);
        bool allGone = true;
        foreach (var old in oldFiles)
        {
            if (newNames.Contains(old)) continue;
            string p = Path.Combine(Folder, RepoFormat.IndexDir, old);
            // ohne File.Exists: das sagt bei einem Netzfehler „weg“, dann blieb die Datei und ihre Packs würden trotzdem gelöscht
            if (!Durable.TryDelete(p)) allGone = false;
        }
        return allGone;
    }

    /// <summary>Quick prüft die Struktur, Full liest zusätzlich jeden benötigten Block (Pack für Pack). Schreibt nur verified.json (Full) und nimmt nachweislich beschädigte Blöcke aus dem Index (<see cref="ForgetCorrupt"/>).</summary>
    public async Task<VerifyResult> VerifyAsync(VerifyLevel level = VerifyLevel.Quick, IProgress<RunProgress>? progress = null,
        CancellationToken ct = default, string? onlySnapshotId = null, bool onlyNewSinceLastFullVerify = false)
    {
        ThrowIfDisposed();
        if (onlySnapshotId != null) CheckId(onlySnapshotId);
        // Lesemarke: ein Aufräumen in einem anderen Vorgang soll nicht mitten in der Prüfung Blöcke wegnehmen
        using var marker = ReaderMarker.TryCreate(Folder, L.T("Prüfen", "verify"));
        RefreshIndexIfChanged();
        for (int attempt = 0; ; attempt++)
        {
            var result = await VerifyOnceAsync(level, progress, ct, onlySnapshotId, onlyNewSinceLastFullVerify).ConfigureAwait(false);
            // Fehler, aber inzwischen ein anderer Index (ein früher begonnenes Aufräumen hat umgepackt): einmal mit dem neuen prüfen statt Fehlalarm.
            // Eine dauerhaft unlesbare Indexdatei ergibt keinen anderen Index, sonst liefe jede volle Prüfung zweimal
            if (result.Ok || attempt > 0 || !IndexChangedAfterRefresh())
            {
                ForgetCorrupt(result);
                return result;
            }
        }
    }

    /// <summary>Index neu laden; true nur, wenn er jetzt anders ist: andere Indexdateien oder weniger unlesbare.</summary>
    private bool IndexChangedAfterRefresh()
    {
        string signature = _indexSignature;
        int problems = _indexProblems.Count;
        return RefreshIndexIfChanged() && (_indexSignature != signature || _indexProblems.Count < problems);
    }

    /// <summary>Nachweislich beschädigte Einträge unter der Sperre aus dem Index nehmen, sonst entdoppelte jede Sicherung dagegen; die nächste speichert sie neu. Lesefehler zählen nicht; geht es gerade nicht, bei der nächsten Prüfung.</summary>
    private void ForgetCorrupt(VerifyResult result)
    {
        if (result.Corrupt.Count == 0 && result.ShortPacks.Count == 0) return;
        try
        {
            using var lk = RepoLock.Acquire(Folder, L.T("Prüfen", "verify"), takeOverForeign: false);
            var cur = LoadIndexFromDisk();
            if (cur.Problems.Count > 0) return; // nicht ganz gelesener Index: nicht umschreiben
            var drop = new HashSet<(string, uint)>(result.Corrupt);
            var packs = cur.Index.GetPacks();
            var lists = packs.Select(_ => new List<IndexEntry>()).ToArray();
            int removed = 0;
            cur.Index.ForEach((id, loc, _) =>
            {
                if (drop.Contains((packs[loc.Pack].Name, loc.Offset))) removed++;
                else lists[loc.Pack].Add(new IndexEntry(id, loc.Offset, loc.StoredLength, loc.RawLength));
            });
            // abgeschnittene Packs mit ihrer wirklichen Länge führen: sonst meldete jede weitere Prüfung sie als zu kurz, obwohl nichts mehr fehlt
            int shortened = 0;
            var lengths = packs.Select((p, i) =>
            {
                if (!result.ShortPacks.TryGetValue(p.Name, out long real) || real >= p.Length || lists[i].Any(e => e.Offset + (long)RepoFormat.EntryHeaderSize + e.StoredLength > real)) return p.Length;
                shortened++;
                return real;
            }).ToArray();
            if (removed == 0 && shortened == 0) return;
            lk.EnsureHeld();
            int written = 0;
            // kürzer als der Kopf: so ein Pack ist leer, und eine Indexdatei damit gälte als beschädigt
            bool gone = RewriteIndex(packs.Select((p, i) => new IndexPack(p.Name, lengths[i], lists[i])).Where(p => p.Length >= RepoFormat.PackHeaderSize).ToList(), cur.Files, ref written);
            var fresh = LoadIndexFromDisk();
            SetIndex(fresh.Index, fresh.Problems, fresh.Files, fresh.Signature);
            // Nicht als verloren merken: ob es den Block wirklich nirgends mehr gibt, zeigt erst ein vollständiger Neuaufbau beim Aufräumen
            if (gone && removed > 0)
                result.Problems.Add(new VerifyProblem(L.T($"{removed} beschädigte Blöcke aus dem Index genommen: die nächste Sicherung speichert sie neu.",
                $"{removed} damaged blocks removed from the index: the next backup stores them again.")));
        }
        catch (Exception ex) when (ex is RepoException or IOException or UnauthorizedAccessException)
        {
            // dann bei der nächsten Prüfung
        }
    }

    private async Task<VerifyResult> VerifyOnceAsync(VerifyLevel level, IProgress<RunProgress>? progress, CancellationToken ct,
        string? onlySnapshotId, bool onlyNewSinceLastFullVerify)
    {
        var sw = Stopwatch.StartNew();
        var result = new VerifyResult { Level = level };
        var idx = Index;
        foreach (var p in IndexProblems)
            result.Problems.Add(new VerifyProblem(L.T("Indexdatei unlesbar: ", "Index file unreadable: ") + p));

        var manifests = ReadAllManifests(onlySnapshotId);
        if (onlySnapshotId != null && manifests.Count == 0)
            throw new RepoException(L.T("Sicherungsstand nicht gefunden: ", "Snapshot not found: ") + onlySnapshotId);
        var affected = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (id, m, err) in manifests)
        {
            if (m != null) continue;
            result.Problems.Add(new VerifyProblem(L.T("Stand unlesbar: ", "Snapshot unreadable: ") + err, id));
            affected.Add(id);
        }

        // am Windows-Zwischenspeicher vorbei: direkt nach der Sicherung prüft sonst der Cache statt des Ziels (Fälschungs-Sticks)
        using var reader = new ChunkReader(this, idx, uncached: true);
        var live = new HashSet<ChunkId>();
        var bad = new HashSet<ChunkId>();
        var expanded = new HashSet<ChunkId>();
        var suspect = new HashSet<ChunkId>(); // Teile unlesbarer Blocklisten
        // Je Stand Blocklisten lesen und jeden Verweis nachsehen; schon gelesene Teile nicht erneut (ein späterer fehlerhafter fällt im zweiten Durchgang auf).
        int mi = 0;
        foreach (var (id, m, _) in manifests)
        {
            ct.ThrowIfCancellationRequested();
            if (m == null) continue;
            progress?.Report(new RunProgress(RunPhase.Verify, 0, 0, mi, manifests.Count, id));
            mi++;
            result.SnapshotsChecked++;
            foreach (var part in Partitions(m))
            {
                bool listOk = true;
                foreach (var r in part.BlockList)
                {
                    live.Add(r.Id);
                    if (!CheckRef(idx, r.Id, r.Length, id, result, bad)) listOk = false;
                }
                if (!listOk)
                {
                    affected.Add(id);
                    continue;
                }
                var fresh = NotExpanded(part.BlockList, expanded);
                if (fresh.Count == 0) continue;
                IReadOnlyList<BlockRef> blocks;
                try
                {
                    blocks = await ReadBlockListPartsAsync(reader, fresh, expanded, ct).ConfigureAwait(false);
                }
                catch (RepoCorruptException ex)
                {
                    result.Problems.Add(new VerifyProblem(ex.Message, id));
                    affected.Add(id);
                    // Full liest die Teile unten einzeln: ein beschädigter kommt dann aus dem Index (ForgetCorrupt)
                    foreach (var r in part.BlockList) (level == VerifyLevel.Full ? suspect : bad).Add(r.Id);
                    continue;
                }
                foreach (var b in blocks)
                {
                    live.Add(b.Id);
                    if (!CheckRef(idx, b.Id, b.Length, id, result, bad)) affected.Add(id);
                }
            }
        }

        // Packs mit benötigten Blöcken: vorhanden und lang genug?
        var byPack = new Dictionary<int, List<(ChunkId Id, ChunkLocation Loc)>>();
        var shortPacks = new HashSet<int>();
        foreach (var c in live)
        {
            if (bad.Contains(c) || !idx.TryGet(c, out var loc)) continue;
            if (!byPack.TryGetValue(loc.Pack, out var l)) byPack[loc.Pack] = l = new List<(ChunkId, ChunkLocation)>();
            l.Add((c, loc));
        }
        var shortLen = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? listed = null;
        HashSet<string> PackNames()
        {
            try { return new HashSet<string>(AllPackFiles().Select(Path.GetFileNameWithoutExtension)!, StringComparer.OrdinalIgnoreCase); }
            catch (DirectoryNotFoundException) when (Exists(Folder)) { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        }
        BeforePackCheck?.Invoke();
        foreach (var (pno, list) in byPack.ToList())
        {
            var pack = idx.GetPack(pno);
            var fi = new FileInfo(RepoFormat.PackPath(Folder, pack.Name));
            bool gone = !fi.Exists;
            if (gone && (listed ??= PackNames()).Contains(pack.Name))
            {
                // „nicht da“ meldet auch ein kurzer Aussetzer des Ziels: weg ist nur, was auch in der Ordnerliste fehlt
                listed = PackNames();
                gone = !listed.Contains(pack.Name);
                fi.Refresh();
            }
            if (gone ? !Exists(Folder) : !fi.Exists)
                throw new IOException(L.T("Der Sicherungsspeicher ist nicht zuverlässig erreichbar: ", "The backup store is not reliably reachable: ") + Folder);
            if (gone)
            {
                result.Problems.Add(new VerifyProblem(L.T("Pack-Datei fehlt", "Pack file is missing") + " (" + list.Count + L.T(" Blöcke)", " blocks)"), Pack: pack.Name));
                foreach (var c in list) bad.Add(c.Id);
                byPack.Remove(pno);
                continue;
            }
            if (fi.Length < pack.Length)
            {
                result.Problems.Add(new VerifyProblem(L.T("Pack-Datei ist kürzer als erwartet", "Pack file is shorter than expected"), Pack: pack.Name));
                // abgeschnitten: die Einträge dahinter gibt es nicht mehr, wie beschädigte aus dem Index nehmen (unten, auch nicht benötigte)
                foreach (var c in list.Where(c => c.Loc.EntryEnd > fi.Length)) bad.Add(c.Id);
                shortLen[pack.Name] = result.ShortPacks[pack.Name] = fi.Length;
                list.RemoveAll(c => c.Loc.EntryEnd > fi.Length);
                shortPacks.Add(pno);
            }
        }

        // Fehlende und abgeschnittene Packs vergessen: sonst entdoppelte jede Sicherung weiter gegen Blöcke, die es nicht mehr gibt.
        // Alle Einträge, nicht nur die benötigten: Blöcke gelöschter Stände dienen weiter zum Entdoppeln, und lag die Blockliste
        // im fehlenden Pack, sind die Datenblöcke hier gar nicht bekannt. Fehlend gilt nur, wenn sich der Ordner auflisten lässt
        // und der Speicher selbst noch da ist: ein kurzer Netzfehler vergisst nichts.
        if (bad.Count > 0 || shortLen.Count > 0)
        {
            HashSet<string>? present = null;
            try { present = new HashSet<string>(AllPackFiles().Select(Path.GetFileNameWithoutExtension)!, StringComparer.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var packs = idx.GetPacks();
            bool lost = present != null && packs.Any(p => !present.Contains(p.Name)) && Exists(Folder);
            if (lost || shortLen.Count > 0)
                idx.ForEach((_, loc, _) =>
                {
                    string name = packs[loc.Pack].Name;
                    if ((lost && !present!.Contains(name)) || (shortLen.TryGetValue(name, out long len) && loc.EntryEnd > len))
                        result.Corrupt.Add((name, loc.Offset));
                });
        }

        if (level == VerifyLevel.Full)
            await VerifyChunksAsync(idx, reader, byPack, live, shortPacks, result, bad, suspect, progress, onlySnapshotId == null, onlyNewSinceLastFullVerify, ct).ConfigureAwait(false);
        else
            result.ChunksChecked = live.Count;

        // Betroffene Stände ermitteln (zweiter Durchgang nur bei Fehlern).
        if (bad.Count > 0)
        {
            var seen = new Dictionary<ChunkId, bool>();
            foreach (var (id, m, _) in manifests)
            {
                if (m == null || affected.Contains(id)) continue;
                if (await UsesAnyAsync(m, reader, bad, seen, ct).ConfigureAwait(false)) affected.Add(id);
            }
        }
        result.AffectedSnapshots.AddRange(affected);
        result.Elapsed = sw.Elapsed;
        progress?.Report(new RunProgress(RunPhase.Verify, result.BytesRead, result.BytesRead, result.SnapshotsChecked, result.SnapshotsChecked));
        return result;
    }

    private static bool CheckRef(ChunkIndex idx, ChunkId id, int length, string snapshot, VerifyResult result, HashSet<ChunkId> bad)
    {
        if (!idx.TryGet(id, out var loc))
        {
            if (bad.Add(id))
                result.Problems.Add(new VerifyProblem(L.T("Block fehlt im Index", "Block is missing from the index"), snapshot, Chunk: id));
            return false;
        }
        if (loc.RawLength != length)
        {
            if (bad.Add(id))
                result.Problems.Add(new VerifyProblem(L.T("Länge des Blocks passt nicht", "Block length does not match"), snapshot, Chunk: id));
            return false;
        }
        return !bad.Contains(id);
    }

    /// <summary>Teile der Blocklisten sind inhaltsadressiert und von vielen Ständen geteilt: jeden nur einmal lesen (<paramref name="seen"/>: enthält einen beschädigten Block?).</summary>
    private async Task<bool> UsesAnyAsync(SnapshotManifest m, ChunkReader reader, HashSet<ChunkId> bad, Dictionary<ChunkId, bool> seen, CancellationToken ct)
    {
        foreach (var part in Partitions(m))
        {
            if (part.BlockList.Any(r => bad.Contains(r.Id))) return true;
            foreach (var r in part.BlockList)
            {
                if (!seen.TryGetValue(r.Id, out bool hit))
                {
                    Interlocked.Increment(ref _blockListPartsRead);
                    bool keep = true;
                    try
                    {
                        hit = (await reader.ReadBlockListAsync([r], ct).ConfigureAwait(false)).Any(b => bad.Contains(b.Id));
                    }
                    catch (RepoCorruptException ex)
                    {
                        hit = true;
                        keep = ex.InnerException is not IOException; // ein Lesefehler gilt nur für diesen Stand, der nächste liest neu
                    }
                    if (keep) seen[r.Id] = hit;
                }
                if (hit) return true;
            }
        }
        return false;
    }

    private async Task VerifyChunksAsync(ChunkIndex idx, ChunkReader reader, Dictionary<int, List<(ChunkId Id, ChunkLocation Loc)>> byPack,
        HashSet<ChunkId> live, HashSet<int> shortPacks, VerifyResult result, HashSet<ChunkId> bad, HashSet<ChunkId> suspect, IProgress<RunProgress>? progress,
        bool wholeRepo, bool onlyNew, CancellationToken ct)
    {
        var previous = LoadVerifyState();
        var skip = onlyNew && previous != null
            ? new HashSet<string>(previous.VerifiedPacks, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var workPacks = new Dictionary<int, List<(ChunkId Id, ChunkLocation Loc)>>();
        long totalBytes = 0, skipped = 0;
        foreach (var (pno, list) in byPack)
        {
            // auch ein früher geprüftes Pack lesen, wenn ein Teil einer unlesbaren Blockliste darin liegt: nur so kommt der beschädigte aus dem Index
            if (skip.Contains(idx.GetPack(pno).Name) && !(suspect.Count > 0 && list.Any(c => suspect.Contains(c.Id))))
            {
                skipped += list.Count;
                continue;
            }
            workPacks[pno] = list;
        }

        // Ein Pack gilt nur als geprüft, wenn alle maßgeblichen Einträge gelesen wurden („nur Neues“ überspringt es danach): darum auch fremde Einträge lesen; nicht gelesene lassen es ungeprüft.
        var incomplete = new HashSet<int>(shortPacks);
        var partial = new HashSet<int>(); // fremde Einträge bewusst nicht gelesen: weder geprüft noch fehlgeschlagen
        var problemPacks = new HashSet<int>();
        if (workPacks.Count > 0)
        {
            idx.ForEach((id, loc, canonical) =>
            {
                if (!canonical || !workPacks.TryGetValue(loc.Pack, out var list)) return;
                // benötigter Block: steht schon in der Liste (maßgeblicher Ort), außer er ist als fehlerhaft bekannt
                if (live.Contains(id))
                {
                    if (bad.Contains(id)) incomplete.Add(loc.Pack);
                }
                else if (!shortPacks.Contains(loc.Pack))
                {
                    // Prüfung eines einzelnen Stands: fremde Einträge nicht lesen (ihr Schaden beträfe ihn nicht); das Pack bleibt dafür ungeprüft
                    if (onlyNew || wholeRepo) list.Add((id, loc));
                    else partial.Add(loc.Pack);
                }
            });
        }

        var work = new List<(int No, string Name, List<(ChunkId Id, ChunkLocation Loc)> Chunks)>();
        foreach (var (pno, list) in workPacks)
        {
            list.Sort((a, b) => a.Loc.Offset.CompareTo(b.Loc.Offset));
            work.Add((pno, idx.GetPack(pno).Name, list));
            foreach (var c in list) totalBytes += RepoFormat.EntryHeaderSize + c.Loc.StoredLength;
        }
        work.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        result.ChunksSkipped = skipped;

        long doneBytes = 0, doneChunks = 0;
        long totalChunks = work.Sum(w => (long)w.Chunks.Count);
        var okPacks = new List<string>();
        var sw = Stopwatch.StartNew();
        var gate = new object();
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 4), CancellationToken = ct };
        await Parallel.ForEachAsync(work, options, async (w, token) =>
        {
            bool packOk = true;
            foreach (var (id, loc) in w.Chunks)
            {
                var dest = ArrayPool<byte>.Shared.Rent(Math.Max(1, loc.RawLength));
                try
                {
                    // ein einmal falsch gelesener Block wird im Leser ein zweites Mal gelesen
                    await reader.ReadLocatedAsync(w.Name, loc, id, dest.AsMemory(0, loc.RawLength), token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is RepoCorruptException or PackMissingException)
                {
                    // Laufwerk oder NAS ganz weg: abbrechen, statt für jeden weiteren Block erneut auf das Netz zu warten
                    if (ex is PackMissingException or RepoCorruptException { InnerException: IOException } && !Exists(Folder)) throw;
                    packOk = false;
                    lock (gate)
                    {
                        if (bad.Add(id)) result.Problems.Add(new VerifyProblem(ex.Message, Pack: w.Name, Chunk: id));
                        // Inhalt gelesen und falsch (kein Lesefehler): nachweislich beschädigt
                        if (ex is RepoCorruptException { InnerException: not IOException }) result.Corrupt.Add((w.Name, loc.Offset));
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(dest);
                }
                long b = Interlocked.Add(ref doneBytes, RepoFormat.EntryHeaderSize + loc.StoredLength);
                long n = Interlocked.Increment(ref doneChunks);
                if (progress != null && (n & 63) == 0)
                    progress.Report(new RunProgress(RunPhase.Verify, b, totalBytes, n, totalChunks, w.Name,
                        sw.Elapsed.TotalSeconds > 0 ? b / sw.Elapsed.TotalSeconds : 0));
            }
            if (!packOk || incomplete.Contains(w.No))
                lock (gate) problemPacks.Add(w.No);
            else if (!partial.Contains(w.No))
                lock (gate) okPacks.Add(w.Name);
        }).ConfigureAwait(false);

        result.ChunksChecked = doneChunks;
        result.BytesRead = doneBytes;

        // Nur vorhandene, vollständig fehlerfrei gelesene Packs merken, auch bei „nur Neues“, sonst läse jede solche Prüfung alles seit der letzten vollständigen erneut.
        var existing = new HashSet<string>(idx.GetPacks().Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var verified = new HashSet<string>(okPacks, StringComparer.OrdinalIgnoreCase);
        // nur teilweise gelesene Packs ohne Fehler zählen nicht als fehlgeschlagen: ein früheres „geprüft“ bleibt
        var failed = new HashSet<string>(work.Where(w => !partial.Contains(w.No) || problemPacks.Contains(w.No)).Select(w => w.Name)
            .Except(okPacks, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        if ((onlyNew || !wholeRepo) && previous != null)
            foreach (var p in previous.VerifiedPacks)
                if (existing.Contains(p) && !failed.Contains(p)) verified.Add(p);
        SaveVerifyState(new VerifyState
        {
            LastFullVerify = wholeRepo ? DateTime.UtcNow : previous?.LastFullVerify,
            VerifiedPacks = verified.Order(StringComparer.Ordinal).ToList(),
            // frisch gelesen: ein Aufräumen kann sie während der Prüfung geändert haben
            LostChunks = LoadVerifyState()?.LostChunks ?? new(),
        });
    }

    /// <summary>Zeitpunkt der letzten vollständigen Prüfung über alle Stände (null = nie).</summary>
    public DateTime? LastFullVerify => LoadVerifyState()?.LastFullVerify;

    private VerifyState? LoadVerifyState()
    {
        string path = Path.Combine(Folder, RepoFormat.VerifyStateFile);
        try
        {
            if (!File.Exists(path)) return null;
            var data = File.ReadAllBytes(path);
            if (Encrypted) data = RepoCrypto.OpenEnvelope(Keys.DataKey!, RepoCrypto.KindVerifyState, data);
            return JsonSerializer.Deserialize(data, GimboJson.Default.VerifyState);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null; // dann eben alles prüfen
        }
    }

    private void SaveVerifyState(VerifyState state)
    {
        try
        {
            var data = JsonSerializer.SerializeToUtf8Bytes(state, GimboJson.Default.VerifyState);
            if (Encrypted) data = RepoCrypto.SealEnvelope(Keys.DataKey!, RepoCrypto.KindVerifyState, data);
            Durable.WriteAtomic(Path.Combine(Folder, RepoFormat.VerifyStateFile), data, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // schreibgeschütztes Ziel (z. B. Rettungsumgebung): nur ein Merkzettel
        }
    }

    /// <summary>Für Tests: die Sperre des laufenden Aufräumens bzw. Neuaufbaus (sonst null).</summary>
    internal RepoLock? MaintenanceLock { get; private set; }

    /// <summary>Ein Aufräumen wurde verschoben (Leser, Platzmangel) oder nicht fertig (Abbruch, Fehler) und ist noch nicht nachgeholt.</summary>
    public bool PrunePending => File.Exists(Path.Combine(Folder, RepoFormat.PrunePendingFile));

    private void MarkPrunePending()
    {
        try
        {
            Durable.WriteAtomic(Path.Combine(Folder, RepoFormat.PrunePendingFile), "1"u8, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // nur ein Merkzettel
        }
    }

    /// <summary>Zeitpunkt des letzten automatischen Index-Neuaufbaus (null = nie).</summary>
    internal DateTime? LastAutoRebuild
    {
        get
        {
            try
            {
                string path = Path.Combine(Folder, RepoFormat.RebuildStateFile);
                if (!File.Exists(path)) return null;
                return DateTime.TryParse(File.ReadAllText(path).Trim(), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t.ToUniversalTime() : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    private void SaveAutoRebuild()
    {
        try
        {
            var data = System.Text.Encoding.ASCII.GetBytes(DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
            Durable.WriteAtomic(Path.Combine(Folder, RepoFormat.RebuildStateFile), data, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // dann wird beim nächsten Mal erneut aufgebaut
        }
    }

    /// <summary>Merkdateien tragen den PC-Namen: ein Erfolg hier entdoppelte nur gegen eigene abgebrochene Läufe, nicht gegen die eines anderen PCs.</summary>
    internal static string UnfinishedPrefix => Environment.MachineName + "~";

    /// <summary>Löscht die Merkdateien abgebrochener Läufe dieses PCs (nach einem erfolgreichen Stand). Fehler zählen nicht.</summary>
    internal static void ClearUnfinishedMarkers(string folder)
    {
        string dir = Path.Combine(folder, RepoFormat.UnfinishedDir);
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, "*" + RepoFormat.UnfinishedExt).ToList())
            {
                string name = Path.GetFileName(f);
                // ohne „~“: Merkdatei einer älteren Version, Herkunft unbekannt
                if (name.StartsWith(UnfinishedPrefix, StringComparison.OrdinalIgnoreCase) || !name.Contains('~')) Durable.TryDelete(f);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // dann verfallen sie mit der Zeit
        }
    }

    /// <summary>Packs aus allen Merkdateien, solange die jüngste jünger als <paramref name="keepFor"/> ist (so halten wiederholte Fehlversuche auch frühere); sonst leer und abgelaufene Merkdateien weg (nicht bei <paramref name="dryRun"/>). null: Merkdateien nicht ganz lesbar, dann schützt alles.</summary>
    private HashSet<string>? UnfinishedPacks(TimeSpan keepFor, bool dryRun)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string dir = Path.Combine(Folder, RepoFormat.UnfinishedDir);
        List<string> files;
        // ohne Exists-Abkürzer: ein kurz unerreichbarer Ordner hieße sonst „nichts zu schützen“
        try
        {
            files = Directory.EnumerateFiles(dir, "*" + RepoFormat.UnfinishedExt)
                .Where(f => f.EndsWith(RepoFormat.UnfinishedExt, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        catch (DirectoryNotFoundException) when (Exists(Folder))
        {
            return set;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        DateTime newest = DateTime.MinValue;
        foreach (var f in files)
        {
            try
            {
                var t = File.GetLastWriteTimeUtc(f);
                if (t > newest) newest = t;
                foreach (var line in File.ReadAllLines(f))
                {
                    var name = line.Trim();
                    if (RepoFormat.IsName(name)) set.Add(name);
                }
            }
            catch (FileNotFoundException)
            {
                // gerade gelöscht (erfolgreicher Lauf)
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // unlesbar: welche Packs sie schützt, ist unbekannt
                return null;
            }
        }
        if (set.Count > 0 && DateTime.UtcNow - newest < keepFor) return set;
        if (!dryRun)
            foreach (var f in files) Durable.TryDelete(f);
        set.Clear();
        return set;
    }

    /// <summary>Löscht Packs ohne lebende Blöcke, packt fast leere um und entfernt Reste ohne Index; Packs abgebrochener Läufe bleiben. Bricht ohne Löschen ab, wenn Index oder Stand unlesbar ist oder ein Block fehlt (optional erst Neuaufbau); bei Lesern bleiben die Packs (<see cref="PrunePending"/>). Vor jeder Änderung wird die Sperre geprüft.</summary>
    public async Task<PruneResult> PruneAsync(PruneOptions? options = null, IProgress<RunProgress>? progress = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        options ??= new PruneOptions();
        lock (_writerGate)
        {
            if (_writer != null || _writerStarting)
                throw new RepoLockedException(L.T("Während einer Sicherung kann nicht aufgeräumt werden.", "Cannot clean up while a backup is running."));
        }
        // gelöschte Stände sind schon weg: scheitert das Aufräumen oder bricht es ab, holt es der nächste Lauf nach
        if (!options.DryRun) MarkPrunePending();
        using var lk = RepoLock.Acquire(Folder, L.T("Aufräumen", "cleanup"), options.TakeOverForeignLock);
        MaintenanceLock = lk;
        try
        {
            return await Task.Run(() => PruneCoreAsync(lk, options, progress, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            MaintenanceLock = null;
        }
    }

    private async Task<PruneResult> PruneCoreAsync(RepoLock lk, PruneOptions options, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var result = new PruneResult { DryRun = options.DryRun };
        void Report(string what, long done = 0, long total = 0) => progress?.Report(new RunProgress(RunPhase.Cleanup, done, total, Current: what));

        // 1. Frischer Stand von der Platte; jeder Zweifel → nichts löschen (beschädigter Index: auf Wunsch erst neu aufbauen).
        ChunkIndex idx;
        HashSet<string> idxFiles;
        HashSet<ChunkId> live;
        while (true)
        {
            Report(L.T("Index lesen", "Reading index"));
            var loaded = LoadIndexFromDisk();
            idx = loaded.Index;
            idxFiles = loaded.Files;
            var manifests = ReadAllManifests();
            var damaged = manifests.Where(m => m.Manifest == null).Select(m => m.Id).ToList();
            if (damaged.Count > 0)
                throw new RepoException(L.T("Aufräumen abgebrochen: Stände sind unlesbar (", "Cleanup aborted: snapshots are unreadable (")
                    + string.Join(", ", damaged) + L.T("). Bitte prüfen oder diese Stände löschen.", "). Please verify or delete these snapshots."));

            string? indexDamage = null;
            live = new HashSet<ChunkId>();
            if (loaded.Problems.Count > 0)
                indexDamage = L.T("Indexdateien sind unlesbar (", "index files are unreadable (") + string.Join("; ", loaded.Problems) + ").";
            else
            {
                Report(L.T("Benötigte Blöcke bestimmen", "Determining needed blocks"));
                var (missingIds, listMissing) = await CollectLiveAsync(idx, manifests, live, ct).ConfigureAwait(false);
                int missing = missingIds.Count;
                // Verlorene Blöcke nur merken, solange sie noch fehlen und gebraucht werden
                var state = LoadVerifyState();
                if (state != null && !options.DryRun && state.LostChunks.RemoveAll(c => !missingIds.Contains(c)) > 0) SaveVerifyState(state);
                bool rebuilt = result.IndexRebuild is { Complete: true };
                if (rebuilt && missing > 0 && !listMissing && !options.DryRun)
                {
                    state ??= new VerifyState();
                    state.LostChunks = missingIds.ToList();
                    SaveVerifyState(state);
                }
                // Hat ein Neuaufbau jedes Pack ganz gelesen, gibt es diese Blöcke nirgends mehr: melden und trotzdem aufräumen. Fehlt aber ein Blocklisten-Teil, ist unbekannt, was er braucht: dann nie weiter.
                if (missing > 0 && !listMissing && (rebuilt || missingIds.IsSubsetOf(state?.LostChunks ?? [])))
                    result.Problems.Add(L.T($"{missing} benötigte Blöcke sind in keinem Pack mehr vorhanden und verloren; betroffene Stände lassen sich nicht vollständig wiederherstellen. Bitte die Sicherung prüfen.",
                        $"{missing} needed blocks no longer exist in any pack and are lost; affected backups cannot be fully restored. Please verify the backup."));
                else if (missing > 0)
                    indexDamage = L.T($"{missing} benötigte Blöcke fehlen im Index.", $"{missing} needed blocks are missing from the index.");
            }
            if (indexDamage == null) break;

            string why = L.T("Aufräumen abgebrochen, damit nichts Benötigtes gelöscht wird: ", "Cleanup aborted so that nothing needed is deleted: ") + indexDamage;
            var last = LastAutoRebuild;
            bool recentlyTried = result.IndexRebuild != null || (last != null && !Fmt.InFuture(last.Value) && DateTime.UtcNow - last.Value < options.AutoRebuildEvery);
            if (!options.RebuildDamagedIndex || options.DryRun || recentlyTried)
            {
                if (recentlyTried)
                    why += L.T(" Der automatische Neuaufbau des Index hat das nicht behoben. Bitte die Sicherung prüfen.",
                        " Rebuilding the index automatically did not fix this. Please verify the backup.");
                else
                    why += L.T(" Der Index wird beim nächsten automatischen Aufräumen neu aufgebaut.",
                        " The index will be rebuilt during the next automatic cleanup.");
                throw new RepoIndexDamagedException(why);
            }
            // Unter derselben Sperre neu aufbauen, dann alles noch einmal von vorn
            result.Problems.Add(why + L.T(" Der Index wird neu aufgebaut.", " Rebuilding the index."));
            Report(L.T("Index neu aufbauen", "Rebuilding index"));
            // erst danach als Versuch merken: ein abgebrochener Neuaufbau (Abbruch, Herunterfahren) sperrte sonst eine Woche lang das Aufräumen
            try
            {
                result.IndexRebuild = RebuildIndexCore(lk, progress, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                SaveAutoRebuild();
                throw;
            }
            SaveAutoRebuild();
            result.Problems.AddRange(result.IndexRebuild.Problems);
        }

        // 2. Packs bewerten (nur kanonische Einträge zählen; Doppel sind tot, außer ihr Pack ersetzt ein fehlendes).
        var packs = idx.GetPacks();
        var (perPack, rescued) = CanonicalEntries(idx, packs);
        var liveBytes = new long[packs.Count];
        var liveCount = new int[packs.Count];
        for (int p = 0; p < packs.Count; p++)
            foreach (var e in perPack[p])
                if (live.Contains(e.Id))
                {
                    liveBytes[p] += RepoFormat.EntryHeaderSize + e.StoredLength;
                    liveCount[p]++;
                }

        // Packs abgebrochener Läufe: weder löschen noch umpacken (der nächste Versuch entdoppelt dagegen)
        var unfinished = UnfinishedPacks(options.KeepUnfinishedFor, options.DryRun);
        var delete = new List<int>();
        var repack = new List<int>();
        for (int p = 0; p < packs.Count; p++)
        {
            if (unfinished == null || unfinished.Contains(packs[p].Name))
            {
                if (liveCount[p] == 0) result.PacksKeptForRetry++;
                continue;
            }
            if (liveCount[p] == 0) delete.Add(p);
            else if (options.RepackBelow > 0 && liveBytes[p] < packs[p].Length * options.RepackBelow) repack.Add(p);
        }

        // Unvollständige Packs (ohne Index) und Temp-Dateien
        var cutoff = DateTime.UtcNow - options.OrphanMinAge;
        var orphans = new List<string>();
        // Nach einem Neuaufbau könnten verlorene Blöcke in von ihm verworfenen Packs stehen (vielleicht nur ein NAS-Aussetzer): die bleiben, solange Blöcke als verloren gelten; jüngere sind Reste und dürfen weg.
        DateTime? keepUpTo = LoadVerifyState()?.LostChunks.Count > 0 ? LastAutoRebuild ?? DateTime.MaxValue : null;
        foreach (var f in result.IndexRebuild == null ? AllPackFiles() : [])
        {
            if (idx.TryGetPack(Path.GetFileNameWithoutExtension(f), out _)) continue;
            try
            {
                var t = File.GetLastWriteTimeUtc(f);
                // ein Tag Spielraum: NAS-Uhr vor, FAT32 mit Ortszeit (Sommerzeit +1 h) ließe ein verworfenes Pack jünger aussehen
                if (t <= cutoff && (keepUpTo == null || t - keepUpTo.Value > TimeSpan.FromDays(1))) orphans.Add(f);
            }
            catch (IOException)
            {
                // gerade weg
            }
        }
        var temps = new List<string>();
        foreach (var dir in new[] { Folder, Path.Combine(Folder, RepoFormat.IndexDir), SnapshotsFolder, Path.Combine(Folder, RepoFormat.UnfinishedDir) })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*" + RepoFormat.TmpExt))
                if (Durable.IsTempName(f) && File.GetLastWriteTimeUtc(f) <= cutoff) temps.Add(f);
        }

        if (options.DryRun)
        {
            result.PacksDeleted = delete.Count;
            result.PacksRepacked = repack.Count;
            result.OrphanPacksDeleted = orphans.Count;
            result.TempFilesDeleted = temps.Count;
            result.ChunksRemoved = delete.Sum(p => (long)perPack[p].Count) + repack.Sum(p => (long)(perPack[p].Count - liveCount[p]));
            result.BytesFreed = delete.Sum(p => packs[p].Length) + repack.Sum(p => packs[p].Length - liveBytes[p])
                                + orphans.Sum(f => SafeLength(f));
            return result;
        }
        ct.ThrowIfCancellationRequested();

        // Liest gerade ein anderer Vorgang? Dann keine Packs anrühren (sein Stand könnte gerade überzählig sein) und beim nächsten Lauf nachholen.
        bool DeferForReaders()
        {
            if (LiveReaders() == 0) return false;
            if (!result.SkippedForReaders)
            {
                result.SkippedForReaders = true;
                result.Problems.Add(L.T("Aufräumen verschoben: Ein anderer Vorgang liest gerade aus der Sicherung. Der Platz wird beim nächsten Lauf freigegeben.",
                    "Cleanup postponed: another operation is currently reading from the backup. The space will be freed during the next run."));
            }
            MarkPrunePending();
            return true;
        }

        // 2b. Reste zuerst: braucht keinen neuen Index und schafft Platz (bei vollem Ziel scheiterte sonst schon die Indexdatei).
        Report(L.T("Reste entfernen", "Removing leftovers"));
        lk.EnsureHeld();
        // Packs außerhalb des Index nur ohne Leser: ein Leser mit älterem Index liest vielleicht gerade daraus
        foreach (var f in LiveReaders() == 0 ? orphans : [])
        {
            long len = SafeLength(f);
            if (Durable.TryDelete(f))
            {
                result.OrphanPacksDeleted++;
                result.BytesFreed += len;
            }
        }
        foreach (var f in temps)
            if (Durable.TryDelete(f)) result.TempFilesDeleted++;

        if (DeferForReaders())
        {
            Report(L.T("Fertig", "Done"));
            return result;
        }

        var currentIdxFiles = new HashSet<string>(idxFiles, StringComparer.OrdinalIgnoreCase);
        int filesWritten = 0;
        try
        {
            // 3. Packs ohne Lebendes: erst Index ohne sie, dann Dateien löschen (gibt vor dem Umpacken Platz frei).
            var deleteSet = new HashSet<int>(delete);
            // Auch ohne Löschen neu schreiben, wenn Doppel für fehlende Packs maßgeblich wurden: erst dann sind die Blöcke lesbar
            if (delete.Count > 0 || rescued > 0)
            {
                Report(L.T("Leere Packs löschen", "Deleting empty packs"));
                // Leser direkt vor dem Löschen erneut prüfen: einer kann seit der ersten Prüfung begonnen haben
                lk.EnsureHeld();
                if (DeferForReaders()) deleteSet.Clear();
                else
                {
                    var keep = Enumerable.Range(0, packs.Count).Where(p => !deleteSet.Contains(p))
                        .Select(p => new IndexPack(packs[p].Name, packs[p].Length, perPack[p]));
                    if (RewriteIndex(keep, currentIdxFiles, ref filesWritten))
                    {
                        lk.EnsureHeld();
                        foreach (int p in delete)
                        {
                            string path = RepoFormat.PackPath(Folder, packs[p].Name);
                            long len = SafeLength(path);
                            if (!File.Exists(path) || Durable.TryDelete(path))
                            {
                                result.PacksDeleted++;
                                result.ChunksRemoved += perPack[p].Count;
                                result.BytesFreed += len;
                            }
                        }
                    }
                    else result.Problems.Add(L.T("Alte Indexdateien ließen sich nicht löschen; Packs bleiben vorerst.", "Old index files could not be deleted; packs are kept for now."));
                    currentIdxFiles = new HashSet<string>(ListIndexFiles().Select(f => Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase);
                }
            }

            // 4. Umpacken, bei wenig Platz portionsweise: jede gibt Platz für die nächste frei, ein nicht lesbares Pack hält die übrigen nicht auf
            var movedOut = new HashSet<int>();
            var movedTo = new List<IndexPack>();
            for (var rest = repack; rest.Count > 0 && !result.SkippedForReaders;)
            {
                var portion = FitToFreeSpace(rest, packs, liveBytes);
                if (portion.Count == 0)
                {
                    result.PacksWithoutSpace = rest.Count;
                    result.Problems.Add(L.T($"Zu wenig Platz am Ziel, um alles umzupacken: {rest.Count} von {repack.Count} Packs bleiben vorerst.",
                        $"Not enough space on the target to repack everything: {rest.Count} of {repack.Count} packs are kept for now."));
                    break;
                }
                rest = rest.Except(portion).ToList();
                var (newPacks, done) = await RepackAsync(idx, packs, perPack, portion, live, result, progress, ct).ConfigureAwait(false);
                if (done.Count > 0)
                {
                    try
                    {
                        lk.EnsureHeld();
                    }
                    catch
                    {
                        foreach (var np in newPacks) Durable.TryDelete(RepoFormat.PackPath(Folder, np.Name));
                        throw;
                    }
                    if (DeferForReaders()) done.Clear();
                }
                if (done.Count == 0)
                {
                    foreach (var np in newPacks) Durable.TryDelete(RepoFormat.PackPath(Folder, np.Name));
                    continue;
                }
                movedOut.UnionWith(done);
                movedTo.AddRange(newPacks);
                var keep = Enumerable.Range(0, packs.Count).Where(p => !deleteSet.Contains(p) && !movedOut.Contains(p))
                    .Select(p => new IndexPack(packs[p].Name, packs[p].Length, perPack[p]))
                    .Concat(movedTo);
                if (!RewriteIndex(keep, currentIdxFiles, ref filesWritten, newPacks))
                {
                    result.Problems.Add(L.T("Alte Indexdateien ließen sich nicht löschen; umgepackte Packs bleiben vorerst.", "Old index files could not be deleted; repacked packs are kept for now."));
                    break;
                }
                lk.EnsureHeld();
                foreach (int p in done)
                {
                    string path = RepoFormat.PackPath(Folder, packs[p].Name);
                    long len = SafeLength(path);
                    if (Durable.TryDelete(path))
                    {
                        result.PacksRepacked++;
                        result.ChunksRemoved += perPack[p].Count - liveCount[p];
                        result.BytesFreed += len;
                    }
                }
                foreach (var np in newPacks) result.BytesFreed -= np.Length;
                if (rest.Count > 0) currentIdxFiles = new HashSet<string>(ListIndexFiles().Select(f => Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase);
            }

            // 5. Viele kleine Indexdateien (z. B. aus langen Sicherungen) zusammenfassen: Öffnen auf dem NAS wird schneller.
            if (ListIndexFiles().Count > Math.Max(1, ConsolidateIndexAbove))
            {
                var cur = LoadIndexFromDisk();
                if (cur.Problems.Count == 0)
                {
                    lk.EnsureHeld();
                    RewriteIndex(CanonicalPacks(cur.Index), cur.Files, ref filesWritten);
                }
            }

            result.IndexFilesWritten = filesWritten;
            // Verschobenes Aufräumen ist nachgeholt; was mangels Platz liegen blieb, holt der nächste Lauf nach
            if (result.PacksWithoutSpace > 0) MarkPrunePending();
            else if (!result.SkippedForReaders) Durable.TryDelete(Path.Combine(Folder, RepoFormat.PrunePendingFile));
        }
        finally
        {
            // In jedem Fall den Index so übernehmen, wie er jetzt auf der Platte steht (sonst beim nächsten Zugriff).
            try
            {
                var fresh = LoadIndexFromDisk();
                SetIndex(fresh.Index, fresh.Problems, fresh.Files, fresh.Signature);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lock (_indexGate) _indexSignature = "";
            }
        }
        Report(L.T("Fertig", "Done"));
        return result;
    }

    /// <summary>Sammelt alle benötigten Blöcke; liefert die im Index fehlenden und ob ein Blocklisten-Teil fehlte (Inhalt dann unbekannt). Unlesbare Blocklisten: Abbruch.</summary>
    private async Task<(HashSet<ChunkId> Missing, bool ListMissing)> CollectLiveAsync(ChunkIndex idx, List<(string Id, SnapshotManifest? Manifest, string? Error)> manifests,
        HashSet<ChunkId> live, CancellationToken ct)
    {
        var missing = new HashSet<ChunkId>();
        var expanded = new HashSet<ChunkId>();
        bool listMissing = false;
        using var reader = new ChunkReader(this, idx);
        foreach (var (id, m, _) in manifests)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var part in Partitions(m!))
            {
                bool partsMissing = false;
                foreach (var r in part.BlockList)
                {
                    live.Add(r.Id);
                    if (!idx.Contains(r.Id))
                    {
                        missing.Add(r.Id);
                        partsMissing = true;
                    }
                }
                if (partsMissing)
                {
                    listMissing = true;
                    continue;
                }
                // Schon gelieferte Teile haben dieselben Blöcke: bei „für immer inkrementell“ fast alles, sonst läse das Aufräumen jede Blockliste je Stand neu.
                var fresh = NotExpanded(part.BlockList, expanded);
                if (fresh.Count == 0) continue;
                IReadOnlyList<BlockRef> blocks;
                try
                {
                    blocks = await ReadBlockListPartsAsync(reader, fresh, expanded, ct).ConfigureAwait(false);
                }
                catch (RepoCorruptException ex)
                {
                    throw new RepoException(L.T("Aufräumen abgebrochen: Blockliste von ", "Cleanup aborted: block list of ") + id
                        + L.T(" ist unlesbar. ", " is unreadable. ") + ex.Message, ex);
                }
                foreach (var b in blocks)
                {
                    live.Add(b.Id);
                    if (!idx.Contains(b.Id)) missing.Add(b.Id);
                }
            }
        }
        return (missing, listMissing);
    }

    /// <summary>Gelesene Teile von Blocklisten beim Prüfen und Aufräumen (für Tests).</summary>
    internal long BlockListPartsRead => Interlocked.Read(ref _blockListPartsRead);

    private long _blockListPartsRead;

    /// <summary>Teile einer Blockliste, die noch nicht gelesen wurden (Reihenfolge bleibt).</summary>
    private static List<ChunkRef> NotExpanded(List<ChunkRef> parts, HashSet<ChunkId> expanded)
    {
        var fresh = new List<ChunkRef>(parts.Count);
        foreach (var r in parts)
            if (!expanded.Contains(r.Id)) fresh.Add(r);
        return fresh;
    }

    /// <summary>Merkt Teile erst nach dem Lesen als gelesen (ein unlesbarer wird beim nächsten Stand erneut versucht); jeder Teil steht für sich (<see cref="BlockListCodec"/>).</summary>
    private async Task<IReadOnlyList<BlockRef>> ReadBlockListPartsAsync(ChunkReader reader, List<ChunkRef> fresh, HashSet<ChunkId> expanded,
        CancellationToken ct)
    {
        Interlocked.Add(ref _blockListPartsRead, fresh.Count);
        var blocks = await reader.ReadBlockListAsync(fresh, ct).ConfigureAwait(false);
        foreach (var r in fresh) expanded.Add(r.Id);
        return blocks;
    }

    /// <summary>Je Pack die maßgeblichen Einträge (ohne Doppel); Packs ohne solche fallen weg.</summary>
    private List<IndexPack> CanonicalPacks(ChunkIndex idx)
    {
        var packs = idx.GetPacks();
        var lists = CanonicalEntries(idx, packs).Lists;
        return packs.Select((p, i) => new IndexPack(p.Name, p.Length, lists[i])).Where(p => p.Entries.Count > 0).ToList();
    }

    /// <summary>Maßgebliche Einträge je Pack. Fehlt das maßgebliche Pack, wird ein Doppel in einem vorhandenen maßgeblich, sonst wäre der Block verloren; Rescued = so umgesetzte.</summary>
    private (List<IndexEntry>[] Lists, int Rescued) CanonicalEntries(ChunkIndex idx, List<PackInfo> packs)
    {
        var lists = new List<IndexEntry>[packs.Count];
        for (int i = 0; i < lists.Length; i++) lists[i] = new List<IndexEntry>();
        // Existenz je Pack nur einmal prüfen und nur für Packs mit Doppeln (auf dem NAS kostet jede Abfrage)
        var exists = new bool?[packs.Count];
        bool Exists(int p) => exists[p] ??= File.Exists(RepoFormat.PackPath(Folder, packs[p].Name));
        var spare = new Dictionary<ChunkId, (int Pack, IndexEntry Entry)>();
        idx.ForEach((id, loc, canonical) =>
        {
            var e = new IndexEntry(id, loc.Offset, loc.StoredLength, loc.RawLength);
            if (canonical) lists[loc.Pack].Add(e);
            else if (!spare.ContainsKey(id) && idx.TryGet(id, out var c) && c.Pack != loc.Pack && !Exists(c.Pack) && Exists(loc.Pack))
                spare[id] = (loc.Pack, e);
        });
        if (spare.Count == 0) return (lists, 0);
        foreach (int p in spare.Keys.Select(id => idx.TryGet(id, out var c) ? c.Pack : -1).Where(p => p >= 0).Distinct())
            lists[p].RemoveAll(e => spare.ContainsKey(e.Id));
        foreach (var (pack, e) in spare.Values) lists[pack].Add(e);
        return (lists, spare.Count);
    }

    private static long SafeLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>Beim Umpacken nicht für Blöcke verfügbar: der vorab belegte Platz des letzten neuen Packs und die neuen Indexdateien neben den alten.</summary>
    internal long RepackReserve() => PackSize + RepoFormat.MaxChunkSize / 16 + 2 * ListIndexInfos().Sum(f => f.Length);

    /// <summary>Alte und neue Packs liegen beim Umpacken nebeneinander: was davon auf das Ziel passt, das Lohnendste zuerst. Sonst scheiterte auf einem fast vollen Ziel jeder Versuch ganz.</summary>
    private List<int> FitToFreeSpace(List<int> repack, List<PackInfo> packs, long[] liveBytes)
    {
        long free = FreeSpaceForTests?.Invoke() ?? (Native.GetDiskFreeSpaceEx(Folder.TrimEnd('\\') + "\\", out ulong f, out _, out _) ? (long)Math.Min(f, long.MaxValue) : -1);
        if (free < 0) return repack; // unbekannt
        long room = free - RepackReserve();
        if (repack.Sum(p => liveBytes[p]) <= room) return repack;
        var fit = new List<int>();
        foreach (int p in repack.OrderBy(p => (double)liveBytes[p] / packs[p].Length))
        {
            if (liveBytes[p] > room) continue;
            room -= liveBytes[p];
            fit.Add(p);
        }
        return fit;
    }

    /// <summary>Kopiert lebende Blöcke geprüft in neue Packs; liefert die dauerhaft geschriebenen neuen und die ganz umgepackten alten. Packs mit Lesefehlern bleiben.</summary>
    private async Task<(List<IndexPack> NewPacks, List<int> Done)> RepackAsync(ChunkIndex idx, List<PackInfo> packs, List<IndexEntry>[] perPack,
        List<int> repack, HashSet<ChunkId> live, PruneResult result, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var newPacks = new List<IndexPack>();
        var done = new List<int>();
        PackAppender? appender = null;
        long total = repack.Sum(p => (long)perPack[p].Count), copied = 0;
        int bufferSize = (int)Math.Clamp(PackSize, 64 * 1024, Math.Max(64 * 1024, WriteBufferSize));
        try
        {
            using var reader = new ChunkReader(this, idx);
            foreach (int p in repack)
            {
                ct.ThrowIfCancellationRequested();
                var name = packs[p].Name;
                progress?.Report(new RunProgress(RunPhase.Cleanup, copied, total, Current: L.T("Umpacken ", "Repacking ") + name));
                bool ok = true;
                foreach (var e in perPack[p].Where(e => live.Contains(e.Id)).OrderBy(e => e.Offset))
                {
                    int len = RepoFormat.EntryHeaderSize + e.StoredLength;
                    var buf = ArrayPool<byte>.Shared.Rent(len);
                    var scratch = ArrayPool<byte>.Shared.Rent(Math.Max(1, e.RawLength));
                    try
                    {
                        int n = await reader.ReadRawAsync(name, e.Offset, buf.AsMemory(0, len), ct).ConfigureAwait(false);
                        if (n < len) throw new ChunkDataException(L.T("Pack ist abgeschnitten", "Pack is truncated"));
                        var h = Codec.DecodeEntry(buf.AsSpan(0, len), e.StoredLength, e.RawLength, e.Id, scratch);
                        appender ??= new PackAppender(Folder, Encrypted, PackSize, bufferSize);
                        appender.Append(buf.AsSpan(0, len), h with { Id = e.Id });
                    }
                    catch (Exception ex) when (ex is ChunkDataException or RepoCorruptException or PackMissingException)
                    {
                        if (ex is PackMissingException or RepoCorruptException { InnerException: IOException } && !Exists(Folder)) throw;
                        ok = false;
                        result.Problems.Add(ChunkReader.Where(name, e.Offset) + ex.Message + L.T(" – Pack bleibt unverändert", " – pack left unchanged"));
                        break;
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buf);
                        ArrayPool<byte>.Shared.Return(scratch);
                    }
                    copied++;
                    if (appender!.Length >= PackSize)
                    {
                        long l = appender.Seal();
                        newPacks.Add(new IndexPack(appender.Name, l, appender.Entries.ToArray()));
                        appender = null;
                    }
                }
                if (ok) done.Add(p);
            }
            if (appender != null)
            {
                if (appender.Entries.Count > 0)
                {
                    long l = appender.Seal();
                    newPacks.Add(new IndexPack(appender.Name, l, appender.Entries.ToArray()));
                }
                else appender.Discard();
                appender = null;
            }
            // die alten Packs sind gleich die einzige Kopie: die neuen erst ungepuffert zurücklesen (Schreibfehler am Ziel, gefälschter Stick)
            if (newPacks.Count > 0 && await ReadBackAsync(newPacks, ct).ConfigureAwait(false) is { } wrong)
            {
                foreach (var np in newPacks) Durable.TryDelete(RepoFormat.PackPath(Folder, np.Name));
                result.Problems.Add(wrong + L.T(" – neu geschrieben falsch, umgepackte Packs bleiben unverändert", " – written wrong, repacked packs left unchanged"));
                return (new List<IndexPack>(), new List<int>());
            }
            return (newPacks, done);
        }
        catch
        {
            // Neue Packs haben noch keinen Index: sofort wieder weg (wichtig bei vollem Ziel).
            appender?.Discard();
            foreach (var np in newPacks) Durable.TryDelete(RepoFormat.PackPath(Folder, np.Name));
            throw;
        }
    }

    /// <summary>Liest neu geschriebene Packs ungepuffert und prüft jeden Eintrag; liefert die erste Abweichung oder null.</summary>
    private async Task<string?> ReadBackAsync(List<IndexPack> written, CancellationToken ct)
    {
        foreach (var np in written) BeforeReadBack?.Invoke(RepoFormat.PackPath(Folder, np.Name));
        using var reader = new ChunkReader(this, uncached: true);
        foreach (var np in written)
        {
            foreach (var e in np.Entries)
            {
                ct.ThrowIfCancellationRequested();
                int len = RepoFormat.EntryHeaderSize + e.StoredLength;
                var buf = ArrayPool<byte>.Shared.Rent(len);
                var scratch = ArrayPool<byte>.Shared.Rent(Math.Max(1, e.RawLength));
                try
                {
                    int n = await reader.ReadRawAsync(np.Name, e.Offset, buf.AsMemory(0, len), ct).ConfigureAwait(false);
                    if (n < len) return ChunkReader.Where(np.Name, e.Offset) + L.T("Pack ist abgeschnitten", "Pack is truncated");
                    Codec.DecodeEntry(buf.AsSpan(0, len), e.StoredLength, e.RawLength, e.Id, scratch);
                }
                catch (Exception ex) when (ex is ChunkDataException or RepoCorruptException or PackMissingException)
                {
                    return ChunkReader.Where(np.Name, e.Offset) + ex.Message;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buf);
                    ArrayPool<byte>.Shared.Return(scratch);
                }
            }
        }
        return null;
    }

    /// <summary>Baut alle Indexdateien aus den Packs neu (jeder Eintrag geprüft, Beschädigtes übersprungen). Für nicht ganz lesbare Packs kommen ungelesene Stellen aus alten Indexdateien; unlesbare alte bleiben dann liegen, damit das Aufräumen das Pack nicht löscht.</summary>
    public async Task<RebuildIndexResult> RebuildIndexAsync(IProgress<RunProgress>? progress = null, CancellationToken ct = default,
        bool takeOverForeignLock = false)
    {
        ThrowIfDisposed();
        lock (_writerGate)
        {
            if (_writer != null || _writerStarting)
                throw new RepoLockedException(L.T("Während einer Sicherung nicht möglich.", "Not possible while a backup is running."));
        }
        using var lk = RepoLock.Acquire(Folder, L.T("Index neu aufbauen", "rebuild index"), takeOverForeignLock);
        MaintenanceLock = lk;
        try
        {
            return await Task.Run(() => RebuildIndexCore(lk, progress, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            MaintenanceLock = null;
        }
    }

    private RebuildIndexResult RebuildIndexCore(RepoLock lk, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var result = new RebuildIndexResult();
        var files = AllPackFiles();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        long total = files.Sum(SafeLength), done = 0;
        var sw = Stopwatch.StartNew();
        var scanned = new Dictionary<string, IndexPack>(StringComparer.OrdinalIgnoreCase);
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        // nicht vollständig gelesene Packs → ab welcher Stelle der Scan nichts mehr lesen konnte
        var incompletePacks = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            result.PacksScanned++;
            progress?.Report(new RunProgress(RunPhase.Cleanup, done, total, result.PacksScanned, files.Length, Path.GetFileName(f),
                sw.Elapsed.TotalSeconds > 0 ? done / sw.Elapsed.TotalSeconds : 0));
            string name = Path.GetFileNameWithoutExtension(f);
            long len = PackLength(f);
            lengths[name] = len;
            paths[name] = f;
            var p = ScanPack(f, result.Problems, ct, out bool incomplete, out long unreadFrom);
            done += len;
            if (incomplete) incompletePacks[name] = unreadFrom;
            if (p != null) scanned[name] = p;
        }

        // Alte Indexdateien: lesbare sind gleich ersetzt; für unvollständig gelesene Packs Einträge aus nicht gelesenen Stellen übernehmen.
        var oldReadable = new List<string>();
        var oldUnreadable = new List<string>();
        int merged = 0;
        foreach (var f in ListIndexFiles())
        {
            ct.ThrowIfCancellationRequested();
            List<IndexPack> oldPacks;
            try
            {
                oldPacks = IndexFile.Parse(File.ReadAllBytes(f), Keys);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                oldUnreadable.Add(Path.GetFileName(f));
                continue;
            }
            oldReadable.Add(Path.GetFileName(f));
            foreach (var op in oldPacks)
            {
                if (!incompletePacks.TryGetValue(op.Name, out long unreadFrom) || !lengths.TryGetValue(op.Name, out long fileLength)) continue;
                // Größe unbekannt (kurzer Aussetzer): die aus dem alten Index, sonst fiele jeder alte Eintrag des Packs weg
                if (fileLength <= 0) fileLength = op.Length;
                merged += MergeOldEntries(scanned, op, paths[op.Name], fileLength, unreadFrom, result.Problems);
            }
        }
        if (merged > 0)
            result.Problems.Add(L.T($"{merged} Einträge aus alten Indexdateien übernommen (Packs nicht vollständig lesbar).",
                $"{merged} entries taken over from old index files (packs not fully readable)."));

        var packs = scanned.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        result.PacksIndexed = packs.Count;
        // verworfene beschädigte Einträge zählen als gelesen (die sind wirklich weg), Lesefehler nicht
        bool allRead = incompletePacks.Values.All(u => u == long.MaxValue);
        result.Complete = allRead;
        result.ChunksIndexed = packs.Sum(p => (long)p.Entries.Count);

        // Unlesbare alte Indexdateien nur löschen, wenn jedes Pack ganz gelesen wurde: sonst steht darin vielleicht das Einzige über ein Pack.
        var delete = new List<string>(oldReadable);
        if (allRead) delete.AddRange(oldUnreadable);
        else if (oldUnreadable.Count > 0)
            result.Problems.Add(L.T("Unlesbare alte Indexdateien bleiben erhalten, weil nicht alle Packs vollständig lesbar waren: ",
                "Unreadable old index files are kept because not all packs were fully readable: ") + string.Join(", ", oldUnreadable));

        int written = 0;
        // Ohne gültige Sperre den Index nicht ersetzen (ein anderer Vorgang könnte gerade schreiben oder aufräumen)
        lk.EnsureHeld();
        if (!RewriteIndex(packs, delete, ref written))
            result.Problems.Add(L.T("Alte Indexdateien ließen sich nicht alle löschen.", "Not all old index files could be deleted."));

        // Nicht vollständig gelesene Packs gelten wieder als ungeprüft: die nächste Prüfung liest sie ganz
        if (incompletePacks.Count > 0 && LoadVerifyState() is { } state)
        {
            int before = state.VerifiedPacks.Count;
            state.VerifiedPacks = state.VerifiedPacks.Where(p => !incompletePacks.ContainsKey(p)).ToList();
            if (state.VerifiedPacks.Count != before) SaveVerifyState(state);
        }

        var fresh = LoadIndexFromDisk();
        SetIndex(fresh.Index, fresh.Problems, fresh.Files, fresh.Signature);
        return result;
    }

    /// <summary>Übernimmt aus einem alten Index nur Einträge ab <paramref name="unreadFrom"/>, wo der Scan nichts lesen konnte, geprüft; Verworfenes kommt nie zurück (sonst Entdoppelung gegen Beschädigtes), Unlesbares ungeprüft.</summary>
    private int MergeOldEntries(Dictionary<string, IndexPack> scanned, IndexPack old, string path, long fileLength, long unreadFrom,
        List<string> problems)
    {
        scanned.TryGetValue(old.Name, out var cur);
        var known = new HashSet<ChunkId>();
        var offsets = new HashSet<uint>();
        var entries = new List<IndexEntry>();
        if (cur != null)
        {
            foreach (var e in cur.Entries)
            {
                known.Add(e.Id);
                offsets.Add(e.Offset);
            }
            entries.AddRange(cur.Entries);
        }
        var candidates = old.Entries.Where(e => e.Offset >= unreadFrom && e.Offset >= RepoFormat.PackHeaderSize
                                                && e.Offset + (long)RepoFormat.EntryHeaderSize + e.StoredLength <= fileLength).ToList();
        if (candidates.Count == 0) return 0;
        FileStream? fs = null;
        try
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // gar nicht lesbar: Kandidaten ungeprüft übernehmen
        }
        int added = 0;
        using var again = new ChunkReader(this, uncached: true);
        using (fs)
        {
            foreach (var e in candidates)
            {
                if (known.Contains(e.Id) || offsets.Contains(e.Offset)) continue;
                // einmal falsch gelesen verwirft ihn erst nach einem zweiten (ungepufferten) Lesen: Verworfenes kommt nie zurück
                if (fs != null && CheckEntry(fs, e) == false && !RecheckEntry(again, old.Name, e))
                {
                    problems.Add(ChunkReader.Where(old.Name, e.Offset) + L.T("Eintrag aus altem Index ist beschädigt und wird nicht übernommen",
                        "entry from old index is damaged and is not taken over"));
                    continue;
                }
                entries.Add(e);
                known.Add(e.Id);
                offsets.Add(e.Offset);
                added++;
            }
        }
        if (added > 0)
        {
            entries.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            scanned[old.Name] = new IndexPack(old.Name, cur?.Length ?? fileLength, entries);
        }
        return added;
    }

    /// <summary>Zweites, ungepuffertes Lesen eines beim ersten Mal falschen Eintrags; true = jetzt in Ordnung oder unlesbar (wird wie Unlesbares ungeprüft übernommen).</summary>
    private bool RecheckEntry(ChunkReader reader, string pack, IndexEntry e)
    {
        BeforeReread?.Invoke();
        int len = RepoFormat.EntryHeaderSize + e.StoredLength;
        var buf = ArrayPool<byte>.Shared.Rent(len);
        var dest = ArrayPool<byte>.Shared.Rent(Math.Max(1, e.RawLength));
        try
        {
            int n = reader.ReadRawAsync(pack, e.Offset, buf.AsMemory(0, len), CancellationToken.None).AsTask().GetAwaiter().GetResult();
            if (n < len) return false;
            Codec.DecodeEntry(buf.AsSpan(0, len), e.StoredLength, e.RawLength, e.Id, dest);
            return true;
        }
        catch (ChunkDataException)
        {
            return false;
        }
        catch (RepoCorruptException ex) when (ex.InnerException is IOException)
        {
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
            ArrayPool<byte>.Shared.Return(dest);
        }
    }

    /// <summary>Liest einen Eintrag und prüft ihn gegen seinen Schlüssel: true in Ordnung, false beschädigt, null unlesbar.</summary>
    private bool? CheckEntry(FileStream fs, IndexEntry e)
    {
        int len = RepoFormat.EntryHeaderSize + e.StoredLength;
        var buf = ArrayPool<byte>.Shared.Rent(len);
        var dest = ArrayPool<byte>.Shared.Rent(Math.Max(1, e.RawLength));
        try
        {
            fs.Position = e.Offset;
            fs.ReadExactly(buf, 0, len);
            Codec.DecodeEntry(buf.AsSpan(0, len), e.StoredLength, e.RawLength, e.Id, dest);
            return true;
        }
        catch (ChunkDataException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
            ArrayPool<byte>.Shared.Return(dest);
        }
    }

    /// <summary>Sammelt alle gültigen Einträge eines Packs. incomplete: nicht alles lesbar (ein abgerissenes Ende zählt nicht); unreadFrom: ab hier nichts gelesen, long.MaxValue = alles.</summary>
    private IndexPack? ScanPack(string path, List<string> problems, CancellationToken ct, out bool incomplete, out long unreadFrom)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        incomplete = false;
        unreadFrom = long.MaxValue;
        var entries = new List<IndexEntry>();
        long length = 0;
        long pos = 0;
        using var again = new ChunkReader(this, uncached: true);
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            length = fs.Length;
            var head = new byte[RepoFormat.PackHeaderSize];
            if (length < head.Length)
            {
                problems.Add(name + ": " + L.T("zu kurz", "too short"));
                return null;
            }
            fs.ReadExactly(head);
            if (RepoFormat.CheckPackHeader(head, name, Encrypted) is { } why)
            {
                // die Einträge dahinter prüfen sich selbst: trotzdem lesen, sonst gälte das Pack als ungelesen und das Aufräumen bräche für immer ab
                problems.Add(name + ": " + why);
                incomplete = true;
            }
            pos = RepoFormat.PackHeaderSize;
            var eh = new byte[RepoFormat.EntryHeaderSize];
            while (pos + RepoFormat.EntryHeaderSize <= length)
            {
                ct.ThrowIfCancellationRequested();
                fs.Position = pos;
                fs.ReadExactly(eh);
                // wie beim Inhalt: einmal falsch gelesen verwirft den Eintrag erst nach einem zweiten (ungepufferten) Lesen
                if (!EntryHeader.TryRead(eh, out var h) && !RereadHeader(again, name, pos, eh, out h))
                {
                    incomplete = true;
                    long next = FindNextEntryHeader(fs, pos + 1, length, ct);
                    if (next < 0)
                    {
                        problems.Add(ChunkReader.Where(name, pos) + L.T("Eintragskopf unlesbar, dahinter kein gültiger Eintrag mehr",
                            "entry header unreadable, no valid entry after it"));
                        break;
                    }
                    problems.Add(ChunkReader.Where(name, pos) + L.T("Eintragskopf unlesbar, weiter ab ", "entry header unreadable, continuing at ")
                        + next.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    pos = next;
                    continue;
                }
                int len = RepoFormat.EntryHeaderSize + h.StoredLength;
                if (pos + len > length || pos + len > uint.MaxValue)
                {
                    problems.Add(ChunkReader.Where(name, pos) + L.T("Eintrag abgeschnitten", "entry truncated"));
                    break;
                }
                var buf = ArrayPool<byte>.Shared.Rent(len);
                var dest = ArrayPool<byte>.Shared.Rent(Math.Max(1, h.RawLength));
                try
                {
                    eh.CopyTo(buf, 0);
                    fs.ReadExactly(buf, RepoFormat.EntryHeaderSize, h.StoredLength);
                    var id = Codec.DecodeVerified(buf.AsSpan(0, len), h, null, dest);
                    entries.Add(new IndexEntry(id, (uint)pos, h.StoredLength, h.RawLength));
                }
                catch (ChunkDataException ex)
                {
                    // einmal falsch gelesen kann auch eine wackelige Verbindung sein: erst ein zweites (ungepuffertes) Lesen verwirft ihn
                    if (Reread(again, name, pos, h, buf, len, dest) is { } id) entries.Add(new IndexEntry(id, (uint)pos, h.StoredLength, h.RawLength));
                    else
                    {
                        incomplete = true;
                        problems.Add(ChunkReader.Where(name, pos) + ex.Message);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buf);
                    ArrayPool<byte>.Shared.Return(dest);
                }
                pos += len;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lesefehler: was bis hierher gefunden wurde, bleibt gültig; ab hier ist nichts gelesen
            incomplete = true;
            unreadFrom = pos;
            problems.Add(name + ": " + ex.Message);
        }
        return entries.Count > 0 ? new IndexPack(name, length, entries) : null;
    }

    /// <summary>Liest einen beim ersten Mal falschen Eintrag erneut ungepuffert; null = wieder falsch, Lesefehler als IOException.</summary>
    private ChunkId? Reread(ChunkReader reader, string pack, long pos, EntryHeader h, byte[] buf, int len, byte[] dest)
    {
        BeforeReread?.Invoke();
        try
        {
            int n = reader.ReadRawAsync(pack, pos + RepoFormat.EntryHeaderSize, buf.AsMemory(RepoFormat.EntryHeaderSize, h.StoredLength), CancellationToken.None)
                .AsTask().GetAwaiter().GetResult();
            return n < h.StoredLength ? null : Codec.DecodeVerified(buf.AsSpan(0, len), h, null, dest);
        }
        catch (ChunkDataException)
        {
            return null;
        }
        catch (RepoCorruptException ex) when (ex.InnerException is IOException io)
        {
            throw io;
        }
    }

    /// <summary>Liest einen beim ersten Mal unlesbaren Eintragskopf erneut ungepuffert in <paramref name="eh"/>; Lesefehler als IOException.</summary>
    private bool RereadHeader(ChunkReader reader, string pack, long pos, byte[] eh, out EntryHeader h)
    {
        BeforeReread?.Invoke();
        try
        {
            int n = reader.ReadRawAsync(pack, pos, eh.AsMemory(), CancellationToken.None).AsTask().GetAwaiter().GetResult();
            if (n == eh.Length && EntryHeader.TryRead(eh, out h)) return true;
        }
        catch (RepoCorruptException ex) when (ex.InnerException is IOException io)
        {
            throw io;
        }
        h = default;
        return false;
    }

    /// <summary>Sucht ab <paramref name="from"/> den nächsten Eintragskopf mit gültiger Prüfsumme; -1 = keiner mehr.</summary>
    private static long FindNextEntryHeader(FileStream fs, long from, long length, CancellationToken ct)
    {
        const int Window = 1 << 20;
        byte lo = (byte)(RepoFormat.EntryMagic & 0xFF), hi = (byte)(RepoFormat.EntryMagic >> 8);
        var buf = new byte[Window + RepoFormat.EntryHeaderSize];
        long start = from;
        while (start + RepoFormat.EntryHeaderSize <= length)
        {
            ct.ThrowIfCancellationRequested();
            int want = (int)Math.Min(buf.Length, length - start);
            fs.Position = start;
            fs.ReadExactly(buf, 0, want);
            int last = want - RepoFormat.EntryHeaderSize;
            for (int i = 0; i <= last; i++)
            {
                if (buf[i] != lo || buf[i + 1] != hi) continue;
                if (EntryHeader.TryRead(buf.AsSpan(i, RepoFormat.EntryHeaderSize), out _)) return start + i;
            }
            start += last + 1;
        }
        return -1;
    }
}

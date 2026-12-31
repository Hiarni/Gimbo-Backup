using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

public sealed class SyncEngineOptions
{
    /// <summary>Ordner für die Zwei-Wege-Stände; Standard <see cref="SyncState.DefaultFolder"/>.</summary>
    public string? StateFolder { get; init; }

    /// <summary>Pfad zum aktuellen Ort auflösen (Pfad, Volume-ID → Pfad), z. B. bei neuem Buchstaben eines USB-Laufwerks; Standard: unverändert.</summary>
    public Func<string, string?, string>? ResolvePath { get; init; }

    /// <summary>Volume-ID hinter einem aufgelösten Pfad (null = keins/unbekannt); ist eine ID gemerkt, muss genau dieses Laufwerk dahinterstecken. Standard: <see cref="SyncPaths.VolumeIdOf"/>.</summary>
    public Func<string, string?>? VolumeIdOf { get; init; }

    public ISourceSnapshotProvider? Snapshots { get; init; }

    public IRecycler? Recycler { get; init; }

    public Func<string, bool>? IsRotational { get; init; }

    public string? MachineName { get; init; }

    /// <summary>Probleme, die nicht als Fehler zählen (Ausnahmen des Nutzers).</summary>
    public ProblemKinds IgnoredProblems { get; init; }

    /// <summary>Ausgelassene Ordner aus den Einstellungen, zusätzlich zu denen der Aufgabe.</summary>
    public IReadOnlyList<string> ExcludedFolders { get; init; } = [];
}

public sealed class SyncRunOptions
{
    /// <summary>Der Benutzer hat die Sicherheitsbremse (leere Quelle, viele Löschungen) ausdrücklich bestätigt.</summary>
    public bool ConfirmedDeletions { get; init; }

    public IProgress<RunProgress>? Progress { get; init; }

    public PauseGate? Pause { get; init; }

    public IRunLog? Log { get; init; }

    /// <summary>Eigene Änderungen des Laufs (vollständige Pfade), z. B. für die Echtzeit-Beobachtung.</summary>
    public Action<string>? OwnWrite { get; init; }

    public RunJournal? Journal { get; init; }
}

/// <summary>Fassade des Ordner-Abgleichs: planen (Vorschau), ausführen, Versionen aufräumen.</summary>
public sealed class SyncEngine
{
    private readonly SyncEngineOptions _o;

    public SyncEngine(SyncEngineOptions? options = null)
    {
        _o = options ?? new SyncEngineOptions();
    }

    private string StateFolder => _o.StateFolder ?? SyncState.DefaultFolder;

    private string Resolve(string path, string? volumeId) =>
        SyncPaths.NormalizeRoot(_o.ResolvePath != null && !string.IsNullOrEmpty(path) ? _o.ResolvePath(path, volumeId) : path);

    /// <summary>Wie <see cref="Resolve"/>, aber null bei leerem oder ungültigem Pfad (der Fehler gehört dem eigenen Paar).</summary>
    private string? TryResolve(string path, string? volumeId)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Resolve(path, volumeId); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { return null; }
    }

    /// <summary>Fehlt das gemerkte Laufwerk, bleibt der Pfad beim alten Buchstaben, den inzwischen ein anderes haben kann: ohne diese Prüfung würde dorthin abgeglichen (bei Zwei-Wege sogar mit dem Stand des richtigen).</summary>
    private bool WrongVolume(string resolved, string? volumeId)
    {
        if (string.IsNullOrEmpty(volumeId) || resolved.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        return !SyncPaths.SameVolumeId((_o.VolumeIdOf ?? SyncPaths.VolumeIdOf)(resolved), volumeId);
    }

    private static string DriveNotConnected(string path, bool isSource)
    {
        string what = isSource ? L.T("der Quelle", "of the source") : L.T("des Ziels", "of the target");
        return L.T($"Laufwerk {what} nicht angeschlossen: {path} – unter diesem Buchstaben ist ein anderes oder kein Laufwerk. Ist es doch das richtige, den Ordner in der Aufgabe über „Durchsuchen“ neu wählen und speichern.",
                   $"Drive {what} not connected: {path} – this letter belongs to a different drive or none. If it is the right drive, choose the folder again via “Browse” in the task and save.");
    }

    /// <summary>Alle Paare einer Aufgabe scannen und vergleichen (ändert nichts).</summary>
    public async Task<SyncJobPlan> PlanAsync(BackupJob job, IRunLog? log = null, IProgress<RunProgress>? progress = null, PauseGate? pause = null, CancellationToken ct = default)
    {
        var settings = job.Sync ?? throw new ArgumentException(L.T("Aufgabe ist kein Ordner-Abgleich.", "Job is not a folder sync."), nameof(job));
        var plans = new List<SyncPlan>();
        for (int i = 0; i < settings.Pairs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            plans.Add(await PlanPairAsync(job, i, log, progress, pause, ct).ConfigureAwait(false));
        }
        return new SyncJobPlan(job.Id, plans);
    }

    /// <summary>Versionsordner der übrigen Paare (beide Seiten bei Zwei-Wege), ohne abschließenden Rückwärtsstrich.</summary>
    private IEnumerable<string> OtherVersionRoots(BackupJob job, int pairIndex)
    {
        var s = job.Sync!;
        bool twoWay = s.Mode == SyncMode.TwoWay;
        for (int k = 0; k < s.Pairs.Count; k++)
        {
            if (k == pairIndex) continue;
            string src, dst;
            try
            {
                src = Resolve(s.Pairs[k].Source, s.Pairs[k].SourceVolumeId);
                dst = Resolve(s.Pairs[k].Target, s.Pairs[k].TargetVolumeId);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { continue; }
            yield return SyncVersions.RootFor(dst, s.VersionFolder, k, s.Pairs.Count, twoWay, false).TrimEnd('\\');
            if (twoWay) yield return SyncVersions.RootFor(src, s.VersionFolder, k, s.Pairs.Count, twoWay, true).TrimEnd('\\');
        }
    }

    public async Task<SyncPlan> PlanPairAsync(BackupJob job, int pairIndex, IRunLog? log = null, IProgress<RunProgress>? progress = null, PauseGate? pause = null, CancellationToken ct = default)
    {
        var s = job.Sync ?? throw new ArgumentException(nameof(job));
        var pair = s.Pairs[pairIndex];
        bool twoWay = s.Mode == SyncMode.TwoWay;
        string src, dst;
        try
        {
            src = Resolve(pair.Source, pair.SourceVolumeId);
            dst = Resolve(pair.Target, pair.TargetVolumeId);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return Invalid(pairIndex, s.Mode, pair.Source, pair.Target, L.T("Ungültiger Ordner: ", "Invalid folder: ") + Problems.Explain(ex));
        }

        // gemerktes Laufwerk (USB) nicht da, Buchstabe gehört einem anderen: Fehler, nie das falsche Laufwerk abgleichen
        bool srcWrong = WrongVolume(src, pair.SourceVolumeId), dstWrong = WrongVolume(dst, pair.TargetVolumeId);
        if (srcWrong || dstWrong)
        {
            string error = srcWrong ? DriveNotConnected(src, isSource: true) : DriveNotConnected(dst, isSource: false);
            if (srcWrong && dstWrong) error += "\n" + DriveNotConnected(dst, isSource: false);
            log.Error(error);
            return new SyncPlan(pairIndex, s.Mode, new ScanTree(src), new ScanTree(dst)) { SourceMissing = srcWrong, TargetMissing = dstWrong, Error = error };
        }

        // gleiche oder (bei Zwei-Wege) ineinander liegende Ordner: nie abgleichen. Auch über subst-Laufwerk, Verbindungspunkt
        // oder Freigabe des eigenen PCs – sonst löschte z. B. Spiegeln die Quelle, die im Ziel steckt.
        bool srcInDst = SyncPaths.TryGetRelativeResolved(dst, src, out string srcRelInDst);
        bool dstInSrc = SyncPaths.TryGetRelativeResolved(src, dst, out string dstRelInSrc);
        // Kennungen nur im Netzwerk (wie TryGetRelativeResolved): lokal zeigen die echten Pfade Aliase, und ein Klon trägt dieselben Kennungen
        bool net = SyncPaths.IsNetwork(SyncPaths.FinalPath(src) ?? src) || SyncPaths.IsNetwork(SyncPaths.FinalPath(dst) ?? dst);
        var idA = net ? SyncPaths.FolderIdentity(src) : null;
        if ((srcInDst && dstInSrc) || (idA != null && idA == SyncPaths.FolderIdentity(dst)))
            return Invalid(pairIndex, s.Mode, src, dst, L.T("Quelle und Ziel sind derselbe Ordner.", "Source and target are the same folder."));
        if (twoWay && (srcInDst || dstInSrc))
            return Invalid(pairIndex, s.Mode, src, dst, L.T("Bei Zwei-Wege dürfen die Ordner nicht ineinander liegen.", "For two-way sync the folders must not be inside each other."));

        // „nie abgleichen“ geht vor: sonst löschte Spiegeln in einem Ordner, den der Benutzer ausdrücklich schützt
        if (FolderExclusions.WriteProblem(_o.ExcludedFolders, twoWay, src, dst, resolve: true) is { } forbidden)
            return Invalid(pairIndex, s.Mode, src, dst, forbidden);

        // Ausnahmen: verschachteltes Ziel/Quelle für beide Seiten; Versionsordner und Ordner anderer Paare nur auf der Seite,
        // in der sie liegen – sonst fehlte ein gleichnamiger Ordner der Gegenseite still im Abgleich
        var excluded = new List<string>();
        if (dstInSrc && dstRelInSrc.Length > 0) excluded.Add(dstRelInSrc);
        if (srcInDst && srcRelInDst.Length > 0) excluded.Add(srcRelInDst);
        // vom Benutzer ausgelassen: auf beiden Seiten, damit Spiegeln nicht löscht, was davon schon am Ziel liegt
        var skipped = FolderExclusions.ForPair(s.Filter.ExcludeFolders, _o.ExcludedFolders, twoWay, pair, src, dst, resolve: true);
        foreach (var rel in skipped) log.Info(L.T($"Ausgelassener Ordner: {rel}", $"Skipped folder: {rel}"));
        excluded.AddRange(skipped);
        var exSrc = new List<string>(excluded);
        var exDst = new List<string>(excluded);
        int pairCount = s.Pairs.Count;
        var versionRoots = new List<string> { SyncVersions.RootFor(dst, s.VersionFolder, pairIndex, pairCount, twoWay, false) };
        if (twoWay) versionRoots.Add(SyncVersions.RootFor(src, s.VersionFolder, pairIndex, pairCount, twoWay, true)); // links nur bei Zwei-Wege
        // Kette: Versionsordner anderer Paare dieser Aufgabe, wo immer sie in Quelle oder Ziel liegen, nie mit abgleichen
        // (der Standardname fällt im Filter ohnehin heraus, ein eigener Name nicht)
        var otherVersionRoots = OtherVersionRoots(job, pairIndex).ToList();
        foreach (var ovr in otherVersionRoots)
        {
            if (SyncPaths.TryGetRelative(src, ovr, out string os) && os.Length > 0) exSrc.Add(os);
            if (SyncPaths.TryGetRelative(dst, ovr, out string od) && od.Length > 0) exDst.Add(od);
        }
        // bei mehreren Paaren liegt je Paar ein Unterordner im angegebenen Ordner: was sonst darin steht (ältere Versionen aus der Zeit
        // mit nur einem Paar), gehört ebenso nicht zum Abgleich, sonst löschte Spiegeln es als überzählig
        var ownRoots = new List<string>(versionRoots);
        if (Path.IsPathFullyQualified(s.VersionFolder ?? "") && SyncPaths.NormalizeRoot(s.VersionFolder!) is var configured && !ownRoots.Contains(configured, StringComparer.OrdinalIgnoreCase))
            ownRoots.Add(configured);
        foreach (var vr in ownRoots)
        {
            if (SyncPaths.TryGetRelative(src, vr, out string r1) && r1.Length > 0) exSrc.Add(r1);
            if (SyncPaths.TryGetRelative(dst, vr, out string r2) && r2.Length > 0) exDst.Add(r2);
            // gleichnamiger Ordner auf der Gegenseite: er würde in den Versionsordner kopiert (und dort aufgeräumt) oder fehlte still
            foreach (var (rel, other) in new[] { (r1, dst), (r2, src) })
            {
                // Standardname nimmt der Filter auf beiden Seiten immer aus (z. B. Kette: Ziel eines Abgleichs als Quelle des nächsten)
                if (rel is not { Length: > 0 } || rel.Equals(SyncPaths.VersionFolderName, StringComparison.OrdinalIgnoreCase)) continue;
                string twin = Path.Combine(other, rel);
                // dort liegt der gleichnamige Versionsordner eines anderen Paars: oben schon ausgenommen
                if (otherVersionRoots.Contains(twin.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)) continue;
                if (!ownRoots.Contains(twin, StringComparer.OrdinalIgnoreCase) && Directory.Exists(twin))
                    return Invalid(pairIndex, s.Mode, src, dst, L.T($"Der Versionsordner „{rel}“ heißt wie ein Ordner in {other}. Bitte den Versionsordner anders benennen.",
                                                                    $"The version folder “{rel}” has the same name as a folder in {other}. Please give the version folder another name."));
            }
        }

        // Ordner anderer Paare im eigenen Zielordner (bei Zwei-Wege jede Seite): ablehnen, sonst löschte Spiegeln dieses Paars bei
        // jedem Lauf, was das andere Paar dort ablegt (oder dessen Originale); Ausnehmen ließe beide Paare hin und her kopieren.
        // Einweg-Kette (Ziel dieses Paars = Quelle eines anderen, auch ein Unterordner davon) bleibt erlaubt
        var written = twoWay ? new[] { dst, src } : new[] { dst };
        var chained = new List<(string Rel, int Pair)>();
        for (int j = 0; j < pairCount; j++)
        {
            if (j == pairIndex) continue;
            var o = s.Pairs[j];
            foreach (var (other, mustDiffer) in new[] { (TryResolve(o.Target, o.TargetVolumeId), true), (TryResolve(o.Source, o.SourceVolumeId), twoWay) })
            {
                if (other == null) continue;
                foreach (var root in written)
                {
                    if (!SyncPaths.TryGetRelativeResolved(root, other, out string rel)) continue;
                    // Einweg-Quelle eines anderen Paars im eigenen Ziel wird nur gelesen. Kommt sie nicht aus der eigenen Quelle,
                    // liegen dort Originale: im Ziel ausnehmen, damit Spiegeln sie nie löscht. Sonst verwaltet dieses Paar sie (Kette)
                    if (!mustDiffer)
                    {
                        if (rel.Length == 0) continue;
                        // Entscheidung hängt am Gegenstück in der Quelle und kippt, sobald es entsteht oder verschwindet: im Protokoll nennen
                        if (Directory.Exists(Path.Combine(src, rel)))
                        {
                            chained.Add((rel, j + 1));
                            log.Info(L.T($"„{rel}“ im Ziel ist die Quelle von Paar {j + 1} und hat ein Gegenstück in der Quelle: wird mitverwaltet.",
                                         $"“{rel}” in the target is the source of pair {j + 1} and has a counterpart in the source: managed by this pair."));
                        }
                        else
                        {
                            exDst.Add(rel);
                            log.Info(L.T($"„{rel}“ im Ziel ist die Quelle von Paar {j + 1} ohne Gegenstück in der Quelle: ausgenommen, Originale bleiben.",
                                         $"“{rel}” in the target is the source of pair {j + 1} with no counterpart in the source: excluded, originals stay."));
                        }
                        continue;
                    }
                    if (rel.Length > 0)
                        return Invalid(pairIndex, s.Mode, src, dst, L.T($"Ein Ordner von Paar {j + 1} liegt in {root}. Die Ordner der Paare dürfen nicht ineinander liegen.",
                                                                        $"A folder of pair {j + 1} is inside {root}. The folders of the pairs must not be inside each other."));
                    if (mustDiffer)
                        return Invalid(pairIndex, s.Mode, src, dst, L.T($"Paar {j + 1} nutzt denselben Ordner {root}. Jedes Paar braucht einen eigenen Zielordner.",
                                                                        $"Pair {j + 1} uses the same folder {root}. Every pair needs its own target folder."));
                }
            }
        }
        var filter = SyncFilter.Create(s.Filter, exSrc);
        var dstFilter = SyncFilter.Create(s.Filter, exDst);

        bool quiet = (_o.IgnoredProblems & ProblemKinds.Unreadable) != 0;
        // offene große Dateien nur auf Seiten nachlesen, von denen kopiert wird
        var tSrc = SyncScanner.ScanAsync(src, filter, new ScanOptions { Log = log, Pause = pause, Progress = progress, QuietUnreadable = quiet, RefreshLargeFiles = true }, ct);
        var tDst = SyncScanner.ScanAsync(dst, dstFilter, new ScanOptions { Log = log, Pause = pause, Progress = progress, QuietUnreadable = quiet, RefreshLargeFiles = twoWay }, ct);
        await Task.WhenAll(tSrc, tDst).ConfigureAwait(false);
        var left = tSrc.Result;
        var right = tDst.Result;
        LogLinks(left, log);
        LogLinks(right, log);

        SyncState? state = null;
        string? statePath = null;
        string leftKey = "", rightKey = "";
        if (twoWay)
        {
            statePath = SyncState.PathFor(StateFolder, job.Id, pair);
            leftKey = SyncState.SideKey(src, pair.SourceVolumeId);
            rightKey = SyncState.SideKey(dst, pair.TargetVolumeId);
            bool damaged;
            string? legacy = null;
            if (!File.Exists(statePath) && !File.Exists(statePath + ".bak"))
                legacy = SyncState.FindLegacy(StateFolder, job.Id, leftKey, rightKey) ?? SyncState.LegacyPathFor(StateFolder, job.Id, pairIndex);
            if (File.Exists(legacy))
            {
                // Stand von vor der Benennung nach Ordnern: übernehmen, wenn er zu diesen Ordnern gehört; der nächste Speicherstand liegt unter dem neuen Namen
                state = SyncState.Load(legacy, leftKey, rightKey, log, out damaged);
            }
            else state = SyncState.Load(statePath, leftKey, rightKey, log, out damaged);
            state?.FollowZone(left.TimesFollowZone, right.TimesFollowZone, SyncState.CurrentOffset());
            if (damaged)
                log.Warn(L.T("Abgleich-Stand beschädigt – dieser Lauf vereinigt nur und löscht nichts; überschriebene ältere Fassungen kommen in den Versionsordner.",
                             "Sync state damaged – this run only merges and deletes nothing; overwritten older versions go to the version folder."));
        }

        IReadOnlySet<long>? differs = null, unknown = null;
        if (s.Compare == CompareMethod.Content && left.RootState == ScanRootState.Ok && right.RootState == ScanRootState.Ok)
        {
            var candidates = SyncPlanner.FindContentCandidates(left, right, filter);
            int par = SyncPaths.IsNetwork(src) || SyncPaths.IsNetwork(dst) ? 4 : _o.IsRotational != null && (_o.IsRotational(src) || _o.IsRotational(dst)) ? 1 : 4;
            var unreadable = new HashSet<long>();
            differs = await Task.Run(() => ContentComparer.FindDifferences(left, right, candidates, par, progress, pause, ct, unreadable), ct).ConfigureAwait(false);
            unknown = unreadable;
        }

        var plan = SyncPlanner.Plan(left, right, s, new SyncPlanInput
        {
            PairIndex = pairIndex,
            Filter = filter,
            State = state,
            ContentDiffers = differs,
            ContentUnknown = unknown,
            TargetVolumeAvailable = SyncPaths.VolumeAvailable(dst),
        });
        if (twoWay)
        {
            plan.StatePath = statePath;
            plan.LeftKey = leftKey;
            plan.RightKey = rightKey;
        }
        // Kette kippt (z. B. neuer, fremder Ordner gleichen Namens in der Quelle): dann ginge auf einmal ein großer Teil des
        // Unterordners weg. Darum die Bremse der Aufgabe je Unterordner; einzelne Löschungen einer normalen Kette laufen durch
        if (!plan.HasError && s.MaxDeletePercent > 0)
        {
            foreach (var (rel, other) in chained)
            {
                int at = plan.Target.Find(rel);
                long files = at > 0 ? FilesUnder(plan.Target, at) : 0;
                // Umbenennen innerhalb des Unterordners (Fotos\2024 → Fotos\2024 Urlaub) nimmt dort nichts weg
                int gone = plan.Actions.Count(a => a.Kind is SyncActionKind.Delete or SyncActionKind.Move && (a.Flags & SyncActionFlags.Dropped) == 0
                                                   && SyncPaths.TryGetRelative(rel, plan.PathOf(a), out _)
                                                   && !(a.Kind == SyncActionKind.Move && SyncPaths.TryGetRelative(rel, plan.NewPathOf(a)!, out _)));
                double pct = files > 0 ? gone * 100.0 / files : 0;
                if (pct <= s.MaxDeletePercent || (gone < SyncPlan.MinDeletionsForBrake && gone < files)) continue;
                plan.ChainBrake = L.T($"Sicherheitsbremse: Der Abgleich würde {Fmt.Percent(pct / 100)} von „{rel}“ im Ziel löschen, das die Quelle von Paar {other} ist (erlaubt: {s.MaxDeletePercent} %).",
                                      $"Safety brake: the sync would delete {Fmt.Percent(pct / 100)} of “{rel}” in the target, which is the source of pair {other} (allowed: {s.MaxDeletePercent} %).");
                break;
            }
        }

        if (plan.HasError) log.Error(plan.Error ?? "");
        else
        {
            log.Info(L.T($"Vergleich {src} → {dst}: {plan.Summary()}", $"Compared {src} → {dst}: {plan.Summary()}"));
            if (plan.FirstTwoWayRun)
                log.Info(s.Conflicts == ConflictPolicy.KeepBoth
                    ? L.T("Erster Zwei-Wege-Abgleich: beide Seiten werden vereinigt, nichts wird gelöscht. Unterscheidet sich eine Datei, bleiben beide Fassungen erhalten.",
                          "First two-way sync: both sides are merged, nothing is deleted. If a file differs, both versions are kept.")
                    : L.T("Erster Zwei-Wege-Abgleich: beide Seiten werden vereinigt, nichts wird gelöscht. Unterscheidet sich eine Datei, gewinnt die neuere Fassung; die ältere kommt in den Versionsordner.",
                          "First two-way sync: both sides are merged, nothing is deleted. If a file differs, the newer version wins; the older one goes to the version folder."));
            foreach (var w in plan.Warnings.Take(100)) log.Warn(w);
            if (plan.WarningCount > 100) log.Warn(L.T($"… und {plan.WarningCount - 100} weitere Hinweise.", $"… and {plan.WarningCount - 100} more notes."));
            if (plan.SuspiciousEmptySource)
                log.Warn(L.T("Sicherheitsbremse: Die Quelle ist leer, im Ziel würde alles gelöscht.", "Safety brake: the source is empty, everything in the target would be deleted."));
            else if (plan.TooManyDeletions)
                log.Warn(L.T($"Sicherheitsbremse: {Fmt.Percent(plan.DeletePercent / 100)} der Dateien würden gelöscht oder endgültig überschrieben (erlaubt: {s.MaxDeletePercent} %).",
                             $"Safety brake: {Fmt.Percent(plan.DeletePercent / 100)} of the files would be deleted or permanently overwritten (allowed: {s.MaxDeletePercent} %)."));
            if (plan.ChainBrake != null)
                log.Warn(plan.ChainBrake);
        }
        return plan;
    }

    private static long FilesUnder(ScanTree t, int dir)
    {
        long n = 0;
        var d = t[dir];
        for (int i = d.ChildStart; i < d.ChildStart + d.ChildCount; i++) n += t[i].IsDirectory ? FilesUnder(t, i) : 1;
        return n;
    }

    private static SyncPlan Invalid(int pairIndex, SyncMode mode, string src, string dst, string error)
    {
        var plan = new SyncPlan(pairIndex, mode, new ScanTree(src), new ScanTree(dst)) { InvalidPair = true, Error = error };
        return plan;
    }

    private static void LogLinks(ScanTree t, IRunLog? log)
    {
        if (t.LinkCount == 0) return;
        log.Info(L.T($"{t.LinkCount} Verknüpfungen (Symlinks/Junctions) in {t.Root} werden nicht verfolgt, z. B. {string.Join(", ", t.LinkPaths.Take(3))}",
                     $"{t.LinkCount} links (symlinks/junctions) in {t.Root} are not followed, e.g. {string.Join(", ", t.LinkPaths.Take(3))}"));
    }

    /// <summary>Ohne Plan wird zuerst geplant; Paare mit Fehler werden übersprungen, greift die Sicherheitsbremse unbestätigt, wird das Paar nicht ausgeführt.</summary>
    public async Task<SyncResult> RunAsync(BackupJob job, SyncJobPlan? plan = null, SyncRunOptions? options = null, CancellationToken ct = default)
    {
        options ??= new SyncRunOptions();
        var s = job.Sync ?? throw new ArgumentException(L.T("Aufgabe ist kein Ordner-Abgleich.", "Job is not a folder sync."), nameof(job));
        if (plan != null && plan.JobId != job.Id) throw new ArgumentException(L.T("Plan gehört zu einer anderen Aufgabe.", "Plan belongs to a different job."), nameof(plan));
        var total = new SyncResult { Outcome = RunOutcome.Skipped };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            plan ??= await PlanAsync(job, options.Log, options.Progress, options.Pause, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            total.Outcome = RunOutcome.Cancelled;
            total.Message = L.T("Abgebrochen.", "Cancelled.");
            total.Duration = clock.Elapsed;
            return total;
        }

        var written = new List<string>();
        // Reihenfolge der Läufe; ein schon gelaufenes Paar, in dessen Quelle danach geschrieben wurde, kommt noch einmal (je einmal)
        var order = Enumerable.Range(0, plan.Pairs.Count).ToList();
        var done = new List<int>();
        var again = new HashSet<int>();
        // Ergebnis eines Paars, das nicht lief (Fehler, Bremse): läuft es später noch einmal, zählt nur der neue Versuch
        var notRun = new SyncResult?[plan.Pairs.Count];
        static bool Overlap(string a, string b) => SyncPaths.TryGetRelativeResolved(a, b, out _) || SyncPaths.TryGetRelativeResolved(b, a, out _);
        for (int n = 0; n < order.Count; n++)
        {
            int i = order[n];
            var p = plan.Pairs[i];
            if (ct.IsCancellationRequested)
            {
                total.Outcome = SyncResult.Worse(total.Outcome, RunOutcome.Cancelled);
                total.Message ??= L.T("Abgebrochen.", "Cancelled.");
                break;
            }
            bool confirmed = options.ConfirmedDeletions;
            // Kette: Quelle und eben beschriebenes Ziel eines früheren Paars liegen ineinander; der Plan von vorhin kennt dessen neue Dateien nicht
            // (und beim ersten Lauf fehlte die Quelle vielleicht noch)
            if ((!p.HasError || p.SourceMissing) && plan.Pairs.Count == s.Pairs.Count
                && written.Any(w => Overlap(w, p.Source.Root)))
            {
                try
                {
                    var fresh = await PlanPairAsync(job, i, options.Log, options.Progress, options.Pause, ct).ConfigureAwait(false);
                    // bestätigt war nur die Bremse des alten Plans
                    confirmed &= p.NeedsConfirmation || !fresh.NeedsConfirmation;
                    p = fresh;
                }
                catch (OperationCanceledException)
                {
                    total.Outcome = SyncResult.Worse(total.Outcome, RunOutcome.Cancelled);
                    total.Message ??= L.T("Abgebrochen.", "Cancelled.");
                    break;
                }
            }
            SyncResult r;
            bool ran = false;
            if (p.HasError)
            {
                r = new SyncResult { Outcome = RunOutcome.Failed, Message = p.Error };
            }
            else if (p.NeedsConfirmation && !confirmed)
            {
                string msg = p.SuspiciousEmptySource
                    ? L.T($"Sicherheitsbremse: Die Quelle {p.Source.Root} ist leer – im Ziel würde alles gelöscht. Nicht ausgeführt; bitte prüfen und bestätigen.",
                          $"Safety brake: the source {p.Source.Root} is empty – everything in the target would be deleted. Not run; please check and confirm.")
                    : p.TooManyDeletions
                    ? L.T($"Sicherheitsbremse: {Fmt.Percent(p.DeletePercent / 100)} der Dateien würden gelöscht oder endgültig überschrieben. Nicht ausgeführt; bitte prüfen und bestätigen.",
                          $"Safety brake: {Fmt.Percent(p.DeletePercent / 100)} of the files would be deleted or permanently overwritten. Not run; please check and confirm.")
                    : p.ChainBrake + L.T(" Nicht ausgeführt; bitte prüfen und bestätigen.", " Not run; please check and confirm.");
                options.Log.Error(msg);
                r = new SyncResult { Outcome = RunOutcome.Failed, Message = msg };
            }
            else
            {
                r = await SyncExecutor.ExecuteAsync(p, s, new SyncRunContext
                {
                    Progress = options.Progress,
                    Pause = options.Pause,
                    Log = options.Log,
                    Snapshots = _o.Snapshots,
                    Recycler = _o.Recycler,
                    IsRotational = _o.IsRotational,
                    MachineName = _o.MachineName,
                    PairCount = s.Pairs.Count,
                    OwnWrite = options.OwnWrite,
                    JobId = job.Id,
                    Journal = options.Journal,
                    IgnoredProblems = _o.IgnoredProblems,
                }, ct).ConfigureAwait(false);
                ran = true;
                // nichts geändert: spätere Paare brauchen keinen neuen Plan
                if (p.Actions.Count > 0)
                {
                    var mine = s.Mode == SyncMode.TwoWay ? new[] { p.Target.Root, p.Source.Root } : new[] { p.Target.Root };
                    written.AddRange(mine);
                    if (plan.Pairs.Count == s.Pairs.Count)
                        foreach (int j in done)
                            if (j != i && !again.Contains(j) && mine.Any(w => Overlap(w, plan.Pairs[j].Source.Root)) && again.Add(j)) order.Add(j);
                }
            }
            // noch einmal nur, wenn es lief oder seine Quelle fehlte (die ein späteres Paar anlegen kann); eine Bremse hielte wieder an
            if (ran || p.SourceMissing) done.Add(i);
            notRun[i] = null;
            if (ran) Merge(r);
            else notRun[i] = r;
        }
        foreach (var r in notRun)
            if (r != null) Merge(r);
        total.Duration = clock.Elapsed;
        options.Log.Info(total.Summary());
        return total;

        void Merge(SyncResult r)
        {
            if (total.Outcome == RunOutcome.Skipped && r.Outcome != RunOutcome.Skipped) total.Outcome = r.Outcome;
            total.Merge(r);
        }
    }
}

using GimboBackup.Core.Jobs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Sync;

public sealed class SyncPlanInput
{
    public int PairIndex { get; init; }

    /// <summary>Für die Attribut-Filter (Größe, Alter, versteckt, System). Ohne Filter gilt nichts als ausgeschlossen.</summary>
    public SyncFilter? Filter { get; init; }

    /// <summary>Zwei-Wege: Stand des letzten Abgleichs (null = erster Lauf: nur vereinigen, nichts löschen).</summary>
    public SyncState? State { get; init; }

    /// <summary>Paare (siehe <see cref="SyncPlanner.ContentKey"/>) mit verschiedenem Inhalt; null = nur Größe und Zeit vergleichen.</summary>
    public IReadOnlySet<long>? ContentDiffers { get; init; }

    /// <summary>Paare, deren Inhalt sich nicht lesen ließ: unbekannt ist nicht „verschieden“, diese Dateien werden mit Hinweis übersprungen statt überschrieben.</summary>
    public IReadOnlySet<long>? ContentUnknown { get; init; }

    /// <summary>Abweichung von genau 1 h als gleich werten (null = automatisch, wenn eine Seite FAT/exFAT ist).</summary>
    public bool? AllowHourShift { get; init; }

    /// <summary>false: Laufwerk/Freigabe des Ziels fehlt – Fehler statt Ordner anlegen.</summary>
    public bool TargetVolumeAvailable { get; init; } = true;
}

/// <summary>Reine Berechnung ohne Dateizugriffe, vollständig testbar mit <see cref="ScanTree.FromEntries"/>.</summary>
public static class SyncPlanner
{
    /// <summary>Zeitabweichung, die als gleich gilt (FAT/exFAT speichern auf 2 s genau, manche NAS ebenso).</summary>
    public static readonly long Tolerance = TimeSpan.FromSeconds(2).Ticks;

    private static readonly long Hour = TimeSpan.FromHours(1).Ticks;

    /// <summary>Abweichung bis 2 s, mit allowHourShift auch genau 1 h (±2 s): nur wenn eine Seite Ortszeit speichert (FAT/exFAT), sonst würde z. B. eine stündlich neu geschriebene Datei gleicher Größe nie übernommen.</summary>
    public static bool TimesEqual(long a, long b, bool allowHourShift)
    {
        long d = Math.Abs(a - b);
        return d <= Tolerance || (allowHourShift && Math.Abs(d - Hour) <= Tolerance);
    }

    /// <summary>Schlüssel eines Dateipaars für <see cref="SyncPlanInput.ContentDiffers"/> (Index links, Index rechts).</summary>
    public static long ContentKey(int left, int right) => ((long)left << 32) | (uint)right;

    public static SyncPlan Plan(ScanTree source, ScanTree target, SyncSettings settings, SyncPlanInput? input = null)
    {
        input ??= new SyncPlanInput();
        var plan = new SyncPlan(input.PairIndex, settings.Mode, source, target) { Compare = settings.Compare };

        // Fehlt die Quelle, ist das ein Fehler – nie „leer“ (sonst würde Spiegeln das ganze Ziel löschen).
        if (source.RootState != ScanRootState.Ok)
        {
            plan.SourceMissing = true;
            plan.Error = RootError(source, isSource: true);
            return plan;
        }
        bool targetMissing = false;
        if (target.RootState != ScanRootState.Ok)
        {
            if (settings.Mode == SyncMode.TwoWay)
            {
                // rechte Seite fehlt: Fehler wie bei der Quelle (nie „leer“), aber als Ziel melden
                plan.TargetMissing = true;
                plan.Error = RootError(target, isSource: false);
                return plan;
            }
            if (target.RootState == ScanRootState.Unreadable || !input.TargetVolumeAvailable)
            {
                plan.TargetMissing = true;
                plan.Error = RootError(target, isSource: false);
                return plan;
            }
            targetMissing = true;
        }

        plan.StaleTemps = settings.Mode == SyncMode.TwoWay ? source.OwnTemps.Concat(target.OwnTemps).ToList() : target.OwnTemps;
        var run = new Run(plan, settings, input);
        if (settings.Mode == SyncMode.TwoWay) run.WalkTwoWay();
        else run.WalkOneWay(targetMissing);
        if (settings.DetectMoves && settings.Mode != SyncMode.Update) run.DetectMoves();
        run.KeepCopiesOfOnlineOnly();
        run.Finish();
        return plan;
    }

    private static string RootError(ScanTree t, bool isSource)
    {
        string what = isSource ? L.T("Quelle", "Source") : L.T("Ziel", "Target");
        return t.RootState == ScanRootState.Unreadable
            ? L.T($"{what} nicht lesbar (Fehler {t.RootError}): {t.Root}", $"{what} not readable (error {t.RootError}): {t.Root}")
              + (t.RootError == Util.RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT ? Runs.Problems.UntrustedMountHint : "")
            : L.T($"{what} nicht gefunden: {t.Root}", $"{what} not found: {t.Root}");
    }

    /// <summary>Alle Dateipaare gleicher Größe (die anderen unterscheiden sich ohnehin); die Ergebnisse gehen als <see cref="SyncPlanInput.ContentDiffers"/> in <see cref="Plan"/>.</summary>
    public static List<(int Left, int Right)> FindContentCandidates(ScanTree source, ScanTree target, SyncFilter? filter = null)
    {
        var result = new List<(int, int)>();
        if (source.RootState != ScanRootState.Ok || target.RootState != ScanRootState.Ok) return result;
        var stack = new Stack<(int, int)>();
        stack.Push((0, 0));
        while (stack.Count > 0)
        {
            var (s, d) = stack.Pop();
            var sd = source[s];
            var dd = target[d];
            int i = sd.ChildStart, iEnd = sd.ChildStart + sd.ChildCount;
            int j = dd.ChildStart, jEnd = dd.ChildStart + dd.ChildCount;
            while (i < iEnd && j < jEnd)
            {
                int c = string.Compare(source[i].Name, target[j].Name, StringComparison.OrdinalIgnoreCase);
                if (c < 0) { i++; continue; }
                if (c > 0) { j++; continue; }
                ref readonly var a = ref source[i];
                ref readonly var b = ref target[j];
                const ScanFlags skip = ScanFlags.Link | ScanFlags.Unreadable | ScanFlags.Pruned | ScanFlags.CaseDuplicate;
                // Größe/Alter erst ausschließen, wenn beide Seiten außerhalb liegen (eher ein Kandidat zu viel als ein Paar, das
                // der Planer vergleicht, ohne dass sein Inhalt geprüft wurde)
                if (!a.Has(skip) && !b.Has(skip) && !OnlineOnly(a) && !OnlineOnly(b) && (filter == null || (!filter.ExcludedByFlags(a) && !filter.ExcludedByFlags(b)
                    && !(filter.ExcludedBySizeOrAge(a) && filter.ExcludedBySizeOrAge(b)))))
                {
                    if (a.IsDirectory && b.IsDirectory) stack.Push((i, j));
                    else if (!a.IsDirectory && !b.IsDirectory && a.Size == b.Size && a.Size > 0) result.Add((i, j));
                }
                i++;
                j++;
            }
        }
        return result;
    }

    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>Datei liegt nur online (z. B. OneDrive „Nur online verfügbar“): Lesen lädt sie erst herunter.</summary>
    internal static bool OnlineOnly(in ScanEntry e) => !e.IsDirectory && (e.Attributes & (RecallOnDataAccess | FileAttributes.Offline)) != 0;

    private sealed class Run
    {
        private readonly SyncPlan _plan;
        private readonly SyncSettings _settings;
        private readonly SyncPlanInput _input;
        private readonly ScanTree _src;
        private readonly ScanTree _dst;
        private readonly ScanTree? _state;
        private readonly List<SyncAction> _actions;
        private readonly List<StateRecord>? _records;
        private readonly bool _content;
        private readonly bool _hourL, _hourR, _hourLR;

        // Dateien je Seite, die der Abgleich wirklich behandelt (Bezug der Sicherheitsbremse)
        private long _srcFiles, _dstFiles;
        private int _onlineOnly;
        // „nur online“ und auf der anderen Seite nicht (oder anders) vorhanden: womöglich eine umbenannte Datei, deren Kopie drüben noch unter dem alten Namen liegt
        private readonly List<(SyncDirection Dir, int From)> _onlineOnlyNew = new();
        private bool _storeNoted;

        public Run(SyncPlan plan, SyncSettings settings, SyncPlanInput input)
        {
            _plan = plan;
            _settings = settings;
            _input = input;
            _src = plan.Source;
            _dst = plan.Target;
            _actions = plan.ActionList;
            _content = settings.Compare == CompareMethod.Content && input.ContentDiffers != null;
            _hourL = input.AllowHourShift ?? _src.LocalTimes;
            _hourR = input.AllowHourShift ?? _dst.LocalTimes;
            _hourLR = _hourL || _hourR;
            if (settings.Mode == SyncMode.TwoWay)
            {
                _state = input.State?.Tree;
                _records = new List<StateRecord>();
                plan.FirstTwoWayRun = _state == null;
            }
        }

        public void WalkOneWay(bool targetMissing)
        {
            var stack = new Stack<(int S, int D, short Depth)>();
            if (targetMissing) Add(new SyncAction { Kind = SyncActionKind.CreateDir, From = 0, To = -1, IsDirectory = true, Depth = 0 });
            else if (OtherStores(0, 0)) return;
            stack.Push((0, targetMissing ? -1 : 0, 0));
            while (stack.Count > 0)
            {
                var (s, d, depth) = stack.Pop();
                short childDepth = (short)Math.Min(depth + 1, short.MaxValue);
                int i = 0, iEnd = 0, j = 0, jEnd = 0;
                if (s >= 0) { i = _src[s].ChildStart; iEnd = i + _src[s].ChildCount; }
                if (d >= 0) { j = _dst[d].ChildStart; jEnd = j + _dst[d].ChildCount; }
                while (i < iEnd || j < jEnd)
                {
                    int c = i >= iEnd ? 1 : j >= jEnd ? -1 : string.Compare(_src[i].Name, _dst[j].Name, StringComparison.OrdinalIgnoreCase);
                    if (c < 0) OneWayKey(i++, -1, childDepth, stack);
                    else if (c > 0) OneWayKey(-1, j++, childDepth, stack);
                    else OneWayKey(i++, j++, childDepth, stack);
                }
            }
        }

        private void OneWayKey(int si, int di, short depth, Stack<(int, int, short)> stack)
        {
            bool hasS = si >= 0, hasD = di >= 0;
            bool mirror = _settings.Mode == SyncMode.Mirror;
            if (Skipped(_src, si, hasD ? _dst : null, di) || OtherStores(si, di)) return;
            // Löschen oder Ersetzen im Gimbo-Speicher des Ziels nie (nur Hineinkopieren und Aktualisieren)
            if (hasD && (!hasS || _src[si].IsDirectory != _dst[di].IsDirectory) && InStore(_dst, di, _src)) return;

            if (hasS && hasD)
            {
                ref readonly var s = ref _src[si];
                ref readonly var d = ref _dst[di];
                if (s.IsDirectory && d.IsDirectory)
                {
                    if (!string.Equals(s.Name, d.Name, StringComparison.Ordinal))
                        Add(new SyncAction { Kind = SyncActionKind.RenameCase, From = si, To = di, IsDirectory = true, Depth = depth });
                    stack.Push((si, di, depth));
                }
                else if (!s.IsDirectory && !d.IsDirectory)
                {
                    _srcFiles++;
                    _dstFiles++;
                    CompareOneWay(si, di, depth);
                }
                else if (!mirror)
                {
                    TypeConflict(_src.RelativePath(si));
                }
                else if (!s.IsDirectory)
                {
                    // Datei ersetzt Ordner: Ordnerinhalt löschen, Ordner entfernen, dann Datei kopieren
                    _srcFiles++;
                    stack.Push((-1, di, depth));
                    Add(new SyncAction { Kind = SyncActionKind.DeleteDir, To = di, From = -1, IsDirectory = true, Depth = depth });
                    Add(new SyncAction { Kind = SyncActionKind.Copy, From = si, To = -1, Bytes = s.Size, Depth = depth, Flags = SyncActionFlags.ReplacesFolder });
                }
                else
                {
                    // Ordner ersetzt Datei: die Datei muss weg, bevor der Ordner angelegt wird – nie als Verschiebung verwenden
                    _dstFiles++;
                    AddDelete(di, depth, SyncDirection.LeftToRight, flags: SyncActionFlags.ReplacedByFolder);
                    Add(new SyncAction { Kind = SyncActionKind.CreateDir, From = si, To = -1, IsDirectory = true, Depth = depth });
                    stack.Push((si, -1, depth));
                }
                return;
            }

            if (hasS)
            {
                ref readonly var s = ref _src[si];
                if (s.IsDirectory)
                {
                    if (s.Has(ScanFlags.InScope)) Add(new SyncAction { Kind = SyncActionKind.CreateDir, From = si, To = -1, IsDirectory = true, Depth = depth });
                    stack.Push((si, -1, depth));
                }
                else
                {
                    _srcFiles++;
                    AddCopy(si, depth, SyncDirection.LeftToRight);
                }
                return;
            }

            ref readonly var t = ref _dst[di];
            if (!t.IsDirectory) _dstFiles++;
            if (!mirror) return; // Aktualisieren löscht nie
            if (t.IsDirectory)
            {
                stack.Push((-1, di, depth));
                if (t.Has(ScanFlags.InScope)) Add(new SyncAction { Kind = SyncActionKind.DeleteDir, To = di, From = -1, IsDirectory = true, Depth = depth });
            }
            else
            {
                AddDelete(di, depth, SyncDirection.LeftToRight);
            }
        }

        private void CompareOneWay(int si, int di, short depth)
        {
            ref readonly var s = ref _src[si];
            ref readonly var d = ref _dst[di];
            // Schreibweise wird angeglichen: ein Ersetzen im selben Lauf muss den neuen Namen behalten
            var nameFlag = SyncActionFlags.None;
            if (!string.Equals(s.Name, d.Name, StringComparison.Ordinal))
            {
                Add(new SyncAction { Kind = SyncActionKind.RenameCase, From = si, To = di, Depth = depth });
                nameFlag = SyncActionFlags.UseSourceName;
            }
            if (ContentUnknown(si, di)) return;
            if (FilesEqual(si, di)) return;
            if (_settings.Mode == SyncMode.Mirror)
            {
                AddUpdate(si, di, depth, SyncDirection.LeftToRight, nameFlag);
                return;
            }
            // Aktualisieren: nur Neueres aus der Quelle; neuere Zieldateien bleiben (Hinweis)
            if (SyncPlanner.TimesEqual(s.WriteTicks, d.WriteTicks, _hourLR))
            {
                _plan.Totals.Skipped++;
                _plan.Warn(L.T($"Gleiche Änderungszeit, aber anderer Inhalt – nicht überschrieben: {_src.RelativePath(si)}",
                               $"Same modification time but different content – not overwritten: {_src.RelativePath(si)}"));
            }
            else if (s.WriteTicks > d.WriteTicks)
            {
                AddUpdate(si, di, depth, SyncDirection.LeftToRight, nameFlag);
            }
            else
            {
                _plan.Totals.TargetNewer++;
                _plan.Warn(L.T($"Ziel ist neuer und bleibt erhalten: {_dst.RelativePath(di)}", $"Target is newer and is kept: {_dst.RelativePath(di)}"));
            }
        }

        public void WalkTwoWay()
        {
            var records = _records!;
            records.Add(new StateRecord { Parent = -1, Name = "", IsDirectory = true, Action = -1, NameAction = -1, NewExists = true, OldExists = true, OldIsDirectory = true });
            if (OtherStores(0, 0))
            {
                if (_state != null)
                    for (int k = _state[0].ChildStart; k < _state[0].ChildStart + _state[0].ChildCount; k++) KeepState(k, 0);
                return;
            }
            var stack = new Stack<(int L, int R, int S, int Rec, short Depth)>();
            stack.Push((0, 0, _state != null ? 0 : -1, 0, 0));
            while (stack.Count > 0)
            {
                var (l, r, s, rec, depth) = stack.Pop();
                short childDepth = (short)Math.Min(depth + 1, short.MaxValue);
                int i = 0, iEnd = 0, j = 0, jEnd = 0, k = 0, kEnd = 0;
                if (l >= 0) { i = _src[l].ChildStart; iEnd = i + _src[l].ChildCount; }
                if (r >= 0) { j = _dst[r].ChildStart; jEnd = j + _dst[r].ChildCount; }
                if (s >= 0) { k = _state![s].ChildStart; kEnd = k + _state[s].ChildCount; }
                while (i < iEnd || j < jEnd || k < kEnd)
                {
                    string? min = null;
                    if (i < iEnd) min = _src[i].Name;
                    if (j < jEnd && (min == null || string.Compare(_dst[j].Name, min, StringComparison.OrdinalIgnoreCase) < 0)) min = _dst[j].Name;
                    if (k < kEnd && (min == null || string.Compare(_state![k].Name, min, StringComparison.OrdinalIgnoreCase) < 0)) min = _state![k].Name;
                    int li = i < iEnd && string.Equals(_src[i].Name, min, StringComparison.OrdinalIgnoreCase) ? i++ : -1;
                    int ri = j < jEnd && string.Equals(_dst[j].Name, min, StringComparison.OrdinalIgnoreCase) ? j++ : -1;
                    int si = k < kEnd && string.Equals(_state![k].Name, min, StringComparison.OrdinalIgnoreCase) ? k++ : -1;
                    TwoWayKey(li, ri, si, rec, childDepth, stack);
                }
            }
        }

        private void TwoWayKey(int li, int ri, int si, int parentRec, short depth, Stack<(int, int, int, int, short)> stack)
        {
            bool hasL = li >= 0, hasR = ri >= 0, hasS = si >= 0;
            if (Skipped(_src, li, _dst, ri) || OtherStores(li, ri))
            {
                KeepState(si, parentRec);
                return;
            }
            if (!hasL && !hasR) return; // auf beiden Seiten gelöscht: fällt aus dem Stand
            // nur noch auf einer Seite, aber im Stand: im Gimbo-Speicher nichts löschen (dann auch nichts zurückkopieren)
            if (hasS && hasL != hasR && InStore(hasL ? _src : _dst, hasL ? li : ri, hasL ? _dst : _src))
            {
                KeepState(si, parentRec);
                return;
            }

            if (hasL && hasR && _src[li].IsDirectory != _dst[ri].IsDirectory)
            {
                TypeConflict(_src.RelativePath(li));
                KeepState(si, parentRec);
                return;
            }
            bool isDir = hasL ? _src[li].IsDirectory : _dst[ri].IsDirectory;
            if (!isDir)
            {
                if (hasL) _srcFiles++;
                if (hasR) _dstFiles++;
            }
            // Stand mit anderer Art (früher Datei, jetzt Ordner): wie „kein Stand“ behandeln
            if (hasS && _state![si].IsDirectory != isDir) hasS = false;

            var rec = new StateRecord { Parent = parentRec, IsDirectory = isDir, Action = -1, NameAction = -1, Name = hasL ? _src[li].Name : _dst[ri].Name };
            if (hasS)
            {
                ref readonly var st = ref _state![si];
                rec.OldExists = true;
                rec.OldIsDirectory = st.IsDirectory;
                rec.OldSize = st.Size;
                rec.OldLeft = st.WriteTicks;
                rec.OldRight = st.CreateTicks;
            }
            int recIndex = _records!.Count;
            _records.Add(rec);
            int sIdx = hasS ? si : -1;

            if (isDir)
            {
                if (hasL && hasR)
                {
                    _ = CaseRenameTwoWay(li, ri, sIdx, recIndex, depth, true);
                    SetNew(recIndex, -1, true, 0, 0, 0);
                    stack.Push((li, ri, sIdx, recIndex, depth));
                }
                else if (hasL)
                {
                    if (hasS)
                    {
                        // rechts gelöscht → links entfernen (nur wenn leer; Neues darin wird zurückkopiert)
                        int a = _src[li].Has(ScanFlags.InScope) ? Add(new SyncAction { Kind = SyncActionKind.DeleteDir, Direction = SyncDirection.RightToLeft, To = li, From = -1, IsDirectory = true, Depth = depth, StateRecord = recIndex }) : -1;
                        SetNew(recIndex, a, false, 0, 0, 0);
                    }
                    else
                    {
                        int a = _src[li].Has(ScanFlags.InScope) ? Add(new SyncAction { Kind = SyncActionKind.CreateDir, Direction = SyncDirection.LeftToRight, From = li, To = -1, IsDirectory = true, Depth = depth, StateRecord = recIndex }) : -1;
                        SetNew(recIndex, a, true, 0, 0, 0);
                    }
                    stack.Push((li, -1, sIdx, recIndex, depth));
                }
                else
                {
                    if (hasS)
                    {
                        int a = _dst[ri].Has(ScanFlags.InScope) ? Add(new SyncAction { Kind = SyncActionKind.DeleteDir, Direction = SyncDirection.LeftToRight, To = ri, From = -1, IsDirectory = true, Depth = depth, StateRecord = recIndex }) : -1;
                        SetNew(recIndex, a, false, 0, 0, 0);
                    }
                    else
                    {
                        int a = _dst[ri].Has(ScanFlags.InScope) ? Add(new SyncAction { Kind = SyncActionKind.CreateDir, Direction = SyncDirection.RightToLeft, From = ri, To = -1, IsDirectory = true, Depth = depth, StateRecord = recIndex }) : -1;
                        SetNew(recIndex, a, true, 0, 0, 0);
                    }
                    stack.Push((-1, ri, sIdx, recIndex, depth));
                }
                return;
            }

            if (hasL && hasR)
            {
                ref readonly var l = ref _src[li];
                ref readonly var r = ref _dst[ri];
                var renamed = CaseRenameTwoWay(li, ri, sIdx, recIndex, depth, false);
                if (ContentUnknown(li, ri))
                {
                    // Inhalt nicht lesbar: alten Stand behalten, nächster Lauf prüft erneut
                    if (hasS) SetNew(recIndex, -1, true, _state![si].Size, _state[si].WriteTicks, _state[si].CreateTicks);
                    else SetNew(recIndex, -1, false, 0, 0, 0);
                    return;
                }
                if (FilesEqual(li, ri))
                {
                    SetNew(recIndex, -1, true, l.Size, l.WriteTicks, r.WriteTicks);
                    return;
                }
                bool cl = true, cr = true;
                if (hasS)
                {
                    cl = Changed(l, _state![si], left: true);
                    cr = Changed(r, _state![si], left: false);
                }
                if (hasS && !cl && !cr)
                {
                    if (!_content)
                    {
                        // Seit dem letzten Abgleich auf keiner Seite geändert: galt da als abgeglichen (z. B. Zeiten auf einem
                        // Laufwerk gerundet). Kein Konflikt bei jedem Lauf – Stand mit den aktuellen Werten fortschreiben.
                        SetNew(recIndex, -1, true, l.Size, l.WriteTicks, r.WriteTicks);
                        return;
                    }
                    // Vergleich nach Inhalt: Größe und Zeit wie im Stand, der Inhalt unterscheidet sich aber wirklich (z. B. mit
                    // erhaltener Zeit geändert). Welche Seite geändert hat, ist unbekannt: Konflikt nach der Regel der Aufgabe,
                    // die überschriebene Fassung kommt immer in die Versionen.
                    Conflict(li, ri, depth, recIndex, renamed, noState: false, keepVersion: true);
                    return;
                }
                if (cl && !cr) AddUpdate(li, ri, depth, SyncDirection.LeftToRight, NameFlag(renamed, SyncDirection.LeftToRight), recIndex);
                else if (!cl && cr) AddUpdate(ri, li, depth, SyncDirection.RightToLeft, NameFlag(renamed, SyncDirection.RightToLeft), recIndex);
                else Conflict(li, ri, depth, recIndex, renamed, noState: !hasS, keepVersion: false);
                return;
            }

            if (hasL)
            {
                ref readonly var l = ref _src[li];
                if (hasS && !Changed(l, _state![si], left: true)) AddDelete(li, depth, SyncDirection.RightToLeft, recIndex);
                else AddCopy(li, depth, SyncDirection.LeftToRight, recIndex); // neu oder geändert (Änderung schlägt Löschung)
            }
            else
            {
                ref readonly var r = ref _dst[ri];
                if (hasS && !Changed(r, _state![si], left: false)) AddDelete(ri, depth, SyncDirection.LeftToRight, recIndex);
                else AddCopy(ri, depth, SyncDirection.RightToLeft, recIndex);
            }
        }

        /// <summary>Schreibweise angleichen; liefert die Richtung der Umbenennung (null = keine).</summary>
        private SyncDirection? CaseRenameTwoWay(int li, int ri, int si, int recIndex, short depth, bool isDir)
        {
            string ln = _src[li].Name, rn = _dst[ri].Name;
            if (string.Equals(ln, rn, StringComparison.Ordinal)) return null;
            // Ohne (bestätigte) Schreibweise im Stand ist unklar, welche Seite umbenannt hat: so lassen und den Namen im Stand
            // als unbestätigt merken – sonst hielte der nächste Lauf die andere Seite für umbenannt.
            if (si < 0 || _state![si].Has(ScanFlags.NameUnconfirmed))
            {
                SetUnconfirmed(recIndex);
                return null;
            }
            string sn = _state![si].Name;
            if (string.Equals(ln, sn, StringComparison.Ordinal))
            {
                // rechts umbenannt → links angleichen
                int a = Add(new SyncAction { Kind = SyncActionKind.RenameCase, Direction = SyncDirection.RightToLeft, From = ri, To = li, IsDirectory = isDir, Depth = depth });
                SetName(recIndex, rn, a, sn);
                return SyncDirection.RightToLeft;
            }
            if (string.Equals(rn, sn, StringComparison.Ordinal))
            {
                int a = Add(new SyncAction { Kind = SyncActionKind.RenameCase, Direction = SyncDirection.LeftToRight, From = li, To = ri, IsDirectory = isDir, Depth = depth });
                SetName(recIndex, ln, a, sn);
                return SyncDirection.LeftToRight;
            }
            SetUnconfirmed(recIndex); // beide Seiten anders als im Stand
            return null;
        }

        /// <summary>Wurde die Zielseite im selben Lauf auf den Namen der Quellseite umbenannt, muss das Ersetzen ihn behalten.</summary>
        private static SyncActionFlags NameFlag(SyncDirection? renamed, SyncDirection dir) =>
            renamed == dir ? SyncActionFlags.UseSourceName : SyncActionFlags.None;

        /// <summary>noState: kein Stand-Eintrag für die Datei; keepVersion: überschriebene Fassung immer in die Versionen.</summary>
        private void Conflict(int li, int ri, short depth, int recIndex, SyncDirection? renamed, bool noState, bool keepVersion)
        {
            _plan.Totals.Conflicts++;
            ref readonly var l = ref _src[li];
            ref readonly var r = ref _dst[ri];
            var policy = _settings.Conflicts;
            var extra = keepVersion ? SyncActionFlags.KeepVersion : SyncActionFlags.None;
            if (noState && policy != ConflictPolicy.KeepBoth)
            {
                // Ohne Stand-Eintrag (erster Lauf, Stand beschädigt oder zu anderen Ordnern, erster Lauf abgebrochen, Datei bisher
                // ausgefiltert …) ist unbekannt, welche Seite sich geändert hat. Eine feste Seite könnte die neuere Fassung
                // überschreiben: die neuere gewinnt, die ältere bleibt als Version.
                policy = ConflictPolicy.NewerWins;
            }
            if (policy == ConflictPolicy.NewerWins)
            {
                // „Die neuere gewinnt, die ältere kommt in die Versionen“ – auch bei Löschregel Papierkorb oder endgültig
                extra |= SyncActionFlags.KeepVersion;
                if (!SyncPlanner.TimesEqual(l.WriteTicks, r.WriteTicks, _hourLR)) policy = l.WriteTicks > r.WriteTicks ? ConflictPolicy.LeftWins : ConflictPolicy.RightWins;
                else policy = ConflictPolicy.KeepBoth; // gleich alt, aber verschieden: nichts verlieren
            }
            switch (policy)
            {
                case ConflictPolicy.LeftWins:
                    AddUpdate(li, ri, depth, SyncDirection.LeftToRight, SyncActionFlags.Conflict | extra | NameFlag(renamed, SyncDirection.LeftToRight), recIndex);
                    break;
                case ConflictPolicy.RightWins:
                    AddUpdate(ri, li, depth, SyncDirection.RightToLeft, SyncActionFlags.Conflict | extra | NameFlag(renamed, SyncDirection.RightToLeft), recIndex);
                    break;
                default:
                    int a = Add(new SyncAction
                    {
                        Kind = SyncActionKind.KeepBoth,
                        Direction = SyncDirection.LeftToRight,
                        Flags = SyncActionFlags.Conflict | NameFlag(renamed, SyncDirection.LeftToRight),
                        From = li,
                        To = ri,
                        Bytes = l.Size + r.Size,
                        Depth = depth,
                        StateRecord = recIndex,
                    });
                    SetNew(recIndex, a, true, l.Size, l.WriteTicks, l.WriteTicks);
                    break;
            }
        }

        private bool Changed(in ScanEntry e, in ScanEntry st, bool left) =>
            e.Size != st.Size || !SyncPlanner.TimesEqual(e.WriteTicks, left ? st.WriteTicks : st.CreateTicks, left ? _hourL : _hourR);

        /// <summary>Teilbaum unverändert in den neuen Stand übernehmen (übersprungen, unlesbar, ausgeschlossen).</summary>
        private void KeepState(int si, int parentRec)
        {
            if (si < 0 || _records == null) return;
            var stack = new Stack<(int S, int Parent)>();
            stack.Push((si, parentRec));
            while (stack.Count > 0)
            {
                var (s, p) = stack.Pop();
                ref readonly var e = ref _state![s];
                int idx = _records.Count;
                _records.Add(new StateRecord
                {
                    Parent = p,
                    Name = e.Name,
                    NameUnconfirmed = e.Has(ScanFlags.NameUnconfirmed),
                    NameAction = -1,
                    IsDirectory = e.IsDirectory,
                    Action = -1,
                    NewExists = true,
                    NewSize = e.Size,
                    NewLeft = e.WriteTicks,
                    NewRight = e.CreateTicks,
                    OldExists = true,
                    OldIsDirectory = e.IsDirectory,
                    OldSize = e.Size,
                    OldLeft = e.WriteTicks,
                    OldRight = e.CreateTicks,
                });
                for (int c = 0; c < e.ChildCount; c++) stack.Push((e.ChildStart + c, idx));
            }
        }

        private void SetNew(int rec, int action, bool exists, long size, long left, long right)
        {
            var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_records);
            ref var r = ref span[rec];
            if (action >= 0) r.Action = action;
            r.NewExists = exists;
            r.NewSize = size;
            r.NewLeft = left;
            r.NewRight = right;
        }

        /// <summary>Neue Schreibweise im Stand – nur, wenn die Umbenennung (Aktion) gelingt; sonst bleibt der alte Name.</summary>
        private void SetName(int rec, string name, int action, string oldName)
        {
            ref var r = ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_records)[rec];
            r.Name = name;
            r.NameAction = action;
            r.OldName = oldName;
        }

        private void SetUnconfirmed(int rec) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_records)[rec].NameUnconfirmed = true;

        /// <summary>Überspringen bei Link, Schreibweisen-Doppel, unlesbar, versteckt/System (eine Seite reicht); Größe/Alter entscheidet einweg die Quelle (fehlt sie, das Ziel), zweiweg erst beide Seiten. a: Quelle bzw. linke Seite.</summary>
        private bool Skipped(ScanTree a, int ai, ScanTree? b, int bi)
        {
            bool excluded = false, unreadable = false, dup = false;
            bool hasA = ai >= 0, hasB = bi >= 0 && b != null;
            if (hasA) Check(a[ai], ref excluded, ref unreadable, ref dup);
            if (hasB) Check(b![bi], ref excluded, ref unreadable, ref dup);
            if (!excluded && _input.Filter is { } f)
            {
                bool outA = hasA && f.ExcludedBySizeOrAge(a[ai]);
                bool outB = hasB && f.ExcludedBySizeOrAge(b![bi]);
                if (hasA && hasB) excluded = _settings.Mode == SyncMode.TwoWay ? outA && outB : outA;
                else excluded = outA || outB;
            }
            if (dup)
            {
                _plan.Totals.Skipped++;
                string p = ai >= 0 ? a.RelativePath(ai) : b!.RelativePath(bi);
                _plan.Warn(L.T($"Mehrere Einträge unterscheiden sich nur in der Groß-/Kleinschreibung – übersprungen: {p}",
                               $"Several entries differ only in letter case – skipped: {p}"));
            }
            else if (unreadable && ai >= 0 && bi >= 0)
            {
                string p = a.RelativePath(ai);
                _plan.Warn(L.T($"Ordner auf einer Seite nicht lesbar – dort wird nichts geändert: {p}",
                               $"Folder not readable on one side – nothing is changed there: {p}"));
            }
            else if (hasA && hasB && LinkMeetsReal(a[ai], b![bi]))
            {
                // sonst meldete der Lauf Erfolg, obwohl dieser Ordner nie gesichert wird
                _plan.Totals.Skipped++;
                string p = a.RelativePath(ai);
                _plan.Warn(L.T($"Auf einer Seite eine Verknüpfung, auf der anderen echte Daten – übersprungen, wird nicht gesichert: {p}",
                               $"A link on one side, real data on the other – skipped, not backed up: {p}"));
            }
            if (excluded || unreadable || dup) return true;
            // Nur online: nicht lesen (lädt herunter), und wie unlesbar behandeln – die Kopie der Gegenseite bleibt
            if ((hasA && OnlineOnly(a[ai])) || (_settings.Mode == SyncMode.TwoWay && hasB && OnlineOnly(b![bi])))
            {
                _onlineOnly++;
                // neu, oder auf einen schon vergebenen Namen umbenannt („y“ löste „x“ ab: die Kopie steckt drüben noch unter „y“)
                bool fresh = hasA != hasB || a[ai].Size != b![bi].Size || !SyncPlanner.TimesEqual(a[ai].WriteTicks, b[bi].WriteTicks, _hourLR);
                if (fresh && hasA && OnlineOnly(a[ai])) _onlineOnlyNew.Add((SyncDirection.LeftToRight, ai));
                if (fresh && _settings.Mode == SyncMode.TwoWay && hasB && OnlineOnly(b![bi])) _onlineOnlyNew.Add((SyncDirection.RightToLeft, bi));
                return true;
            }
            return false;
        }

        /// <summary>Echte Datei bzw. echter Ordner gegenüber einem Link (Zielordner per Junction ausgelagert)? Links der Quelle werden beim Einweg-Abgleich planmäßig ausgelassen.</summary>
        private bool LinkMeetsReal(in ScanEntry a, in ScanEntry b)
        {
            bool la = a.Has(ScanFlags.Link), lb = b.Has(ScanFlags.Link);
            if (la == lb || (la && _settings.Mode != SyncMode.TwoWay)) return false;
            ref readonly var real = ref la ? ref b : ref a;
            return !real.Has(ScanFlags.Pruned) && _input.Filter?.ExcludedByFlags(real) != true;
        }

        /// <summary>Liegt der Eintrag in einem fremden Gimbo-Speicher (oder ist er einer)? Hat die Gegenseite dort denselben Speicher, wird er gespiegelt wie jeder Ordner.</summary>
        private bool InStore(ScanTree t, int i, ScanTree other)
        {
            for (int p = i; p >= 0; p = t[p].Parent)
            {
                if (!t[p].Has(ScanFlags.GimboStore)) continue;
                int o = other.Find(t.RelativePath(p));
                if (o >= 0 && other[o].Has(ScanFlags.GimboStore)) continue;
                if (!_storeNoted)
                {
                    _storeNoted = true;
                    string path = Path.Combine(t.Root, t.RelativePath(p));
                    _plan.Warn(L.T($"Gimbo-Speicher im Ziel wird nicht angetastet (nichts gelöscht oder ersetzt): {path}",
                                   $"Gimbo store in the target is left alone (nothing deleted or replaced): {path}"));
                }
                return true;
            }
            return false;
        }

        /// <summary>Beide Seiten haben hier einen Gimbo-Speicher, aber nicht denselben (etwa gleich benannte Abbild-Aufträge auf zwei Laufwerken): nichts abgleichen, sonst würden zwei Speicher vermischt.</summary>
        private bool OtherStores(int si, int di)
        {
            if (si < 0 || di < 0 || !_src[si].Has(ScanFlags.GimboStore) || !_dst[di].Has(ScanFlags.GimboStore)) return false;
            string? a = _src.StoreIds.GetValueOrDefault(si);
            if (a != null && a == _dst.StoreIds.GetValueOrDefault(di)) return false;
            string rel = _src.RelativePath(si);
            _plan.Warn(L.T($"Zwei verschiedene Gimbo-Speicher am selben Ort, nicht abgeglichen: {SyncPaths.Combine(_src.Root, rel)} ↔ {SyncPaths.Combine(_dst.Root, rel)}. Zum Spiegeln die alte Kopie im Ziel umbenennen oder löschen.",
                           $"Two different Gimbo stores at the same place, not synced: {SyncPaths.Combine(_src.Root, rel)} ↔ {SyncPaths.Combine(_dst.Root, rel)}. To mirror it, rename or delete the old copy in the target."));
            return true;
        }

        private void Check(in ScanEntry e, ref bool excluded, ref bool unreadable, ref bool dup)
        {
            if (e.Has(ScanFlags.CaseDuplicate)) dup = true;
            if (e.Has(ScanFlags.Link | ScanFlags.Pruned)) excluded = true;
            if (e.Has(ScanFlags.Unreadable)) unreadable = true;
            if (_input.Filter != null && _input.Filter.ExcludedByFlags(e)) excluded = true;
        }

        /// <summary>Inhalt nicht vergleichbar (Lesefehler beim Vergleich nach Inhalt)? Dann mit Hinweis überspringen.</summary>
        private bool ContentUnknown(int li, int ri)
        {
            if (!_content || _input.ContentUnknown == null || !_input.ContentUnknown.Contains(ContentKey(li, ri))) return false;
            _plan.Totals.Skipped++;
            string p = _src.RelativePath(li);
            _plan.Warn(L.T($"Inhalt ließ sich nicht vergleichen (Lesefehler) – übersprungen: {p}",
                           $"Content could not be compared (read error) – skipped: {p}"));
            return true;
        }

        private bool FilesEqual(int li, int ri)
        {
            ref readonly var a = ref _src[li];
            ref readonly var b = ref _dst[ri];
            if (a.Size != b.Size) return false;
            // nur online liegende Dateien liest der Inhaltsvergleich nicht (Download): für sie zählt die Zeit
            if (_content && !OnlineOnly(a) && !OnlineOnly(b)) return a.Size == 0 || !_input.ContentDiffers!.Contains(ContentKey(li, ri));
            return SyncPlanner.TimesEqual(a.WriteTicks, b.WriteTicks, _hourLR);
        }

        private void TypeConflict(string path)
        {
            _plan.Totals.Skipped++;
            _plan.Warn(L.T($"Auf einer Seite Datei, auf der anderen Ordner – übersprungen: {path}",
                           $"File on one side, folder on the other – skipped: {path}"));
        }

        private ScanTree FromTree(SyncDirection d) => d == SyncDirection.LeftToRight ? _src : _dst;

        private ScanTree ToTree(SyncDirection d) => d == SyncDirection.LeftToRight ? _dst : _src;

        private void AddCopy(int from, short depth, SyncDirection dir, int rec = -1)
        {
            ref readonly var e = ref FromTree(dir)[from];
            int a = Add(new SyncAction { Kind = SyncActionKind.Copy, Direction = dir, From = from, To = -1, Bytes = e.Size, Depth = depth, StateRecord = rec });
            if (rec >= 0) SetNew(rec, a, true, e.Size, e.WriteTicks, e.WriteTicks);
        }

        private void AddUpdate(int from, int to, short depth, SyncDirection dir, SyncActionFlags flags, int rec = -1)
        {
            ref readonly var e = ref FromTree(dir)[from];
            int a = Add(new SyncAction { Kind = SyncActionKind.Update, Direction = dir, Flags = flags, From = from, To = to, Bytes = e.Size, Depth = depth, StateRecord = rec });
            if (rec >= 0) SetNew(rec, a, true, e.Size, e.WriteTicks, e.WriteTicks);
        }

        private void AddDelete(int to, short depth, SyncDirection dir, int rec = -1, SyncActionFlags flags = SyncActionFlags.None)
        {
            int a = Add(new SyncAction { Kind = SyncActionKind.Delete, Direction = dir, Flags = flags, From = -1, To = to, Bytes = 0, Depth = depth, StateRecord = rec });
            if (rec >= 0) SetNew(rec, a, false, 0, 0, 0);
        }

        private int Add(SyncAction a)
        {
            // Datensatz 0 ist die Wurzel und gehört nie zu einer Aktion: 0 heißt hier „nicht gesetzt“
            if (a.StateRecord == 0 || _records == null) a = a with { StateRecord = -1 };
            _actions.Add(a);
            return _actions.Count - 1;
        }

        /// <summary>
        /// Neue Datei auf einer Seite + verwaiste auf der anderen mit gleicher Größe, Änderungs- und Erstellzeit und Endung → verschieben statt kopieren und löschen.
        /// Größe und Zeit allein reichen nicht (aus einem Archiv entpackte Dateien); nur eindeutige Paare (bei mehreren entscheidet der gleiche Name). Der Ausführer prüft vorher Anfang und Ende des Inhalts.
        /// </summary>
        public void DetectMoves()
        {
            var orphans = new Dictionary<(SyncDirection, long), List<int>>();
            for (int i = 0; i < _actions.Count; i++)
            {
                var a = _actions[i];
                // Datei, an deren Stelle ein Ordner tritt: muss vor dem Anlegen des Ordners weg (der Ausführer legt Ordner vor
                // dem Verschieben an) – als Verschiebung bliebe sie stehen und der Ordner ließe sich nie anlegen
                if (a.Kind != SyncActionKind.Delete || (a.Flags & SyncActionFlags.ReplacedByFolder) != 0) continue;
                long size = ToTree(a.Direction)[a.To].Size;
                if (size <= 0) continue;
                var key = (a.Direction, size);
                if (!orphans.TryGetValue(key, out var list)) orphans[key] = list = new List<int>(1);
                list.Add(i);
            }
            if (orphans.Count == 0) return;

            var used = new HashSet<int>();
            var candidates = new List<int>();
            for (int i = 0; i < _actions.Count; i++)
            {
                var a = _actions[i];
                if (a.Kind != SyncActionKind.Copy || (a.Flags & SyncActionFlags.ReplacesFolder) != 0) continue;
                ref readonly var src = ref FromTree(a.Direction)[a.From];
                if (src.Size <= 0 || !orphans.TryGetValue((a.Direction, src.Size), out var list)) continue;
                // shortcut: mehr als 1000 verwaiste Dateien gleicher Größe werden nicht als Verschiebung gesucht (sonst quadratisch,
                // bei 200.000 hängt die Planung) – dann Kopieren + Löschen, das ist richtig, nur langsamer; bei Bedarf nach Zeit gruppieren
                if (list.Count > 1000) continue;
                var to = ToTree(a.Direction);
                candidates.Clear();
                foreach (int o in list)
                {
                    if (used.Contains(o)) continue;
                    ref readonly var orphan = ref to[_actions[o].To];
                    if (!SyncPlanner.TimesEqual(orphan.WriteTicks, src.WriteTicks, _hourLR)) continue;
                    if (!SyncPlanner.TimesEqual(orphan.CreateTicks, src.CreateTicks, _hourLR)) continue;
                    if (!string.Equals(Path.GetExtension(orphan.Name), Path.GetExtension(src.Name), StringComparison.OrdinalIgnoreCase)) continue;
                    candidates.Add(o);
                }
                int pick = -1;
                if (candidates.Count == 1) pick = candidates[0];
                else if (candidates.Count > 1)
                {
                    foreach (int o in candidates)
                    {
                        if (!string.Equals(to[_actions[o].To].Name, src.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        if (pick >= 0) { pick = -1; break; }
                        pick = o;
                    }
                }
                if (pick < 0) continue;
                used.Add(pick);
                var del = _actions[pick];
                _actions[i] = a with
                {
                    Kind = SyncActionKind.Move,
                    To = del.To,
                    Bytes = 0,
                    Flags = a.Flags | (_settings.Compare == CompareMethod.Content ? SyncActionFlags.VerifyContent : 0),
                };
                _actions[pick] = del with { Flags = del.Flags | SyncActionFlags.Dropped };
                if (_records != null && del.StateRecord >= 0)
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_records)[del.StateRecord].Action = i;
            }
        }

        /// <summary>
        /// Umbenannte oder verschobene Dateien, die nur noch online liegen, kommen am neuen Ort nicht an (Lesen lüde sie herunter).
        /// Ihre Kopie unter dem alten Namen bleibt darum stehen, sonst löschte der Abgleich die einzige gesicherte Fassung.
        /// </summary>
        public void KeepCopiesOfOnlineOnly()
        {
            if (_onlineOnlyNew.Count == 0) return;
            var online = new Dictionary<(SyncDirection, long), List<int>>();
            foreach (var (dir, from) in _onlineOnlyNew)
            {
                long size = FromTree(dir)[from].Size;
                if (size <= 0) continue;
                if (!online.TryGetValue((dir, size), out var list)) online[(dir, size)] = list = new List<int>(1);
                list.Add(from);
            }
            int kept = 0, versioned = 0;
            string first = "", firstVersioned = "";
            var folders = new HashSet<(SyncDirection, int)>();
            for (int i = 0; i < _actions.Count; i++)
            {
                var a = _actions[i];
                if (a.Kind is not (SyncActionKind.Delete or SyncActionKind.Update) || (a.Flags & SyncActionFlags.Dropped) != 0) continue;
                var to = ToTree(a.Direction);
                if (!online.TryGetValue((a.Direction, to[a.To].Size), out var list) || !AnyLooksLike(a, list)) continue;
                if (a.Kind == SyncActionKind.Update || (a.Flags & SyncActionFlags.ReplacedByFolder) != 0)
                {
                    // der alte Name ist neu belegt (Datei oder Ordner): sie kann nicht stehen bleiben, kommt aber auch bei „endgültig“ in die Versionen
                    _actions[i] = a with { Flags = a.Flags | SyncActionFlags.KeepVersion };
                    if (versioned++ == 0) firstVersioned = Path.Combine(to.Root, to.RelativePath(a.To));
                    continue;
                }
                Drop(i);
                if (kept++ == 0) first = Path.Combine(to.Root, to.RelativePath(a.To));
                for (int p = to[a.To].Parent; p >= 0 && folders.Add((a.Direction, p)); p = to[p].Parent) { }
            }
            if (versioned > 0 && _settings.Deletion != DeletionHandling.Versioning)
                _plan.Warn(L.T($"{versioned} Dateien kommen in den Versionsordner, weil sie auf der anderen Seite umbenannt wurden und dort nur online liegen (z. B. OneDrive): {firstVersioned}",
                               $"{versioned} files go to the versions folder because they were renamed on the other side and are online-only there (e.g. OneDrive): {firstVersioned}"));
            if (kept == 0) return;
            for (int i = 0; i < _actions.Count; i++)
                if (_actions[i].Kind == SyncActionKind.DeleteDir && folders.Contains((_actions[i].Direction, _actions[i].To))) Drop(i);
            _plan.Totals.Skipped += kept;
            _plan.Warn(L.T($"{kept} Dateien bleiben unter ihrem alten Namen erhalten, weil sie auf der anderen Seite umbenannt wurden und dort nur online liegen (z. B. OneDrive): {first}",
                           $"{kept} files are kept under their old name because they were renamed on the other side and are online-only there (e.g. OneDrive): {first}"));
        }

        private bool AnyLooksLike(in SyncAction del, List<int> candidates)
        {
            ref readonly var old = ref ToTree(del.Direction)[del.To];
            var from = FromTree(del.Direction);
            foreach (int c in candidates)
            {
                ref readonly var e = ref from[c];
                if (SyncPlanner.TimesEqual(old.WriteTicks, e.WriteTicks, _hourLR)
                    && string.Equals(Path.GetExtension(old.Name), Path.GetExtension(e.Name), StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Löschung verwerfen; der Stand behält den Eintrag, sonst hielte der nächste Lauf ihn für neu und kopierte ihn zurück.</summary>
        private void Drop(int i)
        {
            var a = _actions[i];
            _actions[i] = a with { Flags = a.Flags | SyncActionFlags.Dropped };
            if (_records == null || a.StateRecord < 0) return;
            ref var r = ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_records)[a.StateRecord];
            r.Action = -1;
            r.NewExists = r.OldExists;
            r.NewSize = r.OldSize;
            r.NewLeft = r.OldLeft;
            r.NewRight = r.OldRight;
        }

        public void Finish()
        {
            // Verworfene Aktionen entfernen und Verweise im Stand neu nummerieren
            var map = new int[_actions.Count];
            int n = 0;
            for (int i = 0; i < _actions.Count; i++)
            {
                if ((_actions[i].Flags & SyncActionFlags.Dropped) != 0) { map[i] = -1; continue; }
                map[i] = n;
                _actions[n++] = _actions[i];
            }
            _actions.RemoveRange(n, _actions.Count - n);
            if (_records != null)
            {
                var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_records);
                for (int i = 0; i < span.Length; i++)
                {
                    if (span[i].Action >= 0) span[i].Action = map[span[i].Action];
                    if (span[i].NameAction >= 0) span[i].NameAction = map[span[i].NameAction];
                }
                _plan.StateRecords = _records.ToArray();
            }

            var t = _plan.Totals;
            if (_onlineOnly > 0)
            {
                t.Skipped += _onlineOnly;
                _plan.Warn(L.T($"{_onlineOnly} Dateien liegen nur online (z. B. OneDrive) und wurden ausgelassen.",
                               $"{_onlineOnly} files are online-only (e.g. OneDrive) and were skipped."));
            }
            int delLeft = 0, delRight = 0;
            // endgültig überschrieben ist so verloren wie gelöscht (z. B. von Erpressersoftware verschlüsselte Quelle)
            bool overwriteLoses = _settings.Deletion == DeletionHandling.Permanent;
            foreach (var a in _actions)
            {
                switch (a.Kind)
                {
                    case SyncActionKind.CreateDir: t.CreateDirs++; break;
                    case SyncActionKind.Copy: t.Copies++; t.CopyBytes += a.Bytes; break;
                    case SyncActionKind.Update:
                        t.Updates++;
                        t.UpdateBytes += a.Bytes;
                        if (overwriteLoses && (a.Flags & SyncActionFlags.KeepVersion) == 0)
                        {
                            if (a.Direction == SyncDirection.LeftToRight) delRight++;
                            else delLeft++;
                        }
                        break;
                    case SyncActionKind.KeepBoth: t.Copies += 2; t.CopyBytes += a.Bytes; break;
                    case SyncActionKind.Delete:
                        t.Deletes++;
                        t.DeleteBytes += ToTree(a.Direction)[a.To].Size;
                        if (a.Direction == SyncDirection.LeftToRight) delRight++;
                        else delLeft++;
                        break;
                    case SyncActionKind.DeleteDir: t.DeleteDirs++; break;
                    case SyncActionKind.Move: t.Moves++; break;
                    case SyncActionKind.RenameCase: t.CaseRenames++; break;
                }
            }

            // Bezug sind nur die Dateien, die der Abgleich beim Durchlauf wirklich behandelt hat (ohne ausgeschlossene, Links,
            // Schlüssel mit unlesbarer Gegenseite, Datei gegen Ordner …) – sonst verwässern z. B. viele alte, ausgeschlossene
            // Dateien oder ein nicht lesbarer Quellordner mit vielen Zieldateien den Anteil und die Bremse greift nicht
            long srcFiles = _srcFiles, dstFiles = _dstFiles;
            double pr = dstFiles > 0 ? delRight * 100.0 / dstFiles : 0;
            double pl = srcFiles > 0 ? delLeft * 100.0 / srcFiles : 0;
            _plan.DeletePercent = Math.Max(pr, pl);
            // „Leer“ heißt: auf der Seite gibt es gar keine Datei, die nicht selbst ausgeschlossen ist – Dateien, die nur wegen der
            // Gegenseite (unlesbar, Datei gegen Ordner) übersprungen wurden, zeigen, dass die Seite nicht leer ist
            _plan.SuspiciousEmptySource = (delRight > 0 && srcFiles == 0 && !HasFilesInScope(_src)) || (delLeft > 0 && dstFiles == 0 && !HasFilesInScope(_dst));
            int max = _settings.MaxDeletePercent;
            _plan.TooManyDeletions = max > 0 && delLeft + delRight >= SyncPlan.MinDeletionsForBrake && _plan.DeletePercent > max;
        }

        /// <summary>Gibt es auf der Seite eine Datei, die nicht selbst ausgeschlossen ist (Link, unlesbar, Attribute …)?</summary>
        private bool HasFilesInScope(ScanTree t)
        {
            const ScanFlags skip = ScanFlags.Link | ScanFlags.Pruned | ScanFlags.CaseDuplicate | ScanFlags.Unreadable;
            var filter = _input.Filter;
            var stack = new Stack<int>();
            stack.Push(0);
            while (stack.Count > 0)
            {
                ref readonly var dir = ref t[stack.Pop()];
                for (int c = dir.ChildStart, end = dir.ChildStart + dir.ChildCount; c < end; c++)
                {
                    ref readonly var e = ref t[c];
                    if (e.Has(skip) || (filter != null && filter.ExcludedByAttributes(e))) continue;
                    if (!e.IsDirectory) return true;
                    stack.Push(c);
                }
            }
            return false;
        }
    }
}

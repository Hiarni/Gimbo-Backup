using System.Runtime.InteropServices;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Disks.Vss;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Imaging.Vhdx;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Sync;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Rückfragen der echten Engines an die Oberfläche (laufen im UI-Thread; null = niemand da, z. B. Befehlszeile).</summary>
public sealed class EngineUi
{
    /// <summary>Sicherheitsbremse beim Abgleich: Text mit den Zahlen → true = trotzdem ausführen.</summary>
    public Func<BackupJob, string, Task<bool>>? ConfirmDeletions { get; set; }

    /// <summary>Kennwort einer verschlüsselten Sicherung erfragen (null = abgebrochen).</summary>
    public Func<BackupJob, string, Task<string?>>? AskPassword { get; set; }
}

/// <summary>Pfade einer Aufgabe: wechselnde Laufwerksbuchstaben, Ordner des Sicherungsspeichers, Arbeitsordner.</summary>
internal static class JobPaths
{
    /// <summary>Arbeitsordner für Schattenkopien und eingebundene Sicherungen (Merkdateien, VHDX zum Durchsuchen).</summary>
    public static string WorkDir => Path.Combine(AppSettings.Folder, "work");

    public static string MountDir => Path.Combine(AppSettings.Folder, "mount");

    private const string Marker = "gimbo-job.txt";

    /// <summary>Pfad am aktuellen Ort: hat das Laufwerk mit der Volume-ID einen anderen Buchstaben, wird umgeschrieben; ohne ID oder Laufwerk unverändert (SyncEngine prüft danach die Volume-ID).</summary>
    public static string Resolve(string path, string? volumeId)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(volumeId) || path.StartsWith(@"\\", StringComparison.Ordinal)) return path;
        string? root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return path;
        string want = volumeId.TrimEnd('\\') + "\\";
        if (string.Equals(VolumeOfPath(path, root), want, StringComparison.OrdinalIgnoreCase)) return path;
        string? mp = MountPointOf(want);
        return mp == null ? path : Path.Combine(mp, path[root.Length..]);
    }

    /// <summary>Liegt der Pfad auf dem Laufwerk mit der Volume-ID (über den Mount-Punkt, nicht nur den Buchstaben)? Ohne ID und im Netzwerk immer ja.</summary>
    public static bool OnExpectedVolume(string path, string? volumeId)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(volumeId) || path.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        string? root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return true;
        return string.Equals(VolumeOfPath(path, root)?.TrimEnd('\\'), volumeId.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Volume-ID über den Mount-Punkt (GetVolumePathName, der nächste vorhandene Elternordner zählt); sonst die des Laufwerksbuchstabens.</summary>
    private static string? VolumeOfPath(string path, string root)
    {
        try
        {
            string? probe = Path.GetFullPath(path);
            while (probe != null && !Directory.Exists(probe) && !File.Exists(probe)) probe = Path.GetDirectoryName(probe);
            var buf = new char[1024];
            if (probe != null && GetVolumePathName(probe, buf, buf.Length))
            {
                int end = Array.IndexOf(buf, '\0');
                if (end > 0 && RealMachine.VolumeId(new string(buf, 0, end)) is { } id) return id;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Pfad nicht auswertbar: über den Laufwerksbuchstaben
        }
        return RealMachine.VolumeId(root);
    }

    /// <summary>„Ziel\Name der Aufgabe“; eine Merkdatei mit der Aufgaben-Id hält ihn der Aufgabe zu, nach Umbenennen der Aufgabe wird er gefunden und mit umbenannt.</summary>
    public static string StoreFolder(BackupJob job, string target, bool rename = true)
    {
        string wanted = Path.Combine(target, RunOverlap.SafeName(job.Name));
        string id = job.Id.ToString("N");
        if (Directory.Exists(wanted) && ReadMarker(wanted) == id) return wanted;
        // erst den markierten Ordner suchen: sonst übernähme ein geleerter „Ziel\Name“ die Sicherung und der Speicher in „Name (id8)“ verwaiste
        try
        {
            if (Directory.Exists(target))
            {
                foreach (var dir in Directory.EnumerateDirectories(target))
                {
                    if (ReadMarker(dir) != id) continue;
                    if (Directory.Exists(wanted) || !rename) return dir;
                    try
                    {
                        Directory.Move(dir, wanted);
                        return wanted;
                    }
                    catch (IOException)
                    {
                        return dir; // gerade in Benutzung: alter Name bleibt
                    }
                    catch (UnauthorizedAccessException)
                    {
                        return dir;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ziel nicht lesbar: der erwartete Ordner wird gemeldet, der Fehler kommt beim Öffnen
        }
        if (Directory.Exists(wanted) && ReadMarker(wanted) == null && Adoptable(wanted)) return wanted;
        // gehört einer anderen Aufgabe oder ist ein gewöhnlicher Ordner mit Dateien: eigener Ordner daneben
        if (Directory.Exists(wanted))
            return Path.Combine(target, RunOverlap.SafeName(job.Name) + " (" + id[..8] + ")");
        return wanted;
    }

    /// <summary>Ordner ohne Merkdatei nur übernehmen, wenn er leer ist (Rest eines abgebrochenen Anlegens) oder schon ein Sicherungsspeicher.</summary>
    private static bool Adoptable(string dir)
    {
        try
        {
            return Repository.Exists(dir) || !Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // nicht lesbar: der Fehler kommt beim Öffnen
        }
    }

    public static void WriteMarker(string folder, BackupJob job)
    {
        string id = job.Id.ToString("N");
        // nur einmal schreiben: ein Stromausfall mitten im Schreiben ließe sonst bei jedem Lauf eine leere Merkdatei zurück
        if (ReadMarker(folder) == id) return;
        try { File.WriteAllText(Path.Combine(folder, Marker), id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? ReadMarker(string folder)
    {
        try
        {
            string p = Path.Combine(folder, Marker);
            if (!File.Exists(p)) return null;
            string text = File.ReadAllText(p).Trim();
            // leer oder voller Nullen (Stromausfall beim Schreiben): wie keine Merkdatei, sonst gälte der Ordner als fremd
            return Guid.TryParseExact(text, "N", out _) ? text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? MountPointOf(string volumeGuid)
    {
        var buf = new char[1024];
        if (!GetVolumePathNamesForVolumeName(volumeGuid, buf, buf.Length, out _)) return null;
        // Liste aus nullterminierten Einträgen, am Ende ein leerer; Laufwerksbuchstaben vor Ordner-Mount-Punkten
        var all = new List<string>();
        for (int i = 0; i < buf.Length && buf[i] != '\0';)
        {
            int end = Array.IndexOf(buf, '\0', i);
            if (end < 0) break;
            all.Add(new string(buf, i, end - i));
            i = end + 1;
        }
        return all.FirstOrDefault(m => m.Length == 3 && m[1] == ':') ?? all.FirstOrDefault();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(string fileName, [Out] char[] volumePathName, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNamesForVolumeName(string volumeName, [Out] char[] names, int length, out int needed);
}

/// <summary>Solange nur Läufe im Hintergrundmodus aktiv sind, läuft der Prozess mit niedriger CPU-, E/A- und Speicherpriorität, sonst normal.</summary>
internal static class BackgroundMode
{
    private static readonly object Gate = new();
    private static int _background, _normal;
    private static bool _on;

    public static IDisposable Enter(bool background)
    {
        lock (Gate)
        {
            if (background) _background++;
            else _normal++;
            Apply();
        }
        return new Scope(background);
    }

    private static void Apply()
    {
        bool want = _background > 0 && _normal == 0;
        if (want == _on) return;
        if (SetPriorityClass(GetCurrentProcess(), want ? BackgroundBegin : BackgroundEnd)) _on = want;
    }

    private sealed class Scope(bool background) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0) return;
            lock (Gate)
            {
                if (background) _background--;
                else _normal--;
                Apply();
            }
        }
    }

    private const uint BackgroundBegin = 0x00100000, BackgroundEnd = 0x00200000;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetPriorityClass(nint process, uint priorityClass);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();
}

/// <summary>Schattenkopie für den Ordner-Abgleich: gesperrte Dateien (Outlook, Datenbanken) werden aus ihr gelesen.</summary>
internal sealed class VssSnapshots : ISourceSnapshotProvider
{
    public ISourceSnapshot? CreateSnapshot(string sourceRoot, IRunLog? log, CancellationToken ct)
    {
        if (!Environment.IsPrivilegedProcess) return null;
        // der Ordner selbst, nicht sein Laufwerksbuchstabe: CreateAsync nimmt das Volume, auf dem er wirklich liegt (Mount-Ordner, Verknüpfung)
        string volume = sourceRoot;
        if (string.IsNullOrEmpty(volume) || volume.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        try
        {
            Directory.CreateDirectory(JobPaths.WorkDir);
            var set = ShadowCopySet.CreateAsync([volume], JobPaths.WorkDir, log, ct).GetAwaiter().GetResult();
            return new Snapshot(set);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.Warn(L.T($"Schattenkopie für {volume} nicht möglich: {ex.Message}", $"Shadow copy for {volume} not possible: {ex.Message}"));
            return null;
        }
    }

    private sealed class Snapshot(ShadowCopySet set) : ISourceSnapshot
    {
        public string? Map(string originalFullPath)
        {
            try { return set.MapPath(originalFullPath); }
            catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException) { return null; }
        }

        public void Dispose() => set.Dispose();
    }
}

internal sealed class RealExecutor(EngineUi ui, PasswordCache passwords) : IJobExecutor
{
    /// <summary>Von Hand gestartet: dann darf nachgefragt werden (Sicherheitsbremse, Kennwort).</summary>
    private static bool Interactive(RunContext c) => c.Trigger is "manual" or "tray";

    public async Task<RunResult> RunAsync(BackupJob job, RunContext context)
    {
        using var priority = BackgroundMode.Enter(context.Background);
        return job.Kind == JobKind.Sync ? await SyncAsync(job, context) : await ImageAsync(job, context);
    }

    private async Task<RunResult> SyncAsync(BackupJob job, RunContext c)
    {
        var s = job.Sync;
        if (s.Pairs.Count == 0 || s.Pairs.All(p => p.Source.Length == 0 || p.Target.Length == 0))
            return RunResult.Failed(L.T("Keine Ordner gewählt.", "No folders chosen."));
        // auch für eingespielte oder von Hand geänderte Aufgaben, die nie durch den Editor gingen
        if (RunOverlap.ProtectedTarget(s) is { } blocked) return RunResult.Failed(blocked);
        var engine = new SyncEngine(new SyncEngineOptions
        {
            ResolvePath = JobPaths.Resolve,
            Snapshots = s.UseShadowCopy ? new VssSnapshots() : null,
            MachineName = Environment.MachineName,
            IgnoredProblems = c.IgnoredProblems,
            ExcludedFolders = c.ExcludedFolders,
            IsRotational = DiskCatalog.IsRotational,
        });

        var plan = await engine.PlanAsync(job, c.Log, c.Progress, c.Pause, c.Token);
        bool confirmed = false;
        if (plan.NeedsConfirmation && Interactive(c) && ui.ConfirmDeletions is { } ask)
        {
            confirmed = await ask(job, plan.ConfirmText(s.MaxDeletePercent));
            if (!confirmed)
            {
                c.Log.Warn(L.T("Sicherheitsbremse: nicht bestätigt, nichts geändert.", "Safety brake: not confirmed, nothing changed."));
                return RunResult.Cancelled(L.T("Nicht ausgeführt: zu viele Löschungen, nicht bestätigt", "Not run: too many deletions, not confirmed"));
            }
        }

        var r = await engine.RunAsync(job, plan, new SyncRunOptions { ConfirmedDeletions = confirmed, Progress = c.Progress, Pause = c.Pause, Log = c.Log, OwnWrite = c.OwnWrite, Journal = c.Journal }, c.Token);
        string summary = r.Outcome == RunOutcome.Skipped && r.Message == null
            ? L.T("Alles aktuell, nichts zu tun", "Everything up to date, nothing to do")
            : r.Message is { } m && r.Outcome is RunOutcome.Failed or RunOutcome.Cancelled ? m : r.Summary();
        if (r.DiskFull) summary = L.T("Ziel voll · ", "Target full · ") + summary;
        return new RunResult(r.Outcome, summary)
        {
            BytesTotal = plan.Totals.BytesToCopy,
            BytesWritten = r.BytesCopied,
            Files = r.Copied + r.Updated,
        };
    }

    private async Task<RunResult> ImageAsync(BackupJob job, RunContext c)
    {
        var img = job.Image;
        if (!Environment.IsPrivilegedProcess)
            return RunResult.Failed(L.T("Abbilder brauchen Administratorrechte. Bitte Gimbo Backup als Administrator starten.", "Images need administrator rights. Please start Gimbo Backup as administrator."));
        string target = JobPaths.Resolve(img.Target, img.TargetVolumeId);
        if (target.Length == 0) return RunResult.Failed(L.T("Kein Ziel gewählt.", "No target chosen."));
        if (RunOverlap.ImageTargetOnSource(img, target))
            return RunResult.Failed(L.T("Das Ziel darf nicht auf einem Laufwerk liegen, das gesichert wird. Nimm am besten eine zweite oder externe Platte.", "The target must not be on a drive that is being backed up. Ideally use a second or external drive."));
        string? root = Path.GetPathRoot(target);
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            return RunResult.Failed(L.T($"Ziel {target} ist nicht erreichbar. Ist die Platte angeschlossen?", $"Target {target} is not reachable. Is the drive connected?"));

        // Fehlt die gemerkte Platte, kann unter dem alten Buchstaben ein anderes Laufwerk stecken: dort nicht sichern
        if (!JobPaths.OnExpectedVolume(target, img.TargetVolumeId))
            return RunResult.Failed(L.T($"Das Ziel-Laufwerk ist nicht angeschlossen ({root} ist ein anderes Laufwerk). Wurde es neu formatiert, den Ordner in der Aufgabe über „Durchsuchen“ neu wählen und speichern.",
                                        $"The target drive is not connected ({root} is a different drive). If it was reformatted, choose the folder again via “Browse” in the task and save."));

        string folder = JobPaths.StoreFolder(job, target);
        // die Verschlüsselung gehört dem vorhandenen Speicher: passt die Aufgabe nicht (von Hand geändert), nicht still anders sichern als angezeigt
        if (Repository.Exists(folder) && GimboBackup.Core.Rescue.StoreFinder.IsEncrypted(folder) != img.Encrypt)
            return RunResult.Failed(img.Encrypt
                ? L.T("Die vorhandenen Sicherungen dieser Aufgabe sind nicht verschlüsselt. Für verschlüsselte Sicherungen bitte ein neues Ziel wählen.",
                      "The existing backups of this task are not encrypted. Please choose a new target for encrypted backups.")
                : L.T("Die vorhandenen Sicherungen dieser Aufgabe sind verschlüsselt. Bitte „Verschlüsseln“ in der Aufgabe wieder einschalten.",
                      "The existing backups of this task are encrypted. Please turn “Encrypt” back on in the task."));
        string? password = null;
        if (img.Encrypt)
        {
            // neuer Speicher: ein hier eingegebenes Kennwort gilt für immer, also zweimal abfragen
            password = await passwords.GetAsync(job, Interactive(c) ? ui : null, confirm: !Repository.Exists(folder));
            if (password == null)
                return RunResult.Failed(L.T("Kennwort fehlt: In der Aufgabe speichern oder von Hand starten.", "Password missing: save it in the task or start by hand."));
        }

        c.Progress.Report(new RunProgress(RunPhase.Prepare, 0, 0));
        Repository repo;
        try
        {
            repo = await Task.Run(() => Store.OpenOrCreate(folder, img, password), c.Token);
        }
        catch (WrongPasswordException ex)
        {
            // falsches Kennwort nicht für die Sitzung behalten, sonst scheitert jeder weitere Lauf ohne neue Rückfrage
            passwords.Forget(job.Id);
            return RunResult.Failed(ex.Message);
        }
        using var _ = repo;
        JobPaths.WriteMarker(folder, job);
        Directory.CreateDirectory(JobPaths.WorkDir);

        ImageBackupResult backup;
        string id;
        long stored;
        try
        {
            using (var writer = repo.BeginWrite(compression: img.Compression))
            {
                try
                {
                    backup = await LiveImageBackup.RunAsync(img, writer, JobPaths.WorkDir,
                        new ImageBackupOptions { JobId = job.Id.ToString("N"), JobName = job.Name }, c.Progress, c.Pause, c.Log, c.Token);
                    c.Progress.Report(new RunProgress(RunPhase.Commit, 0, 0));
                    id = writer.Commit(backup.Manifest);
                    stored = writer.StoredBytes;
                }
                catch
                {
                    writer.Abort();
                    throw;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RepoLockedException)
        {
            // Gescheitert (z. B. Ziel voll): trotzdem aufräumen, sonst bliebe der Platz belegt und jeder weitere Lauf scheiterte genauso
            await CleanUpAfterFailureAsync(repo, img, c);
            throw;
        }
        c.Log.Info(L.T($"Sicherungsstand {id} gespeichert: {backup.Summary}", $"Backup {id} saved: {backup.Summary}"));
        var outcome = backup.Outcome;
        var notes = new List<string>();
        var journal = c.Journal == null ? null : c.Journal.Image = new ImageJournal
        {
            BytesRead = backup.BytesRead,
            StoredBytes = stored,
            UnreadableBytes = backup.UnreadableBytes,
            UnreadableRanges = backup.UnreadableRanges,
            SnapshotId = id,
            Target = folder,
            Encrypted = img.Encrypt,
        };
        if (journal != null)
            foreach (var d in backup.Manifest.Disks)
                foreach (var p in d.Partitions)
                {
                    foreach (var f in p.SkippedFolders ?? [])
                        journal.Skipped.Add(((p.Letter?.TrimEnd('\\') ?? p.Label) + "\\" + f.Path, f.Bytes));
                    journal.Parts.Add(new ImageJournal.Part(L.T($"Datenträger {d.Number}", $"Disk {d.Number}") + (d.Model.Length > 0 ? " · " + d.Model : ""),
                        p.Label is { Length: > 0 } lbl ? lbl : p.Name, p.Letter, p.FileSystem, p.Length, p.Role));
                }

        // der Stand ist gespeichert: ein Abbruch ab hier lässt nur Aufräumen und Prüfung aus
        bool cancelled = false;
        // überzählige Stände löschen (nach gescheitertem Lauf auch ohne gelöschte Stände, dessen Reste sind dann alt genug)
        try
        {
            c.Progress.Report(new RunProgress(RunPhase.Cleanup, 0, 0));
            var ret = await repo.ApplyRetentionAsync(img.Retention, null, c.Token);
            if (ret.SkippedForReaders)
                c.Log.Info(L.T("Aufbewahrung verschoben: Ein anderer Vorgang liest gerade aus der Sicherung.", "Retention postponed: another operation is currently reading from the backup."));
            if (ret.Deleted.Count > 0)
                c.Log.Info(L.T($"Aufbewahrung: {ret.Deleted.Count} ältere Stände entfernt", $"Retention: {ret.Deleted.Count} older backups removed"));
            // seit einem halben Jahr nichts Neues von den anderen PC-Namen: wohl ein alter oder umbenannter PC, der nur Platz belegt
            if (ret.NewestForeign < DateTime.UtcNow.AddDays(-180))
                c.Log.Warn(L.T($"{ret.ForeignKept} Stände anderer PCs bleiben unberührt, der neueste ist über 180 Tage alt (alter PC-Name?). Bei Bedarf in der Speicherliste löschen.",
                    $"{ret.ForeignKept} backups of other PCs are left untouched, the newest is over 180 days old (old PC name?). Delete them in the backup list if needed."));
            else if (ret.ForeignKept > 0)
                c.Log.Info(L.T($"{ret.ForeignKept} Stände anderer PCs bleiben unberührt; bei Bedarf in der Speicherliste löschen.",
                    $"{ret.ForeignKept} backups of other PCs are left untouched; delete them in the backup list if needed."));
            if (journal != null) journal.RetentionRemoved = ret.Deleted.Count;
            // auch ein wegen Lesern oder Platzmangel verschobenes Aufräumen nachholen und einen beschädigten Index reparieren
            if (ret.Deleted.Count > 0 || job.LastOutcome == RunOutcome.Failed || repo.PrunePending || repo.IndexProblems.Count > 0)
            {
                var pr = await PruneWithRepairAsync(repo, c);
                if (pr.BytesFreed > 0) notes.Add(L.T($"{Fmt.Bytes(pr.BytesFreed)} freigegeben", $"{Fmt.Bytes(pr.BytesFreed)} freed"));
                if (journal != null) journal.BytesFreed = pr.BytesFreed;
                if (pr.PacksWithoutSpace > 0)
                {
                    notes.Add(L.T("zu wenig Platz am Ziel zum Aufräumen", "not enough space on the target to clean up"));
                    outcome = Worse(outcome, RunOutcome.Warning);
                }
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            notes.Add(L.T("Aufräumen abgebrochen", "cleanup cancelled"));
        }
        catch (Exception ex)
        {
            c.Log.Warn(L.T("Aufbewahrung nicht angewendet: ", "Retention not applied: ") + ex.Message);
            outcome = Worse(outcome, RunOutcome.Warning);
        }

        // Prüfung: neue Blöcke nach jeder Sicherung, alles in größeren Abständen
        if (!cancelled && (img.VerifyAfterBackup || img.DeepVerifyWeeks > 0))
        {
            bool deep = img.DeepVerifyWeeks > 0 && DeepDue(repo, img.DeepVerifyWeeks);
            if (deep || img.VerifyAfterBackup)
            {
                c.Log.Info(deep ? L.T("Vollständige Prüfung aller Stände …", "Full verification of all backups …") : L.T("Prüfung der neuen Blöcke …", "Verifying new blocks …"));
                VerifyResult? v = null;
                try
                {
                    v = deep
                        ? await repo.VerifyAsync(VerifyLevel.Full, c.Progress, c.Token)
                        : await repo.VerifyAsync(VerifyLevel.Full, c.Progress, c.Token, onlySnapshotId: id, onlyNewSinceLastFullVerify: true);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    notes.Add(L.T("Prüfung abgebrochen", "verification cancelled"));
                }
                catch (Exception ex) when (ex is RepoException or IOException or UnauthorizedAccessException)
                {
                    // der Stand ist schon gespeichert: ein Aussetzer des Ziels bei der Prüfung macht den Lauf nicht zum Fehlschlag
                    c.Log.Warn(L.T("Prüfung nicht möglich: ", "Verification not possible: ") + ex.Message);
                    notes.Add(L.T("Prüfung nicht möglich", "verification not possible"));
                    outcome = Worse(outcome, RunOutcome.Warning);
                }
                if (journal != null && v != null)
                {
                    journal.Verified = v.Ok;
                    journal.DeepVerify = deep;
                    journal.VerifyProblems = v.Problems.Count;
                }
                if (v is { Ok: true }) notes.Add(deep ? L.T("alles geprüft", "everything verified") : L.T("geprüft", "verified"));
                else if (v != null)
                {
                    foreach (var p in v.Problems.Take(50)) c.Log.Error(p.Message);
                    if (await Task.Run(() => Store.Affected(repo, v)) is { } affected) c.Log.Error(affected);
                    notes.Add(L.T($"Prüfung: {v.Problems.Count} Probleme", $"Verification: {v.Problems.Count} problems"));
                    outcome = Worse(outcome, RunOutcome.Warning);
                }
            }
        }

        string summary = L.T($"{Fmt.Bytes(backup.BytesRead)} gesichert, {Fmt.Bytes(stored)} neu gespeichert", $"{Fmt.Bytes(backup.BytesRead)} backed up, {Fmt.Bytes(stored)} newly stored")
                         + L.T($" in {Fmt.Duration(backup.Duration)}", $" in {Fmt.Duration(backup.Duration)}")
                         + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : "");
        if (backup.UnreadableRanges > 0)
            summary += L.T($" · {backup.UnreadableRanges} unlesbare Stellen", $" · {backup.UnreadableRanges} unreadable areas");
        if (cancelled) outcome = Worse(outcome, RunOutcome.Cancelled);
        return new RunResult(outcome, summary) { BytesTotal = backup.BytesRead, BytesWritten = stored, SnapshotId = id };
    }

    /// <summary>Nach einem gescheiterten Lauf: Aufbewahrung und Aufräumen trotzdem versuchen. Fehler nur protokollieren.</summary>
    private static async Task CleanUpAfterFailureAsync(Repository repo, ImageSettings img, RunContext c)
    {
        try
        {
            c.Progress.Report(new RunProgress(RunPhase.Cleanup, 0, 0));
            var ret = await repo.ApplyRetentionAsync(img.Retention, null, c.Token);
            if (ret.Deleted.Count > 0)
                c.Log.Info(L.T($"Aufbewahrung: {ret.Deleted.Count} ältere Stände entfernt", $"Retention: {ret.Deleted.Count} older backups removed"));
            var pr = await PruneWithRepairAsync(repo, c);
            if (pr.BytesFreed > 0)
                c.Log.Info(L.T($"Aufräumen nach dem Fehler: {Fmt.Bytes(pr.BytesFreed)} freigegeben", $"Cleanup after the error: {Fmt.Bytes(pr.BytesFreed)} freed"));
        }
        catch (OperationCanceledException)
        {
            // abgebrochen: der ursprüngliche Fehler zählt
        }
        catch (Exception ex)
        {
            c.Log.Warn(L.T("Aufräumen nach dem Fehler nicht möglich: ", "Cleanup after the error not possible: ") + ex.Message);
        }
    }

    /// <summary>Packs eines abgebrochenen Laufs bleiben für den nächsten Versuch; ein beschädigter Index wird unter derselben Sperre neu aufgebaut (höchstens wöchentlich).</summary>
    private static async Task<PruneResult> PruneWithRepairAsync(Repository repo, RunContext c)
    {
        var pr = await repo.PruneAsync(new PruneOptions { RebuildDamagedIndex = true }, c.Progress, c.Token);
        foreach (var p in pr.Problems) c.Log.Warn(p);
        if (pr.IndexRebuild is { } rb)
            c.Log.Info(L.T($"Index neu aufgebaut: {rb.PacksScanned} Packs gelesen, {Fmt.Number(rb.ChunksIndexed)} Blöcke im Index",
                           $"Index rebuilt: {rb.PacksScanned} packs read, {Fmt.Number(rb.ChunksIndexed)} blocks in the index"));
        if (pr.PacksKeptForRetry > 0)
            c.Log.Info(L.T($"{pr.PacksKeptForRetry} Packs des abgebrochenen Laufs bleiben für den nächsten Versuch",
                           $"{pr.PacksKeptForRetry} packs of the interrupted run are kept for the next attempt"));
        return pr;
    }

    private static bool DeepDue(Repository repo, int weeks)
    {
        var last = repo.LastFullVerify;
        if (last != null && !Fmt.InFuture(last.Value.ToUniversalTime())) return DateTime.UtcNow - last.Value.ToUniversalTime() >= TimeSpan.FromDays(7 * weeks);
        // noch nie vollständig geprüft: ab dem ältesten Stand gerechnet (die neuen Blöcke werden ohnehin bei jeder Sicherung geprüft)
        var oldest = repo.ListSnapshots().Select(s => s.Created).DefaultIfEmpty(DateTime.Now).Min();
        return DateTime.Now - oldest >= TimeSpan.FromDays(7 * weeks);
    }

    private static RunOutcome Worse(RunOutcome a, RunOutcome b)
    {
        static int Rank(RunOutcome o) => o switch { RunOutcome.Failed => 4, RunOutcome.Cancelled => 3, RunOutcome.Warning => 2, RunOutcome.Success => 1, _ => 0 };
        return Rank(a) >= Rank(b) ? a : b;
    }
}

internal static class Store
{
    /// <summary>Welche Stände die Schäden betreffen: nur die lassen sich nicht mehr ganz wiederherstellen, und erst ihr Löschen gibt das Aufräumen wieder frei.</summary>
    public static string? Affected(Repository repo, VerifyResult v)
    {
        if (v.AffectedSnapshots.Count == 0) return null;
        // Zeiten aus der Liste (UTC) in Ortszeit; nicht lesbare Stände (gesperrt, beschädigt) mit ihrer Kennung
        var created = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try { foreach (var s in repo.ListSnapshots()) created[s.Id] = s.Created; }
        catch (Exception ex) when (ex is RepoException or IOException or UnauthorizedAccessException) { }
        string list = string.Join(", ", v.AffectedSnapshots.Select(id => created.TryGetValue(id, out var t)
            ? t.ToLocalTime().ToString(L.German ? "d. MMM yyyy HH:mm" : "MMM d, yyyy HH:mm", L.Culture)
            : id[..Math.Min(8, id.Length)]));
        return L.T($"Betroffene Sicherungsstände: {list}", $"Affected backups: {list}");
    }

    public static Repository OpenOrCreate(string folder, ImageSettings img, string? password)
    {
        if (Repository.Exists(folder)) return Open(folder, password);
        try
        {
            return Repository.Create(folder, new RepoCreateOptions { Compression = Math.Clamp(img.Compression, 0, 2), Password = img.Encrypt ? password : null });
        }
        catch (RepoException) when (Repository.Exists(folder))
        {
            // gleichzeitig von einem anderen Vorgang angelegt: dessen Speicher benutzen
            return Open(folder, password);
        }
    }

    public static Repository Open(string folder, string? password)
    {
        try
        {
            return Repository.Open(folder, password);
        }
        catch (WrongPasswordException)
        {
            throw new WrongPasswordException(L.T("Das Kennwort passt nicht zu dieser Sicherung.", "The password does not match this backup."));
        }
    }
}

/// <summary>Kennwörter verschlüsselter Sicherungen: gespeichert (Windows-Datenschutz) oder in dieser Sitzung eingegeben.</summary>
internal sealed class PasswordCache
{
    private readonly Dictionary<Guid, string> _session = new();

    /// <param name="confirm">Neuer Speicher: das Kennwort zur Sicherheit zweimal abfragen (ein Tippfehler wäre sonst für immer).</param>
    public async Task<string?> GetAsync(BackupJob job, EngineUi? ui, bool confirm = false)
    {
        if (Dpapi.Unprotect(job.Image.ProtectedPassword) is { Length: > 0 } saved) return saved;
        lock (_session)
            if (_session.TryGetValue(job.Id, out var pw)) return pw;
        if (ui?.AskPassword is not { } ask) return null;
        string? entered = await ask(job, L.T($"Kennwort für „{job.Name}“", $"Password for “{job.Name}”"));
        if (string.IsNullOrEmpty(entered)) return null;
        if (confirm)
        {
            string? again = await ask(job, L.T($"Kennwort für „{job.Name}“ wiederholen", $"Repeat the password for “{job.Name}”"));
            if (again != entered) return null;
        }
        Remember(job.Id, entered);
        return entered;
    }

    /// <summary>Nach einem Neustart müsste jemand das Kennwort neu eingeben, vorher scheitert jeder automatische Lauf.</summary>
    public bool OnlyInSession(BackupJob job)
    {
        lock (_session)
            if (!_session.ContainsKey(job.Id)) return false;
        return job.Enabled && Dpapi.Unprotect(job.Image.ProtectedPassword) is not { Length: > 0 }; // gespeichert, aber hier nicht lesbar, zählt nicht
    }

    public void Remember(Guid id, string password)
    {
        lock (_session) _session[id] = password;
    }

    public void Forget(Guid id)
    {
        lock (_session) _session.Remove(id);
    }

    public void Forget(BackupJob job) => Forget(job.Id);
}

internal sealed class RealCatalog(EngineUi ui, PasswordCache passwords) : IBackupCatalog
{
    private readonly List<MountedVhdx> _mounted = new();

    private static string? FolderOf(BackupJob job)
    {
        string target = JobPaths.Resolve(job.Image.Target, job.Image.TargetVolumeId);
        if (target.Length == 0) return null;
        string folder = JobPaths.StoreFolder(job, target, rename: false); // Auflisten benennt nie Ordner um
        return Repository.Exists(folder) ? folder : null;
    }

    /// <summary>Speicher öffnen; bei Verschlüsselung mit gespeichertem oder erfragtem Kennwort (interactive = darf fragen).</summary>
    private async Task<Repository?> OpenAsync(BackupJob job, bool interactive)
    {
        // im Hintergrund: ein schlafendes NAS hielte sonst die Oberfläche bis zu einer Minute an
        if (await Task.Run(() => FolderOf(job)) is not { } folder) return null;
        string? pw = null;
        if (job.Image.Encrypt)
        {
            pw = await passwords.GetAsync(job, interactive ? ui : null);
            if (pw == null)
            {
                if (!interactive) return null;
                throw new RepoException(L.T("Die Sicherung ist verschlüsselt. Ohne Kennwort lässt sie sich nicht öffnen.", "The backup is encrypted. It cannot be opened without the password."));
            }
        }
        Repository repo;
        try
        {
            repo = await Task.Run(() => Store.Open(folder, pw));
        }
        catch (RepoException) when (pw != null)
        {
            passwords.Forget(job);
            throw;
        }
        // ein unverschlüsselter Speicher nimmt jedes Kennwort an: liegt er am Ziel einer verschlüsselten Aufgabe, könnte ihn jemand untergeschoben haben
        if (pw != null && !repo.Encrypted)
        {
            repo.Dispose();
            throw new RepoException(L.T("Die Sicherungen am Ziel sind nicht verschlüsselt, obwohl diese Aufgabe verschlüsselt sichert. Sie stammen vielleicht nicht von ihr und werden darum nicht geöffnet.",
                                        "The backups at the target are not encrypted although this task encrypts its backups. They may not come from it and are therefore not opened."));
        }
        return repo;
    }

    public async Task<StoreStats> StatsAsync(BackupJob job, CancellationToken ct = default)
    {
        try
        {
            // zuerst das Ziel: weckt ein schlafendes NAS, bevor der Speicher gesucht wird
            if (!await Task.Run(() => ScheduleMath.PathReady(job.Image.Target, job.Image.TargetVolumeId, Directory.Exists), ct))
                return new StoreStats(0, 0, L.T("Ziel nicht erreichbar", "Target not reachable"));
            using var repo = await OpenAsync(job, false);
            if (repo == null)
                return await Task.Run(() => FolderOf(job), ct) == null ? new StoreStats(0, 0) // noch nie gesichert
                    : new StoreStats(0, 0, job.Image.Encrypt ? L.T("Kennwort nicht gespeichert", "Password not saved") : L.T("Speicher nicht lesbar", "Store not readable"));
            return await Task.Run(() =>
            {
                var snaps = repo.ListSnapshots();
                if (snaps.Count == 0) return new StoreStats(0, 0);
                var st = repo.GetStats();
                return new StoreStats(snaps.Count, st.StoredBytes);
            }, ct);
        }
        catch (Exception ex) when (ex is RepoException or IOException or UnauthorizedAccessException)
        {
            return new StoreStats(0, 0, ex is WrongPasswordException ? L.T("Kennwort passt nicht", "Password does not match") : L.T("Speicher nicht lesbar", "Store not readable"));
        }
    }

    public async Task<IReadOnlyList<SnapshotInfo>> ListAsync(BackupJob job, CancellationToken ct = default)
    {
        using var repo = await OpenAsync(job, true);
        if (repo == null) return [];
        return await Task.Run(() => (IReadOnlyList<SnapshotInfo>)repo.ListSnapshots().OrderByDescending(s => s.Created)
            .Select(s => s with { Created = s.Created.ToLocalTime() }).ToList(), ct); // gespeichert ist UTC, angezeigt wird Ortszeit
    }

    public async Task<SnapshotManifest?> ManifestAsync(BackupJob job, string snapshotId, CancellationToken ct = default)
    {
        using var repo = await OpenAsync(job, true);
        if (repo == null) return null;
        return await Task.Run(() => repo.LoadSnapshot(snapshotId), ct);
    }

    public async Task PinAsync(BackupJob job, string snapshotId, bool pinned)
    {
        using var repo = await OpenAsync(job, true);
        if (repo != null) await Task.Run(() => repo.SetPinned(snapshotId, pinned));
    }

    public async Task<string?> DeleteAsync(BackupJob job, string snapshotId)
    {
        using var repo = await OpenAsync(job, true);
        if (repo == null) return null;
        await repo.DeleteSnapshotsAsync([snapshotId]);
        var pr = await repo.PruneAsync();
        return pr.Problems.Count > 0 ? string.Join(" ", pr.Problems.TakeLast(3)) : null;
    }

    public async Task<RunResult> VerifyAsync(BackupJob job, string snapshotId, bool full, IProgress<RunProgress> progress, CancellationToken ct)
    {
        using var repo = await OpenAsync(job, true);
        if (repo == null) return RunResult.Failed(L.T("Sicherung nicht erreichbar.", "Backup not reachable."));
        var v = await repo.VerifyAsync(full ? VerifyLevel.Full : VerifyLevel.Quick, progress, ct, onlySnapshotId: snapshotId);
        // liest die Stände aus dem Speicher: nicht im UI-Thread, in dem dieser Aufruf weiterläuft
        string? affected = v.Ok ? null : await Task.Run(() => Store.Affected(repo, v));
        return v.Ok
            ? new RunResult(RunOutcome.Success, L.T($"Alle Blöcke lesbar und unverändert ({Fmt.Bytes(v.BytesRead)} geprüft)", $"All blocks readable and unchanged ({Fmt.Bytes(v.BytesRead)} checked)")) { BytesTotal = v.BytesRead }
            : new RunResult(RunOutcome.Failed, L.T($"{v.Problems.Count} Probleme: ", $"{v.Problems.Count} problems: ") + string.Join(" · ", v.Problems.Take(3).Select(p => p.Message))
                + (affected != null ? " · " + affected : ""));
    }

    // SpaceNeeded ist nur geschätzt und die Ansicht liegt meist auf C:: ein volles Systemlaufwerk legt Windows lahm
    private const long BrowseReserve = 5L << 30;

    // Öffnen, Stand laden, Plattenliste und Offline-Nehmen laufen bis zum ersten echten Warten synchron: nie im UI-Thread
    public Task<IReadOnlyList<string>> MountAsync(BackupJob job, string snapshotId, int disk, long? partitionOffset, IProgress<RunProgress> progress, CancellationToken ct)
        => Task.Run(() => MountCoreAsync(job, snapshotId, disk, partitionOffset, progress, ct), ct);

    private async Task<IReadOnlyList<string>> MountCoreAsync(BackupJob job, string snapshotId, int disk, long? partitionOffset, IProgress<RunProgress> progress, CancellationToken ct)
    {
        if (!Environment.IsPrivilegedProcess) throw new InvalidOperationException(L.T("Zum Einbinden braucht Gimbo Backup Administratorrechte.", "Mounting needs administrator rights."));
        using var repo = await OpenAsync(job, true) ?? throw new InvalidOperationException(L.T("Sicherung nicht erreichbar.", "Backup not reachable."));
        // Lesemarke vor dem Laden des Stands: sonst könnte ein Aufräumen dazwischen seine Packs löschen
        using var reader = repo.OpenReader();
        var m = repo.LoadSnapshot(snapshotId);
        var d = m.Disks.FirstOrDefault(x => x.Number == disk) ?? m.Disks.First();
        Directory.CreateDirectory(JobPaths.MountDir);
        string vhdx = Path.Combine(JobPaths.MountDir, $"{snapshotId}-{d.Number}.vhdx");
        // Schon eingebunden (zweites „Durchsuchen“ derselben Platte): wiederverwenden, ein zweites Anhängen schlüge fehl
        MountedVhdx? already;
        lock (_mounted) already = _mounted.FirstOrDefault(x => string.Equals(Path.GetFullPath(x.FilePath), Path.GetFullPath(vhdx), StringComparison.OrdinalIgnoreCase));
        if (already != null) return already.RootsFor(partitionOffset);
        if (!File.Exists(vhdx))
        {
            // erst unter Zwischennamen schreiben, dann umbenennen: eine nach einem Absturz halbe Datei wird nie als fertig wiederverwendet
            string partial = Path.Combine(JobPaths.MountDir, $"{snapshotId}-{d.Number}.partial.vhdx");
            if (File.Exists(partial)) File.Delete(partial);
            long need = VhdxImaging.SpaceNeeded(d);
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(partial))!).AvailableFreeSpace;
            if (free < need + BrowseReserve)
                throw new IOException(L.T($"Zum Durchsuchen ist zu wenig Platz auf {Path.GetPathRoot(partial)}: nötig etwa {Fmt.Bytes(need)} plus {Fmt.Bytes(BrowseReserve)} Reserve, frei {Fmt.Bytes(free)}.",
                                          $"Not enough space on {Path.GetPathRoot(partial)} to browse: about {Fmt.Bytes(need)} plus a {Fmt.Bytes(BrowseReserve)} reserve needed, {Fmt.Bytes(free)} free."));
            // neue IDs: die Kopie darf neben der Originalplatte eingebunden sein
            var r = await VhdxImaging.RestoreToNewVhdxAsync(partial, new SnapshotManifestRef(m, d), reader,
                new RestoreOptions { NewIds = true, Verify = false, RepairBoot = false, ForceDismount = false }, progress, null, null, ct);
            // auch eine Warnung: hier heißt sie, dass ausgelassene Ordner nicht geleert sind und darin scheinbar heile Dateien liegen
            if (r.Outcome != RunOutcome.Success)
            {
                try { File.Delete(partial); } catch { }
                throw new IOException(r.Summary);
            }
            File.Move(partial, vhdx);
        }
        var mounted = await VhdxImaging.MountReadOnlyAsync(vhdx, null, ct);
        lock (_mounted) _mounted.Add(mounted);
        return mounted.RootsFor(partitionOffset);
    }

    public Task UnmountAllAsync() => Task.Run(() =>
    {
        List<MountedVhdx> list;
        lock (_mounted)
        {
            list = _mounted.ToList();
            _mounted.Clear();
        }
        foreach (var m in list)
        {
            string file = m.FilePath;
            try { m.Dispose(); } catch { }
            try { File.Delete(file); } catch { }
        }
        // Reste früherer Sitzungen (Absturz) gleich mit
        try
        {
            if (Directory.Exists(JobPaths.MountDir))
                foreach (var f in Directory.EnumerateFiles(JobPaths.MountDir, "*.vhdx"))
                    try { File.Delete(f); } catch { }
        }
        catch { }
    });

    // Öffnen und Plattenliste laufen synchron bis zum ersten echten Warten: nie im UI-Thread
    public Task<IReadOnlyList<string>> CheckRestoreAsync(BackupJob job, string snapshotId, RestoreRequest request)
        => Task.Run(() => CheckRestoreCoreAsync(job, snapshotId, request));

    private async Task<IReadOnlyList<string>> CheckRestoreCoreAsync(BackupJob job, string snapshotId, RestoreRequest request)
    {
        try
        {
            using var repo = await OpenAsync(job, true);
            if (repo == null) return ["!" + L.T("Sicherung nicht erreichbar.", "Backup not reachable.")];
            var src = Source(repo.LoadSnapshot(snapshotId), request);
            if (request.Kind == RestoreKind.Vhdx)
            {
                string dir = Path.GetDirectoryName(request.Target) ?? "";
                if (!Directory.Exists(dir)) return ["!" + L.T($"Ordner {dir} gibt es nicht.", $"Folder {dir} does not exist.")];
                if (File.Exists(request.Target)) return ["!" + L.T("Die Datei gibt es schon.", "The file already exists.")];
                var partial = new FileInfo(VhdxImaging.PartialPath(request.Target));
                return VhdxImaging.TargetProblem(dir, VhdxImaging.SpaceNeeded(src.Disk), partial.Exists ? partial.Length : 0) is { } why ? ["!" + why]
                    : GimboBackup.Core.Imaging.ImageFolders.Notice(src.Disk, null) is { } missing ? [missing] : [];
            }
            return await Task.Run(() =>
            {
                var catalog = DiskCatalog.Read();
                var (identity, offset) = TargetOf(request, catalog);
                return (IReadOnlyList<string>)WindowsRestore.Check(src, identity, offset, keepIds: false, [repo.Folder], catalog)
                    .Select(i => (i.Severity == SafetySeverity.Blocker ? "!" : "") + i.Text).ToList();
            });
        }
        catch (Exception ex) when (ex is RepoException or IOException or InvalidOperationException or ArgumentException)
        {
            return ["!" + Problems.Explain(ex)];
        }
    }

    public Task<RunResult> RestoreAsync(BackupJob job, string snapshotId, RestoreRequest request, IProgress<RunProgress> progress, PauseGate pause, CancellationToken ct)
        => Task.Run(() => RestoreCoreAsync(job, snapshotId, request, progress, pause, ct), ct);

    private async Task<RunResult> RestoreCoreAsync(BackupJob job, string snapshotId, RestoreRequest request, IProgress<RunProgress> progress, PauseGate pause, CancellationToken ct)
    {
        if (!Environment.IsPrivilegedProcess) return RunResult.Failed(L.T("Zum Wiederherstellen braucht Gimbo Backup Administratorrechte.", "Restoring needs administrator rights."));
        using var repo = await OpenAsync(job, true);
        if (repo == null) return RunResult.Failed(L.T("Sicherung nicht erreichbar.", "Backup not reachable."));
        using var log = new RunLogFile(job, DateTime.Now);
        var options = new RestoreOptions();
        log.Info(L.T($"Wiederherstellen von {snapshotId} nach {request.Target}", $"Restoring {snapshotId} to {request.Target}"));
        try
        {
            // Lesemarke vor dem Laden des Stands: sonst könnte ein Aufräumen dazwischen seine Packs löschen
            using var reader = repo.OpenReader();
            var src = Source(repo.LoadSnapshot(snapshotId), request);
            RestoreResult r;
            if (request.Kind == RestoreKind.Vhdx)
            {
                string partial = VhdxImaging.PartialPath(request.Target);
                if (File.Exists(request.Target)) return RunResult.Failed(L.T($"Die Datei gibt es schon: {request.Target}", $"The file already exists: {request.Target}"));
                if (File.Exists(partial)) File.Delete(partial);
                r = await VhdxImaging.RestoreToNewVhdxAsync(partial, src, reader, options, progress, pause, log, ct);
                if (r.Outcome != RunOutcome.Failed) File.Move(partial, request.Target);
            }
            else
            {
                var catalog = DiskCatalog.Read();
                var (identity, offset) = TargetOf(request, catalog);
                r = request.Kind == RestoreKind.Volume
                    ? await WindowsRestore.RestorePartitionAsync(src, reader, identity, offset!.Value, options, [repo.Folder], progress, pause, log, ct)
                    : await WindowsRestore.RestoreDiskAsync(src, reader, identity, options, [repo.Folder], progress, pause, log, ct);
            }
            log.Info(r.Summary);
            return new RunResult(r.Outcome, r.Summary) { BytesTotal = r.BytesWritten, BytesWritten = r.BytesWritten };
        }
        catch (RestoreRefusedException ex)
        {
            log.Error(ex.Message);
            return RunResult.Failed(ex.Message);
        }
        catch (RestoreUntouchedException ex)
        {
            log.Warn(ex.Message);
            throw;
        }
        catch (OperationCanceledException)
        {
            log.Warn(request.Kind == RestoreKind.Vhdx ? L.T("Wiederherstellen abgebrochen.", "Restore cancelled.")
                : L.T("Wiederherstellen abgebrochen. Das Ziel ist nur teilweise beschrieben und so unbrauchbar: bitte noch einmal wiederherstellen.", "Restore cancelled. The target is only partly written and unusable like this: please restore it again."));
            throw;
        }
        catch (Exception ex)
        {
            // Jeder Fehler gehört ins Protokoll (Platte womöglich schon teilweise beschrieben), die Anzeige übernimmt der Aufrufer
            log.Error(ex.Message);
            throw;
        }
    }

    private static SnapshotManifestRef Source(SnapshotManifest m, RestoreRequest request)
    {
        var disk = m.Disks.FirstOrDefault(d => d.Number == request.SourceDisk)
                   ?? throw new ArgumentException(L.T("Platte nicht im Sicherungsstand.", "Disk not in the backup."));
        PartitionImage? part = null;
        if (request.Kind == RestoreKind.Volume)
            part = disk.Partitions.FirstOrDefault(p => p.Number == request.SourcePartition)
                   ?? throw new ArgumentException(L.T("Partition nicht im Sicherungsstand.", "Partition not in the backup."));
        return new SnapshotManifestRef(m, disk, part);
    }

    /// <summary>Laufwerk (Volume-ID) → Platte und Partition im aktuellen Stand; ganze Platte → genau die beim Bestätigen festgehaltene, steckt dort eine andere, lehnen die Prüfungen ab.</summary>
    private static (DiskIdentity Disk, long? Offset) TargetOf(RestoreRequest request, DiskCatalogSnapshot catalog)
    {
        if (request.Kind == RestoreKind.Volume)
        {
            var v = catalog.FindVolume(request.Target) ?? throw new InvalidOperationException(L.T("Ziel-Laufwerk nicht gefunden.", "Target volume not found."));
            var loc = catalog.Locate(v) ?? throw new InvalidOperationException(L.T("Partition des Ziel-Laufwerks nicht gefunden.", "Partition of the target volume not found."));
            // Laufwerk liegt nicht mehr auf der Platte, die beim Bestätigen dazu gehörte: nicht raten
            if (request.TargetDisk is { } chosen && !chosen.Describes(loc.Disk))
                throw new InvalidOperationException(L.T("Die Platte des Ziel-Laufwerks hat sich seit der Auswahl geändert. Bitte das Ziel neu wählen.",
                                                        "The disk of the target volume has changed since it was selected. Please choose the target again."));
            return (request.TargetDisk ?? loc.Disk.Identity, loc.Partition.Offset);
        }
        // Ganze Platte nur mit den beim Bestätigen festgehaltenen Merkmalen, nie allein über die Nummer
        var identity = request.TargetDisk ?? throw new InvalidOperationException(L.T("Die Zielplatte ist nicht eindeutig erkannt. Bitte das Ziel neu wählen.",
                                                                                     "The target disk is not clearly identified. Please choose the target again."));
        const string prefix = @"\\.\PhysicalDrive";
        if (!request.Target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !int.TryParse(request.Target[prefix.Length..], out int n) || n != identity.Number)
            throw new ArgumentException(L.T("Unbekanntes Ziel.", "Unknown target."));
        return (identity, null);
    }
}

/// <summary>Plattenliste aus dem Kern (Partitionstabellen, Seriennummern) für die Auswahl im Editor und beim Wiederherstellen.</summary>
internal static class RealDisks
{
    public static IReadOnlyList<DiskChoice> Read(IReadOnlyList<VolumeChoice> volumes)
    {
        var catalog = DiskCatalog.Read();
        // Wo Gimbo Backup selbst liegt (Programm, Einstellungen, Arbeitsordner): weder Platte noch Laufwerk dürfen Ziel sein
        var program = WindowsRestore.ProgramPaths().SelectMany(p => DiskCatalog.ExtentsForPath(p, catalog)).ToList();
        var byDisk = new Dictionary<int, List<VolumeChoice>>();
        foreach (var v in volumes)
        {
            var info = catalog.FindVolume(v.Id);
            var loc = info != null ? catalog.Locate(info) : null;
            int n = loc?.Disk.Number ?? -1;
            if (!byDisk.TryGetValue(n, out var list)) byDisk[n] = list = new();
            list.Add(v with
            {
                Disk = n,
                PartitionLength = loc?.Partition.Length ?? 0,
                HasPageFile = info?.HasPageFile == true,
                NoShadowCopy = loc?.Disk.IsRemovable == true,
                HoldsProgram = info != null && program.Any(e => info.Extents.Contains(e)),
            });
        }
        var result = catalog.Disks
            .OrderBy(d => d.Number)
            .Select(d => new DiskChoice(d.Number, d.StableId, d.Model.Length > 0 ? d.Model : L.T("Platte", "Disk"), d.Size, d.IsSystem, d.IsRemovable || d.Bus == "USB", d.Bus,
                byDisk.TryGetValue(d.Number, out var l) ? l : [])
            {
                Identity = d.Identity,
                HoldsBoot = d.HasBootPartition,
                HasPageFile = d.HasPageFile,
                HoldsProgram = program.Any(e => e.Disk == d.Number),
                Unsupported = d.IsWriteProtected ? L.T("schreibgeschützt", "write-protected") : d.Unsupported != null ? L.T("nicht unterstützt", "not supported") : null,
            })
            .ToList();
        return result.Count > 0 ? result : throw new InvalidOperationException("keine Platten");
    }
}

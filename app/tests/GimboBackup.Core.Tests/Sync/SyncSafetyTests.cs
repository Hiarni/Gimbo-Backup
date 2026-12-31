using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

/// <summary>Verweigert dem aktuellen Benutzer das Auflisten eines Ordners (ohne Adminrechte; Besitzer darf die DACL ändern).</summary>
internal sealed class AccessDenier : IDisposable
{
    private readonly DirectoryInfo _dir;
    private readonly FileSystemAccessRule _rule;

    private AccessDenier(string path)
    {
        BackupRight.Suspend();
        _dir = new DirectoryInfo(path);
        _rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var acl = _dir.GetAccessControl();
        acl.AddAccessRule(_rule);
        _dir.SetAccessControl(acl);
    }

    public static AccessDenier Deny(string path) => new(path);

    public void Dispose()
    {
        var acl = _dir.GetAccessControl();
        acl.RemoveAccessRule(_rule);
        _dir.SetAccessControl(acl);
        BackupRight.Resume();
    }

    /// <summary>Erhöht (GitHub) schaltet irgendein Test vorher das Sicherungsrecht für den ganzen Prozess ein, damit listet Windows auch gesperrte Ordner. Solange einer gesperrt ist, ist es aus.</summary>
    private static class BackupRight
    {
        private static readonly Lock Gate = new();
        private static int _suspended;

        public static void Suspend()
        {
            lock (Gate)
            {
                if (_suspended++ > 0) return;
                Core.Disks.Native.EnsureBackupPrivileges(); // schaltet nur einmal je Prozess ein, danach kommt keiner mehr dazwischen
                Set(on: false);
            }
        }

        public static void Resume()
        {
            lock (Gate)
                if (--_suspended == 0) Set(on: true);
        }

        private static void Set(bool on)
        {
            using var me = Process.GetCurrentProcess();
            Assert.True(OpenProcessToken(me.Handle, 0x20 | 0x8, out nint token));
            try
            {
                Assert.True(LookupPrivilegeValue(null, "SeBackupPrivilege", out long luid));
                var state = new Privileges { Count = 1, Luid = luid, Attributes = on ? 2u : 0u };
                Assert.True(AdjustTokenPrivileges(token, false, ref state, 0, 0, 0)); // ohne Adminrechte gibt es das Recht nicht: auch dann true
            }
            finally { CloseHandle(token); }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct Privileges
        {
            public uint Count;
            public long Luid;
            public uint Attributes;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(nint process, uint access, out nint token);

        [DllImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool AdjustTokenPrivileges(nint token, bool disableAll, ref Privileges state, int length, nint previous, nint returned);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(nint handle);
    }
}

public class SyncSafetyTests : SyncTestBase
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TargetDriveGoneDuringTheRunFailsEvenWhenVanishedFilesAreIgnored(int what)
    {
        // „nicht gefunden“ für jede Datei, weil das Laufwerk weg ist: das ist kein Erfolg und kein „schon gelöscht“
        if (what == 1) Write(Dst, "weg.txt", "nur im Ziel");
        else if (what == 2) Directory.CreateDirectory(P(Dst, "leer"));
        else Write(Src, "neu.txt", "neu");
        var job = Job(SyncMode.Mirror);
        var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler() });
        var plan = await engine.PlanAsync(job, Log);
        Directory.Move(Dst, Dst + "-abgezogen");
        try
        {
            var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext
            {
                Log = Log, Recycler = new NoRecycler(), IgnoredProblems = ProblemKinds.Vanished,
            });
            Assert.Equal(RunOutcome.Failed, r.Outcome);
            Assert.Equal(0, r.DeletedN);
        }
        finally
        {
            Directory.Move(Dst + "-abgezogen", Dst);
        }
    }

    [Theory]
    [InlineData(SyncMode.TwoWay)]
    [InlineData(SyncMode.Mirror)]
    public async Task OnlyOwnTempFilesOlderThanADayAreRemoved(SyncMode mode)
    {
        // Reste abgebrochener Kopien werden endgültig gelöscht: nur „.Name.gimbo-tmp“, nur wenn Erstellen und Schreiben über einen Tag her sind
        var old = DateTime.UtcNow.AddDays(-2);
        void Aged(string dir, string name, bool create, bool write)
        {
            Write(dir, name, "rest");
            if (create) File.SetCreationTimeUtc(P(dir, name), old);
            if (write) File.SetLastWriteTimeUtc(P(dir, name), old);
        }
        Write(Src, "a.txt", "a");
        Aged(Src, ".alt.txt.gimbo-tmp", true, true);
        Aged(Dst, ".alt.txt.gimbo-tmp", true, true);
        Aged(Dst, ".frisch.txt.gimbo-tmp", false, false);
        Aged(Dst, ".halb.txt.gimbo-tmp", false, true); // eben erst angelegt, Zeit übernommen: läuft vielleicht noch
        Aged(Dst, "ohnepunkt.gimbo-tmp", true, true);  // keine eigene Zwischendatei

        Assert.True((await RunAsync(Job(mode))).Outcome.IsOk());
        Assert.False(Exists(Dst, ".alt.txt.gimbo-tmp"));
        Assert.True(Exists(Dst, ".frisch.txt.gimbo-tmp"));
        Assert.True(Exists(Dst, ".halb.txt.gimbo-tmp"));
        // die Quelle räumt nur Zwei-Wege auf (dort ist sie auch Ziel)
        Assert.Equal(mode == SyncMode.Mirror, Exists(Src, ".alt.txt.gimbo-tmp"));
        if (mode == SyncMode.TwoWay) Assert.True(Exists(Dst, "ohnepunkt.gimbo-tmp"));
    }

    [Fact]
    public void FreeSpaceIsAskedForTheNearestExistingFolderWithBackslash()
    {
        // nicht die Laufwerkswurzel: ein Bereitstellungsordner ist ein eigenes Volume; Freigaben brauchen den Backslash am Ende
        string existing = Path.Combine(Base, "ziel");
        Directory.CreateDirectory(existing);
        Assert.Equal(existing + @"\", SyncPaths.FreeSpaceQuery(existing));
        Assert.Equal(existing + @"\", SyncPaths.FreeSpaceQuery(Path.Combine(existing, "neu", "tiefer")));
        Assert.Equal(@"C:\", SyncPaths.FreeSpaceQuery(@"C:\"));
    }

    [Fact]
    public void AsideNameIsNeverTheTempNameOfANeighbour()
    {
        // „config.ini“ wird ersetzt, „config.ini.alt“ im selben Lauf kopiert: beide brauchten sonst denselben Zwischennamen
        Assert.NotEqual(SyncPaths.TempNameFor("config.ini.alt"), SyncPaths.AsideNameFor("config.ini"));
        Assert.True(SyncFilter.IsOwnTemp(SyncPaths.AsideNameFor("config.ini"))); // ein Rest wird wie jede Zwischendatei erkannt
    }

    [Fact]
    public async Task MissingSource_FailsAndTouchesNothing()
    {
        Write(Dst, "wichtig.txt", "x");
        var job = Job(SyncMode.Mirror);
        job.Sync!.Pairs[0].Source = P(Base, "gibt-es-nicht");
        var r = await RunAsync(job, confirm: true);
        Assert.Equal(RunOutcome.Failed, r.Outcome);
        Assert.True(Exists(Dst, "wichtig.txt"));
        Assert.Empty(VersionFiles(Dst));
    }

    [Fact]
    public async Task MissingTargetDrive_Fails()
    {
        Write(Src, "a.txt", "a");
        var job = Job(SyncMode.Mirror);
        // ein Laufwerksbuchstabe, den es nicht gibt
        char free = Enumerable.Range('D', 22).Select(c => (char)c).First(c => !Directory.Exists(c + ":\\"));
        job.Sync!.Pairs[0].Target = free + ":\\Backup";
        var plan = await Engine().PlanAsync(job, Log);
        Assert.True(plan.Pairs[0].TargetMissing);
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Failed, r.Outcome);
    }

    [Fact]
    public async Task EmptySource_BrakeStops_ConfirmProceeds()
    {
        for (int i = 0; i < 5; i++) Write(Dst, $"f{i}.txt", "x");
        var job = Job(SyncMode.Mirror);
        var plan = await Engine().PlanAsync(job, Log);
        Assert.True(plan.NeedsConfirmation);
        Assert.True(plan.Pairs[0].SuspiciousEmptySource);
        var r = await RunAsync(job);
        Assert.Equal(RunOutcome.Failed, r.Outcome);
        Assert.Equal(5, Files(Dst).Count);
        var r2 = await RunAsync(job, confirm: true);
        Assert.Equal(RunOutcome.Success, r2.Outcome);
        Assert.Empty(Files(Dst));
        Assert.Equal(5, VersionFiles(Dst).Count);
    }

    [Fact]
    public async Task TooManyDeletions_BrakeStops()
    {
        for (int i = 0; i < 30; i++) Write(Dst, $"f{i}.txt", "x");
        for (int i = 0; i < 5; i++) Write(Src, $"f{i}.txt", "x");
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.MaxDeletePercent = 50));
        Assert.Equal(RunOutcome.Failed, r.Outcome);
        Assert.Equal(30, Files(Dst).Count);
        Assert.Contains("%", r.Message);
    }

    [Fact]
    public async Task UnreadableSourceSubfolder_NothingDeletedInTarget()
    {
        Write(Src, "gesperrt\\a.txt", "a");
        Write(Src, "ok.txt", "o");
        Write(Dst, "gesperrt\\a.txt", "a");
        Write(Dst, "gesperrt\\nur-im-ziel.txt", "bleibt");
        Write(Dst, "weg.txt", "weg");
        RunOutcome outcome;
        using (AccessDenier.Deny(P(Src, "gesperrt")))
        {
            var r = await RunAsync(Job(SyncMode.Mirror));
            outcome = r.Outcome;
        }
        Assert.Equal(RunOutcome.Warning, outcome);
        Assert.True(Exists(Dst, "gesperrt\\a.txt"));
        Assert.True(Exists(Dst, "gesperrt\\nur-im-ziel.txt"));
        Assert.False(Exists(Dst, "weg.txt"));
        Assert.Contains(Log.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains("gesperrt"));
    }

    [Fact]
    public async Task UnreadableSourceRoot_IsError()
    {
        Write(Src, "a.txt", "a");
        Write(Dst, "b.txt", "b");
        using (AccessDenier.Deny(Src))
        {
            var r = await RunAsync(Job(SyncMode.Mirror), confirm: true);
            Assert.Equal(RunOutcome.Failed, r.Outcome);
        }
        Assert.True(Exists(Dst, "b.txt"));
    }

    [Fact]
    public async Task Cancel_DuringLargeFile_LeavesNoPartialFile()
    {
        WriteBytes(Src, "gross.bin", 40 * 1024 * 1024, 3);
        Write(Dst, "gross.bin", "alte fassung");
        using var cts = new CancellationTokenSource();
        var job = Job(SyncMode.Mirror, s => s.BandwidthLimit = 8 * 1024 * 1024);
        var progress = new SyncProgressProbe();
        var engine = Engine();
        var task = engine.RunAsync(job, null, new SyncRunOptions { Log = Log, Progress = progress }, cts.Token);
        var sw = Stopwatch.StartNew();
        while (progress.MaxDone < 2 * 1024 * 1024 && sw.ElapsedMilliseconds < 20000) await Task.Delay(20);
        cts.Cancel();
        var r = await task;
        Assert.Equal(RunOutcome.Cancelled, r.Outcome);
        Assert.Equal("alte fassung", Read(Dst, "gross.bin"));
        Assert.DoesNotContain(Directory.GetFiles(Dst, "*", SearchOption.AllDirectories), f => f.EndsWith(SyncPaths.TempSuffix));
        Assert.Empty(VersionFiles(Dst));
    }

    [Fact]
    public async Task PauseAndResume()
    {
        for (int i = 0; i < 20; i++) Write(Src, $"f{i}.txt", "x");
        var gate = new PauseGate();
        gate.Pause();
        var task = Engine().RunAsync(Job(SyncMode.Mirror), null, new SyncRunOptions { Log = Log, Pause = gate });
        await Task.Delay(400);
        Assert.False(task.IsCompleted);
        Assert.Empty(Files(Dst));
        gate.Resume();
        var r = await task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal(20, Files(Dst).Count);
    }

    [Fact]
    public async Task BandwidthLimit_IsRoughlyKept()
    {
        WriteBytes(Src, "a.bin", 3 * 1024 * 1024, 1);
        WriteBytes(Src, "b.bin", 3 * 1024 * 1024, 2);
        var sw = Stopwatch.StartNew();
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.BandwidthLimit = 3 * 1024 * 1024));
        sw.Stop();
        Assert.Equal(RunOutcome.Success, r.Outcome);
        // 6 MB bei 3 MB/s ≈ 2 s (abzüglich kleinem Startvorrat)
        Assert.InRange(sw.Elapsed.TotalSeconds, 1.4, 10);
    }

    [Fact]
    public async Task LockedSource_IsReadFromSnapshot()
    {
        Write(Src, "outlook.pst", "postfach");
        string snapRoot = P(Base, "schattenkopie");
        Write(snapRoot, "outlook.pst", "postfach");
        var provider = new FakeSnapshots(Src, snapRoot);
        var job = Job(SyncMode.Mirror, s => s.UseShadowCopy = true);
        SyncResult r;
        using (new FileStream(P(Src, "outlook.pst"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = await RunAsync(job, Engine(snapshots: provider));
        Assert.True(r.Outcome == RunOutcome.Success, string.Join(Environment.NewLine, Log.Lines.Select(l => l.Text)));
        Assert.Equal("postfach", Read(Dst, "outlook.pst"));
        Assert.Equal(1, provider.Created);
        Assert.True(provider.Disposed);
    }

    [Fact]
    public async Task LockedSource_WithoutSnapshot_IsErrorButRunContinues()
    {
        Write(Src, "gesperrt.db", "x");
        Write(Src, "frei.txt", "y");
        SyncResult r;
        using (new FileStream(P(Src, "gesperrt.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.Equal(1, r.Failed);
        Assert.Single(r.Errors);
        Assert.True(Exists(Dst, "frei.txt"));
        Assert.False(Exists(Dst, "gesperrt.db"));
        Assert.DoesNotContain(Directory.GetFiles(Dst), f => f.EndsWith(SyncPaths.TempSuffix));
    }

    [Fact]
    public void ShellRecycler_RefusingSinkPreventsDeletion()
    {
        // prüft die COM-Verdrahtung: der Empfänger lehnt ab, die Datei bleibt (der echte Papierkorb wird nicht benutzt)
        Write(Base, "probe\\nicht-löschen.txt", "x");
        var rec = new ShellRecycler { RefuseAllForTest = true };
        string path = P(Base, "probe\\nicht-löschen.txt");
        Assert.True(rec.CanRecycle(path));
        Assert.False(rec.CanRecycle(@"\\server\freigabe\a.txt"));
        var result = rec.Recycle([path]);
        Assert.False(result[0]);
        Assert.True(Exists(Base, "probe\\nicht-löschen.txt"));
        Assert.True(rec.PreDeleteCalls >= 1);
    }

    [Fact]
    public void VersionCleanup_ByCountAndAge()
    {
        string root = P(Base, "versionen");
        var now = new DateTime(2025, 6, 1, 12, 0, 0);
        for (int d = 0; d < 6; d++) Write(root, $"docs\\bericht {now.AddDays(-d * 10):yyyy-MM-dd HHmmss}.docx", "v");
        Write(root, $"docs\\bericht {now:yyyy-MM-dd HHmmss} (2).docx", "v2");
        Write(root, $"anderes {now.AddDays(-100):yyyy-MM-dd HHmmss}", "ohne endung");
        Write(root, "fremde datei.txt", "bleibt");
        Write(root, SyncVersions.MarkerName, ""); // vom Abgleich angelegter Versionsordner
        Directory.CreateDirectory(P(root, "leer\\ordner"));

        var r = SyncVersions.Cleanup(root, keepDays: 45, keepCount: 3, nowLocal: now);
        var left = Files(root);
        Assert.Contains("fremde datei.txt", left);
        Assert.Equal(3, left.Count(f => f.StartsWith("docs\\bericht")));
        Assert.Contains($"docs\\bericht {now:yyyy-MM-dd HHmmss} (2).docx", left);
        Assert.DoesNotContain(left, f => f.StartsWith("anderes"));
        Assert.Equal(5, r.FilesRemoved);
        Assert.False(DirExists(root, "leer"));
    }

    [Fact]
    public void VersionCleanup_ForeignFolder_IsNotTouched()
    {
        // frei gewählter, schon vorhandener Ordner mit eigenen Dateien des Benutzers (Name sieht zufällig wie eine Version aus)
        string root = P(Base, "archiv");
        var now = new DateTime(2025, 6, 1, 12, 0, 0);
        Write(root, $"foto {now.AddDays(-400):yyyy-MM-dd HHmmss}.jpg", "urlaub");
        Write(root, "notizen.txt", "privat");
        var r = SyncVersions.Cleanup(root, keepDays: 30, keepCount: 0, nowLocal: now, log: Log);
        Assert.Equal(0, r.FilesRemoved);
        Assert.Equal(2, Files(root).Count);
        Assert.Contains(Log.Lines, l => l.Level == LogLevel.Warning);

        // nur Namen wie Versionen, aber ohne Merkdatei (Bilder-Ordner des Snipping Tools): wird nie übernommen
        string shots = P(Base, "Screenshots");
        Write(shots, $"Screenshot {now.AddDays(-400):yyyy-MM-dd HHmmss}.png", "bild");
        Write(shots, $"Screenshot {now.AddDays(-1):yyyy-MM-dd HHmmss}.png", "bild");
        var shotLog = new MemoryRunLog();
        var r2 = SyncVersions.Cleanup(shots, keepDays: 30, keepCount: 1, nowLocal: now, log: shotLog);
        Assert.Equal(0, r2.FilesRemoved);
        Assert.Equal(2, Files(shots).Count);
        Assert.False(Exists(shots, SyncVersions.MarkerName));
        Assert.Contains(shotLog.Lines, l => l.Level == LogLevel.Warning);

        // Standardordner gehört immer dem Abgleich
        string def = P(Base, "z\\" + SyncPaths.VersionFolderName);
        Write(def, $"b {now.AddDays(-400):yyyy-MM-dd HHmmss}.txt", "alt");
        Write(def, "fremd.txt", "x");
        Assert.Equal(1, SyncVersions.Cleanup(def, keepDays: 30, keepCount: 0, nowLocal: now).FilesRemoved);
    }

    [Fact]
    public async Task CustomVersionFolder_CreatedByRun_IsMarkedAndCleaned()
    {
        string vroot = P(Base, "meine-versionen");
        Directory.CreateDirectory(vroot); // leer vorhanden (im Auswahlfenster angelegt): zählt wie neu
        var job = Job(SyncMode.Mirror, s => { s.VersionFolder = vroot; s.VersionKeepCount = 1; s.VersionKeepDays = 0; });
        for (int i = 0; i < 3; i++)
        {
            Write(Src, "a.txt", $"fassung {i}", T0.AddHours(i + 1));
            var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler() });
            var plan = await engine.PlanAsync(job, Log);
            var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler(), StampLocal = new DateTime(2025, 1, 1).AddMinutes(i) });
            Assert.Equal(RunOutcome.Success, r.Outcome);
        }
        Assert.True(Exists(vroot, SyncVersions.MarkerName));
        Assert.Single(Files(vroot), f => f.StartsWith("a "));
    }

    [Fact]
    public async Task VolumeIdMismatch_FailsAndTouchesNothing()
    {
        Write(Src, "a.txt", "a");
        Write(Dst, "fremd.txt", "gehört einem anderen Laufwerk");
        foreach (var mode in new[] { SyncMode.Mirror, SyncMode.TwoWay })
        {
            var job = Job(mode);
            job.Sync!.Pairs[0].TargetVolumeId = @"\\?\Volume{11111111-1111-1111-1111-111111111111}\";
            // unter dem Buchstaben steckt ein anderes Laufwerk
            var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler(), VolumeIdOf = _ => @"\\?\Volume{22222222-2222-2222-2222-222222222222}\" });
            var plan = await engine.PlanAsync(job, Log);
            Assert.True(plan.Pairs[0].TargetMissing);
            Assert.False(plan.Pairs[0].SourceMissing);
            var r = await RunAsync(job, engine, confirm: true);
            Assert.Equal(RunOutcome.Failed, r.Outcome);
            Assert.Equal(["fremd.txt"], Files(Dst));
            Assert.False(File.Exists(SyncState.PathFor(StateDir, job.Id, job.Sync.Pairs[0])));

            // Quelle auf dem falschen Laufwerk ebenso
            job.Sync.Pairs[0].TargetVolumeId = null;
            job.Sync.Pairs[0].SourceVolumeId = @"\\?\Volume{11111111-1111-1111-1111-111111111111}\";
            var p2 = await engine.PlanAsync(job, Log);
            Assert.True(p2.Pairs[0].SourceMissing);
            Assert.Equal(["fremd.txt"], Files(Dst));
        }

        // richtiges Laufwerk (ID passt, auch ohne abschließenden Trenner): läuft
        var ok = Job(SyncMode.Mirror, s => s.MaxDeletePercent = 0);
        ok.Sync!.Pairs[0].TargetVolumeId = @"\\?\Volume{11111111-1111-1111-1111-111111111111}";
        var okEngine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler(), VolumeIdOf = _ => @"\\?\Volume{11111111-1111-1111-1111-111111111111}\" });
        Assert.Equal(RunOutcome.Success, (await RunAsync(ok, okEngine, confirm: true)).Outcome);
        Assert.Equal(["a.txt"], Files(Dst));
    }

    [Fact]
    public void VersionNames()
    {
        var t = new DateTime(2026, 12, 7, 14, 30, 5);
        Assert.Equal(@"V\a\b\foto 2026-12-07 143005.jpg", SyncVersions.VersionPath("V", @"a\b\foto.jpg", t));
        Assert.Equal(@"V\.bashrc 2026-12-07 143005", SyncVersions.VersionPath("V", ".bashrc", t));
        Assert.Equal(@"V\archiv.tar 2026-12-07 143005 (2).gz", SyncVersions.VersionPath("V", "archiv.tar.gz", t, 2));
        Assert.True(SyncVersions.TryParse("archiv.tar 2026-12-07 143005 (2).gz", out var o, out var st, out int n));
        Assert.Equal("archiv.tar.gz", o);
        Assert.Equal(t, st);
        Assert.Equal(2, n);
        Assert.False(SyncVersions.TryParse("urlaub.jpg", out _, out _, out _));
        Assert.False(SyncVersions.TryParse("x 2024-01-01 120000 (99999999999).txt", out _, out _, out _)); // fremde Datei, kein Zähler von uns
    }

    [Fact]
    public void VersionNames_LongName_SameShortBaseForEveryCounter()
    {
        // knapp unter der Grenze: ohne festen Platz für den Zähler kürzte erst „(2)“ den Namen, die Versionen fielen auseinander
        var t = new DateTime(2026, 12, 7, 14, 30, 5);
        string name = new string('x', 233) + ".txt";
        var names = new[] { 0, 2, 10001 }.Select(n => Path.GetFileName(SyncVersions.VersionPath("V", name, t, n))).ToList();
        Assert.All(names, n => Assert.True(n.Length <= 255));
        Assert.Single(names.Select(n => n[..n.IndexOf(" 2026-", StringComparison.Ordinal)]).Distinct());
        Assert.All(names, n => Assert.True(SyncVersions.TryParse(n, out _, out _, out _)));
    }

    [Fact]
    public void VersionNames_LongNamesDifferingAtTheEnd_StayApart()
    {
        // gekürzte lange Namen mit gleichem Anfang: getrennte Versionen und getrennte Gruppen beim Aufräumen
        var t = new DateTime(2026, 12, 7, 14, 30, 5);
        string a = new string('x', 250) + "a.txt", b = new string('x', 250) + "b.txt";
        string root = Path.Combine(Base, SyncPaths.VersionFolderName);
        var paths = new[] { SyncVersions.VersionPath(root, a, t), SyncVersions.VersionPath(root, a, t.AddDays(1)),
            SyncVersions.VersionPath(root, b, t), SyncVersions.VersionPath(root, b, t.AddDays(1)) };
        Assert.Equal(4, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(paths, p => Assert.True(Path.GetFileName(p).Length <= 255));
        Directory.CreateDirectory(root);
        foreach (var p in paths) File.WriteAllText(SyncPaths.Long(p), "v");
        var r = SyncVersions.Cleanup(root, 0, 1, t.AddDays(2));
        Assert.Equal(2, r.FilesRemoved);
        Assert.True(File.Exists(SyncPaths.Long(paths[1])));
        Assert.True(File.Exists(SyncPaths.Long(paths[3])));
    }

    [Fact]
    public async Task VersionCleanup_WithoutNewVersions_AtMostHourly()
    {
        // Echtzeit-Abgleich ohne neue Versionen: der Versionsordner wird nicht bei jedem Lauf ganz durchsucht
        var job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.VersionKeepCount = 0; s.VersionKeepDays = 1; });
        Write(Dst, "weg.txt", "nur im Ziel");
        async Task Run(DateTime stamp)
        {
            var plan = await Engine().PlanAsync(job, Log);
            Assert.NotEqual(RunOutcome.Failed, (await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler(), StampLocal = stamp })).Outcome);
        }
        await Run(new DateTime(2025, 1, 1));
        Assert.Single(VersionFiles(Dst));
        await Run(new DateTime(2025, 1, 10));
        Assert.Single(VersionFiles(Dst));
        foreach (var k in SyncExecutor.VersionsCleaned.Keys.Where(k => k.StartsWith(Dst, StringComparison.OrdinalIgnoreCase)).ToList())
            SyncExecutor.VersionsCleaned[k] = DateTime.UtcNow.AddHours(-2);
        await Run(new DateTime(2025, 1, 10));
        Assert.Empty(VersionFiles(Dst));
    }

    [Fact]
    public async Task OldVersionsAreStillCleanedAfterVersioningWasSwitchedOff()
    {
        var job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.VersionKeepCount = 0; s.VersionKeepDays = 0; });
        for (int i = 0; i < 3; i++)
        {
            Write(Dst, $"weg{i}.txt", $"nur im Ziel {i}");
            var plan = await Engine().PlanAsync(job, Log);
            var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler(), StampLocal = new DateTime(2025, 1, 1).AddMinutes(i) });
            Assert.Equal(RunOutcome.Success, r.Outcome);
        }
        Assert.Equal(3, VersionFiles(Dst).Count);

        job.Sync!.Deletion = DeletionHandling.Permanent;
        job.Sync.VersionKeepDays = 1;
        var p2 = await Engine().PlanAsync(job, Log);
        await SyncExecutor.ExecuteAsync(p2.Pairs[0], job.Sync, new SyncRunContext { Log = Log, Recycler = new NoRecycler(), StampLocal = new DateTime(2025, 1, 10) });
        Assert.Empty(VersionFiles(Dst));
    }

    [Fact]
    public async Task VersionKeepCount_AppliedAfterRun()
    {
        var job = Job(SyncMode.Mirror, s => { s.VersionKeepCount = 2; s.VersionKeepDays = 0; });
        for (int i = 0; i < 4; i++)
        {
            Write(Src, "a.txt", $"fassung {i}", T0.AddHours(i + 1));
            Write(Dst, "a.txt", $"ziel {i}", T0);
            var engine = new SyncEngine(new SyncEngineOptions { StateFolder = StateDir, Recycler = new NoRecycler() });
            var plan = await engine.PlanAsync(job, Log);
            var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler(), StampLocal = new DateTime(2025, 1, 1).AddMinutes(i) });
            Assert.Equal(RunOutcome.Success, r.Outcome);
        }
        Assert.Equal(2, VersionFiles(Dst).Count);
    }

    [Fact]
    public void ShellRecycler_NameEndingInDotOrSpace_NotRecyclable()
    {
        var rec = new ShellRecycler();
        Assert.False(rec.CanRecycle(P(Base, "probe\\name.")));
        Assert.False(rec.CanRecycle(P(Base, "probe\\name ")));
        Assert.False(rec.CanRecycle(P(Base, "ordner \\a.txt")));
        Assert.False(rec.CanRecycle(P(Base, "ordner.\\a.txt")));
    }

    [Fact]
    public void ShellRecycler_TurnedOffInWindows_IsRecognised()
    {
        const string id = "{ae73f544-0000-0000-0000-000000000000}";
        Func<string, string, int> only(string key, string name) => (k, n) => k.EndsWith(key, StringComparison.Ordinal) && n == name ? 1 : 0;
        Assert.True(ShellRecycler.IsTurnedOff(id, only(@"\BitBucket\Volume\" + id, "NukeOnDelete")));
        Assert.True(ShellRecycler.IsTurnedOff(null, only(@"\Policies\Explorer", "NoRecycleFiles")));
        Assert.False(ShellRecycler.IsTurnedOff("{b}", only(@"\BitBucket\Volume\" + id, "NukeOnDelete")));
        Assert.False(ShellRecycler.IsTurnedOff(null, (_, _) => 0));

        // echtes Laufwerk: ist er dort abgeschaltet, lehnt Windows ab und die Datei bleibt; sonst nichts in den Papierkorb legen
        Write(Src, "a.txt", "x", T0);
        if (!ShellRecycler.IsTurnedOff(P(Src, "a.txt"))) return;
        Assert.False(new ShellRecycler().Recycle([P(Src, "a.txt")])[0]);
        Assert.True(File.Exists(P(Src, "a.txt")));
    }

    [Fact]
    public async Task TargetChangedDuringCopy_IsNotOverwritten()
    {
        Write(Src, "a.txt", "neu aus der quelle", T0.AddHours(2));
        Write(Dst, "a.txt", "alt", T0);
        string target = P(Dst, "a.txt");
        int calls = 0;
        var job = Job(SyncMode.Mirror);
        // zweite eigene Meldung für die Zieldatei kommt direkt vor dem Einsetzen: jetzt speichert der Benutzer dort
        var r = await Engine().RunAsync(job, null, new SyncRunOptions
        {
            Log = Log,
            OwnWrite = p =>
            {
                if (!string.Equals(p, target, StringComparison.OrdinalIgnoreCase) || ++calls != 2) return;
                Write(Dst, "a.txt", "gerade gespeichert", T0.AddHours(3));
            },
        });
        Assert.Equal(2, calls);
        Assert.Equal("gerade gespeichert", Read(Dst, "a.txt"));
        Assert.Equal(1, r.Skipped);
        Assert.Empty(VersionFiles(Dst));
        Assert.DoesNotContain(Directory.GetFiles(Dst), f => f.EndsWith(SyncPaths.TempSuffix));
    }

    [Fact]
    public async Task RecycleBin_PlacingFails_NothingIsOverwrittenOrLost()
    {
        Write(Src, "a.txt", "neu", T0.AddHours(2));
        Write(Dst, "a.txt", "alt", T0);
        var job = Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.RecycleBin);
        string bin = P(Base, "papierkorb");
        // nachdem die alte Fassung im Papierkorb liegt, speichert jemand dort eine neue Datei: Einsetzen scheitert
        var r = await RunAsync(job, Engine(new RacingRecycler(bin)));
        Assert.Equal(1, r.Failed);
        Assert.Equal("fremd", Read(Dst, "a.txt")); // nie überschrieben
        Assert.Contains(Directory.GetFiles(bin), f => File.ReadAllText(f) == "alt"); // alte Fassung nicht verloren
        var r2 = await RunAsync(job, Engine(new FakeRecycler(bin)));
        Assert.Equal(RunOutcome.Success, r2.Outcome);
        Assert.Equal("neu", Read(Dst, "a.txt"));
        Assert.Equal(["a.txt"], Files(Dst));
    }

    [Fact]
    public void VersionCleanup_SharedFolder_OnlyOwningJobCleans()
    {
        string root = P(Base, "gemeinsam");
        var now = new DateTime(2025, 6, 1, 12, 0, 0);
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        Write(root, $"x {now.AddDays(-20):yyyy-MM-dd HHmmss}.txt", "alt");
        SyncVersions.WriteMarker(root, a);
        // eine andere Aufgabe mit kürzerer Aufbewahrung räumt dort nicht auf
        Assert.Equal(0, SyncVersions.Cleanup(root, keepDays: 7, keepCount: 0, nowLocal: now, jobId: b).FilesRemoved);
        Assert.Single(Files(root), f => f.StartsWith("x "));
        // Unterordner mit eigener Merkdatei (z. B. „left“ einer Zwei-Wege-Aufgabe) gehört nicht dazu
        string sub = P(root, "left");
        Write(sub, $"y {now.AddDays(-20):yyyy-MM-dd HHmmss}.txt", "alt");
        SyncVersions.WriteMarker(sub, b);
        Assert.Equal(1, SyncVersions.Cleanup(root, keepDays: 7, keepCount: 0, nowLocal: now, jobId: a).FilesRemoved);
        Assert.True(Exists(sub, $"y {now.AddDays(-20):yyyy-MM-dd HHmmss}.txt"));

        // ältere Merkdatei ohne Aufgabe: die erste Aufgabe übernimmt den Ordner
        string legacy = P(Base, "alt-merkdatei");
        Write(legacy, $"z {now.AddDays(-20):yyyy-MM-dd HHmmss}.txt", "alt");
        SyncVersions.WriteMarker(legacy);
        Assert.Equal(0, SyncVersions.Cleanup(legacy, keepDays: 30, keepCount: 0, nowLocal: now, jobId: a).FilesRemoved);
        Assert.Equal(a, SyncVersions.MarkerJob(legacy));
        Assert.Equal(0, SyncVersions.Cleanup(legacy, keepDays: 7, keepCount: 0, nowLocal: now, jobId: b).FilesRemoved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VersionMarker_LinkAtItsName_TargetStaysUntouched(bool symlink)
    {
        string root = P(Base, "versionen");
        Directory.CreateDirectory(root);
        string elsewhere = P(Base, "fremd.txt");
        File.WriteAllText(elsewhere, "fremd");
        string marker = P(root, SyncVersions.MarkerName);
        if (symlink)
        {
            try { File.CreateSymbolicLink(marker, elsewhere); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // ohne Recht dafür nicht prüfbar
        }
        else
        {
            // harter Link: geht ohne besondere Rechte, Schreiben über den Namen änderte die fremde Datei
            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{marker}\" \"{elsewhere}\"") { UseShellExecute = false, CreateNoWindow = true };
            using var proc = Process.Start(psi)!;
            proc.WaitForExit();
            if (proc.ExitCode != 0) return;
        }

        var id = Guid.NewGuid();
        SyncVersions.WriteMarker(root, id, replace: true);

        Assert.Equal("fremd", File.ReadAllText(elsewhere));
        Assert.False(File.GetAttributes(marker).HasFlag(FileAttributes.ReparsePoint));
        Assert.True(File.GetAttributes(marker).HasFlag(FileAttributes.Hidden));
        Assert.Equal(id, SyncVersions.MarkerJob(root));
    }

    [Fact]
    public void CopyPermissions_SourceElsewhereThanPlanned_IsNotRead()
    {
        Write(Src, "geplant.txt", "a");
        Write(Src, "fremd.txt", "b");
        Write(Dst, "kopie.txt", "a");
        string at = SyncPaths.Long(SyncPaths.FinalPath(P(Src, "geplant.txt"))!);
        Assert.Equal(0, FileCopier.CopyPermissions(SyncPaths.Long(P(Src, "geplant.txt")), SyncPaths.Long(P(Dst, "kopie.txt")), at));
        // der Pfad führt inzwischen zu einer anderen Datei (wie nach einem Tausch gegen einen Link): deren Rechte kommen nicht herüber
        Assert.Equal(SyncNative.ERROR_REQUEST_ABORTED, FileCopier.CopyPermissions(SyncPaths.Long(P(Src, "fremd.txt")), SyncPaths.Long(P(Dst, "kopie.txt")), at));
    }

    [Fact]
    public async Task OnlineOnlyFileReplacedByFolder_StaysInTheVersionsEvenWhenDeletingPermanently()
    {
        Write(Dst, "Foo", "einzige Kopie", T0);
        Write(Src, @"Foo\alt", "einzige Kopie", T0);
        File.SetAttributes(P(Src, @"Foo\alt"), FileAttributes.Offline);
        Write(Dst, "weg.txt", "darf weg", T0);
        await RunAsync(Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.Permanent), confirm: true);
        Assert.True(DirExists(Dst, "Foo"));
        Assert.Equal("einzige Kopie", Read(P(Dst, SyncPaths.VersionFolderName), Assert.Single(VersionFiles(Dst))));
        Assert.False(Exists(Dst, "weg.txt"));
    }

    [Fact]
    public async Task InvalidTimestamp_DoesNotStopTheRun()
    {
        Write(Src, "kaputt.txt", "x");
        Write(Src, "gut.txt", "y");
        using (var h = File.OpenHandle(P(Src, "kaputt.txt"), FileMode.Open, FileAccess.ReadWrite))
        {
            long bad = 0x7FFF_FFFF_FFFF_FF00;
            if (!SetFileTime(h, ref bad, ref bad, ref bad)) return; // Dateisystem nimmt solche Zeiten nicht an
        }
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => File.GetLastWriteTimeUtc(P(Src, "kaputt.txt")));
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.True(r.Outcome.IsOk(), string.Join("\n", Log.Lines.Select(l => l.Text)));
        Assert.Equal("y", Read(Dst, "gut.txt"));
        Assert.Equal("x", Read(Dst, "kaputt.txt"));
        Assert.Equal(RunOutcome.Skipped, (await RunAsync(Job(SyncMode.Mirror))).Outcome); // beim zweiten Mal gleich
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool DefineDosDevice(int flags, string device, string? target);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileTime(Microsoft.Win32.SafeHandles.SafeFileHandle h, ref long creation, ref long access, ref long write);

    [Fact]
    public async Task RealFolderAgainstLinkInTarget_IsReported()
    {
        Write(Src, @"Daten\wichtig.txt", "x");
        Write(Base, @"anderswo\y.txt", "y");
        Directory.CreateDirectory(Dst);
        if (!Tests.Rescue.RescueSafetyTests.MakeJunction(P(Dst, "Daten"), P(Base, "anderswo"))) return;
        var r = await RunAsync(Job(SyncMode.Mirror));
        Assert.Equal(RunOutcome.Warning, r.Outcome); // sonst glaubte man, „Daten“ sei gesichert
        Assert.Contains(Log.Lines, l => l.Text.Contains("Daten") && (l.Text.Contains("Verknüpfung") || l.Text.Contains("link")));
        Assert.False(Exists(Base, @"anderswo\wichtig.txt"));
    }

    [Fact]
    public async Task SecondPairWithAbsoluteVersionFolder_KeepsOlderVersions()
    {
        // Versionen aus der Zeit mit einem Paar liegen direkt im Ordner, danach nutzt jedes Paar einen Unterordner
        Write(Dst, @"Alt\bericht.2024-01-01_100000.txt", "alte Fassung");
        Write(Src, "a.txt", "a");
        Write(Base, @"zwei\b.txt", "b");
        var job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.VersionFolder = P(Dst, "Alt"); s.VersionKeepDays = 0; s.VersionKeepCount = 0; });
        job.Sync!.Pairs.Add(new FolderPair { Source = P(Base, "zwei"), Target = P(Base, "zwei-ziel") });
        var r = await RunAsync(job, confirm: true);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("alte Fassung", Read(Dst, @"Alt\bericht.2024-01-01_100000.txt"));
    }

    [Fact]
    public void Fat32TakesNoFileFrom4GiB()
    {
        Assert.True(SyncPaths.TooLargeFor("FAT32", 1L << 32));
        Assert.False(SyncPaths.TooLargeFor("FAT32", (1L << 32) - 1));
        Assert.True(SyncPaths.TooLargeFor("FAT", 5L << 30));
        Assert.False(SyncPaths.TooLargeFor("exFAT", 5L << 30));
        Assert.False(SyncPaths.TooLargeFor("NTFS", 5L << 30));
        Assert.False(SyncPaths.TooLargeFor(null, 5L << 30));
    }

    [Fact]
    public async Task SourceInsideTargetViaJunction_IsExcluded()
    {
        // Quelle ist eine Verknüpfung auf einen Unterordner des Ziels: nach dem Pfadtext nicht verschachtelt
        Write(Dst, "sub\\wichtig.txt", "nicht löschen");
        string link = P(Base, "verknuepfung");
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{P(Dst, "sub")}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using (var proc = Process.Start(psi)!)
        {
            proc.WaitForExit(10000);
            Assert.Equal(0, proc.ExitCode);
        }
        try
        {
            var job = Job(SyncMode.Mirror, s => s.MaxDeletePercent = 0);
            job.Sync!.Pairs[0].Source = link;
            var r = await RunAsync(job, confirm: true);
            Assert.True(Exists(Dst, "sub\\wichtig.txt"));
            if (!AdminMade(link))
            {
                // Junction ohne Adminrechte angelegt (lokal): Quelle gar nicht gelesen
                Assert.Equal(RunOutcome.Failed, r.Outcome);
                return;
            }
            Assert.NotEqual(RunOutcome.Failed, r.Outcome);
            Assert.Equal("nicht löschen", Read(Dst, "wichtig.txt")); // Inhalt der Quelle kam ins Ziel

            // Zwei-Wege: abgelehnt
            var two = Job(SyncMode.TwoWay);
            two.Sync!.Pairs[0].Source = link;
            var plan = await Engine().PlanAsync(two, Log);
            Assert.True(plan.Pairs[0].InvalidPair);
        }
        finally
        {
            Directory.Delete(link); // nur die Verknüpfung
        }
    }

    [Fact]
    public async Task RecycleBin_PlacingFailsWithTargetNameFree_OldVersionComesBack()
    {
        Write(Src, "a.txt", "neu", T0.AddHours(2));
        Write(Dst, "a.txt", "alt", T0);
        var job = Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.RecycleBin);
        string bin = P(Base, "papierkorb");
        var linking = new LinkingRecycler(bin, P(Base, "zweiter-name.txt"));
        // alte Fassung im Papierkorb, a.txt frei, aber die Zwischendatei hat einen zweiten Namen: Einsetzen über den eigenen Griff wird abgelehnt, die alte Fassung muss zurück
        var r = await RunAsync(job, Engine(linking));
        if (!linking.Linked) return; // Zwischendatei ließ sich nicht verlinken: hier nicht prüfbar
        Assert.Equal(1, r.Failed);
        Assert.Equal("alt", Read(Dst, "a.txt")); // das Ziel fehlt nie
        Assert.Equal(["a.txt"], Files(Dst)); // keine Zwischendatei, kein beiseitegelegter Rest
        var r2 = await RunAsync(job, Engine(new FakeRecycler(bin)));
        Assert.Equal(RunOutcome.Success, r2.Outcome);
        Assert.Equal("neu", Read(Dst, "a.txt"));
    }

    [Fact]
    public void PlaceTempByHandle_SecondLinkToTheCopy_IsRefused()
    {
        string tmp = P(Dst, ".kopie.txt" + SyncPaths.TempSuffix);
        Write(Dst, Path.GetFileName(tmp), "kopie");
        using (var own = SyncNative.CreateFile(SyncPaths.Long(tmp), 0x10000 /* DELETE */, SyncNative.FILE_SHARE_ALL, 0, SyncNative.OPEN_EXISTING, 0, 0))
        {
            Assert.False(own.IsInvalid);
            // ein zweiter Name der Kopie, angelegt, während Gimbo sie noch offen hält
            Assert.True(SyncNative.CreateHardLink(SyncPaths.Long(P(Base, "zweiter-name.txt")), SyncPaths.Long(tmp), 0));
            Assert.Equal(SyncNative.ERROR_REQUEST_ABORTED, FileCopier.PlaceTemp(own, SyncPaths.Long(P(Dst, "kopie.txt")), replace: false));
            Assert.False(File.Exists(P(Dst, "kopie.txt")));
            Assert.True(File.Exists(tmp));
            // ohne zweiten Namen geht es über denselben Griff
            File.Delete(P(Base, "zweiter-name.txt"));
            Assert.Equal(0, FileCopier.PlaceTemp(own, SyncPaths.Long(P(Dst, "kopie.txt")), replace: false));
        }
        Assert.Equal("kopie", Read(Dst, "kopie.txt"));
    }

    [Fact]
    public void CompareContent_ReadingAFails_DoesNotSpoilTheNextComparison()
    {
        // A ist in einem Bereich gesperrt und scheitert, während B noch in seinen Puffer liest: der Puffer darf erst danach zurück in den Pool, sonst sähe der nächste Vergleich „verschieden“
        const int size = 1024 * 1024;
        WriteBytes(Base, "gesperrt.bin", size, seed: 1);
        WriteBytes(Base, "b.bin", size, seed: 2);
        WriteBytes(Base, "x.bin", size, seed: 3);
        WriteBytes(Base, "y.bin", size, seed: 3);
        using var locker = new FileStream(P(Base, "gesperrt.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        locker.Lock(0, size);
        for (int k = 0; k < 500; k++)
        {
            Assert.Null(ContentComparer.CompareContent(P(Base, "gesperrt.bin"), P(Base, "b.bin")));
            Assert.True(ContentComparer.CompareContent(P(Base, "x.bin"), P(Base, "y.bin")), $"Durchgang {k}: gleiche Dateien als verschieden gesehen");
        }
        locker.Unlock(0, size);
    }

    [Theory]
    [InlineData(SyncMode.Mirror, false)]
    [InlineData(SyncMode.TwoWay, false)]
    [InlineData(SyncMode.TwoWay, true)]
    public async Task GroupedFlush_OnTheReceivingSide_BeforeTheCopiesGetTheirNames(SyncMode mode, bool toLeft)
    {
        const int n = 5;
        string from = toLeft ? Dst : Src, to = toLeft ? Src : Dst;
        for (int k = 0; k < n; k++) Write(from, $"d{k}.txt", $"inhalt {k}");
        var job = Job(mode, s => s.Threads = 1); // nacheinander: beim k-ten Leeren liegen genau k-1 Kopien unter ihrem Namen
        var plan = await Engine().PlanAsync(job, Log);
        var problems = new List<string>();
        VolumeFlusher? receiving = null;
        receiving = new VolumeFlusher(() =>
        {
            var names = Directory.GetFiles(to).Select(f => Path.GetFileName(f)).ToList();
            int temps = names.Count(f => f.EndsWith(SyncPaths.TempSuffix));
            if (temps == 0 && names.Count == n) return true; // letztes Leeren, bevor der Stand gespeichert wird
            // die gerade fertige Kopie steht noch unter ihrem Zwischennamen: erst nach dem Leeren wird umbenannt
            if (temps != 1 || names.Count - temps != receiving!.VolumeFlushes) problems.Add(string.Join(", ", names));
            return true;
        }, slowLimit: TimeSpan.FromSeconds(30)); // auf einem ausgelasteten PC reichen 100 ms nicht, dann leerte sich jede Datei selbst
        var sending = new VolumeFlusher(() =>
        {
            problems.Add("auf der Seite der Quelle geleert");
            return true;
        });
        string receivingRoot = SyncPaths.FinalPath(to)!;
        var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext
        {
            Log = Log,
            Recycler = new NoRecycler(),
            OpenFlusher = root => string.Equals(SyncPaths.FinalPath(root), receivingRoot, StringComparison.OrdinalIgnoreCase) ? receiving : sending,
        });

        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Empty(problems);
        Assert.Equal(n, receiving.VolumeFlushes); // jede Kopie über das gebündelte Leeren der empfangenden Seite
        Assert.Equal(0, sending.VolumeFlushes);
        for (int k = 0; k < n; k++) Assert.Equal($"inhalt {k}", Read(to, $"d{k}.txt"));
        Assert.DoesNotContain(Directory.GetFiles(to), f => f.EndsWith(SyncPaths.TempSuffix));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoWay_CopyThatNeverReachedTheDrive_IsCopiedAgainNotDeleted(bool update)
    {
        var job = Job(SyncMode.TwoWay);
        Write(Src, "bleibt.txt", "x");
        if (update) Write(Src, "a.docx", "alt", T0);
        await RunAsync(job);
        Write(Src, "a.docx", "neue Fassung", T0.AddHours(2));
        var plan = await Engine().PlanAsync(job, Log);
        // das Laufwerk bestätigt das letzte Leeren nicht (Kabel ab, Strom weg)
        var first = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext
        {
            Log = Log, Recycler = new NoRecycler(), OpenFlusher = _ => new VolumeFlusher(() => false),
        });
        Assert.Equal(RunOutcome.Warning, first.Outcome); // nicht „fertig“ melden
        // und beim nächsten Anstecken ist das Umbenennen dort nie passiert
        if (update) Write(Dst, "a.docx", "alt", T0);
        else File.Delete(P(Dst, "a.docx"));

        var r = await RunAsync(job, confirm: true);
        Assert.Equal(0, r.Deleted);
        Assert.Equal("neue Fassung", Read(Src, "a.docx"));
        Assert.Equal("neue Fassung", Read(Dst, "a.docx"));
        // kam doch alles an, ist danach nichts mehr zu tun
        Assert.Empty((await Engine().PlanAsync(job, Log)).Pairs[0].Describe());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoWay_UncertainDeletion_NeverDeletesARestoredFile(bool arrived)
    {
        var job = Job(SyncMode.TwoWay, s => s.Deletion = DeletionHandling.Permanent);
        Write(Src, "bleibt.txt", "x");
        Write(Src, "d.txt", "wichtig", T0);
        await RunAsync(job);
        File.Delete(P(Src, "d.txt"));
        var plan = await Engine().PlanAsync(job, Log);
        await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext
        {
            Log = Log, Recycler = new NoRecycler(), OpenFlusher = _ => new VolumeFlusher(() => false),
        });
        Assert.False(File.Exists(P(Dst, "d.txt")));
        // angekommen: links aus einer Sicherung zurückgeholt; nicht angekommen: rechts wieder da
        Write(arrived ? Src : Dst, "d.txt", "wichtig", T0);
        var r = await RunAsync(job, confirm: true);
        Assert.Equal(0, r.Deleted);
        Assert.Equal("wichtig", Read(Src, "d.txt"));
        Assert.Equal("wichtig", Read(Dst, "d.txt"));
    }

    /// <summary>Legt in den Papierkorb und gibt danach der fertigen Zwischendatei einen zweiten Namen (fester Link).</summary>
    [Theory]
    [InlineData(DeletionHandling.Versioning)]
    [InlineData(DeletionHandling.RecycleBin)]
    public async Task LockedTarget_LeavesNoFakeVersionAndKeepsTheRealOnes(DeletionHandling handling)
    {
        var job = Job(SyncMode.Mirror, s => { s.Deletion = handling; s.VersionKeepCount = 2; s.VersionKeepDays = 0; });
        for (int i = 0; i < 3; i++)
        {
            Write(Src, "a.txt", "Fassung " + i, T0.AddHours(3 * i));
            await RunAsync(job);
        }
        var before = VersionFiles(Dst);
        Assert.Equal(2, before.Count);
        Write(Src, "a.txt", "neu", T0.AddHours(20));
        using (new FileStream(P(Dst, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            for (int i = 0; i < 2; i++)
            {
                var r = await RunAsync(job);
                Assert.Equal(1, r.Failed);
            }
        }
        Assert.Equal(before, VersionFiles(Dst));
        Assert.Equal(["a.txt"], Files(Dst));
        Assert.Equal("Fassung 2", Read(Dst, "a.txt"));
    }

    [Fact]
    public async Task DriveLostWhileRecycling_ForgetsNothing()
    {
        for (int i = 0; i < 4; i++) Write(Src, $"{i}.txt", "x" + i);
        // Laufwerksbuchstabe, der mitten im Lauf verschwindet (umbenennen geht nicht, der Lauf hält die Dateien fest)
        var used = Environment.GetLogicalDrives().Select(d => char.ToUpperInvariant(d[0])).ToHashSet();
        string stick = Enumerable.Range(0, 20).Select(i => (char)('Z' - i)).First(c => !used.Contains(c)) + ":";
        Directory.CreateDirectory(P(Dst, "ziel"));
        Assert.True(DefineDosDevice(0, stick, Dst));
        try
        {
            var job = Job(SyncMode.TwoWay, s => { s.Deletion = DeletionHandling.RecycleBin; s.Pairs[0].Target = stick + @"\ziel"; });
            await RunAsync(job, confirm: true);
            Assert.True(Exists(Dst, @"ziel\1.txt"), string.Join("\n", Log.Lines.Select(l => l.Text)));
            File.Delete(P(Src, "1.txt"));
            bool pulled = false;
            var lost = await RunAsync(job, Engine(new CallbackRecycler(_ => pulled = DefineDosDevice(2, stick, null))), confirm: true);
            Assert.True(pulled);
            Assert.Equal(RunOutcome.Failed, lost.Outcome);
            Assert.Equal(0, lost.Deleted);
            Assert.True(DefineDosDevice(0, stick, Dst));
            var again = await RunAsync(job, Engine(new FakeRecycler(P(Base, "korb"))), confirm: true);
            Assert.Equal(RunOutcome.Success, again.Outcome);
        }
        finally { DefineDosDevice(2, stick, null); }
        Assert.False(Exists(Src, "1.txt")); // die Löschung gilt weiter, die Datei kommt nicht zurück
        Assert.False(Exists(Dst, @"ziel\1.txt"));
    }

    [Fact]
    public async Task FileChangedWhileEarlierOnesAreRecycled_IsSkipped()
    {
        for (int i = 0; i < 201; i++) Write(Dst, $"{i:000}.txt", "alt");
        Write(Src, "bleibt.txt", "x");
        string? late = null;
        var bin = new FakeRecycler(P(Base, "korb"));
        var r = await RunAsync(Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.RecycleBin), Engine(new CallbackRecycler(paths =>
        {
            if (late == null)
            {
                late = Files(Dst).First(f => !paths.Any(p => p.EndsWith(f, StringComparison.OrdinalIgnoreCase)) && f != "bleibt.txt");
                Write(Dst, late, "eben gespeichert", T0.AddHours(9));
            }
            bin.Recycle(paths);
        })), confirm: true);
        Assert.Equal(1, r.Skipped);
        Assert.Equal("eben gespeichert", Read(Dst, late!));
        Assert.Equal(200, r.Deleted);
    }

    private sealed class CallbackRecycler(Action<IReadOnlyList<string>> act) : IRecycler
    {
        public bool CanRecycle(string fullPath) => true;

        public bool[] Recycle(IReadOnlyList<string> fullPaths)
        {
            act(fullPaths);
            return fullPaths.Select(_ => true).ToArray();
        }
    }

    private sealed class LinkingRecycler(string bin, string secondName) : IRecycler
    {
        public bool Linked { get; private set; }

        public bool CanRecycle(string fullPath) => true;

        public bool[] Recycle(IReadOnlyList<string> fullPaths)
        {
            Directory.CreateDirectory(bin);
            var r = new bool[fullPaths.Count];
            for (int i = 0; i < fullPaths.Count; i++)
            {
                string p = fullPaths[i];
                File.Move(SyncPaths.Long(p), Path.Combine(bin, Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(p)));
                string tmp = Path.Combine(Path.GetDirectoryName(p)!, SyncPaths.TempNameFor(Path.GetFileName(p)));
                Linked = SyncNative.CreateHardLink(SyncPaths.Long(secondName), SyncPaths.Long(tmp), 0);
                r[i] = true;
            }
            return r;
        }
    }

    /// <summary>Legt in den Papierkorb und speichert danach eine fremde Datei unter dem Namen, damit das Einsetzen scheitert.</summary>
    private sealed class RacingRecycler(string bin) : IRecycler
    {
        public bool CanRecycle(string fullPath) => true;

        public bool[] Recycle(IReadOnlyList<string> fullPaths)
        {
            Directory.CreateDirectory(bin);
            var r = new bool[fullPaths.Count];
            for (int i = 0; i < fullPaths.Count; i++)
            {
                string p = fullPaths[i];
                File.Move(SyncPaths.Long(p), Path.Combine(bin, Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(p)));
                File.WriteAllText(SyncPaths.Long(p), "fremd");
                r[i] = true;
            }
            return r;
        }
    }

    private sealed class SyncProgressProbe : IProgress<RunProgress>
    {
        private long _max;

        public long MaxDone => Interlocked.Read(ref _max);

        public void Report(RunProgress value)
        {
            long cur;
            while (value.Done > (cur = Interlocked.Read(ref _max)) && Interlocked.CompareExchange(ref _max, value.Done, cur) != cur) { }
        }
    }

    [Theory]
    [InlineData(DeletionHandling.Permanent)]
    [InlineData(DeletionHandling.Versioning)]
    [InlineData(DeletionHandling.RecycleBin)]
    public async Task FolderSwappedForSymlinkAfterPlanning_NothingBehindItIsDeleted(DeletionHandling deletion)
    {
        Write(Dst, @"x\opfer.txt", "gleich");
        Write(Dst, @"y\weg.txt", "normal");
        string elsewhere = P(Base, "woanders");
        Write(elsewhere, "opfer.txt", "gleich"); // gleiche Größe und Zeit: der Vergleich vor dem Löschen bemerkt den Tausch nicht
        var job = Job(SyncMode.Mirror, s => s.Deletion = deletion);
        var plan = await Engine().PlanAsync(job, Log);

        // zwischen Plan und Löschen: x gegen einen symbolischen Link tauschen (Entwicklermodus erlaubt das jedem Konto)
        if (!SwapForLink(P(Dst, "x"), elsewhere)) return;

        var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext
        {
            Log = Log,
            Recycler = deletion == DeletionHandling.RecycleBin ? new FakeRecycler(P(Base, "papierkorb")) : new NoRecycler(),
        });
        Assert.Equal("gleich", Read(elsewhere, "opfer.txt"));
        Assert.Single(Directory.GetFiles(elsewhere));
        Assert.False(Exists(Dst, @"y\weg.txt")); // normaler Pfad: wird weiter gelöscht
        Assert.Equal(RunOutcome.Warning, r.Outcome);
    }

    /// <summary>Ordner wegschieben und an seiner Stelle eine Verknüpfung nach <paramref name="elsewhere"/>; false: nicht möglich.</summary>
    private bool SwapForLink(string dir, string elsewhere)
    {
        Directory.Move(dir, P(Base, Guid.NewGuid().ToString("N")));
        try { Directory.CreateSymbolicLink(dir, elsewhere); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // ohne Recht dafür eine Junction: gleicher Weg über einen Reparse-Punkt (blockt der RedirectionGuard sie, scheitert der Schritt)
            return Tests.Rescue.RescueSafetyTests.MakeJunction(dir, elsewhere);
        }
        return true;
    }

    [Theory]
    [InlineData(false, DeletionHandling.Permanent)]
    [InlineData(true, DeletionHandling.Permanent)]
    [InlineData(true, DeletionHandling.Versioning)]
    public async Task FolderSwappedForLinkAfterPlanning_NothingIsWrittenBehindIt(bool update, DeletionHandling deletion)
    {
        Write(Src, @"x\neu.txt", "neu");
        Write(Dst, @"x\alt.txt", "alt");
        if (update) Write(Src, @"x\alt.txt", "neuer Inhalt", T0.AddHours(1));
        Write(Src, @"y\normal.txt", "normal");
        string elsewhere = P(Base, "woanders");
        Write(elsewhere, "alt.txt", "alt"); // gleiche Größe und Zeit: der Vergleich vor dem Ersetzen bemerkt den Tausch nicht
        var job = Job(SyncMode.Update, s => s.Deletion = deletion);
        var plan = await Engine().PlanAsync(job, Log);

        if (!SwapForLink(P(Dst, "x"), elsewhere)) return;
        var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler() });

        Assert.Equal(["alt.txt"], Directory.GetFileSystemEntries(elsewhere).Select(Path.GetFileName));
        Assert.Equal("alt", Read(elsewhere, "alt.txt"));
        Assert.Equal("normal", Read(Dst, @"y\normal.txt")); // normaler Pfad: wird weiter kopiert
        Assert.Equal(RunOutcome.Warning, r.Outcome);
    }

    [Fact]
    public void VersionSubfolderSwappedForLink_NothingBehindItIsRemoved()
    {
        string root = P(Dst, SyncPaths.VersionFolderName);
        Write(root, @"sub\a 2020-01-01 120000.txt", "alt");
        Write(root, @"ok\b 2020-01-01 120000.txt", "alt");
        Directory.CreateDirectory(P(root, @"ok\leer"));
        string final = Util.RedirectionGuard.FinalDirectory(SyncPaths.Long(root))!;
        string elsewhere = P(Base, "woanders");
        Write(elsewhere, "a 2020-01-01 120000.txt", "fremd");
        Directory.CreateDirectory(P(elsewhere, "leer"));

        // zwischen Einlesen und Löschen getauscht: die gefundenen Pfade führen jetzt nach „woanders“
        if (!SwapForLink(P(root, "sub"), elsewhere)) return;
        var r = SyncVersions.Remove(root, final, [(P(root, @"sub\a 2020-01-01 120000.txt"), 3), (P(root, @"ok\b 2020-01-01 120000.txt"), 3)],
            [P(root, @"sub\leer"), P(root, @"ok\leer")], Log);

        Assert.Equal("fremd", Read(elsewhere, "a 2020-01-01 120000.txt"));
        Assert.True(Directory.Exists(P(elsewhere, "leer")));
        Assert.False(Exists(root, @"ok\b 2020-01-01 120000.txt")); // normaler Pfad: wird weiter aufgeräumt
        Assert.False(DirExists(root, @"ok\leer"));
        Assert.Equal((1, 1, 1), (r.FilesRemoved, r.Errors, r.FoldersRemoved));
    }

    [Fact]
    public void VersionFolderThatIsALink_IsNotCleanedUp()
    {
        string elsewhere = P(Base, "woanders");
        Write(elsewhere, "a 2020-01-01 120000.txt", "fremd");
        Directory.CreateDirectory(P(elsewhere, "leer"));
        string root = P(Dst, SyncPaths.VersionFolderName);
        Directory.CreateDirectory(root);
        if (!SwapForLink(root, elsewhere)) return;

        var r = SyncVersions.Cleanup(root, keepDays: 1, keepCount: 0, nowLocal: DateTime.Now, log: Log, sideRoot: Dst);
        Assert.Equal((0, 1), (r.FilesRemoved, r.Errors));
        Assert.True(File.Exists(P(elsewhere, "a 2020-01-01 120000.txt")));
        Assert.True(Directory.Exists(P(elsewhere, "leer")));
    }

    [Fact]
    public async Task TargetAsAdminShare_StillCopiesReplacesAndDeletes()
    {
        string full = Path.GetFullPath(Dst);
        string unc = $@"\\localhost\{full[0]}$\{full[3..]}";
        if (!Directory.Exists(unc)) return; // Verwaltungsfreigabe nicht erreichbar (abgeschaltet oder ohne Rechte)
        Write(Src, @"x\neu.txt", "neu");
        Write(Src, @"x\geaendert.txt", "neuer Inhalt");
        Write(Dst, @"x\geaendert.txt", "alt");
        Write(Dst, @"weg\alt.txt", "alt");
        var job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.Pairs[0].Target = unc; });
        var r = await RunAsync(job, confirm: true);
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.Equal("neu", Read(Dst, @"x\neu.txt"));
        Assert.Equal("neuer Inhalt", Read(Dst, @"x\geaendert.txt"));
        Assert.False(Exists(Dst, @"weg\alt.txt"));
        Assert.Equal(2, VersionFiles(Dst).Count);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("", false)]
    [InlineData("a.txt", false)]
    [InlineData(@"tief\b.txt", false)]
    public void PinnedItem_BlocksRenamingTheFoldersAboveIt(string inner, bool holdDir)
    {
        // Grundannahme: solange der Abgleich einen Ordner (oder etwas darin) offen hält, lässt sich kein Ordner darüber umbenennen, also nicht gegen eine Verknüpfung tauschen; den offenen Ordner selbst sperrt nur holdDir
        Write(Dst, @"x\a.txt", "a");
        Write(Dst, @"x\tief\b.txt", "b");
        using var h = Util.RedirectionGuard.Pin(SyncPaths.Long(P(P(Dst, "x"), inner).TrimEnd('\\')), null, holdDir, out _);
        Assert.NotNull(h);
        bool selfMoved = Record.Exception(() => Directory.Move(P(Dst, "x"), P(Dst, "y"))) == null;
        Assert.Equal(inner.Length == 0 && !holdDir, selfMoved); // Griff ohne Lesezugriff auf den Ordner selbst: der lässt sich umbenennen
        if (selfMoved) Directory.Move(P(Dst, "y"), P(Dst, "x"));
        Assert.NotNull(Record.Exception(() => Directory.Move(Dst, Dst + "-alt")));
        Assert.True(Exists(Dst, @"x\a.txt"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TargetRootThatIsALink_IsUsedOnlyIfAnAdminMadeIt(bool symlink)
    {
        string real = P(Base, "echtes-ziel");
        Write(real, @"x\weg.txt", "alt");
        string link = P(Base, "ziel-link");
        if (symlink)
        {
            try { Directory.CreateSymbolicLink(link, real); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        }
        else if (!Tests.Rescue.RescueSafetyTests.MakeJunction(link, real)) return;
        var job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Permanent; s.Pairs[0].Target = link; });
        var r = await RunAsync(job, confirm: true);

        // sonst könnte ein Programm ohne Adminrechte das Ziel gegen eine Verknüpfung nach C:\Programme tauschen; ohne Adminrechte angelegt (lokal) abgelehnt, erhöht angelegt (CI) erlaubt
        if (AdminMade(link))
        {
            Assert.False(Exists(real, @"x\weg.txt"));
            Assert.Equal(0, r.Skipped);
        }
        else
        {
            Assert.Equal(RunOutcome.Failed, r.Outcome);
            Assert.Contains(Problems.UntrustedMountHint, r.Message);
            Assert.True(Exists(real, @"x\weg.txt"));
        }
    }

    [Fact]
    public void UntrustedLinkOnThePath_IsFound()
    {
        Assert.Equal(0, Util.RedirectionGuard.CheckPath(P(Dst, @"fehlt\noch"), null)); // wird erst angelegt: nichts umgelenkt
        string link = P(Base, "verknuepfung");
        if (!Tests.Rescue.RescueSafetyTests.MakeJunction(link, Dst)) return;
        int untrusted = AdminMade(link) ? 0 : Util.RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT;
        Assert.Equal(untrusted, Util.RedirectionGuard.CheckPath(P(link, @"unter\ordner"), null));
        Assert.Equal(untrusted, Util.RedirectionGuard.CheckPath(link, Util.RedirectionGuard.FinalDirectory(SyncPaths.Long(link))));
        Assert.Equal(0, Util.RedirectionGuard.CheckPath(Dst, Util.RedirectionGuard.FinalDirectory(SyncPaths.Long(Dst))));
    }

    [Fact]
    public void PathThatCannotBeOpened_ReportsTheRealError()
    {
        // nicht erreichbare Freigabe: ihr Netzfehler, nie der Hinweis auf eine Verknüpfung
        int net = Util.RedirectionGuard.CheckPath(@"\\gimbo-gibt-es-nicht.invalid\freigabe\ordner", null);
        Assert.True(net is not (0 or Util.RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT), $"Fehler {net}");
    }

    [Fact]
    public void IsAt_FallsBackToTheRootsNtForm()
    {
        // manche Dateisysteme (WinFsp/rclone, Google Drive, altes SMB) nennen die DOS-Form nur für die Wurzel
        string dos, nt;
        using (var h = SyncNative.CreateFile(SyncPaths.Long(Dst), 0, SyncNative.FILE_SHARE_ALL, 0, SyncNative.OPEN_EXISTING, SyncNative.FILE_FLAG_BACKUP_SEMANTICS, 0))
        {
            dos = Util.RedirectionGuard.FinalRoot(h)!;
            nt = Util.RedirectionGuard.FinalPath(h, 2)!;
        }
        string expected = SyncPaths.Combine(dos.TrimEnd('\\'), @"a\b.txt");
        Assert.True(Util.RedirectionGuard.Matches(null, nt + @"\a\b.txt", expected));
        Assert.False(Util.RedirectionGuard.Matches(null, nt + @"\fremd\b.txt", expected));
        Assert.False(Util.RedirectionGuard.Matches(dos + @"\fremd\b.txt", nt + @"\fremd\b.txt", expected));
        // Schattenkopie (keine Wurzel gemerkt): weiter nur die genaue NT-Form
        Assert.False(Util.RedirectionGuard.Matches(null, @"\Device\HarddiskVolumeShadowCopy9\fremd\b.txt", @"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy9\x\b.txt"));
        // gar kein Ort ermittelbar: ungeprüft wie eine Wurzel ohne wirklichen Ort, statt alles zu überspringen
        Assert.True(Util.RedirectionGuard.Matches(null, null, expected));
    }

    [Fact]
    public void HoldDir_FolderWithoutListRight_IsStillHeld()
    {
        // Ablage auf dem NAS, in die man nur schreiben darf: Festhalten mit Durchqueren statt Auflisten
        string drop = P(Dst, "ablage");
        Directory.CreateDirectory(drop);
        string expected = SyncPaths.Combine(Util.RedirectionGuard.FinalDirectory(SyncPaths.Long(Dst))!.TrimEnd('\\'), "ablage");
        using (AccessDenier.Deny(drop))
        {
            using var h = Util.RedirectionGuard.Pin(SyncPaths.Long(drop), expected, holdDir: true, out int err);
            Assert.True(h != null, $"Fehler {err}");
            Assert.NotNull(Record.Exception(() => Directory.Move(drop, drop + "-alt")));
            Assert.NotNull(Record.Exception(() => Directory.Move(Dst, Dst + "-alt")));
        }
    }

    /// <summary>Reparse-Punkt mit fremder Kennung ohne Link-Bit, wie OneDrive-Platzhalter oder deduplizierte Dateien; false: nicht möglich.</summary>
    private static unsafe bool MarkAsNonLinkReparsePoint(string file)
    {
        using var h = SyncNative.CreateFile(SyncPaths.Long(file), 0x40000000 /* GENERIC_WRITE */, 0, 0, SyncNative.OPEN_EXISTING, SyncNative.FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) return false;
        byte* buf = stackalloc byte[24]; // REPARSE_GUID_DATA_BUFFER ohne Daten
        new Span<byte>(buf, 24).Clear();
        *(uint*)buf = 0x1234;
        Guid.NewGuid().TryWriteBytes(new Span<byte>(buf + 8, 16));
        return Disks.Native.DeviceIoControl(h, 0x900A4 /* FSCTL_SET_REPARSE_POINT */, buf, 24, null, 0, out _, 0);
    }

    [Fact]
    public void TempFileWithNonLinkReparsePoint_GetsTimesAndIsPlaced()
    {
        string tmp = P(Dst, ".a.txt" + SyncPaths.TempSuffix);
        Write(Dst, Path.GetFileName(tmp), "inhalt");
        if (!MarkAsNonLinkReparsePoint(tmp)) return;
        long t = T0.AddYears(-1).Ticks;
        Assert.Equal(0, FileCopier.SetTimesAndAttributes(SyncPaths.Long(tmp), t, t, FileAttributes.Archive));
        Assert.Equal(0, FileCopier.PlaceTemp(SyncPaths.Long(tmp), SyncPaths.Long(P(Dst, "a.txt")), replace: false));
        Assert.True(File.Exists(P(Dst, "a.txt")));
        Assert.False(File.Exists(tmp));
    }

    [Fact]
    public void VersionWithNonLinkReparsePoint_IsCleanedUp()
    {
        string root = P(Dst, SyncPaths.VersionFolderName);
        Write(root, @"sub\a 2020-01-01 120000.txt", "alt");
        SyncVersions.WriteMarker(root);
        if (!MarkAsNonLinkReparsePoint(P(root, @"sub\a 2020-01-01 120000.txt"))) return;
        var r = SyncVersions.Cleanup(root, keepDays: 1, keepCount: 0, nowLocal: DateTime.Now, log: Log, sideRoot: Dst);
        Assert.Equal((1, 0), (r.FilesRemoved, r.Errors));
    }

    [Fact]
    public async Task SourceFolderSwappedForLinkAfterPlanning_NothingBehindItIsCopied()
    {
        Write(Src, @"x\geheim.txt", "harmlos");
        Write(Src, @"y\normal.txt", "normal");
        string elsewhere = P(Base, "fremd");
        Write(elsewhere, "geheim.txt", "GEHEIM"); // z. B. Dateien eines anderen Kontos, die nur Gimbo mit vollen Rechten lesen kann
        var job = Job(SyncMode.Mirror, s => s.VerifyCopies = true);
        var plan = await Engine().PlanAsync(job, Log);

        if (!SwapForLink(P(Src, "x"), elsewhere)) return;
        var r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler() });

        Assert.False(Exists(Dst, @"x\geheim.txt"));
        Assert.Empty(Directory.GetFiles(P(Dst, "x"))); // auch keine Zwischendatei
        Assert.Equal("normal", Read(Dst, @"y\normal.txt")); // normaler Pfad: wird weiter kopiert
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.Equal(1, r.Skipped);
    }

    [Fact]
    public async Task LockedSource_LinkInTheSnapshot_IsNotRead()
    {
        Write(Src, @"x\geheim.txt", "harmlos");
        string snapRoot = P(Base, "schattenkopie");
        Directory.CreateDirectory(P(snapRoot, "x"));
        string elsewhere = P(Base, "fremd");
        Write(elsewhere, "geheim.txt", "GEHEIM");
        var job = Job(SyncMode.Mirror, s => s.UseShadowCopy = true);
        var plan = await Engine().PlanAsync(job, Log);

        // vor dem Anlegen der Schattenkopie getauscht: darin führt x woanders hin (ein relativer Link bliebe sogar in der Kopie)
        if (!SwapForLink(P(snapRoot, "x"), elsewhere)) return;
        SyncResult r;
        using (new FileStream(P(Src, @"x\geheim.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler(), Snapshots = new FakeSnapshots(Src, snapRoot) });

        Assert.False(Exists(Dst, @"x\geheim.txt"));
        Assert.Equal(RunOutcome.Warning, r.Outcome);
    }

    [Fact]
    public async Task ReadOnlyFolderSwappedForLinkAfterPlanning_TargetKeepsItsAttributes()
    {
        // Grundannahme: SetFileAttributes ändert bei einer Verknüpfung am Ende nur sie selbst, nie ihr Ziel
        Directory.CreateDirectory(P(Dst, "leer"));
        string elsewhere = P(Base, "fremd");
        Directory.CreateDirectory(elsewhere);
        File.SetAttributes(elsewhere, FileAttributes.Directory | FileAttributes.ReadOnly);
        var job = Job(SyncMode.Mirror, s => s.Deletion = DeletionHandling.Permanent);
        var plan = await Engine().PlanAsync(job, Log);

        if (!SwapForLink(P(Dst, "leer"), elsewhere)) return;
        File.SetAttributes(P(Dst, "leer"), FileAttributes.Directory | FileAttributes.ReadOnly); // die Verknüpfung selbst: Entfernen hebt den Schutz auf
        await SyncExecutor.ExecuteAsync(plan.Pairs[0], job.Sync!, new SyncRunContext { Log = Log, Recycler = new NoRecycler() });

        Assert.True(Directory.Exists(elsewhere));
        Assert.True(File.GetAttributes(elsewhere).HasFlag(FileAttributes.ReadOnly));
    }

    private sealed class FakeSnapshots(string sourceRoot, string snapRoot) : ISourceSnapshotProvider
    {
        public int Created { get; private set; }

        public bool Disposed { get; private set; }

        public ISourceSnapshot? CreateSnapshot(string root, IRunLog? log, CancellationToken ct)
        {
            Created++;
            return new Snap(this, sourceRoot, snapRoot);
        }

        private sealed class Snap(FakeSnapshots owner, string sourceRoot, string snapRoot) : ISourceSnapshot
        {
            // wie die echte Schattenkopie: der Abgleich fragt mit dem wirklichen Ort, das Ergebnis enthält keine Kurznamen (RUNNER~1)
            public string? Map(string originalFullPath) =>
                SyncPaths.TryGetRelative(SyncPaths.FinalPath(sourceRoot)!, originalFullPath, out string rel) ? Path.Combine(SyncPaths.FinalPath(snapRoot)!, rel) : null;

            public void Dispose() => owner.Disposed = true;
        }
    }

    [Theory]
    [InlineData(@"E:\a.txt", @"E:\")]
    [InlineData(@"E:\", @"E:\")]
    [InlineData(@"E:\a\b.txt", @"E:\a")]
    [InlineData(@"\\?\E:\a.txt", @"\\?\E:\")]
    [InlineData(@"\\?\E:\", @"\\?\E:\")]
    [InlineData(@"\\?\UNC\s\sh\a.txt", @"\\?\UNC\s\sh")]
    public void ParentOf_KeepsDriveRoot(string full, string parent)
    {
        Assert.Equal(parent, SyncExecutor.ParentOf(full));
        // der Elternordner liegt wieder im Bereich der Wurzel (Laufwerk bzw. Freigabe)
        string root = SyncPaths.NormalizeRoot(full.Contains("UNC") ? @"\\s\sh\" : @"E:\");
        Assert.True(SyncPaths.TryGetRelative(root, SyncExecutor.ParentOf(full), out _));
    }

    private static string Dacl(string path) => new FileInfo(path).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TempFileSwappedForLink_OtherFileKeepsPermissionsAndTimes(bool symlink)
    {
        // eigene Rechte der Quelle: kämen beim Übernehmen mit
        Write(Src, "quelle.txt", "q");
        var src = new FileInfo(P(Src, "quelle.txt"));
        var acl = src.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null), FileSystemRights.ReadData, AccessControlType.Allow));
        src.SetAccessControl(acl);
        string victim = P(Base, "opfer.txt");
        Write(Base, "opfer.txt", "opfer");
        string dacl = Dacl(victim);
        string tmp = P(Dst, ".kopie.txt" + SyncPaths.TempSuffix);
        if (symlink)
        {
            try { File.CreateSymbolicLink(tmp, victim); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // ohne Recht dafür nicht prüfbar
        }
        else
        {
            using var proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{tmp}\" \"{victim}\"") { UseShellExecute = false, CreateNoWindow = true })!;
            proc.WaitForExit();
            if (proc.ExitCode != 0) return;
        }

        Assert.NotEqual(0, FileCopier.CopyPermissions(SyncPaths.Long(src.FullName), SyncPaths.Long(tmp), null));
        long old = T0.AddYears(-5).Ticks;
        Assert.NotEqual(0, FileCopier.SetTimesAndAttributes(SyncPaths.Long(tmp), old, old, FileAttributes.Hidden | FileAttributes.ReadOnly));
        // auch nicht an den Platz: im Ziel läge sonst ein Link bzw. ein zweiter Name der fremden Datei
        Assert.NotEqual(0, FileCopier.PlaceTemp(SyncPaths.Long(tmp), SyncPaths.Long(P(Dst, "kopie.txt")), replace: true));
        Assert.False(File.Exists(P(Dst, "kopie.txt")));
        Assert.Equal(dacl, Dacl(victim));
        Assert.Equal(T0, File.GetLastWriteTimeUtc(victim));
        Assert.Equal(FileAttributes.Archive, File.GetAttributes(victim) & (FileAttributes.Archive | FileAttributes.Hidden | FileAttributes.ReadOnly));
    }

    [Fact]
    public async Task CopyPermissions_ExplicitFromSource_InheritedFromTargetFolder()
    {
        var guests = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        var world = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        Write(Src, "a.txt", "inhalt");
        var src = new FileInfo(P(Src, "a.txt"));
        var acl = src.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(guests, FileSystemRights.ReadData, AccessControlType.Allow));
        src.SetAccessControl(acl);
        var dst = new DirectoryInfo(Dst);
        var dacl = dst.GetAccessControl();
        dacl.AddAccessRule(new FileSystemAccessRule(world, FileSystemRights.ReadData, InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        dst.SetAccessControl(dacl);

        var r = await RunAsync(Job(SyncMode.Mirror, s => s.CopyPermissions = true));
        Assert.Equal(RunOutcome.Success, r.Outcome);
        Assert.DoesNotContain(Log.Lines, l => l.Level == LogLevel.Warning);
        var rules = new FileInfo(P(Dst, "a.txt")).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        Assert.Contains(rules, x => x.IdentityReference.Equals(guests) && !x.IsInherited);
        Assert.Contains(rules, x => x.IdentityReference.Equals(world) && x.IsInherited);
    }

    [Fact]
    public async Task VersionFolderThatIsALink_RunEndsWithWarning()
    {
        string elsewhere = P(Base, "woanders");
        Write(elsewhere, "a 2020-01-01 120000.txt", "fremd");
        string root = P(Dst, SyncPaths.VersionFolderName);
        Directory.CreateDirectory(root);
        if (!SwapForLink(root, elsewhere)) return;
        Write(Src, "neu.txt", "neu");

        var r = await RunAsync(Job(SyncMode.Mirror, s => s.VersionKeepDays = 1));
        Assert.Equal(RunOutcome.Warning, r.Outcome);
        Assert.Equal("neu", Read(Dst, "neu.txt"));
        Assert.True(File.Exists(P(elsewhere, "a 2020-01-01 120000.txt")));
    }
}

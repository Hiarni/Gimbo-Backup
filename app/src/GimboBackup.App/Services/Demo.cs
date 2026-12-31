using GimboBackup.Core.Jobs;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Beispieldaten für <c>--demo</c> und Screenshots; liest und schreibt nichts außer den umgeleiteten Einstellungs- und Verlaufsdateien.</summary>
public static class Demo
{
    private static readonly DateTime Now = DateTime.Now;

    /// <summary>Tempo-Verlauf einer Minute mit Schüben und Lücken, wie ihn eine SSD beim Schreiben zeigt.</summary>
    public static SpeedStats SampleSpeed(bool image)
    {
        double[] shape = [1.5, 1.6, 1.55, 1.6, 1.4, 0.7, 0.45, 0.42, 0.44, 0.43, 0.6, 1.1, 1.3, 1.25, 1.3, 1.5, 1.65, 1.6, 1.2, 0.8];
        double bytes = image ? 1.42e9 : 182e6, items = image ? 1350 : 36;
        string phase = image ? RunPhase.Backup : RunPhase.Copy;
        var s = new SpeedStats();
        double done = 0, n = 0;
        for (int i = 0; i <= SpeedStats.HistoryLength; i++)
        {
            s.Sample(TimeSpan.FromSeconds(i), new RunProgress(phase, (long)done, long.MaxValue, (long)n), paused: false);
            double f = shape[i % shape.Length] * (1 + i * 7 % 5 / 40.0) / 1.15;
            done += bytes * f;
            n += items * f;
        }
        return s;
    }

    public static Guid SystemJob { get; } = Guid.Parse("6b1f0c2e-7a51-4c1e-9a7e-0b5d1c3e5a01");
    public static Guid DataJob { get; } = Guid.Parse("6b1f0c2e-7a51-4c1e-9a7e-0b5d1c3e5a02");
    public static Guid ProjectsJob { get; } = Guid.Parse("6b1f0c2e-7a51-4c1e-9a7e-0b5d1c3e5a03");
    public static Guid GamesJob { get; } = Guid.Parse("6b1f0c2e-7a51-4c1e-9a7e-0b5d1c3e5a04");
    public static Guid StickJob { get; } = Guid.Parse("6b1f0c2e-7a51-4c1e-9a7e-0b5d1c3e5a05");

    private static DateTime At(int daysAgo, int hour, int minute) => Now.Date.AddDays(-daysAgo).AddHours(hour).AddMinutes(minute);

    public static List<BackupJob> Jobs() =>
    [
        new BackupJob
        {
            Id = SystemJob,
            Name = L.T("Windows-System", "Windows system"),
            Kind = JobKind.Image,
            Image = new ImageSettings
            {
                Sources = [new ImageSource { Kind = ImageSourceKind.System, Label = "C: Windows" }],
                Target = @"E:\Gimbo Backup",
                Compression = 1,
                VerifyAfterBackup = true,
                SkipFolders = [new ImageFolder { Path = @"C:\Users\Alex\Downloads" }, new ImageFolder { Path = @"C:\Program Files (x86)\Steam\steamapps\common" }],
            },
            Schedule = new JobSchedule { Kind = TriggerKind.Weekly, Time = "12:30", Days = [1, 2, 3, 4, 5], WakeToRun = false },
            Created = Now.AddDays(-90),
            LastRun = At(1, 12, 31),
            LastSuccess = At(1, 12, 31),
            LastOutcome = RunOutcome.Success,
            LastSummary = L.T("52,4 GB gesichert, 1,3 GB neu", "52.4 GB backed up, 1.3 GB new"),
        },
        new BackupJob
        {
            Id = DataJob,
            Name = L.T("Dokumente und Bilder", "Documents and pictures"),
            Kind = JobKind.Sync,
            Sync = new SyncSettings
            {
                Pairs =
                [
                    new FolderPair { Source = @"C:\Users\Alex\Documents", Target = @"E:\Spiegel\Dokumente" },
                    new FolderPair { Source = @"C:\Users\Alex\Pictures", Target = @"E:\Spiegel\Bilder" },
                ],
                Mode = SyncMode.Mirror,
                Deletion = DeletionHandling.Versioning,
                DetectMoves = true,
                UseShadowCopy = true,
            },
            Schedule = new JobSchedule { Kind = TriggerKind.Interval, IntervalHours = 2, Time = "08:00" },
            Created = Now.AddDays(-90),
            LastRun = Now.AddMinutes(-47),
            LastSuccess = Now.AddMinutes(-47),
            LastOutcome = RunOutcome.Success,
            LastSummary = L.T("38 Dateien kopiert, 2 gelöscht", "38 files copied, 2 deleted"),
        },
        new BackupJob
        {
            Id = ProjectsJob,
            Name = L.T("Projekte mit Versionen", "Projects with versions"),
            Kind = JobKind.Sync,
            Sync = new SyncSettings
            {
                Pairs = [new FolderPair { Source = @"D:\Projekte", Target = @"\\NAS\Sicherung\Projekte" }],
                Mode = SyncMode.Update,
                Deletion = DeletionHandling.Versioning,
                VersionKeepDays = 90,
                DetectMoves = true,
            },
            Schedule = new JobSchedule { Kind = TriggerKind.RealTime, RealTimeDelaySeconds = 10 },
            Created = Now.AddDays(-60),
            LastRun = Now.AddMinutes(-6),
            LastSuccess = Now.AddMinutes(-6),
            LastOutcome = RunOutcome.Success,
            LastSummary = L.T("3 Dateien kopiert", "3 files copied"),
        },
        new BackupJob
        {
            Id = GamesJob,
            Name = L.T("Daten-Laufwerk D:", "Data drive D:"),
            Kind = JobKind.Image,
            Image = new ImageSettings
            {
                Sources = [new ImageSource { Kind = ImageSourceKind.Volume, Id = @"\\?\Volume{d0000000-0000-0000-0000-000000000001}\", Label = "D: Daten" }],
                Target = @"F:\Gimbo Backup",
                Compression = 2,
                Encrypt = true,
                Retention = new RetentionPolicy { KeepLast = 2, KeepDaily = 0, KeepWeekly = 4, KeepMonthly = 12, KeepYearly = 2 },
            },
            Schedule = new JobSchedule { Kind = TriggerKind.DriveConnected, MinHoursBetween = 72 },
            Created = Now.AddDays(-200),
            LastRun = At(9, 19, 4),
            LastSuccess = At(9, 19, 4),
            LastOutcome = RunOutcome.Success,
            LastSummary = L.T("412 GB gesichert, 6,8 GB neu", "412 GB backed up, 6.8 GB new"),
            WarnAfterDays = 14,
        },
        new BackupJob
        {
            Id = StickJob,
            Name = L.T("Musik auf USB-Stick", "Music on USB stick"),
            Kind = JobKind.Sync,
            Sync = new SyncSettings
            {
                Pairs = [new FolderPair { Source = @"C:\Users\Alex\Music", Target = @"G:\Musik" }],
                Mode = SyncMode.TwoWay,
                Conflicts = ConflictPolicy.KeepBoth,
                Deletion = DeletionHandling.RecycleBin,
            },
            Schedule = new JobSchedule { Kind = TriggerKind.Manual },
            Created = Now.AddDays(-30),
            LastRun = At(3, 18, 12),
            LastSuccess = At(12, 17, 40),
            LastOutcome = RunOutcome.Warning,
            LastSummary = L.T("1 Konflikt: beide Fassungen behalten", "1 conflict: kept both versions"),
        },
    ];

    public static List<RunRecord> History()
    {
        var list = new List<RunRecord>();
        var rnd = new Random(7);
        var jobs = Jobs();
        RunRecord R(BackupJob j, DateTime start, RunOutcome o, string trig, long total, long written, long files, string summary, double minutes, params string[] problems) => new()
        {
            JobId = j.Id,
            JobName = j.Name,
            Kind = j.Kind,
            Start = start,
            Duration = TimeSpan.FromMinutes(minutes),
            Outcome = o,
            Trigger = trig,
            BytesTotal = total,
            BytesWritten = written,
            Files = files,
            Summary = summary,
            Problems = problems.ToList(),
        };
        var sys = jobs[0];
        var data = jobs[1];
        var proj = jobs[2];
        var games = jobs[3];
        var stick = jobs[4];
        const long G = 1L << 30, M = 1L << 20;
        list.Add(R(proj, Now.AddMinutes(-6), RunOutcome.Success, "realtime", 3 * M, 3 * M, 3, L.T("3 Dateien kopiert", "3 files copied"), 0.02));
        list.Add(R(data, Now.AddMinutes(-47), RunOutcome.Success, "schedule", 41 * G, 212 * M, 40, L.T("38 Dateien kopiert, 2 gelöscht", "38 files copied, 2 deleted"), 0.4));
        list.Add(R(proj, Now.AddHours(-3), RunOutcome.Success, "realtime", 18 * M, 18 * M, 12, L.T("12 Dateien kopiert", "12 files copied"), 0.05));
        for (int d = 1; d <= 20; d++)
        {
            var day = Now.Date.AddDays(-d);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                long neu = (long)((0.6 + rnd.NextDouble() * 1.8) * G);
                list.Add(R(sys, day.AddHours(12).AddMinutes(30 + rnd.Next(3)), RunOutcome.Success, d == 6 ? "manual" : "schedule", 52L * G + d * 90 * M, neu, 0,
                    L.T($"52,{4 - d % 4} GB gesichert, {Fmt.Bytes(neu)} neu", $"52.{4 - d % 4} GB backed up, {Fmt.Bytes(neu)} new"), 3.2 + rnd.NextDouble() * 2));
            }
            for (int h = 8; h <= 20; h += 6)
                list.Add(R(data, day.AddHours(h).AddMinutes(rnd.Next(5)), RunOutcome.Success, "schedule", 41 * G, rnd.Next(4, 160) * M, rnd.Next(3, 60),
                    L.T($"{rnd.Next(3, 60)} Dateien kopiert", $"{rnd.Next(3, 60)} files copied"), 0.3 + rnd.NextDouble()));
        }
        list.Add(R(stick, At(3, 18, 12), RunOutcome.Warning, "manual", 18 * G, 64 * M, 9, L.T("1 Konflikt: beide Fassungen behalten", "1 conflict: kept both versions"), 1.4,
            L.T(@"Konflikt: Playlists\Sommer.m3u8 wurde auf beiden Seiten geändert", @"Conflict: Playlists\Summer.m3u8 was changed on both sides")));
        list.Add(R(games, At(9, 19, 4), RunOutcome.Success, "drive", 412 * G, (long)(6.8 * G), 0, L.T("412 GB gesichert, 6,8 GB neu", "412 GB backed up, 6.8 GB new"), 14.5));
        list.Add(R(data, At(10, 14, 2), RunOutcome.Failed, "schedule", 0, 0, 0, L.T("Ziel E: nicht erreichbar", "Target E: not reachable"), 0.01,
            L.T(@"Das Ziel E:\Spiegel ist nicht angeschlossen.", @"The target E:\Spiegel is not connected.")));
        list.Add(R(stick, At(12, 17, 40), RunOutcome.Success, "manual", 18 * G, 840 * M, 31, L.T("31 Dateien kopiert", "31 files copied"), 2.1));
        list.Add(R(sys, At(13, 21, 15), RunOutcome.Cancelled, "manual", 21 * G, 400 * M, 0, L.T("Abgebrochen", "Cancelled"), 1.1));
        return list.OrderByDescending(r => r.Start).ToList();
    }

    private static readonly long T = 1L << 40, G = 1L << 30;

    public sealed class Machine : IMachine
    {
        private static readonly VolumeChoice C = new(@"\\?\Volume{c0000000-0000-0000-0000-000000000001}\", "C:", "Windows", "NTFS", 930 * G, 412 * G, true, false, 0);
        private static readonly VolumeChoice D = new(@"\\?\Volume{d0000000-0000-0000-0000-000000000001}\", "D:", L.T("Daten", "Data"), "NTFS", 2 * T - 100 * G, 1100 * G, false, false, 1);
        private static readonly VolumeChoice E = new(@"\\?\Volume{e0000000-0000-0000-0000-000000000001}\", "E:", L.T("Sicherung", "Backup"), "NTFS", 4 * T - 300 * G, 2600 * G, false, false, 2);
        private static readonly VolumeChoice F = new(@"\\?\Volume{f0000000-0000-0000-0000-000000000001}\", "F:", L.T("Extern", "External"), "exFAT", 5 * T - 400 * G, 3900 * G, false, true, 3);
        private static readonly VolumeChoice Gv = new(@"\\?\Volume{90000000-0000-0000-0000-000000000001}\", "G:", "USB-STICK", "exFAT", 64 * G, 21 * G, false, true, 4);

        public Task<IReadOnlyList<DiskChoice>> DisksAsync() => Task.FromResult<IReadOnlyList<DiskChoice>>(
        [
            new DiskChoice(0, "S6B0NL0W123456", "Samsung SSD 990 PRO 1TB", 1 * T - 70 * G, true, false, "NVMe", [C]),
            new DiskChoice(1, "WD-WX12A3456789", "WDC WD20EZBX", 2 * T - 100 * G, false, false, "SATA", [D]),
            new DiskChoice(2, "ZA1234BC", "Seagate IronWolf 4TB", 4 * T - 300 * G, false, false, "SATA", [E]),
            new DiskChoice(3, "NA9X1234", "WD Elements 5TB", 5 * T - 400 * G, false, true, "USB", [F]),
            new DiskChoice(4, "0401123456789", "SanDisk Ultra 64GB", 64 * G, false, true, "USB", [Gv]),
        ]);

        public IReadOnlyList<VolumeChoice> Volumes() => [C, D, E, F, Gv];
    }

    public sealed class Catalog : IBackupCatalog
    {
        private readonly Dictionary<Guid, List<SnapshotInfo>> _snaps = new();

        private List<SnapshotInfo> For(BackupJob job)
        {
            if (_snaps.TryGetValue(job.Id, out var list)) return list;
            list = new List<SnapshotInfo>();
            if (job.Kind == JobKind.Image)
            {
                bool sys = job.Id == SystemJob;
                var rnd = new Random(sys ? 3 : 5);
                // Tagesstände der letzten Woche, dann Wochen- und Monatsstände (wie es die Aufbewahrung übrig lässt)
                var times = new List<DateTime>();
                if (sys)
                {
                    for (int d = 1; d <= 9; d++)
                        if (Now.Date.AddDays(-d).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) times.Add(At(d, 12, 31));
                    for (int w = 2; w <= 4; w++) times.Add(At(w * 7 + 1, 12, 30));
                    for (int m = 2; m <= 6; m++) times.Add(Now.Date.AddMonths(-m).AddHours(12.5));
                }
                else
                {
                    times.AddRange([At(9, 19, 4), At(24, 18, 40), At(51, 20, 2), At(88, 19, 30), At(170, 18, 10)]);
                }
                int i = 0;
                foreach (var t in times.OrderByDescending(x => x))
                {
                    long total = sys ? 52L * G + rnd.Next(-800, 800) * (1L << 20) : 412L * G - i * 3L * G;
                    long stored = sys ? (i == times.Count - 1 ? 31L * G : (long)((0.5 + rnd.NextDouble() * 2) * G)) : (i == times.Count - 1 ? 350L * G : (long)((3 + rnd.NextDouble() * 6) * G));
                    list.Add(new SnapshotInfo(t.ToString("yyyyMMdd-HHmmss"), t, job.Name, total, stored,
                        Pinned: sys && i == 6, Note: sys && i == 6 ? L.T("Vor dem großen Windows-Update", "Before the big Windows update") : null));
                    i++;
                }
            }
            _snaps[job.Id] = list;
            return list;
        }

        public Task<StoreStats> StatsAsync(BackupJob job, CancellationToken ct = default)
        {
            var l = For(job);
            return Task.FromResult(new StoreStats(l.Count, l.Sum(s => s.StoredBytes)));
        }

        public Task<IReadOnlyList<SnapshotInfo>> ListAsync(BackupJob job, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SnapshotInfo>>(For(job).OrderByDescending(s => s.Created).ToList());

        public Task<SnapshotManifest?> ManifestAsync(BackupJob job, string snapshotId, CancellationToken ct = default)
        {
            var s = For(job).FirstOrDefault(x => x.Id == snapshotId);
            if (s == null) return Task.FromResult<SnapshotManifest?>(null);
            const long M = 1L << 20;
            bool sys = job.Id == SystemJob;
            var disk = sys
                ? new DiskImage
                {
                    Number = 0, Model = "Samsung SSD 990 PRO 1TB", Bus = "NVMe", Size = 1 * T - 70 * G, SectorSize = 512, Style = "GPT", IsSystem = true,
                    Partitions =
                    [
                        new PartitionImage { Number = 1, Offset = M, Length = 100 * M, Role = "Efi", FileSystem = "FAT32", Label = L.T("EFI-Systempartition", "EFI system partition"), UsedBytes = 34 * M },
                        new PartitionImage { Number = 2, Offset = 101 * M, Length = 16 * M, Role = "Msr", Label = L.T("Reserviert (MSR)", "Reserved (MSR)"), UsedBytes = 16 * M },
                        new PartitionImage { Number = 3, Offset = 117 * M, Length = 930 * G, Letter = "C:", Label = "Windows", FileSystem = "NTFS", IsWindows = true, UsedBytes = s.TotalBytes - 700 * M,
                            SkippedFolders = [new SkippedFolder { Path = @"Users\Alex\Downloads", Bytes = 38 * G }, new SkippedFolder { Path = @"Program Files (x86)\Steam\steamapps\common", Bytes = 214 * G }] },
                        new PartitionImage { Number = 4, Offset = 931 * G, Length = 700 * M, Role = "Recovery", FileSystem = "NTFS", Label = L.T("Windows-Wiederherstellung", "Windows recovery"), UsedBytes = 590 * M },
                    ],
                }
                : new DiskImage
                {
                    Number = 1, Model = "WDC WD20EZBX", Bus = "SATA", Size = 2 * T - 100 * G, SectorSize = 4096, Style = "GPT", Partial = true,
                    Partitions = [new PartitionImage { Number = 2, Offset = 16 * M, Length = 2 * T - 100 * G, Letter = "D:", Label = L.T("Daten", "Data"), FileSystem = "NTFS", UsedBytes = s.TotalBytes }],
                };
            return Task.FromResult<SnapshotManifest?>(new SnapshotManifest
            {
                Id = s.Id, Created = s.Created, JobId = job.Id.ToString("N"), JobName = job.Name, Machine = "DESKTOP-ALEX", OsVersion = "Windows 11 Pro 25H2",
                Note = s.Note, Pinned = s.Pinned, Disks = [disk], TotalBytes = s.TotalBytes, StoredBytes = s.StoredBytes, NewBytes = s.StoredBytes,
                Seconds = sys ? 214 : 870,
            });
        }

        public Task PinAsync(BackupJob job, string snapshotId, bool pinned)
        {
            var l = For(job);
            int i = l.FindIndex(x => x.Id == snapshotId);
            if (i >= 0) l[i] = l[i] with { Pinned = pinned };
            return Task.CompletedTask;
        }

        public Task<string?> DeleteAsync(BackupJob job, string snapshotId)
        {
            For(job).RemoveAll(x => x.Id == snapshotId);
            return Task.FromResult<string?>(null);
        }

        public async Task<RunResult> VerifyAsync(BackupJob job, string snapshotId, bool full, IProgress<RunProgress> progress, CancellationToken ct)
        {
            var s = For(job).First(x => x.Id == snapshotId);
            for (int i = 0; i <= 40; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress.Report(new RunProgress(RunPhase.Verify, s.TotalBytes * i / 40, s.TotalBytes, 0, 0, "", 1.6e9));
                await Task.Delay(60, ct);
            }
            return new RunResult(RunOutcome.Success, L.T("Alle Blöcke lesbar und unverändert", "All blocks readable and unchanged")) { BytesTotal = s.TotalBytes };
        }

        public Task<IReadOnlyList<string>> MountAsync(BackupJob job, string snapshotId, int disk, long? partitionOffset, IProgress<RunProgress> progress, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<string>>(["X:\\"]);

        public Task UnmountAllAsync() => Task.CompletedTask;

        public async Task<RunResult> RestoreAsync(BackupJob job, string snapshotId, RestoreRequest request, IProgress<RunProgress> progress, PauseGate pause, CancellationToken ct)
        {
            long total = 52L * G;
            for (int i = 0; i <= 100; i++)
            {
                await pause.WaitAsync(ct);
                progress.Report(new RunProgress(RunPhase.Restore, total * i / 100, total, 0, 0, "", 1.1e9));
                await Task.Delay(50, ct);
            }
            return new RunResult(RunOutcome.Success, L.T("Wiederhergestellt", "Restored")) { BytesTotal = total, BytesWritten = total };
        }

        public Task<IReadOnlyList<string>> CheckRestoreAsync(BackupJob job, string snapshotId, RestoreRequest request) =>
            Task.FromResult<IReadOnlyList<string>>(request.Target.StartsWith("C:", StringComparison.OrdinalIgnoreCase)
                ? ["!" + L.T("Das laufende Windows kann sich nicht selbst überschreiben. Starte dafür die Rettungsumgebung.", "The running Windows cannot overwrite itself. Start the rescue environment for this.")]
                : [L.T("Alles auf dem Ziel wird ersetzt.", "Everything on the target will be replaced.")]);
    }

    public sealed class Executor : IJobExecutor
    {
        /// <summary>Screenshots: Läufe bleiben bei diesem Anteil stehen (statt fertig zu werden).</summary>
        public double? HoldAt { get; set; }

        private static readonly string[] ProjectFiles =
        [
            @"Website\index.html", @"Website\img\hero.webp", @"Kunden\Bauer\Angebot 2026-118.pdf", @"Kunden\Bauer\Pläne\Erdgeschoss v4.dwg",
            @"Fotos\Shooting Dezember\DSC_1042.NEF", @"Fotos\Shooting Dezember\DSC_1043.NEF", @"Buchhaltung\2026\Rechnungen Q4.xlsx",
            @"Vorlagen\Briefkopf.dotx", @"Kunden\Weber\Entwurf Logo v3.psd", @"Notizen\Besprechung 2026-12-04.md",
        ];

        /// <summary>Beispieldateien einer Aufgabe (relativ zum ersten Ordnerpaar).</summary>
        public static string[] FilesFor(BackupJob job) => job.Id == ProjectsJob ? ProjectFiles : Files;

        // Aufteilung eines Beispiel-Abgleichs mit n Änderungen: erst löschen, dann verschieben, ersetzen, zuletzt neu kopieren
        private const int DemoDeletes = 2, DemoMoves = 3, DemoUpdates = 9;

        private static RunActivity ActivityAt(int i) =>
            i < DemoDeletes ? RunActivity.Delete : i < DemoDeletes + DemoMoves ? RunActivity.Move : i < DemoDeletes + DemoMoves + DemoUpdates ? RunActivity.Update : RunActivity.Copy;

        private static RunTally TallyAt(int i, int n)
        {
            int copy = n - DemoDeletes - DemoMoves - DemoUpdates;
            return new RunTally(Math.Clamp(i - DemoDeletes - DemoMoves - DemoUpdates, 0, copy), copy,
                Math.Clamp(i - DemoDeletes - DemoMoves, 0, DemoUpdates), DemoUpdates,
                Math.Clamp(i - DemoDeletes, 0, DemoMoves), DemoMoves, Math.Min(i, DemoDeletes), DemoDeletes);
        }

        /// <summary>Beispiel-Journal eines Abgleichs (für den Bericht nach dem Demo-Lauf und die Berichte der Screenshots).</summary>
        public static void FillSync(RunJournal j, BackupJob job, int n, int seed, bool withException = false, long bytes = 0)
        {
            var rnd = new Random(seed);
            var pairs = job.Sync.Pairs;
            for (int p = 0; p < pairs.Count; p++) j.BeginPair(p, pairs[p].Source, pairs[p].Target, job.Sync.Mode == SyncMode.TwoWay);
            var files = FilesFor(job);
            bool projects = job.Id == ProjectsJob;
            // über die Beispielliste hinaus: weitere glaubhafte Namen statt „(1)“-Kopien
            string F(int i) => i < files.Length ? files[i] : projects
                ? (i % 4) switch
                {
                    0 => $@"Fotos\Shooting Dezember\DSC_{1044 + i}.NEF",
                    1 => $@"Kunden\Bauer\Pläne\Detail {i:00}.dwg",
                    2 => $@"Website\img\galerie-{i:00}.webp",
                    _ => $@"Buchhaltung\2026\Belege\Beleg {1180 + i}.pdf",
                }
                : (i % 3) switch
                {
                    0 => $@"Pictures\Urlaub 2026\IMG_{4814 + i}.jpg",
                    1 => $@"Documents\Steuer\2026\Beleg {i:00}.pdf",
                    _ => $@"Pictures\Screenshots\2026-12-05 14{i % 60:00}02.png",
                };
            // Größen so, dass neu + ersetzt zusammen die übertragene Menge des Laufs ergeben
            var sizes = new long[n];
            for (int i = 0; i < n; i++) sizes[i] = (long)(rnd.NextDouble() * rnd.NextDouble() * 48 * (1 << 20)) + 12_000;
            long moved = 0;
            for (int i = 0; i < n; i++) if (ActivityAt(i) is RunActivity.Copy or RunActivity.Update) moved += sizes[i];
            if (bytes > 0 && moved > 0)
                for (int i = 0; i < n; i++)
                    if (ActivityAt(i) is RunActivity.Copy or RunActivity.Update) sizes[i] = Math.Max(4_096, (long)(sizes[i] * (double)bytes / moved));
            for (int i = 0; i < n; i++)
            {
                string f = F(i);
                long size = sizes[i];
                int pair = pairs.Count > 1 ? i % pairs.Count : 0;
                switch (ActivityAt(i))
                {
                    case RunActivity.Delete:
                        j.Add(new JournalEntry(JournalKind.Deleted, f, null, size, i == 0 ? OldVersion.RecycleBin : OldVersion.Versions, Pair: pair));
                        break;
                    case RunActivity.Move:
                        j.Add(new JournalEntry(JournalKind.Moved, Path.Combine(L.T("Archiv", "Archive"), f), f, size, Pair: pair));
                        break;
                    case RunActivity.Update:
                        bool versions = i % 2 == 0;
                        j.Add(new JournalEntry(JournalKind.Updated, f,
                            versions ? Path.Combine(pairs[pair].Target, ".gimbo-versionen", f + " " + DateTime.Now.ToString("yyyy-MM-dd HHmmss")) : null,
                            size, versions ? OldVersion.Versions : OldVersion.RecycleBin, Pair: pair));
                        break;
                    default:
                        j.Add(new JournalEntry(JournalKind.Copied, f, null, size, Pair: pair));
                        break;
                }
            }
            if (withException)
                j.Add(new JournalEntry(JournalKind.Excepted, @"AppData\Outlook\Postfach.pst", null, 0, OldVersion.None,
                    L.T("Datei in Benutzung: Der Prozess kann nicht auf die Datei zugreifen, da sie von einem anderen Prozess verwendet wird. (32)",
                        "File in use: The process cannot access the file because it is being used by another process. (32)")));
        }

        /// <summary>Beispiel-Angaben eines Abbilds (für den Bericht).</summary>
        public static ImageJournal ImageSample(long read, long stored, string target, string id) => new()
        {
            BytesRead = read,
            StoredBytes = stored,
            SnapshotId = id,
            Target = target,
            Verified = true,
            RetentionRemoved = 1,
            BytesFreed = (long)(2.4 * (1L << 30)),
            Parts =
            {
                new ImageJournal.Part(L.T("Datenträger 0 · Samsung SSD 990 PRO 1TB", "Disk 0 · Samsung SSD 990 PRO 1TB"), "EFI", null, "FAT32", 100L << 20, "Efi"),
                new ImageJournal.Part(L.T("Datenträger 0 · Samsung SSD 990 PRO 1TB", "Disk 0 · Samsung SSD 990 PRO 1TB"), "Windows", "C:", "NTFS", 930L << 30, "Windows"),
                new ImageJournal.Part(L.T("Datenträger 0 · Samsung SSD 990 PRO 1TB", "Disk 0 · Samsung SSD 990 PRO 1TB"), L.T("Wiederherstellung", "Recovery"), null, "NTFS", 750L << 20, "Recovery"),
            },
        };

        private static readonly string[] Files =
        [
            @"Documents\Steuer\2026\Belege.pdf", @"Pictures\Urlaub 2026\IMG_4812.jpg", @"Pictures\Urlaub 2026\IMG_4813.jpg",
            @"Documents\Bewerbung\Lebenslauf.docx", @"Pictures\Familie\2026-11-28 Geburtstag.mp4", @"Documents\Haushalt.xlsx",
            @"Pictures\Screenshots\2026-12-05 141102.png", @"Documents\Rezepte\Brot.md",
        ];

        public async Task<RunResult> RunAsync(BackupJob job, RunContext c)
        {
            var ct = c.Token;
            try
            {
                if (job.Kind == JobKind.Image)
                {
                    const long total = 52L * (1L << 30) + 400L * (1L << 20);
                    c.Log.Info(L.T("Schattenkopie wird erstellt …", "Creating shadow copy …"));
                    await Step(c, RunPhase.Snapshot, 1200);
                    await Step(c, RunPhase.Scan, 900);
                    int steps = 300;
                    for (int i = 0; i <= steps; i++)
                    {
                        await c.Pause.WaitAsync(ct);
                        double f = i / (double)steps;
                        // Screenshots: hier stehen bleiben, bis HoldAt wieder frei ist
                        while (HoldAt is { } h && f >= h)
                        {
                            Report(c, RunPhase.Backup, (long)(total * f), total, @"C:\Windows\System32\DriverStore\FileRepository", 1.42e9);
                            await Task.Delay(100, ct);
                        }
                        Report(c, RunPhase.Backup, (long)(total * f), total, f < 0.5 ? @"C:\Windows\WinSxS" : @"C:\Program Files", 1.42e9);
                        await Task.Delay(30, ct);
                    }
                    await Step(c, RunPhase.Commit, 500);
                    if (job.Image.VerifyAfterBackup) await Step(c, RunPhase.Verify, 1200);
                    long neu = (long)(1.3 * (1L << 30));
                    if (c.Journal != null) c.Journal.Image = ImageSample(total, neu, Path.Combine(job.Image.Target, "Gimbo Backup"), DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    return new RunResult(RunOutcome.Success, L.T($"{Fmt.Bytes(total)} gesichert, {Fmt.Bytes(neu)} neu", $"{Fmt.Bytes(total)} backed up, {Fmt.Bytes(neu)} new"))
                    {
                        BytesTotal = total, BytesWritten = neu, SnapshotId = DateTime.Now.ToString("yyyyMMdd-HHmmss"),
                    };
                }
                else
                {
                    const long total = 340L * (1L << 20);
                    await Step(c, RunPhase.Prepare, 300);
                    await Step(c, RunPhase.Scan, 900);
                    await Step(c, RunPhase.Compare, 600);
                    int n = 46;
                    var files = FilesFor(job);
                    string root = job.Sync.Pairs.FirstOrDefault()?.Target ?? "";
                    for (int i = 0; i <= n; i++)
                    {
                        await c.Pause.WaitAsync(ct);
                        double f = i / (double)n;
                        string file = files[i % files.Length];
                        var act = ActivityAt(Math.Min(i, n - 1));
                        string target = act == RunActivity.Delete ? L.T("Papierkorb", "Recycle bin") : Path.Combine(root, Path.GetDirectoryName(file) ?? "");
                        long size = (long)((0.4 + (i * 37 % 100) / 25.0) * (1 << 20));
                        RunProgress P() => new(RunPhase.Copy, (long)(total * f), total, i, n, file, 182e6, act, target, size, TallyAt(i, n));
                        while (HoldAt is { } h && f >= h)
                        {
                            c.Progress.Report(P());
                            await Task.Delay(100, ct);
                        }
                        c.Progress.Report(P());
                        await Task.Delay(90, ct);
                    }
                    await Step(c, RunPhase.Cleanup, 300);
                    if (c.Journal != null) FillSync(c.Journal, job, n, 11, bytes: total);
                    return new RunResult(RunOutcome.Success, L.T($"{n - 14} neu, 9 ersetzt, 2 gelöscht, 3 verschoben", $"{n - 14} new, 9 replaced, 2 deleted, 3 moved"))
                    {
                        BytesTotal = 41L * (1L << 30), BytesWritten = total, Files = n,
                    };
                }
            }
            catch (OperationCanceledException)
            {
                return RunResult.Cancelled();
            }
        }

        private static void Report(RunContext c, string phase, long done, long total, string current, double speed) =>
            c.Progress.Report(new RunProgress(phase, done, total, 0, 0, current, speed));

        private static async Task Step(RunContext c, string phase, int ms)
        {
            await c.Pause.WaitAsync(c.Token);
            c.Progress.Report(new RunProgress(phase, 0, 0, 0, 0, "", 0));
            await Task.Delay(ms, c.Token);
        }
    }
}

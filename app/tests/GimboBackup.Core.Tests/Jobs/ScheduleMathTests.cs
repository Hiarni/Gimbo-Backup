using GimboBackup.Core.Jobs;

namespace GimboBackup.Core.Tests.Jobs;

public class ScheduleMathTests
{
    private static JobSchedule Every(int hours, string time = "08:00") =>
        new() { Kind = TriggerKind.Interval, IntervalHours = hours, Time = time, CatchUp = true };

    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0);

    [Fact]
    public void IntervalRunsAllDayLikeTheWindowsTask()
    {
        // „alle 4 Stunden ab 08:00“: 08, 12, 16, 20, 00, 04, dann wieder 08 (wie die Windows-Aufgabe mit Wiederholung)
        var s = Every(4);
        Assert.Equal(At(7, 12), ScheduleMath.Last(s, At(7, 13)));
        Assert.Equal(At(7, 16), ScheduleMath.Next(s, At(7, 13)));
        Assert.Equal(At(8, 4), ScheduleMath.Last(s, At(8, 5)));
        Assert.Equal(At(8, 8), ScheduleMath.Next(s, At(8, 5)));
        // vor der Uhrzeit am Tag gehört der Termin zum Raster des Vortags
        Assert.Equal(At(7, 4), ScheduleMath.Last(s, At(7, 7, 59)));
    }

    [Fact]
    public void IntervalThatDoesNotDivideTheDayStartsAgainAtTheTime()
    {
        // alle 5 Stunden ab 08:00: 08, 13, 18, 23, 04, dann 08 (nicht 09)
        var s = Every(5);
        Assert.Equal(At(8, 4), ScheduleMath.Last(s, At(8, 7)));
        Assert.Equal(At(8, 8), ScheduleMath.Next(s, At(8, 7)));
        Assert.Equal(At(8, 8), ScheduleMath.Last(s, At(8, 8, 30)));
    }

    [Fact]
    public void IntervalIsDueAfterEachStepNotOnlyOncePerDay()
    {
        var s = Every(2);
        // um 10:05 lief zuletzt um 08:00: der Termin 10:00 ist fällig
        Assert.True(ScheduleMath.IsDue(s, At(7, 10, 5), At(7, 8)));
        // schon um 10:00 gelaufen: nicht noch einmal
        Assert.False(ScheduleMath.IsDue(s, At(7, 10, 5), At(7, 10)));
    }

    [Fact]
    public void FailedRunShortlyBeforeTheTimeDoesNotReplaceIt()
    {
        var job = new BackupJob
        {
            Schedule = new JobSchedule { Kind = TriggerKind.Daily, Time = "20:00", CatchUp = true }, Created = At(1, 8), LastRun = At(7, 19, 52), LastOutcome = Runs.RunOutcome.Success,
        };
        Assert.False(ScheduleMath.IsDue(job, At(7, 20, 1)));
        foreach (var bad in new[] { Runs.RunOutcome.Failed, Runs.RunOutcome.Cancelled })
        {
            job.LastOutcome = bad;
            Assert.True(ScheduleMath.IsDue(job, At(7, 20, 1)));
        }
        // Windows startete Sekunden zu früh: dieser Lauf war der Termin, auch wenn er scheiterte
        job.LastRun = At(7, 20).AddSeconds(-20);
        job.LastOutcome = Runs.RunOutcome.Failed;
        Assert.False(ScheduleMath.IsDue(job, At(7, 20, 1)));
    }

    [Fact]
    public void FailedRunDoesNotUseUpTheGapAfterReplugging()
    {
        var job = new BackupJob
        {
            Schedule = new JobSchedule { Kind = TriggerKind.DriveConnected, MinHoursBetween = 12 }, LastRun = At(7, 10), LastSuccess = At(4, 10), LastOutcome = Runs.RunOutcome.Failed,
        };
        Assert.True(ScheduleMath.DriveGapPassed(job, At(7, 10, 10)));
        job.LastOutcome = Runs.RunOutcome.Cancelled; // selbst angehalten: nicht gleich wieder
        Assert.False(ScheduleMath.DriveGapPassed(job, At(7, 10, 10)));
        job.LastOutcome = Runs.RunOutcome.Success;
        Assert.False(ScheduleMath.DriveGapPassed(job, At(7, 10, 10)));
    }

    [Fact]
    public void AppDoesNotStartBeforeTheTimeButTheWindowsTaskMay()
    {
        var s = new JobSchedule { Kind = TriggerKind.Daily, Time = "20:00", CatchUp = true };
        var lastRun = At(6, 20);
        // drei Minuten vor dem Termin: die App startet noch nicht
        Assert.False(ScheduleMath.IsDue(s, At(7, 19, 57), lastRun));
        // die Windows-Aufgabe meldet sich ein paar Sekunden zu früh: zählt mit Vorlauf schon
        Assert.True(ScheduleMath.IsDue(s, At(7, 19, 59), lastRun, ScheduleMath.Slack));
        Assert.True(ScheduleMath.IsDue(s, At(7, 20, 1), lastRun));
    }

    [Fact]
    public void TaskCreatedShortlyBeforeItsTimeRunsTheSameDay()
    {
        // um 19:55 angelegt, „täglich 20:00“: der erste Lauf ist heute 20:00, nicht erst morgen
        var s = new JobSchedule { Kind = TriggerKind.Daily, Time = "20:00", CatchUp = true };
        var created = At(7, 19, 55);
        Assert.True(ScheduleMath.IsDue(s, At(7, 20, 0), created, neverRan: true));
        Assert.True(ScheduleMath.IsDue(s, At(7, 19, 59), created, ScheduleMath.Slack, neverRan: true));
        // nach einem echten Lauf kurz vor dem Termin (Windows-Aufgabe zu früh) gilt der Spielraum weiter
        Assert.False(ScheduleMath.IsDue(s, At(7, 20, 1), At(7, 19, 59)));
    }

    [Fact]
    public void ChangeToWinterTimeDoesNotRunTwice()
    {
        // täglich 02:30, gelaufen um 02:30 Sommerzeit; nach der Umstellung ist es wieder 02:05: nicht noch einmal
        var s = new JobSchedule { Kind = TriggerKind.Daily, Time = "02:30", CatchUp = true };
        var lastRun = new DateTime(2026, 10, 25, 2, 30, 0);
        Assert.False(ScheduleMath.IsDue(s, new DateTime(2026, 10, 25, 2, 5, 0), lastRun));
        Assert.False(ScheduleMath.IsDue(s, new DateTime(2026, 10, 25, 2, 31, 0), lastRun));
        Assert.False(ScheduleMath.MinGapPassed(new JobSchedule { MinHoursBetween = 4 }, new DateTime(2026, 10, 25, 2, 5, 0), lastRun));
        // echte zurückgestellte Uhr (Tage): wieder fällig
        Assert.True(ScheduleMath.IsDue(s, new DateTime(2026, 10, 20, 3, 0, 0), lastRun));
    }

    [Fact]
    public void IdleRunsOncePerIdlePhaseEvenWithoutGap()
    {
        var s = new JobSchedule { Kind = TriggerKind.Idle, IdleMinutes = 10, MinHoursBetween = 0 };
        // seit 22:00 untätig, Lauf um 22:10 begonnen und fertig: um 23:00 noch dieselbe Leerlaufphase, nicht noch einmal
        Assert.False(ScheduleMath.IdleDue(s, At(7, 23), TimeSpan.FromMinutes(60), At(7, 22, 10)));
        // um 23:00 benutzt, seit 23:00 wieder untätig: neue Phase, nach 10 Minuten fällig
        Assert.True(ScheduleMath.IdleDue(s, At(7, 23, 10), TimeSpan.FromMinutes(10), At(7, 22, 10)));
        // noch nicht lange genug untätig
        Assert.False(ScheduleMath.IdleDue(s, At(7, 23, 5), TimeSpan.FromMinutes(5), At(7, 22, 10)));
    }

    [Fact]
    public void BatteryWaitEndsWhenTheSlotIsNoLongerDue()
    {
        BackupJob Job(bool catchUp, bool notOnBattery = true) => new()
        {
            Created = At(1, 8), LastRun = At(6, 20),
            Schedule = new() { Kind = TriggerKind.Daily, Time = "20:00", CatchUp = catchUp, NotOnBattery = notOnBattery },
        };
        // Termin 7.12. 20:00 auf Akku ausgelassen: Gimbo wartet auf den Netzstrom
        Assert.True(ScheduleMath.BatteryWaitPending([Job(false)], At(7, 20, 10)));
        // ohne Nachholen verfällt er nach 30 Minuten, mit Nachholen wartet Gimbo weiter
        Assert.False(ScheduleMath.BatteryWaitPending([Job(false)], At(7, 20, 45)));
        Assert.True(ScheduleMath.BatteryWaitPending([Job(true)], At(7, 23)));
        // nachgeholt, abgeschaltet oder ohne Akku-Sperre: nichts wartet
        var done = Job(true);
        done.LastRun = At(7, 21);
        Assert.False(ScheduleMath.BatteryWaitPending([done], At(7, 23)));
        var off = Job(true);
        off.Enabled = false;
        Assert.False(ScheduleMath.BatteryWaitPending([off, Job(true, notOnBattery: false)], At(7, 23)));
    }

    [Fact]
    public void DriveConnectedRunsOnceWhenAllowedAndNotAfterUnplugging()
    {
        // beim Start schon gesteckt: läuft einmal, danach nicht wieder, solange es steckt
        var (p, run) = ScheduleMath.DriveConnectedStep(false, wasPresent: false, present: true, canRun: true);
        Assert.True(run);
        (p, run) = ScheduleMath.DriveConnectedStep(p, true, true, true);
        Assert.False(run);

        // angesteckt, Mindestabstand noch nicht vorbei bzw. Aufgabe läuft: wartet, startet später ohne neues Anstecken
        (p, run) = ScheduleMath.DriveConnectedStep(false, false, true, canRun: false);
        Assert.False(run);
        (p, run) = ScheduleMath.DriveConnectedStep(p, true, true, canRun: false);
        Assert.False(run);
        (p, run) = ScheduleMath.DriveConnectedStep(p, true, true, canRun: true);
        Assert.True(run);
        Assert.False(p);

        // vor dem Start abgezogen: kein Lauf, auch nicht, wenn es danach dürfte
        (p, run) = ScheduleMath.DriveConnectedStep(false, false, true, canRun: false);
        (p, run) = ScheduleMath.DriveConnectedStep(p, true, present: false, canRun: true);
        Assert.False(run);
        (p, run) = ScheduleMath.DriveConnectedStep(p, false, false, true);
        Assert.False(run || p);

        // Ziel auf ein anderes, schon steckendes Laufwerk geändert: zählt wie Anstecken (AutoTriggers.Reset gibt wasPresent false)
        var job = new BackupJob { Kind = JobKind.Sync, Sync = new() { Pairs = [new() { Source = @"C:\Daten", Target = @"E:\Sicherung" }] } };
        var before = ScheduleMath.DriveTarget(job);
        job.Name = "umbenannt";
        Assert.Equal(before, ScheduleMath.DriveTarget(job)); // nur bearbeitet: kein Lauf nach jedem Speichern
        job.Sync.Pairs[0].Target = @"F:\Sicherung";
        Assert.NotEqual(before, ScheduleMath.DriveTarget(job));
        (p, run) = ScheduleMath.DriveConnectedStep(false, ScheduleMath.StillPresent(true, before, ScheduleMath.DriveTarget(job)), present: true, canRun: false);
        Assert.True(p);
        Assert.False(run);
        // gleiches Ziel, steckt weiter: kein neuer Lauf
        (p, run) = ScheduleMath.DriveConnectedStep(false, ScheduleMath.StillPresent(true, before, before), present: true, canRun: true);
        Assert.False(p || run);
        // Ein ganzes Abbild hängt am Abbildziel
        var image = new BackupJob { Kind = JobKind.Image, Image = new() { Target = @"G:\Abbilder", TargetVolumeId = @"\\?\Volume{1}\" } };
        Assert.Equal((@"G:\Abbilder", @"\\?\Volume{1}\"), ScheduleMath.DriveTarget(image));
    }

    [Fact]
    public void PathReadyLooksUpVolumeDriveOrShareRoot()
    {
        var asked = new List<string>();
        bool Lookup(string root, bool answer)
        {
            asked.Add(root);
            return answer;
        }
        // Netzfreigabe: Wurzel \\server\freigabe, wie sie der Takt prüft (ausgeschaltetes NAS → warten)
        Assert.False(ScheduleMath.PathReady(@"\\nas\backup\Fotos", null, r => Lookup(r, false)));
        Assert.True(ScheduleMath.PathReady(@"\\?\UNC\nas\backup\Fotos", null, r => Lookup(r, true)));
        // Laufwerk über die Wurzel, Wechseldatenträger über die Volume-Kennung
        Assert.True(ScheduleMath.PathReady(@"E:\Sicherung", null, r => Lookup(r, true)));
        Assert.False(ScheduleMath.PathReady(@"E:\Sicherung", @"\\?\Volume{1}\", r => Lookup(r, false)));
        Assert.Equal(new[] { @"\\nas\backup", @"\\nas\backup", @"E:\", @"\\?\Volume{1}\" }, asked);
        // ohne Pfad nichts da
        Assert.False(ScheduleMath.PathReady("", null, _ => true));
    }
}

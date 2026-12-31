using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Jobs;

public class OverdueTests
{
    private static readonly DateTime Now = new(2026, 12, 31, 12, 0, 0);

    private static BackupJob Job(double lastSuccessDaysAgo, int warnAfter = 7) => new()
    {
        Name = "Musik", WarnAfterDays = warnAfter, Created = Now.AddDays(-100), LastOutcome = RunOutcome.Success,
        LastRun = Now.AddDays(-lastSuccessDaysAgo), LastSuccess = Now.AddDays(-lastSuccessDaysAgo),
    };

    [Fact]
    public void OverdueTaskIsRemindedOncePerDay()
    {
        var j = Job(11);
        Assert.Equal([j], Overdue.ToRemind([j], Now));
        j.OverdueNotified = Now;
        Assert.Empty(Overdue.ToRemind([j], Now.AddSeconds(30)));
        Assert.Empty(Overdue.ToRemind([j], Now.AddHours(23)));
        Assert.Equal([j], Overdue.ToRemind([j], Now.AddHours(24)));
    }

    [Fact]
    public void NotOverdueOffOrDisabledIsNeverReminded()
    {
        var disabled = Job(11);
        disabled.Enabled = false;
        Assert.Empty(Overdue.ToRemind([Job(6), Job(400, warnAfter: 0), disabled], Now));
    }

    [Fact]
    public void NeverRunCountsFromCreation()
    {
        var j = Job(0);
        (j.LastRun, j.LastSuccess, j.LastOutcome) = (default, default, null);
        Assert.Equal([j], Overdue.ToRemind([j], Now));
        j.Created = Now.AddDays(-3);
        Assert.Empty(Overdue.ToRemind([j], Now));
    }

    [Fact]
    public void RecentFailureAlreadyReportedItself()
    {
        var j = Job(11);
        (j.LastOutcome, j.LastRun) = (RunOutcome.Failed, Now.AddHours(-20));
        Assert.Empty(Overdue.ToRemind([j], Now));
        // seit Tagen kein Versuch mehr: erinnern
        j.LastRun = Now.AddDays(-5);
        Assert.Equal([j], Overdue.ToRemind([j], Now));
    }

    [Fact]
    public void AllOverdueTasksShareOneReminder()
    {
        var known = Job(11);
        known.OverdueNotified = Now.AddHours(-1);
        var fresh = Job(8);
        Assert.Equal([known, fresh], Overdue.ToRemind([known, Job(1), fresh], Now));
    }

    [Fact]
    public void ReminderFromTheFutureDoesNotSilence()
    {
        // Uhr stand beim letzten Hinweis falsch
        var j = Job(11);
        j.OverdueNotified = Now.AddYears(3);
        Assert.Equal([j], Overdue.ToRemind([j], Now));
    }

    [Fact]
    public void ReminderTimeSurvivesSaving()
    {
        var j = Job(11);
        j.OverdueNotified = Now;
        Assert.Equal(Now, JobStore.Clone(j).OverdueNotified);
    }
}

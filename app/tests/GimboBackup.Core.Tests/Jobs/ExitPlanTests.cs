using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Jobs;

public class ExitPlanTests
{
    private static bool Exit(ExitPlan p, bool busy = false, bool notices = false, bool ownWork = false, bool otherWindow = false, bool batteryWait = false) =>
        p.ShouldExit(busy, notices, ownWork, otherWindow, batteryWait);

    [Fact]
    public void CloseAfterTheRun_WaitsForTheNotice_ButNotOnceTheWindowIsOpenAgain()
    {
        var p = new ExitPlan { AfterNotices = true };
        Assert.False(Exit(p, notices: true));
        Assert.False(Exit(p, busy: true));
        Assert.True(p.Pending);
        Assert.True(Exit(p));

        p.OnWindowShown();
        Assert.False(p.Pending);
        Assert.False(Exit(p));
    }

    [Fact]
    public void CloseAfterTheRun_WaitsForAnOpenReport()
    {
        var p = new ExitPlan { AfterNotices = true };
        Assert.False(Exit(p, otherWindow: true));
        Assert.True(Exit(p));
    }

    [Fact]
    public void CloseAfterTheRun_IsDroppedWhileTheUserRestores()
    {
        var p = new ExitPlan { AfterNotices = true };
        Assert.False(Exit(p, ownWork: true));
        Assert.False(Exit(p)); // auch danach nicht mehr
    }

    [Fact]
    public void StartedForTheRun_EndsWhenIdle_UnlessSomethingIsOpenOrWaiting()
    {
        var p = new ExitPlan { WhenIdle = true };
        Assert.False(Exit(p, notices: true));
        Assert.False(Exit(p, otherWindow: true));
        Assert.False(Exit(p, batteryWait: true));
        Assert.True(Exit(p));
        p.OnWindowShown();
        Assert.False(Exit(p));
    }

    [Fact]
    public void NothingPlanned_NeverEnds_AndOnlyExitLimitsTheNotices()
    {
        Assert.False(Exit(new ExitPlan()));
        Assert.Null(new ExitPlan { WhenIdle = true }.NoticeLimit);
        Assert.Equal(TimeSpan.FromSeconds(15), new ExitPlan { Soon = true }.NoticeLimit);
    }
}

using GimboBackup.Core.Runs;
using GimboBackup.Core.Settings;

namespace GimboBackup.Core.Tests.Jobs;

public class AfterRunTests
{
    private static string? Free() => null;

    [Fact]
    public void ShutdownOnlyAfterSuccessfulStartedRunsAndNeverDuringRestore()
    {
        Assert.Equal((AfterRunAction.Shutdown, (string?)null), AfterRun.Decide(AfterRunAction.Shutdown, "schedule", true, false, Free, Free));
        // Wiederherstellung läuft (oder PC benutzt): auslassen und sagen warum
        Assert.Equal((AfterRunAction.Nothing, "Wiederherstellung"), AfterRun.Decide(AfterRunAction.Shutdown, "manual", true, false, () => "Wiederherstellung", Free));
        Assert.Equal((AfterRunAction.Nothing, "x"), AfterRun.Decide(AfterRunAction.Sleep, "schedule", true, false, () => "x", Free));
        // fehlgeschlagen oder Demo: nichts
        Assert.Equal(AfterRunAction.Nothing, AfterRun.Decide(AfterRunAction.Shutdown, "manual", false, false, Free, Free).Action);
        Assert.Equal(AfterRunAction.Nothing, AfterRun.Decide(AfterRunAction.Hibernate, "manual", true, true, Free, Free).Action);
        // Echtzeit, Leerlauf, Laufwerk: weder ausschalten noch beenden (sonst endete die Automatik)
        foreach (var t in new[] { "realtime", "idle", "drive" })
        {
            Assert.Equal(AfterRunAction.Nothing, AfterRun.Decide(AfterRunAction.Shutdown, t, true, false, Free, Free).Action);
            Assert.Equal(AfterRunAction.Nothing, AfterRun.Decide(AfterRunAction.CloseApp, t, true, false, Free, Free).Action);
            Assert.True(AfterRun.KeepsAppRunning(t));
        }
        // Beenden fragt nicht nach dem PC, wartet aber auf eigene Arbeit (VHDX-Ausgabe)
        Assert.Equal((AfterRunAction.CloseApp, (string?)null), AfterRun.Decide(AfterRunAction.CloseApp, "schedule", true, false, () => throw new InvalidOperationException(), Free));
        Assert.Equal((AfterRunAction.Nothing, "VHDX"), AfterRun.Decide(AfterRunAction.CloseApp, "schedule", true, false, Free, () => "VHDX"));
    }
}

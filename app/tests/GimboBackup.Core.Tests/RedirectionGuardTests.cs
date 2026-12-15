using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

// Der Schutz lässt sich nicht wieder ausschalten: erst nach den parallelen Tests, sonst fänden deren Junctions (ohne Adminrechte
// angelegt) ihr Ziel nicht mehr
[CollectionDefinition("Umlenkschutz", DisableParallelization = true)]
public sealed class RedirectionGuardCollection;

[Collection("Umlenkschutz")]
public class RedirectionGuardTests
{
    [Fact]
    public void GuardIsOnAfterEnable()
    {
        bool enabled = RedirectionGuard.Enable();
        var on = RedirectionGuard.IsOn();
        if (!enabled && on == null) return; // ältere Windows-Version kennt den Schutz nicht
        Assert.True(enabled);
        Assert.True(on);
    }
}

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

    [Fact]
    public void GuardOn_TrustsWindowsProfileJunctions_NotOwnOnes()
    {
        if (!RedirectionGuard.Enable() || RedirectionGuard.IsOn() != true) return; // ältere Windows-Version kennt den Schutz nicht
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-guard-" + Guid.NewGuid().ToString("N"));
        string target = Path.Combine(dir, "ziel"), link = Path.Combine(dir, "link");
        Directory.CreateDirectory(target);
        try
        {
            // eigene Junction: ohne Adminrechte angelegt weiter abgelehnt, erhöht (CI) wie jede Administrator-Verknüpfung erlaubt
            if (Rescue.RescueSafetyTests.MakeJunction(link, target))
            {
                bool admin = Core.Rescue.SecureFolder.IsTrustedOwner(RedirectionGuard.LinkOwner(link), null);
                Assert.Equal(admin ? 0 : RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT, RedirectionGuard.CheckPath(Path.Combine(link, "x"), null));
            }
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(dir, true);
        }
        // von Windows angelegte Kompatibilitäts-Junction im Profil (gehört dem Benutzer): wie der Schutz vertrauen
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var name in new[] { "Application Data", "Anwendungsdaten" })
        {
            var compat = new DirectoryInfo(Path.Combine(profile, name));
            if (compat.Exists && (compat.Attributes & FileAttributes.ReparsePoint) != 0)
                Assert.Equal(0, RedirectionGuard.CheckPath(Path.Combine(compat.FullName, "Microsoft"), null));
        }
    }
}

using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class StartChecksTests
{
    [Theory]
    // eigene jobs.json kaputt, nichts übernommen: muss gemeldet werden
    [InlineData(true, null, null, true)]
    // genau diese Liste schon als „nicht übernommen“ gemeldet
    [InlineData(true, "alt.json", "alt.json", false)]
    [InlineData(true, "alt.json", "andere.json", true)]
    [InlineData(true, "alt.json", null, true)]
    [InlineData(false, null, null, false)]
    public void WarnTasksUnreadable(bool damaged, string? failed, string? notTakenOver, bool warn) =>
        Assert.Equal(warn, StartChecks.WarnTasksUnreadable(damaged, failed, notTakenOver));

    [Fact]
    public void LegacyStarted_NotWrittenIntoAFolderOthersCanChange()
    {
        // ein Temp-Ordner gehört dem Konto (bzw. erbt dessen Vollzugriff): dort darf das erhöhte Gimbo nichts anlegen
        var dir = Path.Combine(Path.GetTempPath(), "gimbo-legacy-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(StartChecks.WriteLegacyStarted(dir, "restart-ok.txt", 42));
            Assert.False(File.Exists(Path.Combine(dir, "restart-ok.txt")));
            Assert.False(StartChecks.WriteLegacyStarted(Path.Combine(dir, "fehlt"), "restart-ok.txt", 42));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LegacyStarted_WrittenIntoAFolderOnlyAdminsCanChange()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        if (!new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)) return; // Rechte setzen geht nur erhöht
        var dir = Path.Combine(Path.GetTempPath(), "gimbo-legacy-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            GimboBackup.Core.Rescue.SecureFolder.AdminWriteUserRead(dir);
            File.WriteAllText(Path.Combine(dir, "restart-ok.txt"), "alt");
            Assert.True(StartChecks.WriteLegacyStarted(dir, "restart-ok.txt", 42));
            Assert.Equal("42", File.ReadAllText(Path.Combine(dir, "restart-ok.txt")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

// Der Umlenkschutz bleibt nach dem Einschalten an: darum in dessen Sammlung, nach den übrigen Tests
[Collection("Umlenkschutz")]
public class StartChecksGuardTests
{
    [Fact]
    public void LegacyStarted_WithGuardAlsoInAFolderTheAccountCanChange_ButNeverThroughALink()
    {
        RedirectionGuard.Enable();
        if (RedirectionGuard.IsOn() != true) return; // ältere Windows-Version kennt den Schutz nicht
        var dir = Path.Combine(Path.GetTempPath(), "gimbo-legacy-" + Guid.NewGuid().ToString("N")[..8]);
        var link = dir + "-link";
        Directory.CreateDirectory(dir);
        try
        {
            Assert.True(StartChecks.WriteLegacyStarted(dir, "restart-ok.txt", 42));
            Assert.Equal("42", File.ReadAllText(Path.Combine(dir, "restart-ok.txt")));
            if (!Rescue.RescueSafetyTests.MakeJunction(link, dir)) return; // ohne mklink nicht prüfbar
            Assert.False(StartChecks.WriteLegacyStarted(link, "restart-ok.txt", 7));
            Assert.Equal("42", File.ReadAllText(Path.Combine(dir, "restart-ok.txt")));
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(dir, true);
        }
    }
}

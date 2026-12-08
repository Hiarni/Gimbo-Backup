using GimboBackup.Core.Automation;

namespace GimboBackup.Core.Tests.Jobs;

public class WindowsTasksTests
{
    [Fact]
    public void PrincipalUserIsReadFromThePrincipalNotTheTrigger()
    {
        // der Anmelde-Auslöser hat auch eine UserId: maßgeblich ist der Benutzer, unter dem der Eintrag läuft
        const string xml = """
            <Task>
              <Triggers><LogonTrigger><UserId>PC\Anna</UserId></LogonTrigger></Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>S-1-5-21-1-2-3-1001</UserId>
                  <LogonType>InteractiveToken</LogonType>
                </Principal>
              </Principals>
            </Task>
            """;
        Assert.Equal("S-1-5-21-1-2-3-1001", WindowsTasks.PrincipalUser(xml));
        Assert.Null(WindowsTasks.PrincipalUser("<Task><Principals><Principal id=\"Author\"><GroupId>S-1-5-32-544</GroupId></Principal></Principals></Task>"));
        Assert.Null(WindowsTasks.PrincipalUser("kein XML"));
    }

    [Fact]
    public void AutostartNameIsPerUserAndValid()
    {
        Assert.StartsWith(WindowsTasks.Folder + "Autostart ", WindowsTasks.AutostartName);
        Assert.Equal("a_b_c", WindowsTasks.SafeName("a:b*c"));
        Assert.Equal("Max Muster", WindowsTasks.SafeName(" Max Muster. "));
        Assert.Equal("_", WindowsTasks.SafeName(""));
    }
}

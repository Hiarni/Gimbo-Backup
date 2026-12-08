using GimboBackup.Core.Automation;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class AppInstallTests
{
    [Fact]
    public void InstallFolderComparisonIgnoresTrailingSlashAndCase()
    {
        // Inno Setup trägt InstallLocation mit abschließendem \ ein
        Assert.True(AppInstall.SameFolder(@"C:\Program Files\Gimbo Backup\", @"c:\program files\gimbo backup"));
        Assert.False(AppInstall.SameFolder(@"C:\Program Files\Gimbo Backup\", @"C:\Tools\Gimbo Backup"));
        Assert.False(AppInstall.SameFolder(null, @"C:\Tools"));
    }

    [Fact]
    public void UninstallRemovesOnlyTasksOfThisExe()
    {
        // Aufgaben-XML wie von schtasks /XML: Pfad in Anführungszeichen, XML-maskiert
        const string xml = """
            <Actions Context="Author">
              <Exec>
                <Command>"C:\Program Files\Gimbo Backup\Gimbo Backup.exe"</Command>
                <Arguments>--run 0123456789ab --trigger schedule</Arguments>
              </Exec>
            </Actions>
            """;
        Assert.Equal(@"C:\Program Files\Gimbo Backup\Gimbo Backup.exe", WindowsTasks.ActionCommand(xml));
        Assert.Equal(@"C:\A & B\x.exe", WindowsTasks.ActionCommand("<Command>&quot;C:\\A &amp; B\\x.exe&quot;</Command>"));
        Assert.Null(WindowsTasks.ActionCommand("<Task />"));
    }
}

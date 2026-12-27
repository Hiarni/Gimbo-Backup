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
    public void MovingAnInstallationKeepsForeignFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "gimbo-umzug-" + Guid.NewGuid().ToString("N"));
        string old = Path.Combine(root, "alt"), shared = Path.Combine(root, "geteilt"), now = Path.Combine(root, @"neu\Gimbo Backup.exe"), foreign = Path.Combine(root, "fremd");
        string[] ours = ["Gimbo Backup.exe", "Gimbo Backup.exe.old", "LICENSE.txt", "WebView2Loader.dll", "unins000.exe", "unins000.dat", @"toast\a.png", @"runtimes\win-x64\native\WebView2Loader.dll"];
        void Fill(string dir, params string[] files)
        {
            foreach (var f in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, f))!);
                File.WriteAllText(Path.Combine(dir, f), "x");
            }
        }
        try
        {
            // nur Eigenes: der Ordner verschwindet ganz
            Fill(old, ours);
            AppInstall.RemoveMovedFrom(Path.Combine(old, "Gimbo Backup.exe"), now);
            Assert.False(Directory.Exists(old));

            // fremde Datei daneben bleibt, samt Ordner
            Fill(old, [.. ours, "Notizen.txt"]);
            AppInstall.RemoveMovedFrom(Path.Combine(old, "Gimbo Backup.exe"), now);
            Assert.Equal([Path.Combine(old, "Notizen.txt")], Directory.GetFiles(old, "*", SearchOption.AllDirectories));

            // anderes Programm im selben Ordner: nur die eindeutig eigenen Dateien
            Fill(shared, "Gimbo Backup.exe", "Anderes.exe", "WebView2Loader.dll", "unins000.exe", "LICENSE.txt");
            AppInstall.RemoveMovedFrom(Path.Combine(shared, "Gimbo Backup.exe"), now);
            Assert.False(File.Exists(Path.Combine(shared, "Gimbo Backup.exe")));
            Assert.Equal(4, Directory.GetFiles(shared).Length);

            // umgelenkter Unterordner: dahinter wird nichts gelöscht
            Fill(foreign, "bild.png");
            Fill(old, "Gimbo Backup.exe");
            if (Rescue.RescueSafetyTests.MakeJunction(Path.Combine(old, "toast"), foreign))
            {
                AppInstall.RemoveMovedFrom(Path.Combine(old, "Gimbo Backup.exe"), now);
                Assert.True(File.Exists(Path.Combine(foreign, "bild.png")));
            }

            // der neue Ordner selbst wird nie geleert
            Fill(root, @"neu\Gimbo Backup.exe");
            AppInstall.RemoveMovedFrom(now, now);
            Assert.True(File.Exists(now));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void MovedTaskStartsTheNewExeAndKeepsTheRest()
    {
        const string xml = "\r\n<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task><UserId>S-1-5-21-1</UserId><Exec><Command>\"D:\\Alt &amp; Neu\\Gimbo Backup.exe\"</Command><Arguments>--run 01 --trigger schedule</Arguments><WorkingDirectory>D:\\Alt &amp; Neu</WorkingDirectory></Exec></Task>";
        const string exe = @"C:\Program Files\Gimbo Backup\Gimbo Backup.exe";
        string moved = WindowsTasks.Moved(xml, exe)!;
        Assert.StartsWith("<?xml", moved);
        Assert.Equal(exe, WindowsTasks.ActionCommand(moved));
        Assert.Contains(@"<WorkingDirectory>C:\Program Files\Gimbo Backup</WorkingDirectory>", moved);
        Assert.Contains("<UserId>S-1-5-21-1</UserId>", moved);
        Assert.Contains("--run 01 --trigger schedule", moved);
        Assert.DoesNotContain("Alt", moved);
        Assert.Null(WindowsTasks.Moved("<Task/>", exe));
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

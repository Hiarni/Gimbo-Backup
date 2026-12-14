using GimboBackup.Core.Automation;

namespace GimboBackup.Core.Tests;

public class SafeFileTests
{
    [Fact]
    public async Task Load_BriefLock_ReadsMainFileNotBackup()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gimbo-safefile-tests-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "jobs.json");
            File.WriteAllText(path, "neu");
            File.WriteAllText(SafeFile.BackupOf(path), "alt");
            using var locked = new ManualResetEventSlim();
            // Virenscanner hält die Datei kurz exklusiv fest: sonst käme die ältere Sicherung zurück und würde beim nächsten Speichern geschrieben
            var holder = Task.Run(() =>
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                locked.Set();
                Thread.Sleep(300);
            });
            locked.Wait();
            Assert.Equal("neu", SafeFile.Load(path, t => t, out bool damaged));
            Assert.False(damaged);
            await holder;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}

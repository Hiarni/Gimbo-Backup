using System.Diagnostics;
using GimboBackup.Core.Automation;

namespace GimboBackup.Core.Tests;

public class ConsoleToolTests
{
    [Fact]
    public void Run_BackgroundChildKeepsPipeOpen_ReturnsAfterExit()
    {
        // Befehl startet ein Programm im Hintergrund, das die Ausgabe erbt: darf nicht warten, bis es endet
        var started = DateTime.Now.AddSeconds(-1);
        var sw = Stopwatch.StartNew();
        var (code, output) = ConsoleTool.Run("cmd.exe", "/d /c echo gimbo-da& start \"\" /b ping -n 30 127.0.0.1", 60_000);
        sw.Stop();
        foreach (var p in Process.GetProcessesByName("PING"))
        {
            try { if (p.StartTime >= started) p.Kill(); } catch { }
        }
        Assert.Equal(0, code);
        // was vor dem Kind kam, geht nicht verloren
        Assert.Contains("gimbo-da", output);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), sw.Elapsed.ToString());
    }
}

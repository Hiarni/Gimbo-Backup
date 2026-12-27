using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class OldToastsTests
{
    private const string Exe = @"C:\Program Files\Gimbo Backup\GimboBackup.exe";

    [Theory]
    [InlineData("\"" + Exe + "\" -ToastActivated", true)]
    [InlineData(Exe + " -ToastActivated", true)]
    [InlineData("\"c:\\program files\\gimbo backup\\gimbobackup.exe\" -ToastActivated", true)]
    [InlineData("\"" + Exe + "\"", false)] // keine Anmeldung für Benachrichtigungen
    [InlineData("\"C:\\Program Files\\Anderes\\App.exe\" -ToastActivated", false)]
    [InlineData("\"" + Exe + ".alt.exe\" -ToastActivated", false)]
    public void IsOurs_NurDieEigeneExe(string command, bool ours) => Assert.Equal(ours, OldToasts.IsOurs(command, Exe));

    [Fact]
    public void RemoveImages_LaesstFremdesLiegen()
    {
        var dir = Directory.CreateTempSubdirectory("gimbo-toast-");
        try
        {
            string P(string name) => Path.Combine(dir.FullName, name);
            File.WriteAllText(P("symbol-v3.png"), "");
            File.WriteAllText(P("status-ok.png"), "");
            File.WriteAllText(P("urlaub.png"), "");

            OldToasts.RemoveImages(dir.FullName);
            Assert.Equal(["urlaub.png"], dir.GetFiles().Select(f => f.Name));

            File.Delete(P("urlaub.png"));
            OldToasts.RemoveImages(dir.FullName);
            Assert.False(Directory.Exists(dir.FullName));
            OldToasts.RemoveImages(dir.FullName); // schon weg: kein Fehler
        }
        finally
        {
            if (Directory.Exists(dir.FullName)) dir.Delete(true);
        }
    }
}

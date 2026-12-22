using System.Diagnostics;

namespace GimboBackup.App.Services;

/// <summary>Öffnen über den Explorer: die erhöhte App nähme mit ShellExecute Zuordnungen aus HKCU (vom Konto änderbar) und startete sie mit vollen Rechten.</summary>
internal static class Explorer
{
    // fester Pfad ohne ShellExecute: „explorer.exe“ allein fände auch einen Eintrag unter HKCU\…\App Paths
    private static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public static void Open(string path) => Process.Start(new ProcessStartInfo(Exe, $"\"{path}\"") { UseShellExecute = false })?.Dispose();

    /// <summary>Ordner öffnen und die Datei darin markieren.</summary>
    public static void Select(string path) => Process.Start(new ProcessStartInfo(Exe, $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();

    /// <summary>Gibt es den Ordner? Nicht im UI-Thread und höchstens 2 s: bei ausgeschaltetem NAS öffnet ein Auswahldialog sonst erst nach langem Warten.</summary>
    public static async Task<bool> ReachableAsync(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        var check = Task.Run(() => Directory.Exists(folder));
        return await Task.WhenAny(check, Task.Delay(2000)) == check && check.Result;
    }
}

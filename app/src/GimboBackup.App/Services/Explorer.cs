using System.Diagnostics;

namespace GimboBackup.App.Services;

/// <summary>
/// Dateien, Ordner und Webadressen über den Explorer öffnen. Die App läuft erhöht: ShellExecute nähme die Zuordnungen aus HKCU
/// (vom Konto ohne Adminrechte änderbar) und startete das Programm dazu mit vollen Rechten. Der Explorer gibt das Öffnen an
/// die Shell des Benutzers ab, dort läuft es ohne erhöhte Rechte.
/// </summary>
internal static class Explorer
{
    // fester Pfad ohne ShellExecute: „explorer.exe“ allein fände auch einen Eintrag unter HKCU\…\App Paths
    private static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public static void Open(string path) => Process.Start(new ProcessStartInfo(Exe, $"\"{path}\"") { UseShellExecute = false })?.Dispose();

    /// <summary>Ordner öffnen und die Datei darin markieren.</summary>
    public static void Select(string path) => Process.Start(new ProcessStartInfo(Exe, $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
}

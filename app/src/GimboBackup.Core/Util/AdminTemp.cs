using System.Security.Principal;
using GimboBackup.Core.Rescue;

namespace GimboBackup.Core.Util;

/// <summary>Ablage für Dateien, die das erhöhte Programm danach ausführt oder einliest: in %TEMP% könnte ein nicht erhöhtes Programm desselben Benutzers sie dazwischen austauschen, %ProgramData%\GimboBackup\Temp ändern nur Administratoren und SYSTEM.</summary>
public static class AdminTemp
{
    private static readonly object Lock = new();

    /// <summary>Ohne Administratorrechte (Tests, Demo) der normale Temp-Ordner: dann gibt es keine Rechte zu erschleichen.</summary>
    public static string Folder
    {
        get
        {
            if (!IsElevated()) return Path.GetTempPath();
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string dir = Path.Combine(programData, "GimboBackup", "Temp");
            lock (Lock) SecureFolder.AdminOnlyBelow(programData, dir);
            return dir;
        }
    }

    /// <summary>Neuer, eindeutiger Dateiname im abgesicherten Ordner (die Datei wird nicht angelegt).</summary>
    public static string NewFile(string prefix, string extension) =>
        Path.Combine(Folder, $"{prefix}-{Guid.NewGuid():N}{extension}");

    private static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}

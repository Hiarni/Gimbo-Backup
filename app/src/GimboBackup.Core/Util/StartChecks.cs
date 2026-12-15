using System.Globalization;
using System.Security.AccessControl;

namespace GimboBackup.Core.Util;

/// <summary>Kleine Entscheidungen beim Programmstart, ohne Oberfläche (damit testbar).</summary>
public static class StartChecks
{
    /// <summary>
    /// „Aufgaben nicht lesbar“ zeigen? Ja bei beschädigter Liste, außer genau diese Liste wurde schon als „nicht übernommen“
    /// gemeldet (beide null heißt: die eigene jobs.json ist kaputt, das muss gemeldet werden).
    /// </summary>
    public static bool WarnTasksUnreadable(bool loadDamaged, string? migrationFailed, string? notTakenOver) =>
        loadDamaged && !(notTakenOver != null && migrationFailed == notTakenOver);

    /// <summary>
    /// Für ein 1.1.16 oder älter, das nach seinem Update auf „restart-ok.txt“ im alten Ordner (%APPDATA%\GimboBackup) wartet.
    /// Nur, wenn der Ordner kein Link ist und allein Administratoren ihn ändern dürfen (so von 1.1.12 bis 1.1.16 abgesichert) oder
    /// der Umlenkschutz an ist (konnte 1.1.16 ihn nicht absichern, etwa umgeleitet auf eine Freigabe, nähme es das Update sonst
    /// stündlich zurück; Junctions eines Kontos ohne Adminrechte folgt Gimbo dann nicht), und nie durch eine vorhandene Datei
    /// hindurch: die wird erst gelöscht (bei einem Link nur er selbst), dann neu angelegt.
    /// Gimbo läuft erhöht, der Ordner liegt aber im Profil des Kontos. True, wenn geschrieben.
    /// </summary>
    // shortcut: nur für Updates von 1.1.16 und älter; entfernen, wenn von dort kein Update mehr kommt
    public static bool WriteLegacyStarted(string dir, string name, int pid)
    {
        try
        {
            var d = new DirectoryInfo(dir);
            if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0
                || (RedirectionGuard.IsOn() != true
                    && Rescue.SecureFolder.Writable(d.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access), Rescue.SecureFolder.Change)))
                return false;
            string file = Path.Combine(dir, name);
            File.Delete(file);
            // CreateNew: liegt inzwischen wieder etwas dort (auch ein Link), wird abgelehnt statt hindurchgeschrieben
            using var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var w = new StreamWriter(fs);
            w.Write(pid.ToString(CultureInfo.InvariantCulture));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }
}

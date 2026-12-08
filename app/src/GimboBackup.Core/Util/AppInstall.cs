using Microsoft.Win32;

namespace GimboBackup.Core.Util;

/// <summary>
/// Installierte Fassung (Installer unter „Programme“, auch über winget): Eintrag unter „Apps“ aktuell halten und beim
/// Deinstallieren aufräumen. Die tragbare Fassung (ZIP) hat keinen solchen Eintrag. Das Update tauscht in beiden Fällen
/// die EXE aus (wie bei Gimbo Defragger); danach zieht <see cref="RefreshVersion"/> die Version unter „Apps“ nach.
/// </summary>
public static class AppInstall
{
    /// <summary>AppId im Installer (app\installer\GimboBackup.iss) und ProductCode in winget. Nie ändern.</summary>
    public const string AppId = "{580A5BD9-9243-4696-B1CD-395281A04487}";

    /// <summary>Vom Installer beim Deinstallieren übergeben: laufendes Gimbo beenden und aufräumen.</summary>
    public const string UninstallArg = "--deinstallieren";

    /// <summary>Auftrag des Deinstallierens an das laufende Gimbo: Läufe abbrechen und ohne Rückfrage beenden.</summary>
    public const string QuitArg = "--beenden-fuer-deinstallation";

    /// <summary>
    /// Vom Installer vor einem Update (auch über winget) an die installierte EXE übergeben: laufendes Gimbo wie beim
    /// Deinstallieren beenden. Exitcode 0, wenn danach keins mehr läuft; sonst bricht der Installer ab.
    /// </summary>
    public const string UpdateQuitArg = "--fuer-update-beenden";

    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId + "_is1";

    private static RegistryKey? OpenKey(bool writable)
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return hklm.OpenSubKey(UninstallKey, writable);
    }

    /// <summary>Läuft diese EXE aus dem Ordner, den der Installer eingetragen hat? Eine tragbare Kopie daneben zählt nicht.</summary>
    public static bool IsInstalled(string exePath)
    {
        try
        {
            using var k = OpenKey(writable: false);
            return exePath.Length > 0 && SameFolder(k?.GetValue("InstallLocation") as string, Path.GetDirectoryName(exePath));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Nach einem Update aus dem Programm heraus (tauscht nur die EXE) die Version unter „Apps“ nachziehen, damit Windows und
    /// winget den richtigen Stand sehen. Gimbo läuft mit Administratorrechten und darf den Eintrag schreiben.
    /// </summary>
    public static void RefreshVersion(string exePath, string version)
    {
        try
        {
            if (!IsInstalled(exePath)) return;
            using var k = OpenKey(writable: true);
            if (k == null || (k.GetValue("DisplayVersion") as string) == version) return;
            k.SetValue("DisplayVersion", version);
        }
        catch
        {
            // ohne Nachtrag weiter
        }
    }

    internal static bool SameFolder(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a.Trim())),
                                 Path.TrimEndingDirectorySeparator(Path.GetFullPath(b.Trim())), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Der echte Pfad der EXE, falls über eine symbolische Verknüpfung gestartet.</summary>
    public static string RealPath(string exePath)
    {
        try
        {
            var target = new FileInfo(exePath).ResolveLinkTarget(returnFinalTarget: true);
            return target is { Exists: true } ? target.FullName : exePath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return exePath;
        }
    }
}

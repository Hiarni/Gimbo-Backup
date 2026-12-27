using Microsoft.Win32;

namespace GimboBackup.Core.Util;

/// <summary>Installierte Fassung: Eintrag unter „Apps“ aktuell halten und beim Deinstallieren aufräumen; die tragbare (ZIP) hat keinen.</summary>
public static class AppInstall
{
    /// <summary>AppId im Installer (app\installer\GimboBackup.iss). Nie ändern.</summary>
    public const string AppId = "{580A5BD9-9243-4696-B1CD-395281A04487}";

    public const string UninstallArg = "--deinstallieren";

    /// <summary>Auftrag des Deinstallierens an das laufende Gimbo: Läufe abbrechen und ohne Rückfrage beenden.</summary>
    public const string QuitArg = "--beenden-fuer-deinstallation";

    /// <summary>Vom Installer vor einem Update: laufendes Gimbo beenden; Exitcode 0, wenn danach keins mehr läuft, sonst bricht der Installer ab.</summary>
    public const string UpdateQuitArg = "--fuer-update-beenden";

    /// <summary>Vom Installer nach dem Umzug aus einem ungeschützten Ordner, danach der Pfad der alten EXE. Läuft aus der neuen, geschützten EXE; die alte wird nie gestartet, jeder könnte sie ausgetauscht haben.</summary>
    public const string MovedArg = "--umgezogen";

    // was Installer und Updater je in den Programmordner gelegt haben; Fremdes bleibt
    private static readonly string[] OwnFiles = ["Gimbo Backup.exe", "Gimbo Backup.exe.*", ".gimbo-update-*"];
    private static readonly string[] SharedFiles =
    [
        "LICENSE.txt", "LICENSE.txt.*", "THIRD-PARTY-NOTICES.txt", "THIRD-PARTY-NOTICES.txt.*", "wpfgfx_cor3.dll*", "PresentationNative_cor3.dll*", "D3DCompiler_47_cor3.dll*",
        "vcruntime140_cor3.dll*", "PenImc_cor3.dll*", "WebView2Loader.dll*", "unins000.exe", "unins000.dat", "unins000.msg",
    ];

    /// <summary>Alten Programmordner nach dem Umzug leeren: nur eigene Dateien, nie durch eine Verknüpfung hindurch. Liegt dort noch ein anderes Programm, bleibt alles, was auch ihm gehören könnte. Zuletzt den Ordner, falls leer.</summary>
    public static void RemoveMovedFrom(string oldExe, string newExe)
    {
        string? dir = Path.GetDirectoryName(oldExe);
        if (string.IsNullOrEmpty(dir) || !Path.IsPathFullyQualified(oldExe) || SameFolder(dir, Path.GetDirectoryName(newExe))) return;
        if (RedirectionGuard.FinalDirectory(dir) is not { } real || SameFolder(real.Replace(@"\\?\", ""), Path.GetDirectoryName(newExe))) return;
        Remove(dir, real, OwnFiles);
        if (Files(dir, "*.exe").Any(f => !Path.GetFileName(f).Equals("unins000.exe", StringComparison.OrdinalIgnoreCase))) return;
        Remove(dir, real, SharedFiles);
        foreach (var (sub, patterns) in new[] { ("toast", new[] { "*.png", "*.ico" }), (@"runtimes\win-x64\native", ["WebView2Loader.dll*"]) })
        {
            string path = Path.Combine(dir, sub);
            // ein umgelenkter Unterordner gehört nicht uns
            if (RedirectionGuard.FinalDirectory(path) is { } realSub && realSub.Equals(Path.Combine(real, sub), StringComparison.OrdinalIgnoreCase)) Remove(path, realSub, patterns);
            for (string? d = path; d != null && d.Length > dir.Length; d = Path.GetDirectoryName(d)) RemoveIfEmpty(d);
        }
        RemoveIfEmpty(dir);

        static void Remove(string folder, string real, string[] patterns)
        {
            foreach (var f in patterns.SelectMany(p => Files(folder, p))) Automation.ReportFiles.DeleteInside(real, f);
        }
        static string[] Files(string folder, string pattern)
        {
            try { return Directory.GetFiles(folder, pattern); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        }
        static void RemoveIfEmpty(string folder)
        {
            try { Directory.Delete(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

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

    /// <summary>Nach einem Update die Version unter „Apps“ nachziehen (Gimbo läuft erhöht und darf den Eintrag schreiben).</summary>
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

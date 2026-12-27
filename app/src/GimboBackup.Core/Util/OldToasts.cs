using Microsoft.Win32;

namespace GimboBackup.Core.Util;

/// <summary>Entfernt die Anmeldung für Windows-Benachrichtigungen, die Versionen bis 3.0.1 angelegt haben (AppUserModelId, COM-Eintrag, Bilderordner); nur Einträge, die auf diese EXE zeigen.</summary>
public static class OldToasts
{
    public static void Remove(params string?[] exePaths)
    {
        var exes = exePaths.Where(p => !string.IsNullOrEmpty(p)).Select(p => p!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var folder in exes.Select(Path.GetDirectoryName).Append(Jobs.JobStore.UserFolder))
            if (folder != null) RemoveImages(Path.Combine(folder, "toast"));

        using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
        using var ids = classes?.OpenSubKey("AppUserModelId", writable: true);
        if (classes is null || ids is null) return;
        foreach (var id in ids.GetSubKeyNames())
        {
            string? clsid;
            using (var key = ids.OpenSubKey(id)) clsid = key?.GetValue("CustomActivator") as string;
            if (string.IsNullOrEmpty(clsid)) continue;
            using (var server = classes.OpenSubKey($@"CLSID\{clsid}\LocalServer32"))
                if (server?.GetValue(null) is not string command || !exes.Any(exe => IsOurs(command, exe))) continue;
            ids.DeleteSubKeyTree(id, false);
            classes.DeleteSubKeyTree($@"CLSID\{clsid}", false);
            using var settings = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings", writable: true);
            settings?.DeleteSubKeyTree(id, false);
        }
    }

    internal static bool IsOurs(string command, string exePath)
    {
        var text = command.TrimStart().TrimStart('"');
        return command.Contains("-ToastActivated", StringComparison.OrdinalIgnoreCase)
            && text.StartsWith(exePath, StringComparison.OrdinalIgnoreCase)
            && (text.Length == exePath.Length || text[exePath.Length] is '"' or ' ');
    }

    /// <summary>Nur die eigenen Bilder; liegt sonst etwas im Ordner, bleibt er.</summary>
    internal static void RemoveImages(string folder)
    {
        var dir = new DirectoryInfo(folder);
        if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        foreach (var f in dir.GetFiles())
            if (f.Name.StartsWith("symbol-v", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("status-", StringComparison.OrdinalIgnoreCase))
                if (f.Extension.ToLowerInvariant() is ".png" or ".tmp") f.Delete();
        if (!dir.EnumerateFileSystemInfos().Any()) dir.Delete();
    }
}

using Microsoft.Win32;

namespace GimboBackup.Core.Imaging;

/// <summary>Angaben zum laufenden Windows für den Sicherungsstand.</summary>
public static class SystemInfo
{
    /// <summary>„Windows 11 Pro 25H2 (26200.1234)“; leer, wenn nicht lesbar.</summary>
    public static string OsVersion()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (k == null) return Environment.OSVersion.VersionString;
            return Describe(k.GetValue("ProductName") as string, k.GetValue("DisplayVersion") as string,
                k.GetValue("CurrentBuild") as string, k.GetValue("UBR") is int ubr ? ubr : -1);
        }
        catch
        {
            return Environment.OSVersion.VersionString;
        }
    }

    /// <summary>
    /// Baut den Text. Windows 11 meldet in ProductName noch „Windows 10“ (Kompatibilität): ab Build 22000 wird korrigiert.
    /// </summary>
    public static string Describe(string? product, string? displayVersion, string? build, int ubr)
    {
        string name = string.IsNullOrWhiteSpace(product) ? "Windows" : product.Trim();
        if (int.TryParse(build, out int b) && b >= 22000 && name.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
            name = "Windows 11" + name[10..];
        if (!string.IsNullOrWhiteSpace(displayVersion)) name += " " + displayVersion.Trim();
        if (!string.IsNullOrWhiteSpace(build)) name += ubr >= 0 ? $" ({build}.{ubr})" : $" ({build})";
        return name;
    }
}

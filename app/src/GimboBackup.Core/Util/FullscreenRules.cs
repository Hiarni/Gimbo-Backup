namespace GimboBackup.Core.Util;

public static class FullscreenRules
{
    public static readonly IReadOnlySet<string> Harmless = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "mstsc", "msrdc", "msrdcw", "RdClient.Windows", "Windows365", "vmconnect", "RDCMan", "mRemoteNG", "RemoteDesktopManager", "RoyalTS",
        "AnyDesk", "TeamViewer", "rustdesk", "vncviewer", "tvnviewer", "UltraVNC", "nxplayer.bin", "remoting_desktop", "SupRemo",
        "DWRCC", "Splashtop", "strwinclt", "g2mainh",
        "wfica32", "CDViewer", "vmware-view", "vmware-remotemks", "vmware", "vmplayer", "VirtualBoxVM", "VirtualBox",
    };

    public static string Normalize(string? name)
    {
        var s = (name ?? "").Trim().Trim('"', '\'').Trim();
        var slash = s.LastIndexOfAny(['\\', '/']);
        if (slash >= 0) s = s[(slash + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s.Trim();
    }

    public static bool IsIgnored(string? process) => Harmless.Contains(Normalize(process));
}

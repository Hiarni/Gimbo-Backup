using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

namespace GimboBackup.Core.Util;

/// <summary>
/// Meldung aufs Handy: schickt Titel und Text als einfache HTTPS-Nachricht an eine eigene Adresse, z. B. ein ntfy-Thema
/// („https://ntfy.sh/mein-geheimes-thema“) oder einen eigenen Dienst. Fehler werden still verworfen, der Lauf zählt.
/// </summary>
public static class Push
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>https; http nur im eigenen Netz (z. B. ntfy auf dem NAS), sonst gingen Thema und Text lesbar durchs Internet.</summary>
    public static bool Valid(string url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && InOwnNetwork(uri)));

    /// <summary>
    /// Loopback, Heimnetz-Namen (*.local, *.lan, fritz.box, *.home.arpa; .box allein ist seit 2024 öffentlich), private IPv4-Adresse (10/8, 172.16/12, 192.168/16, 169.254/16)
    /// oder IPv6 im eigenen Netz (fc00::/7, fe80::/10).
    /// </summary>
    private static bool InOwnNetwork(Uri uri)
    {
        if (uri.IsLoopback || uri.Host.Equals("fritz.box", StringComparison.OrdinalIgnoreCase)
            || new[] { ".local", ".lan", ".fritz.box", ".home.arpa" }.Any(s => uri.Host.EndsWith(s, StringComparison.OrdinalIgnoreCase))) return true;
        if (!IPAddress.TryParse(uri.DnsSafeHost, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        return b[0] == 10 || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    public static async Task<string?> SendAsync(string url, string title, string text, bool problem)
    {
        if (!Valid(url, out var uri)) return "URL";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };
            // ntfy wertet diese Kopfzeilen aus; andere Dienste ignorieren sie
            req.Headers.TryAddWithoutValidation("Title", Uri.EscapeDataString(title).Length == title.Length ? title : "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(title)) + "?=");
            req.Headers.TryAddWithoutValidation("Tags", problem ? "warning" : "white_check_mark");
            if (problem) req.Headers.TryAddWithoutValidation("Priority", "high");
            using var res = await Http.SendAsync(req);
            return res.IsSuccessStatusCode ? null : ((int)res.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}

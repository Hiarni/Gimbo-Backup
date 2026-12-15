using System.Net.Http;
using System.Text;

namespace GimboBackup.App.Services;

/// <summary>
/// Meldung aufs Handy: schickt Titel und Text als einfache HTTPS-Nachricht an eine eigene Adresse, z. B. ein ntfy-Thema
/// („https://ntfy.sh/mein-geheimes-thema“) oder einen eigenen Dienst. Fehler werden still verworfen, der Lauf zählt.
/// </summary>
public static class Push
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Nur https: über http gingen Thema und Text lesbar durchs Netz.</summary>
    public static bool Valid(string url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri) => Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps;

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

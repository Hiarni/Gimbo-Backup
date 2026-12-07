using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GimboBackup.Core.Util;

/// <summary>Ein gefundenes Update. Stage: Vorabstufe (alpha &lt; beta &lt; rc &lt; fertige Version), wichtig bei gleicher Nummer.
/// LocalFile: Update aus einer lokalen Datei statt eines Downloads (für die Tests von <see cref="AppUpdate.PrepareAsync"/>).</summary>
public sealed record AppRelease(Version Version, string Source, Uri? ZipUrl = null, string? LocalFile = null, string? Sha256 = null, int Stage = AppUpdate.Final)
{
    public string VersionText => Version.ToString(3) + AppUpdate.StageSuffix(Stage);
}

public static partial class AppUpdate
{
    public const string Repo = "Hiarni/Gimbo-Backup";
    public const string ExeName = "Gimbo Backup.exe";
    public const string OldExeName = "GimboBackup.exe";
    public static readonly Uri LatestUrl = new($"https://api.github.com/repos/{Repo}/releases/latest");

    [GeneratedRegex(@"v?(?<v>\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionRx();

    public static Version? ParseVersion(string? text)
    {
        var m = VersionRx().Match(text ?? "");
        return m.Success && Version.TryParse(m.Groups["v"].Value, out var v) ? Norm(v) : null;
    }

    public static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public const int Alpha = 0, Beta = 1, Rc = 2, Final = 3;

    [GeneratedRegex(@"\d+\.\d+(?:\.\d+)?-(?<s>alpha|beta|rc|pre|preview)", RegexOptions.IgnoreCase)]
    private static partial Regex StageRx();

    /// <summary>Vorabstufe aus einem Versionstext ("0.9.1-beta+abc" → Beta); ohne Zusatz die fertige Version.</summary>
    public static int ParseStage(string? text)
    {
        var m = StageRx().Match(text ?? "");
        if (!m.Success) return Final;
        return m.Groups["s"].Value.ToLowerInvariant() switch
        {
            "alpha" => Alpha,
            "beta" => Beta,
            "rc" => Rc,
            _ => Alpha,
        };
    }

    public static string StageSuffix(int stage) => stage switch
    {
        Alpha => "-alpha",
        Beta => "-beta",
        Rc => "-rc",
        _ => "",
    };

    /// <summary>Ist (v, stage) neuer als (current, currentStage)? Bei gleicher Nummer zählt die Stufe: 0.9.1 &gt; 0.9.1-beta &gt; 0.9.1-alpha.</summary>
    public static bool IsNewer(Version v, int stage, Version current, int currentStage)
    {
        int c = Norm(v).CompareTo(Norm(current));
        return c > 0 || (c == 0 && stage > currentStage);
    }

    public static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GimboBackup");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>Alle Releases (auch Vorabversionen wie Alpha/Beta): solange das Programm selbst eine Vorabversion ist, sollen Updates ankommen.</summary>
    public static readonly Uri ReleasesUrl = new($"https://api.github.com/repos/{Repo}/releases?per_page=15");

    /// <summary>So lange darf die Update-Suche dauern; der Client selbst wartet für Downloads bis zu 15 Minuten.</summary>
    public static TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public static async Task<AppRelease?> CheckGitHubAsync(HttpClient http, CancellationToken ct = default, bool includePrerelease = true)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CheckTimeout);
        string json;
        try
        {
            using var resp = await http.GetAsync(includePrerelease ? ReleasesUrl : LatestUrl, limit.Token).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidOperationException(L.T("Auf GitHub ist keine Version abrufbar (Seite nicht öffentlich oder noch kein Release).",
                                                        "No version can be fetched from GitHub (page not public or no release yet)."));
            if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException(RateLimitText(ResetTime(resp)));
            resp.EnsureSuccessStatusCode();
            json = await resp.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(TimeoutText);
        }
        if (!includePrerelease) return ParseGitHub(json);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        return doc.RootElement.EnumerateArray()
            .Select(e => ParseGitHub(e.GetRawText(), allowPrerelease: true))
            .Where(r => r != null)
            .OrderByDescending(r => r!.Version)
            .ThenByDescending(r => r!.Stage)
            .FirstOrDefault();
    }

    private static string TimeoutText => L.T("GitHub antwortet nicht (Zeitüberschreitung).", "GitHub does not respond (timeout).");

    /// <summary>Ab wann GitHub wieder Anfragen annimmt (Kopfzeile X-RateLimit-Reset, Unix-Zeit), in Ortszeit.</summary>
    private static DateTime? ResetTime(HttpResponseMessage resp)
    {
        if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(values.FirstOrDefault(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var unix)
            && unix > 0 && unix < 253402300799)
            return DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
        return null;
    }

    private static string RateLimitText(DateTime? reset) => reset is { } r
        ? L.T($"GitHub-Abfragegrenze erreicht, bitte ab {r.ToString("HH:mm", L.Culture)} Uhr erneut versuchen.",
              $"GitHub request limit reached, please try again after {r.ToString("HH:mm", L.Culture)}.")
        : L.T("GitHub-Abfragegrenze erreicht, bitte in einer Stunde erneut versuchen.",
              "GitHub request limit reached, please try again in an hour.");

    /// <summary>Verständliche, zweisprachige Meldung für Fehler bei Update-Suche und Download statt der englischen .NET-Texte.
    /// ct: das Abbruch-Token des Aufrufers; ein Abbruch durch den Nutzer gilt nicht als Zeitüberschreitung.</summary>
    public static string Describe(Exception ex, CancellationToken ct = default)
    {
        if (ex is AggregateException { InnerExceptions.Count: 1 } agg) ex = agg.InnerExceptions[0];
        return ex switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => RateLimitText(null),
            HttpRequestException { StatusCode: { } code } => L.T($"GitHub meldet Fehler {(int)code}.", $"GitHub reports error {(int)code}."),
            HttpRequestException => L.T("Keine Verbindung zu GitHub. Bitte Internetverbindung prüfen.", "No connection to GitHub. Please check the internet connection."),
            TimeoutException => TimeoutText,
            OperationCanceledException when !ct.IsCancellationRequested => TimeoutText,
            _ => ex.Message,
        };
    }

    public static AppRelease? ParseGitHub(string json, bool allowPrerelease = false)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (!allowPrerelease && root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
        string? tagName = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null;
        var version = ParseVersion(tagName);
        if (version is null || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
            var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) continue;
            var digest = a.TryGetProperty("digest", out var g) ? g.GetString() : null;
            var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
            return new AppRelease(version, "GitHub", ZipUrl: uri, Sha256: sha, Stage: ParseStage(tagName));
        }
        return null;
    }

    public static Version? ExeVersion(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            return ParseVersion(info.ProductVersion) ?? ParseVersion(info.FileVersion);
        }
        catch
        {
            return null;
        }
    }

    public static AppRelease? NewerThan(Version current, params AppRelease?[] found) => NewerThan(current, Final, found);

    public static AppRelease? NewerThan(Version current, int currentStage, params AppRelease?[] found) =>
        found.Where(r => r is not null && IsNewer(r.Version, r.Stage, current, currentStage))
             .OrderByDescending(r => r!.Version).ThenByDescending(r => r!.Stage).FirstOrDefault();

    public static async Task<string> PrepareAsync(HttpClient? http, AppRelease release, string exePath, IProgress<double>? progress = null, CancellationToken ct = default, IProgress<string>? detail = null)
    {
        var dir = Path.GetDirectoryName(exePath)!;
        var newExe = exePath + ".new";
        var ext = release.ZipUrl is { } z && !z.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ".exe" : ".zip";
        var download = Path.Combine(dir, $".gimbo-update-{Guid.NewGuid().ToString("N")[..6]}{ext}");
        try
        {
            string source;
            if (release.LocalFile is { } local)
            {
                source = local;
            }
            else if (release.ZipUrl is { } url && http is not null)
            {
                await Download.DownloadAsync(http, url, download, st =>
                {
                    if (st.Fraction >= 0) progress?.Report(Math.Min(0.9, st.Fraction * 0.9));
                    detail?.Report(st.Text);
                }, ct: ct).ConfigureAwait(false);
                source = download;
            }
            else
            {
                throw new InvalidOperationException(L.T("Keine Quelle für das Update.", "No source for the update."));
            }

            // Aus dem Netz nur mit Prüfsumme (GitHub nennt sie zu jeder Datei): ohne sie ließe sich eine abgebrochene oder
            // veränderte Datei nicht erkennen. Lokale Datei: liegt neben der ZIP eine Prüfsumme (.sha256), muss sie passen.
            // Fehlt sie dort, entscheidet die Versionsprüfung unten.
            if (release.LocalFile == null && release.Sha256 is not { Length: 64 })
                throw new InvalidOperationException(L.T("Zum Update fehlt die Prüfsumme, es lässt sich nicht sicher prüfen. Es wurde nichts geändert.",
                                                        "The update has no checksum, so it cannot be verified. Nothing was changed."));
            if ((release.Sha256 ?? (release.LocalFile is { } lf ? SidecarSha256(lf) : null)) is { Length: 64 } expected)
            {
                string actual;
                await using (var fs = File.OpenRead(source)) actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
                if (actual != expected)
                    throw new InvalidOperationException(L.T("Das heruntergeladene Update ist beschädigt (Prüfsumme stimmt nicht). Es wurde nichts geändert.",
                                                            "The downloaded update is damaged (checksum mismatch). Nothing was changed."));
            }

            DeleteFile(newExe);
            if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(source);
                // Nur das Programm selbst; eine beliebige andere .exe im Paket (z. B. tools/vc_redist.exe) wäre das falsche.
                var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                            ?? zip.Entries.FirstOrDefault(e => e.Name.Equals(OldExeName, StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidOperationException(L.T("Im Update fehlt das Programm.", "The update does not contain the program."));
                entry.ExtractToFile(newExe);
            }
            else
            {
                File.Copy(source, newExe);
            }
            // Eine schreibgeschützte Quelle vererbt das Attribut; als EXE ließe sie sich beim nächsten Update nicht mehr löschen.
            ClearReadOnly(newExe);

            CheckExe(newExe);
            var got = ExeVersion(newExe);
            if (got is null || got < Norm(release.Version))
                throw new InvalidOperationException(L.T($"Das Update hat nicht die erwartete Version {release.VersionText} (gefunden: {got?.ToString(3) ?? "keine"}). Es wurde nichts geändert.",
                                                        $"The update does not have the expected version {release.VersionText} (found: {got?.ToString(3) ?? "none"}). Nothing was changed."));
            progress?.Report(1);
            return newExe;
        }
        catch
        {
            try { DeleteFile(newExe); } catch { }
            throw;
        }
        finally
        {
            try { DeleteFile(download); } catch { }
        }
    }

    /// <summary>Prüfsumme aus „&lt;Datei&gt;.sha256“ oder „&lt;Name&gt;.sha256“ neben der Datei (erstes Wort aus 64 Hex-Zeichen).
    /// null, wenn keine solche Datei daneben liegt; liegt eine da, die keine Prüfsumme enthält, gilt das Update als beschädigt.</summary>
    public static string? SidecarSha256(string file)
    {
        foreach (var side in new[] { file + ".sha256", Path.ChangeExtension(file, ".sha256") })
        {
            if (!File.Exists(side)) continue;
            var hash = File.ReadAllText(side).Split([' ', '\t', '\r', '\n', '*'], StringSplitOptions.RemoveEmptyEntries)
                           .FirstOrDefault(w => w.Length == 64 && w.All(char.IsAsciiHexDigit));
            return hash?.ToLowerInvariant()
                   ?? throw new InvalidOperationException(L.T($"Die Prüfsummendatei {Path.GetFileName(side)} enthält keine Prüfsumme. Es wurde nichts geändert.",
                                                             $"The checksum file {Path.GetFileName(side)} contains no checksum. Nothing was changed."));
        }
        return null;
    }

    private static void ClearReadOnly(string file)
    {
        try
        {
            var a = File.GetAttributes(file);
            if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, a & ~FileAttributes.ReadOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Löscht auch schreibgeschützte Dateien (sonst bliebe z. B. eine .exe.old liegen, und jedes weitere Update scheiterte).</summary>
    private static void DeleteFile(string file)
    {
        if (!File.Exists(file)) return;
        ClearReadOnly(file);
        File.Delete(file);
    }

    public static void CheckExe(string file)
    {
        var fi = new FileInfo(file);
        if (!fi.Exists || fi.Length < 1_000_000)
            throw new InvalidOperationException(L.T("Das Update ist unvollständig.", "The update is incomplete."));
        using var fs = fi.OpenRead();
        if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z')
            throw new InvalidOperationException(L.T("Das Update ist kein Windows-Programm.", "The update is not a Windows program."));
    }

    public static void Swap(string exePath, string newExe)
    {
        var old = exePath + ".old";
        MoveAsideOld(old);
        File.Move(exePath, old);
        try
        {
            File.Move(newExe, exePath);
        }
        catch
        {
            File.Move(old, exePath);
            throw;
        }
    }

    /// <summary>Eine liegen gebliebene .old wegräumen. Lässt sie sich nicht löschen (z. B. läuft die alte Version noch oder ein
    /// Virenscanner hält sie), wird sie auf einen eindeutigen Namen umbenannt, denn eine laufende EXE lässt sich umbenennen.
    /// Sonst scheiterte jedes weitere Update an ihr. <see cref="CleanupOld"/> räumt solche Reste später weg.</summary>
    private static void MoveAsideOld(string old)
    {
        try
        {
            DeleteFile(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            File.Move(old, old + "." + Guid.NewGuid().ToString("N")[..6]);
        }
    }

    /// <summary>Macht <see cref="Swap"/> rückgängig: die neue Datei wird wieder zu .new, die alte (laufende) wieder zur EXE.
    /// Scheitert der zweite Schritt, kommt die neue Datei zurück an den Platz der EXE, damit nie gar keine EXE dasteht;
    /// die Ausnahme wird danach weitergereicht (Zustand dann wie nach <see cref="Swap"/>).</summary>
    public static void Unswap(string exePath)
    {
        var old = exePath + ".old";
        if (!File.Exists(old)) return;
        var newExe = exePath + ".new";
        DeleteFile(newExe);
        File.Move(exePath, newExe);
        try
        {
            MoveWithRetry(old, exePath);
        }
        catch
        {
            // Ohne diese Rücknahme fehlte die EXE, und nach dem Beenden startete nichts mehr.
            try { MoveWithRetry(newExe, exePath); } catch { }
            throw;
        }
        try { DeleteFile(newExe); } catch { }
    }

    private static void MoveWithRetry(string from, string to, int attempts = 4)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                File.Move(from, to);
                return;
            }
            catch (Exception ex) when (i < attempts && ex is IOException or UnauthorizedAccessException)
            {
                // Virenscanner oder Explorer halten die Datei oft nur kurz fest.
                Thread.Sleep(150 * i);
            }
        }
    }

    public static void CleanupOld(string exePath)
    {
        foreach (var f in new[] { exePath + ".old", exePath + ".new" })
        {
            try { DeleteFile(f); } catch { }
        }
        // Reste abgebrochener Downloads (Absturz, Beenden während des Ladens). Eine gerade geschriebene Datei ist gesperrt und bleibt.
        try
        {
            // dazu umbenannte alte Versionen („<exe>.old.xxxxxx“, siehe Swap), die damals noch gesperrt waren
            if (Path.GetDirectoryName(exePath) is { Length: > 0 } dir && Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, ".gimbo-update-*").Concat(Directory.GetFiles(dir, ".gimbo-schreibtest-*"))
                                           .Concat(Directory.GetFiles(dir, Path.GetFileName(exePath) + ".old.*")))
                {
                    try { DeleteFile(f); } catch { }
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static bool CanWrite(string exePath)
    {
        try
        {
            var test = Path.Combine(Path.GetDirectoryName(exePath)!, $".gimbo-schreibtest-{Guid.NewGuid().ToString("N")[..6]}");
            File.WriteAllText(test, "");
            File.Delete(test);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GimboBackup.Core.Util;

/// <summary>Stage: Vorabstufe samt Nummer (alpha &lt; beta.1 &lt; beta.2 &lt; rc &lt; fertig), zählt bei gleicher Nummer. Unsigned: ohne gültige Gimbo-Signatur, wird nicht installiert.</summary>
public sealed record AppRelease(Version Version, Uri? ZipUrl = null, string? Sha256 = null, int Stage = AppUpdate.Final, bool Unsigned = false, string? Notes = null)
{
    public string VersionText => Version.ToString(3) + AppUpdate.StageSuffix(Stage);
}

public static partial class AppUpdate
{
    public const string Repo = "Hiarni/Gimbo-Backup";
    public const string ExeName = "Gimbo Backup.exe";
    public const string OldExeName = "GimboBackup.exe";

    /// <summary>Öffentlicher Gimbo-Release-Schlüssel (ECDSA P-256); der private bleibt beim Entwickler, ein übernommenes GitHub-Konto allein kann so kein Update verteilen.</summary>
    private const string ReleasePublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEY17IkfehibhVpfmGC4h0kt1b6QXaCzVynZzdr0Ibz7iSvvnkT+8VSGMuR5zUBccxXTsyIMCxtP+lw90BXVDVWg==";

    public static string UnsignedText => L.T("Dieses Update hat keine gültige Gimbo-Signatur und wird darum nicht installiert. Es wurde nichts geändert.",
                                             "This update has no valid Gimbo signature and is therefore not installed. Nothing was changed.");

    [GeneratedRegex(@"v?(?<v>\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionRx();

    public static Version? ParseVersion(string? text)
    {
        var m = VersionRx().Match(text ?? "");
        return m.Success && Version.TryParse(m.Groups["v"].Value, out var v) ? Norm(v) : null;
    }

    public static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Stufen in Tausendern, dazu die Nummer der Vorabversion (beta.2 = Beta + 2).</summary>
    public const int Alpha = 0, Beta = 1000, Rc = 2000, Final = 3000;

    [GeneratedRegex(@"\d+\.\d+(?:\.\d+)?-(?<s>alpha|beta|rc|preview|pre)(?:\.?(?<n>\d{1,3}))?", RegexOptions.IgnoreCase)]
    private static partial Regex StageRx();

    /// <summary>Vorabstufe aus einem Versionstext ("0.9.1-beta.2+abc" → Beta + 2); ohne Zusatz die fertige Version.</summary>
    public static int ParseStage(string? text)
    {
        var m = StageRx().Match(text ?? "");
        if (!m.Success) return Final;
        int n = m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        return n + m.Groups["s"].Value.ToLowerInvariant() switch
        {
            "beta" => Beta,
            "rc" => Rc,
            _ => Alpha,
        };
    }

    public static string StageSuffix(int stage) => stage >= Final ? "" : (stage / Beta) switch
    {
        0 => "-alpha",
        1 => "-beta",
        _ => "-rc",
    } + (stage % Beta > 0 ? "." + (stage % Beta) : "");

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

    /// <summary>Die letzten Releases, auch Vorabversionen (Alpha/Beta kommen nur an, solange das Programm selbst eine ist).</summary>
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
            using var resp = await http.GetAsync(ReleasesUrl, limit.Token).ConfigureAwait(false);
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
        return PickRelease(json, includePrerelease);
    }

    /// <summary>Neuestes signiertes Release; ein unsigniertes nur, wenn keines signiert ist (sonst verdeckte eines ohne Signatur das letzte gute).</summary>
    internal static AppRelease? PickRelease(string json, bool includePrerelease, string? publicKey = null)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        var all = doc.RootElement.EnumerateArray()
            .Select(e => ParseGitHub(e.GetRawText(), includePrerelease, publicKey))
            .OfType<AppRelease>()
            .OrderByDescending(r => r.Version)
            .ThenByDescending(r => r.Stage)
            .ToList();
        return all.FirstOrDefault(r => !r.Unsigned) ?? all.FirstOrDefault();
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

    /// <summary>Verständliche, zweisprachige Meldung statt der englischen .NET-Texte; ein Abbruch über ct gilt nicht als Zeitüberschreitung.</summary>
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

    /// <summary>publicKey: nur für Tests, sonst der eingebaute Gimbo-Schlüssel.</summary>
    public static AppRelease? ParseGitHub(string json, bool allowPrerelease = false, string? publicKey = null)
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
            // Die Prüfsumme zählt nur mit Signatur darüber, und nur für ein Paket genau dieser Version (kein altes, signiertes Paket)
            var notes = root.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
            bool signed = sha is not null && name.Equals($"Gimbo-Backup-{tagName}.zip", StringComparison.OrdinalIgnoreCase)
                          && IsSigned(notes, name, sha, publicKey ?? ReleasePublicKey);
            return new AppRelease(version, ZipUrl: uri, Sha256: signed ? sha : null, Stage: ParseStage(tagName), Unsigned: !signed, Notes: notes);
        }
        return null;
    }

    /// <summary>Die Notizen enden mit einem unsichtbaren Block, je Paket „&lt;Name&gt; &lt;Signatur base64&gt;“, signiert über „&lt;Name&gt;\n&lt;sha256 klein&gt;“.</summary>
    internal static bool IsSigned(string? notes, string assetName, string sha256, string publicKey)
    {
        if (string.IsNullOrEmpty(notes)) return false;
        var m = Regex.Match(notes, $@"^{Regex.Escape(assetName)} ([A-Za-z0-9+/]+={{0,2}})\s*$", RegexOptions.Multiline);
        if (!m.Success) return false;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return key.VerifyData(System.Text.Encoding.UTF8.GetBytes($"{assetName}\n{sha256.ToLowerInvariant()}"),
                                  Convert.FromBase64String(m.Groups[1].Value), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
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

    public static AppRelease? NewerThan(Version current, int currentStage, params AppRelease?[] found) =>
        found.Where(r => r is not null && IsNewer(r.Version, r.Stage, current, currentStage))
             .OrderByDescending(r => r!.Version).ThenByDescending(r => r!.Stage).FirstOrDefault();

    /// <summary>Lädt das Paket, prüft die Prüfsumme und legt jede Datei als „&lt;Ziel&gt;.new“ neben ihr Ziel; Rückgabe: die Ziele, die EXE zuerst.</summary>
    public static async Task<string[]> PrepareAsync(HttpClient? http, AppRelease release, string exePath, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(exePath)!;
        var inside = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar;
        var files = new List<string>();
        var download = Path.Combine(dir, $".gimbo-update-{Guid.NewGuid().ToString("N")[..6]}.zip");
        if (release.Unsigned) throw new InvalidOperationException(UnsignedText);
        try
        {
            if (release.ZipUrl is not { } url || http is null)
                throw new InvalidOperationException(L.T("Keine Quelle für das Update.", "No source for the update."));
            await Download.DownloadAsync(http, url, download, st =>
            {
                if (st.Fraction >= 0) progress?.Report(Math.Min(0.9, st.Fraction * 0.9));
            }, ct: ct).ConfigureAwait(false);

            // Nur mit Prüfsumme (GitHub nennt sie zu jeder Datei): ohne sie ließe sich eine abgebrochene oder veränderte Datei nicht erkennen
            if (release.Sha256 is not { Length: 64 } expected)
                throw new InvalidOperationException(L.T("Zum Update fehlt die Prüfsumme, es lässt sich nicht sicher prüfen. Es wurde nichts geändert.",
                                                        "The update has no checksum, so it cannot be verified. Nothing was changed."));
            string actual;
            await using (var fs = File.OpenRead(download)) actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (actual != expected)
                throw new InvalidOperationException(L.T("Das heruntergeladene Update ist beschädigt (Prüfsumme stimmt nicht). Es wurde nichts geändert.",
                                                        "The downloaded update is damaged (checksum mismatch). Nothing was changed."));

            using (var zip = ZipFile.OpenRead(download))
            {
                // Nur das Programm selbst; eine beliebige andere .exe im Paket (z. B. tools/vc_redist.exe) wäre das falsche.
                var exe = zip.Entries.FirstOrDefault(e => e.Name.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                          ?? zip.Entries.FirstOrDefault(e => e.Name.Equals(OldExeName, StringComparison.OrdinalIgnoreCase))
                          ?? throw new InvalidOperationException(L.T("Im Update fehlt das Programm.", "The update does not contain the program."));
                // die übrigen Dateien aus dem Ordner der EXE im Paket (samt Unterordnern) gehören neben die EXE
                // shortcut: eine DLL, die das neue Paket nicht mehr hat, bleibt liegen (jede Version bringt alle sechs mit, beim
                // Deinstallieren räumt das Setup sie namentlich weg); wegräumen, sobald ein Release eine davon streicht oder verschiebt
                var root = exe.FullName[..^exe.Name.Length];
                foreach (var e in zip.Entries.Where(e => e != exe).Prepend(exe))
                {
                    if (e.Name.Length == 0 || !e.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    var target = e == exe ? exePath : Path.GetFullPath(Path.Combine(dir, e.FullName[root.Length..]));
                    // nichts außerhalb des Programmordners (etwa „..\“ im Paket) und nichts über die EXE
                    if (!target.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(L.T("Das Update enthält eine ungültige Datei. Es wurde nichts geändert.", "The update contains an invalid file. Nothing was changed."));
                    if (files.Contains(target, StringComparer.OrdinalIgnoreCase)) continue;
                    files.Add(target);
                    DeleteFile(target + ".new");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    e.ExtractToFile(target + ".new");
                    // Eine schreibgeschützte Quelle vererbt das Attribut; die Datei ließe sich beim nächsten Update nicht mehr löschen.
                    ClearReadOnly(target + ".new");
                }
            }

            var newExe = exePath + ".new";
            CheckExe(newExe);
            var got = ExeVersion(newExe);
            if (got is null || got < Norm(release.Version))
                throw new InvalidOperationException(L.T($"Das Update hat nicht die erwartete Version {release.VersionText} (gefunden: {got?.ToString(3) ?? "keine"}). Es wurde nichts geändert.",
                                                        $"The update does not have the expected version {release.VersionText} (found: {got?.ToString(3) ?? "none"}). Nothing was changed."));
            progress?.Report(1);
            return [.. files];
        }
        catch
        {
            Discard(files);
            throw;
        }
        finally
        {
            try { DeleteFile(download); } catch { }
        }
    }

    /// <summary>Bereitgelegte Dateien eines nicht eingespielten Updates wegräumen.</summary>
    public static void Discard(IEnumerable<string> files)
    {
        foreach (var f in files)
            try { DeleteFile(f + ".new"); } catch { }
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

    /// <summary>Die bisherige Datei wird zu „.old“ (geladene DLLs und die laufende EXE lassen sich umbenennen, nicht überschreiben), die neue nimmt ihren Platz ein; scheitert eine, kommen alle bisherigen zurück.</summary>
    public static void Swap(IReadOnlyList<string> files)
    {
        var done = new List<string>();
        try
        {
            foreach (var f in files)
            {
                MoveAsideOld(f + ".old");
                done.Add(f);
                // ein Virenscanner prüft die frische .new oft gerade: kurz warten statt das ganze Update zurückzunehmen
                if (File.Exists(f)) MoveWithRetry(f, f + ".old");
                MoveWithRetry(f + ".new", f);
            }
        }
        catch
        {
            try { Unswap(done); } catch { }
            Discard(files);
            throw;
        }
    }

    /// <summary>Lässt sich eine .old nicht löschen (alte Version läuft noch, Virenscanner), wird sie eindeutig umbenannt, sonst scheiterte jedes weitere Update an ihr.</summary>
    private static void MoveAsideOld(string old)
    {
        try
        {
            DeleteFile(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MoveWithRetry(old, old + "." + Guid.NewGuid().ToString("N")[..6]);
        }
    }

    /// <summary>Scheitert das Zurücknehmen, kommt die neue Datei an ihren Platz, damit nie gar keine EXE dasteht; die erste Ausnahme folgt nach den übrigen Dateien.</summary>
    public static void Unswap(IReadOnlyList<string> files)
    {
        Exception? first = null;
        foreach (var f in files.Reverse())
        {
            var old = f + ".old";
            var newFile = f + ".new";
            try
            {
                if (!File.Exists(f))
                {
                    // Tausch mittendrin gescheitert: die alte steht noch als .old
                    if (File.Exists(old)) MoveWithRetry(old, f);
                    continue;
                }
                if (File.Exists(newFile)) continue; // noch nicht getauscht
                MoveWithRetry(f, newFile);
                if (File.Exists(old))
                    try
                    {
                        MoveWithRetry(old, f);
                    }
                    catch
                    {
                        // Ohne diese Rücknahme fehlte die Datei, und nach dem Beenden startete nichts mehr.
                        try { MoveWithRetry(newFile, f); } catch { }
                        throw;
                    }
                try { DeleteFile(newFile); } catch { }
            }
            catch (Exception ex)
            {
                first ??= ex;
            }
        }
        if (first != null) throw first;
    }

    private static void MoveWithRetry(string from, string to, int attempts = 5)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                File.Move(from, to);
                return;
            }
            catch (Exception ex) when (i < attempts && ex is (IOException and not FileNotFoundException) or UnauthorizedAccessException)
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
            {
                foreach (var f in Directory.GetFiles(dir, ".gimbo-update-*").Concat(Directory.GetFiles(dir, ".gimbo-schreibtest-*"))
                                           .Concat(Directory.GetFiles(dir, Path.GetFileName(exePath) + ".old.*")))
                {
                    try { DeleteFile(f); } catch { }
                }
                // Reste nur zu einer DLL oder einem unserer Lizenztexte, die es gibt: der Ordner einer tragbaren Kopie kann fremde Dateien enthalten
                var sub = Path.Combine(dir, "runtimes");
                foreach (var f in Directory.GetFiles(dir).Concat(Directory.Exists(sub) ? Directory.GetFiles(sub, "*", SearchOption.AllDirectories) : []))
                    if (LeftoverOf(f) is { } own && File.Exists(own) && (own.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        || Path.GetFileName(own).ToUpperInvariant() is "LICENSE.TXT" or "THIRD-PARTY-NOTICES.TXT"))
                        try { DeleteFile(f); } catch { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Zu welcher Datei gehört ein Rest „x.old“, „x.new“ oder „x.old.xxxxxx“ eines Updates? Sonst null.</summary>
    internal static string? LeftoverOf(string file) =>
        file.EndsWith(".old", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".new", StringComparison.OrdinalIgnoreCase) ? file[..^4]
        : LeftoverRx().Match(file) is { Success: true } m ? file[..m.Index] : null;

    [GeneratedRegex(@"\.old\.[0-9a-f]{6}$", RegexOptions.IgnoreCase)]
    private static partial Regex LeftoverRx();

    /// <summary>Läuft dieselbe EXE in einer anderen angemeldeten Sitzung? Dann nicht tauschen: sie lädt Programmteile später unter ihrem Pfad nach und bekäme die der neuen Fassung.</summary>
    public static bool UsedInOtherSession(string exe)
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        bool used = false;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            using (p)
                try { used |= p.SessionId != me.SessionId && string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { } // eben beendet
        return used;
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

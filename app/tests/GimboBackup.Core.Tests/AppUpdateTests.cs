using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class AppUpdateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gimbo-update-tests-" + Guid.NewGuid().ToString("N")[..10]);

    public AppUpdateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class ZipServer(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    private static byte[] Zip(params string[] entryNames)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in entryNames)
            {
                using var w = zip.CreateEntry(name).Open();
                w.Write("MZ"u8);
            }
        return ms.ToArray();
    }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private async Task<string> Refused(byte[] zip, string? sha)
    {
        using var http = new HttpClient(new ZipServer(zip));
        var release = new AppRelease(new Version(9, 0, 0), new Uri("https://example.invalid/update.zip"), sha);
        string exe = Path.Combine(_dir, AppUpdate.ExeName);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AppUpdate.PrepareAsync(http, release, exe));
        // nichts liegen geblieben: weder neue EXE noch Download
        Assert.Empty(Directory.GetFiles(_dir));
        return ex.Message;
    }

    [Fact]
    public async Task MissingDigest_IsRefused()
    {
        var zip = Zip(AppUpdate.ExeName);
        Assert.Contains(L.T("fehlt die Prüfsumme", "has no checksum"), await Refused(zip, null));
    }

    [Fact]
    public async Task WrongHash_IsRefused()
    {
        var zip = Zip(AppUpdate.ExeName);
        Assert.Contains(L.T("Prüfsumme stimmt nicht", "checksum mismatch"), await Refused(zip, new string('0', 64)));
    }

    [Fact]
    public async Task ZipWithoutProgram_IsRefused()
    {
        // eine andere EXE im Paket ist nicht das Programm
        var zip = Zip("tools/vc_redist.exe");
        Assert.Contains(L.T("fehlt das Programm", "does not contain the program"), await Refused(zip, Sha(zip)));
    }

    [Fact]
    public async Task ZipWithFileOutsideTheProgramFolder_IsRefused()
    {
        // „..\“ im Paket schriebe neben den Programmordner; auch die schon bereitgelegte EXE bleibt nicht liegen
        var zip = Zip(AppUpdate.ExeName, "../boese.dll");
        Assert.Contains(L.T("ungültige Datei", "invalid file"), await Refused(zip, Sha(zip)));
        // ausgepackt würde als „.new“ neben dem Ziel
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_dir)!, "boese.dll.new")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_dir)!, "boese.dll")));
    }

    private string Put(string rel, string text)
    {
        var f = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, text);
        return f;
    }

    [Fact]
    public void Swap_ReplacesAllFilesAndUnswapRestoresThem()
    {
        var exe = Put(AppUpdate.ExeName, "alt");
        var dll = Put("wpfgfx_cor3.dll", "alt");
        var added = Path.Combine(_dir, "runtimes", "win-x64", "native", "WebView2Loader.dll");
        foreach (var f in new[] { exe, dll, added }) Put(f + ".new", "neu");
        string[] files = [exe, dll, added];

        AppUpdate.Swap(files);
        Assert.All(files, f => Assert.Equal("neu", File.ReadAllText(f)));
        Assert.Equal("alt", File.ReadAllText(dll + ".old"));

        AppUpdate.Unswap(files);
        Assert.Equal("alt", File.ReadAllText(exe));
        Assert.Equal("alt", File.ReadAllText(dll));
        // neu hinzugekommen: wieder weg, ebenso alle .old und .new
        Assert.False(File.Exists(added));
        Assert.DoesNotContain(Directory.GetFiles(_dir, "*", SearchOption.AllDirectories), f => f.EndsWith(".old") || f.EndsWith(".new"));
    }

    [Fact]
    public void Swap_FailingMidway_PutsEverythingBack()
    {
        var exe = Put(AppUpdate.ExeName, "alt");
        var dll = Put("wpfgfx_cor3.dll", "alt");
        Put(exe + ".new", "neu");
        // zur DLL fehlt die neue Datei: der Tausch scheitert nach der EXE
        Assert.ThrowsAny<IOException>(() => AppUpdate.Swap([exe, dll]));
        Assert.Equal("alt", File.ReadAllText(exe));
        Assert.Equal("alt", File.ReadAllText(dll));
        Assert.Equal([exe, dll], Directory.GetFiles(_dir).Order());
    }

    [Fact]
    public void Swap_WaitsForABrieflyLockedFile()
    {
        var exe = Put(AppUpdate.ExeName, "alt");
        var dll = Put("wpfgfx_cor3.dll", "alt");
        Put(exe + ".new", "neu");
        Put(dll + ".new", "neu");
        // wie ein Virenscanner, der die frische Datei kurz offen hält
        var scan = ReleaseLater(dll + ".new");
        AppUpdate.Swap([exe, dll]);
        scan.Join();
        Assert.Equal("neu", File.ReadAllText(exe));
        Assert.Equal("neu", File.ReadAllText(dll));
    }

    [Fact]
    public void Unswap_WaitsForABrieflyLockedFile()
    {
        var exe = Put(AppUpdate.ExeName, "alt");
        Put(exe + ".new", "neu");
        AppUpdate.Swap([exe]);
        var scan = ReleaseLater(exe);
        AppUpdate.Unswap([exe]);
        scan.Join();
        Assert.Equal("alt", File.ReadAllText(exe));
        Assert.False(File.Exists(exe + ".new"));
    }

    /// <summary>Eigener Thread statt Thread-Pool-Timer: parallel laufende Tests können den Pool so auslasten, dass der Timer erst nach allen Wiederholungen feuert.</summary>
    private static Thread ReleaseLater(string file)
    {
        var scan = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var t = new Thread(() =>
        {
            Thread.Sleep(200);
            scan.Dispose();
        }) { IsBackground = true };
        t.Start();
        return t;
    }

    [Fact]
    public void CleanupOld_RemovesOnlyLeftoversOfExistingDlls()
    {
        var exe = Put(AppUpdate.ExeName, "x");
        Put("a.dll", "x");
        Put("LICENSE.txt", "x");
        Put("THIRD-PARTY-NOTICES.txt", "x");
        var gone = new[] { Put("a.dll.old", "x"), Put("a.dll.new", "x"), Put("a.dll.old.0a1b2c", "x"), Put(AppUpdate.ExeName + ".old", "x"),
            Put("LICENSE.txt.old", "x"), Put("THIRD-PARTY-NOTICES.txt.old", "x") };
        // fremde Dateien einer tragbaren Kopie bleiben
        var kept = new[] { Put("notiz.txt.old", "x"), Put("b.dll.new", "x"), Put("a.dll.old.zzz", "x") };
        AppUpdate.CleanupOld(exe);
        Assert.All(gone, f => Assert.False(File.Exists(f), f));
        Assert.All(kept, f => Assert.True(File.Exists(f), f));
    }

    private static bool Newer(string a, string b) =>
        AppUpdate.IsNewer(AppUpdate.ParseVersion(a)!, AppUpdate.ParseStage(a), AppUpdate.ParseVersion(b)!, AppUpdate.ParseStage(b));

    [Fact]
    public void Versions_CompareNumericallyAndByStageNumber()
    {
        Assert.True(Newer("v1.1.16", "1.1.9"));
        Assert.False(Newer("1.1.9", "1.1.16"));
        Assert.True(Newer("1.2.0-beta.2", "1.2.0-beta.1"));
        Assert.False(Newer("1.2.0-beta.1", "1.2.0-beta.2"));
        Assert.False(Newer("1.2.0-beta.1", "1.2.0-beta.1"));
        Assert.True(Newer("1.2.0-beta", "1.2.0-alpha.9"));
        Assert.True(Newer("1.2.0", "1.2.0-rc.3"));
        Assert.Equal("1.2.0-beta.2", new AppRelease(new Version(1, 2, 0), Stage: AppUpdate.ParseStage("v1.2.0-beta.2")).VersionText);
        Assert.Equal("1.2.0", new AppRelease(new Version(1, 2, 0)).VersionText);
    }

    [Fact]
    public void ParseGitHub_IgnoresDraftsAndPicksNewest()
    {
        static string Rel(string tag, bool draft = false, bool pre = false) =>
            $$"""{"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(pre ? "true" : "false")}},"assets":[{"name":"Gimbo-Backup-{{tag}}.zip","browser_download_url":"https://example.invalid/{{tag}}.zip"}]}""";
        Assert.Null(AppUpdate.ParseGitHub(Rel("v9.0.0", draft: true), allowPrerelease: true));
        Assert.Null(AppUpdate.ParseGitHub(Rel("v1.2.0-beta.1", pre: true)));
        var found = new[] { Rel("v1.1.9"), Rel("v1.1.16"), Rel("v1.2.0-beta.2", pre: true), Rel("v1.2.0-beta.1", pre: true), Rel("v9.0.0", draft: true) }
            .Select(j => AppUpdate.ParseGitHub(j, allowPrerelease: true)).ToArray();
        Assert.Equal("1.2.0-beta.2", AppUpdate.NewerThan(new Version(1, 1, 16), AppUpdate.Final, found)!.VersionText);
        Assert.Equal("1.1.16", AppUpdate.NewerThan(new Version(1, 1, 9), AppUpdate.Final, found.Where(r => r?.Stage == AppUpdate.Final).ToArray())!.VersionText);
        Assert.Null(AppUpdate.NewerThan(new Version(1, 2, 0), AppUpdate.Beta + 2, found));
    }

    [Fact]
    public async Task ParseGitHub_AcceptsOnlyAPackageSignedWithTheGimboKey()
    {
        using var mine = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pub = Convert.ToBase64String(mine.ExportSubjectPublicKeyInfo());
        const string sha = "ab12000000000000000000000000000000000000000000000000000000000000";
        static string Sig(ECDsa k, string name, string hash) =>
            Convert.ToBase64String(k.SignData(System.Text.Encoding.UTF8.GetBytes($"{name}\n{hash}"), HashAlgorithmName.SHA256));
        static string Rel(string tag, string asset, string hash, string? sigLine) =>
            System.Text.Json.JsonSerializer.Serialize(new
            {
                tag_name = tag,
                body = "Notizen\n\n<!-- gimbo-signature\n" + sigLine + "\n-->\n",
                assets = new[] { new { name = asset, browser_download_url = "https://example.invalid/" + asset, digest = "sha256:" + hash } },
            });
        AppRelease? Parse(string json) => AppUpdate.ParseGitHub(json, publicKey: pub);

        const string zip = "Gimbo-Backup-v9.0.0.zip";
        var ok = Parse(Rel("v9.0.0", zip, sha, $"{zip} {Sig(mine, zip, sha)}"))!;
        Assert.False(ok.Unsigned);
        Assert.Equal(sha, ok.Sha256);

        // fehlende Signatur, Signatur zu anderer Prüfsumme, fremder Schlüssel, altes signiertes Paket unter neuem Tag
        foreach (var json in new[]
        {
            Rel("v9.0.0", zip, sha, null),
            Rel("v9.0.0", zip, sha, $"{zip} {Sig(mine, zip, "cd" + sha[2..])}"),
            Rel("v9.0.0", zip, sha, $"{zip} {Sig(other, zip, sha)}"),
            Rel("v9.0.0", "Gimbo-Backup-v1.0.0.zip", sha, $"Gimbo-Backup-v1.0.0.zip {Sig(mine, "Gimbo-Backup-v1.0.0.zip", sha)}"),
            Rel("v9.0.0", "Gimbo-Backup-v9.0.0-beta.1.zip", sha, $"Gimbo-Backup-v9.0.0-beta.1.zip {Sig(mine, "Gimbo-Backup-v9.0.0-beta.1.zip", sha)}"),
        })
        {
            var r = Parse(json)!;
            Assert.True(r.Unsigned, json);
            Assert.Null(r.Sha256);
        }

        // ein neueres unsigniertes Release verdeckt das signierte nicht; ohne signiertes bleibt die Warnung
        string list = "[" + Rel("v9.1.0", "Gimbo-Backup-v9.1.0.zip", sha, null) + "," + Rel("v9.0.0", zip, sha, $"{zip} {Sig(mine, zip, sha)}") + "]";
        Assert.Equal("9.0.0", AppUpdate.PickRelease(list, includePrerelease: false, pub)!.VersionText);
        Assert.True(AppUpdate.PickRelease("[" + Rel("v9.1.0", "Gimbo-Backup-v9.1.0.zip", sha, null) + "]", false, pub)!.Unsigned);

        // ein unsigniertes Update wird gar nicht erst geladen
        using var http = new HttpClient(new ZipServer(Zip(AppUpdate.ExeName)));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AppUpdate.PrepareAsync(http, Parse(Rel("v9.0.0", zip, sha, null))!, Path.Combine(_dir, AppUpdate.ExeName)));
        Assert.Equal(AppUpdate.UnsignedText, ex.Message);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("https://ntfy.sh/thema", true)]
    [InlineData("http://ntfy.sh/thema", false)]
    [InlineData("http://192.168.1.5:8080/thema", true)]
    [InlineData("http://10.0.0.2/thema", true)]
    [InlineData("http://172.16.0.1/thema", true)]
    [InlineData("http://172.31.255.1/thema", true)]
    [InlineData("http://172.32.0.1/thema", false)]
    [InlineData("http://127.0.0.1/thema", true)]
    [InlineData("http://localhost/thema", true)]
    [InlineData("http://[::1]/thema", true)]
    [InlineData("http://nas.local/thema", true)]
    [InlineData("http://192.168.1.5.example.com/thema", false)]
    [InlineData("http://192.168.1.1.evil.com/thema", false)]
    [InlineData("http://fritz.box/thema", true)]
    [InlineData("http://nas.fritz.box/thema", true)]
    [InlineData("http://x.box/thema", false)]
    [InlineData("http://nas.lan/thema", true)]
    [InlineData("http://nas.home.arpa/thema", true)]
    [InlineData("http://evil-box.com/thema", false)]
    [InlineData("http://lan/thema", false)]
    [InlineData("http://169.254.10.1/thema", true)]
    [InlineData("http://169.253.10.1/thema", false)]
    [InlineData("http://[fd12:3456::1]/thema", true)]
    [InlineData("http://[fe80::1]/thema", true)]
    [InlineData("http://[2001:db8::1]/thema", false)]
    [InlineData("ftp://192.168.1.5/thema", false)]
    [InlineData("kein link", false)]
    public void PushUrl_HttpsOrHttpInOwnNetwork(string url, bool valid) => Assert.Equal(valid, Push.Valid(url, out _));
}

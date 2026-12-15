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

    /// <summary>Liefert immer dieselbe ZIP, ohne Netz.</summary>
    private sealed class ZipServer(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    private static byte[] Zip(string entryName)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = zip.CreateEntry(entryName).Open();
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

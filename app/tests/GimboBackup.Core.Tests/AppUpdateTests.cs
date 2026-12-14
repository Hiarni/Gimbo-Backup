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
}

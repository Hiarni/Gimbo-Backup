using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Rescue;

/// <summary>Ergebnis eines Windows-Werkzeugs (dism, bcdedit, diskpart).</summary>
public sealed record ToolResult(int ExitCode, string Output)
{
    public bool Ok => ExitCode == 0;

    /// <summary>Letzte sinnvolle Zeilen der Ausgabe, für Fehlermeldungen.</summary>
    public string Tail(int lines = 4)
    {
        var l = Output.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0 && !s.All(c => c is '=' or '-' or '.' or ' ' or '[' or ']' or '%' or (>= '0' and <= '9'))).ToList();
        return string.Join(" ", l.Skip(Math.Max(0, l.Count - lines)));
    }
}

/// <summary>Startet Windows-Werkzeuge aus System32 ohne Fenster, mit Zeitlimit und Ausgabe in der Konsolen-Codepage.</summary>
public static partial class SystemTools
{
    static SystemTools()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
    }

    public static string System32 => Environment.GetFolderPath(Environment.SpecialFolder.System);

    public static string Path(string exe) => System.IO.Path.Combine(System32, exe);

    public static async Task<ToolResult> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct = default, string? stdin = null)
    {
        var psi = new ProcessStartInfo(exe.Contains('\\') ? exe : Path(exe))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin != null,
            StandardOutputEncoding = OemEncoding(),
            StandardErrorEncoding = OemEncoding(),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(exe);
        var outTask = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errTask = p.StandardError.ReadToEndAsync(CancellationToken.None);
        if (stdin != null)
        {
            await p.StandardInput.WriteAsync(stdin).ConfigureAwait(false);
            p.StandardInput.Close();
        }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
            return new ToolResult(-1, L.T($"{System.IO.Path.GetFileName(exe)} hat nicht rechtzeitig geantwortet.", $"{System.IO.Path.GetFileName(exe)} did not respond in time."));
        }
        string output = await outTask.ConfigureAwait(false) + await errTask.ConfigureAwait(false);
        return new ToolResult(p.ExitCode, output);
    }

    /// <summary>Wie <see cref="RunAsync"/>, wirft aber mit einer verständlichen Meldung, wenn das Werkzeug scheitert.</summary>
    public static async Task<string> RunCheckedAsync(string exe, IEnumerable<string> args, TimeSpan timeout, IRunLog? log, CancellationToken ct = default, string? stdin = null)
    {
        var list = args.ToList();
        var r = await RunAsync(exe, list, timeout, ct, stdin).ConfigureAwait(false);
        if (!r.Ok)
        {
            string text = $"{System.IO.Path.GetFileNameWithoutExtension(exe)} {string.Join(' ', list)}: {r.Tail()} ({r.ExitCode})";
            log.Warn(text);
            throw new IOException(text);
        }
        return r.Output;
    }

    private static Encoding OemEncoding()
    {
        try { return Encoding.GetEncoding((int)GetOEMCP()); }
        catch { return Encoding.UTF8; }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetOEMCP();

    /// <summary>Startet der PC über UEFI (sonst klassisches BIOS)?</summary>
    public static bool IsUefi()
    {
        try { return GetFirmwareType(out uint t) && t == 2; }
        catch { return true; }
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFirmwareType(out uint type);
}

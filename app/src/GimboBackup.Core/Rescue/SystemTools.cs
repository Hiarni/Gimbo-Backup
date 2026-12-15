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
            // Auf das Ende warten: ein gleich folgendes „dism /Discard“ scheitert, solange DISM noch am Beenden ist
            try { p.Kill(true); } catch { }
            try { p.WaitForExit(10_000); } catch { }
            if (ct.IsCancellationRequested) throw;
            return new ToolResult(-1, L.T($"{System.IO.Path.GetFileName(exe)} hat nicht rechtzeitig geantwortet.", $"{System.IO.Path.GetFileName(exe)} did not respond in time."));
        }
        // Ein noch laufender Kindprozess (DismHost) kann die Ausgabe offen halten: höchstens 10 s auf ihr Ende warten
        try { await Task.WhenAll(outTask, errTask).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false); }
        catch (TimeoutException) { }
        string output = Done(outTask) + Done(errTask);
        return new ToolResult(p.ExitCode, output);
    }

    private static string Done(Task<string> read) => read.IsCompletedSuccessfully ? read.Result : "";

    /// <summary>Aktive Tastaturbelegung (KLID wie „00000407“), leer wenn unbekannt.</summary>
    public static unsafe string KeyboardLayout()
    {
        char* name = stackalloc char[9]; // KL_NAMELENGTH
        try { return GetKeyboardLayoutNameW(name) ? new string(name) : ""; }
        catch { return ""; }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetKeyboardLayoutNameW(char* name);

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

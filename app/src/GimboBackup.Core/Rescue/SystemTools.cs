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
        // Stückweise mitlesen: hält ein Kindprozess die Ausgabe offen, bleibt das bis dahin Gelesene erhalten
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var outTask = Pump(p.StandardOutput, stdout);
        var errTask = Pump(p.StandardError, stderr);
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
            try { await p.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false); } catch { }
            if (ct.IsCancellationRequested) throw;
            return new ToolResult(-1, L.T($"{System.IO.Path.GetFileName(exe)} hat nicht rechtzeitig geantwortet.", $"{System.IO.Path.GetFileName(exe)} did not respond in time."));
        }
        // Ein noch laufender Kindprozess (DismHost) kann die Ausgabe offen halten: höchstens 10 s auf ihr Ende warten
        try { await Task.WhenAll(outTask, errTask).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false); }
        catch (TimeoutException) { }
        string output;
        lock (stdout) lock (stderr) output = stdout.ToString() + stderr.ToString();
        return new ToolResult(p.ExitCode, output);
    }

    private static async Task Pump(StreamReader reader, StringBuilder into)
    {
        var buf = new char[4096];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buf, CancellationToken.None).ConfigureAwait(false)) > 0)
                lock (into) into.Append(buf, 0, n);
        }
        catch
        {
            // Prozess schon entsorgt: das bis dahin Gelesene reicht
        }
    }

    /// <summary>
    /// Standard-Tastaturbelegung des Benutzers (KLID wie „00000407“), leer wenn unbekannt. Nicht die gerade aktive: wer
    /// zwischen Belegungen wechselt, bekäme sonst eine zufällige, und jeder Wechsel erzwänge einen neuen Bau der Rettung.
    /// </summary>
    public static unsafe string KeyboardLayout()
    {
        try
        {
            // Gimbo läuft als derselbe Benutzer mit Adminrechten: HKCU ist seine Einstellung
            using var preload = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Preload");
            using var subst = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Substitutes");
            string? first = preload?.GetValue("1") as string;
            if (UserLayout(first, first == null ? null : subst?.GetValue(first) as string) is { } klid) return klid;
        }
        catch
        {
            // Registrierung nicht lesbar: die aktive Belegung
        }
        char* name = stackalloc char[9]; // KL_NAMELENGTH
        try { return GetKeyboardLayoutNameW(name) ? new string(name) : ""; }
        catch { return ""; }
    }

    /// <summary>Erste Belegung aus „Preload“, ersetzt durch ihren Eintrag in „Substitutes“ (etwa „d0010407“ → „00010407“); null, wenn ungültig.</summary>
    internal static string? UserLayout(string? preload, string? substitute) =>
        RescueConfig.KeyboardArgument(substitute) != null ? substitute
        : RescueConfig.KeyboardArgument(preload) != null ? preload : null;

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

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Automation;

/// <summary>Konsolenprogramme von Windows (schtasks, sc, fsutil, chkdsk, defrag) starten und ihre Ausgabe richtig lesen.</summary>
public static class ConsoleTool
{
    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    private static readonly Lazy<Encoding> OemLazy = new(() =>
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            // die OEM-Codepage des Systems, nicht die der App-Kultur (die App stellt ihre Kultur auf de-AT bzw. en-GB um,
            // beide haben 850; ein polnisches oder russisches Windows schreibt aber in 852 bzw. 866)
            uint cp = GetOEMCP();
            if (cp == 65001) return new UTF8Encoding(false);
            if (cp > 0) return Encoding.GetEncoding((int)cp);
        }
        catch
        {
            // unten der Rückfall
        }
        try { return Encoding.GetEncoding(System.Globalization.CultureInfo.InstalledUICulture.TextInfo.OEMCodePage); }
        catch { return Encoding.Default; }
    });

    /// <summary>Codepage, in der Konsolenprogramme ihre Ausgabe schreiben.</summary>
    public static Encoding Oem => OemLazy.Value;

    /// <summary>
    /// Programm aus dem Systemordner ausführen. Ausgabe und Fehlerausgabe werden gleichzeitig gelesen (ein voller Puffer hielte
    /// das Programm sonst an), und die Zeitgrenze gilt wirklich: hängt das Programm, wird es beendet. Ein Abbruch über
    /// <paramref name="ct"/> beendet das Programm samt Unterprozessen und wirft <see cref="OperationCanceledException"/>.
    /// </summary>
    public static (int Code, string Output) Run(string exe, string args, int timeoutMs = 30000, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Oem,
                StandardErrorEncoding = Oem,
            };
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            bool exited;
            using (ct.Register(() => { try { p.Kill(true); } catch { } }))
                exited = p.WaitForExit(timeoutMs);
            if (ct.IsCancellationRequested)
            {
                try { p.Kill(true); } catch { }
                throw new OperationCanceledException(ct);
            }
            if (!exited)
            {
                try { p.Kill(true); } catch { }
                return (-1, TimeoutText(exe, timeoutMs));
            }
            p.WaitForExit(); // erst jetzt sind beide Ausgaben vollständig
            return (p.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    internal static string TimeoutText(string exe, int timeoutMs)
    {
        string name = Path.GetFileNameWithoutExtension(exe);
        int sec = Math.Max(1, (timeoutMs + 999) / 1000);
        return L.T($"{name}: Zeitüberschreitung ({sec} s)", $"{name}: timed out ({sec} s)");
    }
}

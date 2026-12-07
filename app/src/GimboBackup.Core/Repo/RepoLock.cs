using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>
/// Schreibsperre eines Sicherungsordners (Datei „lock“). Die Datei bleibt offen (nur Lesen geteilt, DeleteOnClose): solange
/// der Halter lebt, kann sie niemand löschen oder übernehmen; endet der Prozess, verschwindet sie von selbst. Bleibt sie nach
/// einem Stromausfall liegen, wird sie übernommen, wenn sie vom selben Rechner stammt und der Prozess nicht mehr läuft.
/// Von einem anderen Rechner nur mit ausdrücklicher Erlaubnis.
/// </summary>
internal sealed class RepoLock : IDisposable
{
    private static readonly ConcurrentDictionary<string, int> s_held = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, object> s_monitors = new(StringComparer.OrdinalIgnoreCase);

    private readonly FileStream _fs;
    private readonly string _key;
    private int _disposed;

    public string Purpose { get; }

    private RepoLock(FileStream fs, string key, string purpose)
    {
        _fs = fs;
        _key = key;
        Purpose = purpose;
        s_held.AddOrUpdate(key, 1, (_, n) => n + 1);
    }

    private static string Key(string folder) => Path.GetFullPath(folder).TrimEnd('\\', '/');

    /// <summary>Hält dieser Prozess gerade eine Sperre auf den Ordner (z. B. eine laufende Sicherung)?</summary>
    public static bool HeldByThisProcess(string folder) => s_held.TryGetValue(Key(folder), out int n) && n > 0;

    /// <summary>Prozessweites Schloss je Ordner: Notizen/Anheften und Löschen von Ständen schließen sich gegenseitig aus.</summary>
    public static object Monitor(string folder) => s_monitors.GetOrAdd(Key(folder), _ => new object());

    public static RepoLock Acquire(string folder, string purpose, bool takeOverForeign)
    {
        string path = Path.Combine(folder, RepoFormat.LockFile);
        for (int attempt = 0; attempt < 6; attempt++)
        {
            FileStream? fs = null;
            try
            {
                fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 1,
                    FileOptions.DeleteOnClose | FileOptions.WriteThrough);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Sperre vorhanden: prüfen unten
            }
            catch (UnauthorizedAccessException) when (attempt < 5 && Directory.Exists(folder))
            {
                // Löschen der alten Sperre schwebt noch: kurz warten, erneut versuchen (sonst echtes Rechteproblem)
                Thread.Sleep(20 * (attempt + 1));
                continue;
            }

            if (fs != null)
            {
                try
                {
                    var info = Describe(purpose);
                    fs.Write(JsonSerializer.SerializeToUtf8Bytes(info, GimboJson.Default.RepoLockInfo));
                    fs.Flush(true);
                    return new RepoLock(fs, Key(folder), purpose);
                }
                catch
                {
                    fs.Dispose();
                    throw;
                }
            }

            if (!TryRemoveStale(path, takeOverForeign, out var holder))
                throw new RepoLockedException(LockedMessage(holder));
        }
        throw new RepoLockedException(LockedMessage(null));
    }

    /// <summary>true: verwaiste Sperre entfernt (erneut versuchen). false: die Sperre ist gültig.</summary>
    private static bool TryRemoveStale(string path, bool takeOverForeign, out RepoLockInfo? holder)
    {
        holder = null;
        FileStream exclusive;
        try
        {
            // Lässt sich die Datei exklusiv öffnen, hält sie niemand mehr offen.
            exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (IOException)
        {
            holder = TryReadInfo(path);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // Löschen schwebt (DeleteOnClose des Halters) oder keine Rechte: gleich erneut versuchen bzw. melden
            holder = TryReadInfo(path);
            return holder == null;
        }

        using (exclusive)
        {
            byte[] bytes = new byte[Math.Min(exclusive.Length, 64 * 1024)];
            exclusive.ReadExactly(bytes);
            try
            {
                holder = JsonSerializer.Deserialize(bytes, GimboJson.Default.RepoLockInfo);
            }
            catch (JsonException)
            {
                holder = null; // leer oder halb geschrieben: Halter starb beim Anlegen
            }
        }

        if (holder != null && !IsStale(holder, takeOverForeign)) return false;
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // jemand anderes war schneller: neuer Versuch klärt es
        }
        return true;
    }

    /// <summary>
    /// Wird nur gefragt, wenn die Datei exklusiv geöffnet werden konnte, also kein Halter sie mehr offen hat. Vom selben
    /// Rechner ist das eindeutig (jeder Halter hält sie offen, bis er fertig ist). Von einem anderen Rechner könnte nur die
    /// Netzverbindung kurz weg sein: dann nur mit ausdrücklicher Erlaubnis.
    /// </summary>
    private static bool IsStale(RepoLockInfo h, bool takeOverForeign) =>
        string.Equals(h.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase) || takeOverForeign;

    private static RepoLockInfo? TryReadInfo(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] bytes = new byte[Math.Min(fs.Length, 64 * 1024)];
            fs.ReadExactly(bytes);
            return JsonSerializer.Deserialize(bytes, GimboJson.Default.RepoLockInfo);
        }
        catch
        {
            return null;
        }
    }

    private static RepoLockInfo Describe(string purpose)
    {
        DateTime start;
        using (var p = Process.GetCurrentProcess()) start = p.StartTime.ToUniversalTime();
        return new RepoLockInfo
        {
            Machine = Environment.MachineName,
            ProcessId = Environment.ProcessId,
            ProcessStart = start,
            User = Environment.UserName,
            Purpose = purpose,
            Created = DateTime.UtcNow,
        };
    }

    private static string LockedMessage(RepoLockInfo? h)
    {
        if (h == null)
            return L.T("Die Sicherung wird gerade von einem anderen Vorgang benutzt.", "The backup is currently in use by another operation.");
        var sb = new StringBuilder();
        string since = h.Created.ToLocalTime().ToString("g", L.Culture);
        bool here = string.Equals(h.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        sb.Append(L.T("Die Sicherung wird gerade benutzt", "The backup is currently in use"));
        if (!string.IsNullOrEmpty(h.Purpose)) sb.Append(" (").Append(h.Purpose).Append(')');
        sb.Append(here
            ? L.T(" – auf diesem PC, Prozess ", " – on this PC, process ") + h.ProcessId.ToString(CultureInfo.InvariantCulture)
            : L.T(" – vom PC „", " – by PC \"") + h.Machine + L.T("“", "\""));
        sb.Append(L.T(", seit ", ", since ")).Append(since).Append('.');
        if (!here)
            sb.Append(L.T(" Läuft dort nichts mehr, kann die Sperre ausdrücklich übernommen werden.",
                " If nothing is running there any more, the lock can be taken over explicitly."));
        return sb.ToString();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        s_held.AddOrUpdate(_key, 0, (_, n) => Math.Max(0, n - 1));
        try
        {
            _fs.Dispose(); // DeleteOnClose entfernt die Datei
        }
        catch
        {
            // Ziel weg (NAS getrennt): die Sperre verfällt dort mit der Sitzung
        }
    }
}

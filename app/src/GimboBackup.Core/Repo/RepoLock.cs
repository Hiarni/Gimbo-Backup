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
    private readonly string _path;
    private readonly byte[] _content;
    private int _disposed;

    public string Purpose { get; }

    private RepoLock(FileStream fs, string key, string path, byte[] content, string purpose)
    {
        _fs = fs;
        _key = key;
        _path = path;
        _content = content;
        Purpose = purpose;
        s_held.AddOrUpdate(key, 1, (_, n) => n + 1);
    }

    /// <summary>
    /// Prüft, ob die Sperre noch gilt: das eigene Handle lässt sich lesen, und unter dem Pfad liegt noch genau unsere Datei.
    /// Auf einer Netzfreigabe kann eine getrennte Sitzung die Sperre lautlos verlieren (der Server schließt das Handle und
    /// löscht die Datei), und ein anderer Rechner hat sie dann womöglich schon übernommen. Wirft <see cref="RepoException"/>.
    /// </summary>
    public void EnsureHeld()
    {
        bool ok;
        try
        {
            lock (_fs)
            {
                ok = Volatile.Read(ref _disposed) == 0 && SameContent(_fs);
            }
            if (ok)
            {
                using var byPath = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                ok = SameContent(byPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            ok = false;
        }
        if (!ok)
            throw new RepoException(L.T("Die Sperre der Sicherung ist verloren gegangen (Verbindung zum Ziel unterbrochen?). Der Vorgang wird abgebrochen, damit er sich nicht mit einem anderen überschneidet.",
                "The lock on the backup was lost (connection to the target interrupted?). The operation is aborted so that it does not overlap with another one."));
    }

    private bool SameContent(FileStream fs)
    {
        if (fs.Length != _content.Length) return false;
        var buf = new byte[_content.Length];
        fs.Position = 0;
        fs.ReadExactly(buf);
        return buf.AsSpan().SequenceEqual(_content);
    }

    /// <summary>Nur für Tests: Handle schließen, als hätte der Server die Sitzung getrennt (die Datei verschwindet).</summary>
    internal void SimulateLoss()
    {
        lock (_fs) _fs.Dispose();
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
                    var content = JsonSerializer.SerializeToUtf8Bytes(Describe(purpose), GimboJson.Default.RepoLockInfo);
                    fs.Write(content);
                    fs.Flush(true);
                    return new RepoLock(fs, Key(folder), path, content, purpose);
                }
                catch
                {
                    fs.Dispose();
                    throw;
                }
            }

            if (!TryRemoveStale(path, takeOverForeign, out var holder))
                throw new RepoLockedException(LockedMessage(holder, folder));
        }
        throw new RepoLockedException(LockedMessage(null, folder));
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // jemand anderes war schneller oder das Löschen schwebt noch: neuer Versuch klärt es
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

    private static string LockedMessage(RepoLockInfo? h, string folder)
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
        // Die App bietet keine Übernahme an: genau sagen, was man selbst tun kann (Stick abgezogen, PC umbenannt)
        if (!here)
            sb.Append(L.T($" Sichert dort gerade nichts (z. B. Laufwerk abgezogen oder PC umbenannt), die Datei „{RepoFormat.LockFile}“ im Ordner {folder} löschen und erneut starten.",
                $" If nothing is backing up there right now (e.g. the drive was unplugged or the PC renamed), delete the file \"{RepoFormat.LockFile}\" in the folder {folder} and start again."));
        return sb.ToString();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        s_held.AddOrUpdate(_key, 0, (_, n) => Math.Max(0, n - 1));
        try
        {
            lock (_fs) _fs.Dispose(); // DeleteOnClose entfernt die Datei
        }
        catch
        {
            // Ziel weg (NAS getrennt): die Sperre verfällt dort mit der Sitzung
        }
    }
}

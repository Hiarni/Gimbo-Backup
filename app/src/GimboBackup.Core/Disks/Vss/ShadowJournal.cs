using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace GimboBackup.Core.Disks.Vss;

/// <summary>Eine von Gimbo angelegte Schattenkopie, wie sie in der Merkdatei steht.</summary>
public sealed record ShadowJournalEntry(string Id, string Volume, DateTime CreatedUtc, int ProcessId, long ProcessStartUtcTicks);

/// <summary>
/// Merkdatei im Arbeitsordner: jede angelegte Schattenkopie wird sofort eingetragen und nach dem Löschen ausgetragen. Stürzt
/// das Programm ab, findet der nächste Start die übrig gebliebenen und entfernt sie – aber nur die eines Prozesses, der nicht
/// mehr läuft (zwei gleichzeitige Sicherungen löschen sich nicht gegenseitig die Schattenkopien).
/// </summary>
public static class ShadowJournal
{
    public const string FileName = "gimbo-shadowcopies.txt";

    public static string PathIn(string workDir) => Path.Combine(workDir, FileName);

    public static string Format(ShadowJournalEntry e) => string.Join('|', e.Id, e.Volume,
        e.CreatedUtc.ToString("o", CultureInfo.InvariantCulture), e.ProcessId.ToString(CultureInfo.InvariantCulture),
        e.ProcessStartUtcTicks.ToString(CultureInfo.InvariantCulture));

    public static ShadowJournalEntry? Parse(string line)
    {
        var f = line.Split('|');
        if (f.Length != 5 || f[0].Length == 0) return null;
        if (!DateTime.TryParse(f[2], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var created)) return null;
        if (!int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)) return null;
        if (!long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long start)) return null;
        return new ShadowJournalEntry(f[0], f[1], created, pid, start);
    }

    public static List<ShadowJournalEntry> Read(string workDir) => WithFile(workDir, fs => ReadAll(fs));

    public static void Add(string workDir, ShadowJournalEntry entry) => WithFile(workDir, fs =>
    {
        var all = ReadAll(fs);
        all.Add(entry);
        WriteAll(fs, all);
        return 0;
    });

    public static void Remove(string workDir, IEnumerable<string> ids)
    {
        var set = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        WithFile(workDir, fs =>
        {
            var all = ReadAll(fs);
            if (all.RemoveAll(e => set.Contains(e.Id)) > 0) WriteAll(fs, all);
            return 0;
        });
    }

    /// <summary>Gehört der Eintrag einem noch laufenden Prozess (gleiche Nummer und gleiche Startzeit)?</summary>
    public static bool IsOwnerAlive(ShadowJournalEntry e)
    {
        try
        {
            using var p = Process.GetProcessById(e.ProcessId);
            return p.StartTime.ToUniversalTime().Ticks == e.ProcessStartUtcTicks;
        }
        catch
        {
            return false;
        }
    }

    public static long CurrentProcessStartTicks()
    {
        using var p = Process.GetCurrentProcess();
        return p.StartTime.ToUniversalTime().Ticks;
    }

    private static List<ShadowJournalEntry> ReadAll(FileStream fs)
    {
        fs.Position = 0;
        using var r = new StreamReader(fs, Encoding.UTF8, leaveOpen: true);
        var list = new List<ShadowJournalEntry>();
        string? line;
        while ((line = r.ReadLine()) != null)
            if (Parse(line.Trim()) is { } e) list.Add(e);
        return list;
    }

    private static void WriteAll(FileStream fs, List<ShadowJournalEntry> all)
    {
        fs.Position = 0;
        fs.SetLength(0);
        var text = string.Concat(all.Select(e => Format(e) + "\r\n"));
        var bytes = new UTF8Encoding(false).GetBytes(text);
        fs.Write(bytes);
        fs.Flush(flushToDisk: true);
    }

    /// <summary>Exklusiv öffnen (andere Gimbo-Prozesse warten kurz), damit sich Einträge nicht überschreiben.</summary>
    private static T WithFile<T>(string workDir, Func<FileStream, T> action)
    {
        Directory.CreateDirectory(workDir);
        string path = PathIn(workDir);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return action(fs);
            }
            catch (IOException) when (attempt < 50)
            {
                Thread.Sleep(100);
            }
        }
    }
}

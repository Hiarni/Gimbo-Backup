using System.Text.Json;
using System.Text.Json.Serialization;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Settings;

#pragma warning disable IL2026, IL3050

namespace GimboBackup.Core.Runs;

/// <summary>Ein Lauf im Verlauf.</summary>
public sealed record RunRecord
{
    public Guid JobId { get; init; }
    public string JobName { get; init; } = "";
    public JobKind Kind { get; init; }
    public DateTime Start { get; init; }
    public TimeSpan Duration { get; init; }
    public RunOutcome Outcome { get; init; }

    /// <summary>Was den Lauf ausgelöst hat: manual, schedule, logon, idle, drive, realtime, tray, cli.</summary>
    public string Trigger { get; init; } = "manual";

    /// <summary>Gelesene/verglichene Bytes (Abbild: belegte Bytes, Abgleich: Summe der geprüften Dateien).</summary>
    public long BytesTotal { get; init; }

    /// <summary>Tatsächlich übertragene bzw. neu gespeicherte Bytes.</summary>
    public long BytesWritten { get; init; }

    public long Files { get; init; }

    /// <summary>Kurztext: „1 204 Dateien kopiert, 12 gelöscht“ bzw. „52,1 GB gesichert, 1,2 GB neu“.</summary>
    public string Summary { get; init; } = "";

    /// <summary>Die ersten Fehler/Warnungen (vollständig im Protokoll).</summary>
    public List<string> Problems { get; init; } = new();

    public string? LogFile { get; init; }

    /// <summary>Abbild: Id des entstandenen Sicherungsstands.</summary>
    public string? SnapshotId { get; init; }

    /// <summary>Gespeicherter Bericht zu diesem Lauf (HTML), falls einer erstellt wurde.</summary>
    public string? ReportFile { get; init; }

    [JsonIgnore]
    public bool Automatic => Trigger is not ("manual" or "tray" or "cli");
}

/// <summary>Verlauf aller Läufe (höchstens 2000 Einträge) in %APPDATA%\GimboBackup\history.json.</summary>
public static class RunHistory
{
    private static readonly object Lock = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };
    private const int Max = 2000;

    public static string? OverridePath { get; set; }

    /// <summary>Wie viele Tage Einträge bleiben (0 = unbegrenzt); setzt die App aus den Einstellungen.</summary>
    public static Func<int>? KeepDays { get; set; }

    public static event Action? Changed;

    private static string FilePath => OverridePath ?? Path.Combine(AppSettings.Folder, "history.json");

    private static bool Expired(DateTime t, int days) => days > 0 && t < DateTime.Now.AddDays(-days);

    private static List<JsonElement> LoadRaw(out bool damaged) =>
        SafeFile.Load(FilePath, t => JsonSerializer.Deserialize<List<JsonElement>>(t), out damaged) ?? new();

    private static RunRecord? Parse(JsonElement e)
    {
        try { return e.ValueKind == JsonValueKind.Object ? e.Deserialize<RunRecord>(Json) : null; }
        catch { return null; }
    }

    private static DateTime TimeOf(JsonElement e) => Parse(e)?.Start ?? DateTime.MaxValue;

    public static List<RunRecord> Load()
    {
        lock (Lock) return LoadRaw(out _).Select(Parse).OfType<RunRecord>().ToList();
    }

    public static void Add(RunRecord r)
    {
        lock (Lock)
        {
            var list = LoadRaw(out bool damaged);
            if (damaged) SafeFile.KeepDamaged(FilePath);
            list.Insert(0, JsonSerializer.SerializeToElement(r, Json));
            var evicted = new List<JsonElement>();
            // zuerst die ältesten Echtzeit-Läufe: sie kommen oft und verdrängten sonst die wöchentlichen Abbild-Sicherungen
            for (int i = list.Count - 1; i >= 0 && list.Count > Max; i--)
                if (list[i].ValueKind == JsonValueKind.Object && list[i].TryGetProperty(nameof(RunRecord.Trigger), out var t) && t.ValueEquals("realtime"))
                {
                    evicted.Add(list[i]);
                    list.RemoveAt(i);
                }
            if (list.Count > Max)
            {
                evicted.AddRange(list.Skip(Max));
                list.RemoveRange(Max, list.Count - Max);
            }
            int days = KeepDays?.Invoke() ?? 0;
            bool expired = days > 0 && list.RemoveAll(x => Expired(TimeOf(x), days)) > 0;
            Write(list, expired);
            if (evicted.Count > 0) DeleteLogs(evicted, list);
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Protokolle verdrängter Läufe löschen: sonst blieben bei einem Echtzeit-Abgleich Hunderttausende Dateien im Jahr liegen, die
    /// niemand mehr öffnet und die jeder Start beim Kürzen durchgeht. Nur eigene Protokolle im Protokollordner, die kein
    /// verbliebener Lauf nennt.
    /// </summary>
    private static void DeleteLogs(List<JsonElement> evicted, List<JsonElement> kept)
    {
        static string? LogOf(JsonElement e) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nameof(RunRecord.LogFile), out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        var still = new HashSet<string>(kept.Select(LogOf).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var log in evicted.Select(LogOf).OfType<string>())
            if (!still.Contains(log)) RunLogFile.DeleteOwn(log);
    }

    public static int Prune(int? keepDays = null)
    {
        int days = keepDays ?? KeepDays?.Invoke() ?? 0;
        if (days <= 0) return 0;
        int removed;
        lock (Lock)
        {
            if (!File.Exists(FilePath)) return 0;
            var list = LoadRaw(out bool damaged);
            if (damaged) return 0;
            removed = list.RemoveAll(x => Expired(TimeOf(x), days));
            if (removed > 0) Write(list, true);
        }
        if (removed > 0) Changed?.Invoke();
        return removed;
    }

    public static void Clear()
    {
        lock (Lock) SafeFile.Delete(FilePath);
        Changed?.Invoke();
    }

    private static void Write(List<JsonElement> list, bool dropOld)
    {
        try { SafeFile.Write(FilePath, JsonSerializer.Serialize(list, Json), dropOld); }
        catch { /* Verlauf ist nicht kritisch */ }
    }
}

/// <summary>Protokolldatei eines Laufs (%APPDATA%\GimboBackup\logs\&lt;Aufgabe&gt;\&lt;Zeit&gt;.log). Thread-sicher, zeilenweise.</summary>
public sealed class RunLogFile : IRunLog, IDisposable
{
    private readonly StreamWriter? _w;
    private readonly object _lock = new();
    private readonly List<string> _problems = new();

    public string? Path { get; }

    public int Warnings { get; private set; }

    public int Errors { get; private set; }

    /// <summary>Die ersten 50 Warnungen und Fehler (für Verlauf und Hinweis).</summary>
    public IReadOnlyList<string> Problems { get { lock (_lock) return _problems.ToList(); } }

    public static string Folder => FolderOverride ?? System.IO.Path.Combine(AppSettings.Folder, "logs");

    internal static string? FolderOverride { get; set; }

    public RunLogFile(BackupJob job, DateTime start)
        : this(System.IO.Path.Combine(Folder, job.Id.ToString("N")[..8], start.ToString("yyyyMMdd-HHmmss") + ".log"),
               $"Gimbo Backup · {job.Name} · {start:yyyy-MM-dd HH:mm:ss}")
    {
    }

    /// <param name="flushInterval">
    /// Spätestens nach dieser Zeit landen auch Info-Zeilen in der Datei (Warnungen und Fehler sofort). So fehlen nach einem harten
    /// Ende (Absturz, Strom weg) höchstens die letzten Sekunden, ohne dass jede der vielen Info-Zeilen einzeln auf die Platte muss.
    /// </param>
    internal RunLogFile(string path, string header, TimeSpan? flushInterval = null)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            Path = path;
            _w = new StreamWriter(new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.Read), new System.Text.UTF8Encoding(true)) { AutoFlush = false };
            _w.WriteLine(header);
            _w.Flush();
            var every = flushInterval ?? TimeSpan.FromSeconds(2);
            _timer = new Timer(_ => FlushPending(), null, every, every);
        }
        catch
        {
            // Ohne Protokolldatei weiterarbeiten (z. B. AppData voll); Probleme bleiben im Speicher
            _w = null;
        }
    }

    private readonly Timer? _timer;
    private bool _pending;

    public void Write(LogLevel level, string text)
    {
        lock (_lock)
        {
            if (level == LogLevel.Warning) Warnings++;
            if (level == LogLevel.Error) Errors++;
            if (level != LogLevel.Info && _problems.Count < 50) _problems.Add(text);
            try
            {
                if (_w == null) return;
                _w.WriteLine($"{DateTime.Now:HH:mm:ss} {(level == LogLevel.Info ? " " : level == LogLevel.Warning ? "!" : "X")} {text}");
                if (level != LogLevel.Info)
                {
                    _w.Flush();
                    _pending = false;
                }
                else _pending = true;
            }
            catch { }
        }
    }

    private void FlushPending()
    {
        lock (_lock)
        {
            if (!_pending || _w == null) return;
            try { _w.Flush(); } catch { }
            _pending = false;
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        lock (_lock)
        {
            try { _w?.Flush(); _w?.Dispose(); } catch { }
            _pending = false;
        }
    }

    /// <summary>
    /// Löscht ein Protokoll, wenn es wirklich in einem Aufgaben-Ordner direkt unter dem Protokollordner liegt (*.log). Verknüpfungen
    /// wird nicht gefolgt: zeigt der Aufgaben-Ordner woanders hin oder ist die Datei selbst eine, bleibt das Ziel unberührt.
    /// </summary>
    internal static bool DeleteOwn(string path)
    {
        try
        {
            string full = System.IO.Path.GetFullPath(path);
            string? dir = System.IO.Path.GetDirectoryName(full);
            string logs = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(Folder));
            if (dir == null || !System.IO.Path.GetExtension(full).Equals(".log", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(System.IO.Path.GetDirectoryName(dir), logs, StringComparison.OrdinalIgnoreCase))
                return false;
            // wirkliche Orte: der Aufgaben-Ordner muss auch nach Auflösen aller Verknüpfungen direkt im Protokollordner liegen
            if (Util.RedirectionGuard.FinalDirectory(logs) is not { } realLogs || Util.RedirectionGuard.FinalDirectory(dir) is not { } realDir
                || !string.Equals(System.IO.Path.GetDirectoryName(realDir.TrimEnd('\\')), realLogs.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return false;
            return Automation.ReportFiles.DeleteInside(realDir, full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Protokolle älter als <paramref name="days"/> Tage löschen. Unbegrenzt (0): keine, auch Wiederherstellungs-Protokolle (nie im
    /// Verlauf) und die nach „Verlauf leeren“ bleiben; die einer gelöschten Aufgabe räumt das Löschen der Aufgabe weg.
    /// </summary>
    public static void Prune(int days)
    {
        if (days <= 0 || !Directory.Exists(Folder)) return;
        var limit = DateTime.Now.AddDays(-days);
        try
        {
            foreach (var f in Directory.EnumerateFiles(Folder, "*.log", SearchOption.AllDirectories))
                try { if (File.GetLastWriteTime(f) < limit) File.Delete(f); } catch { }
        }
        catch { }
    }
}

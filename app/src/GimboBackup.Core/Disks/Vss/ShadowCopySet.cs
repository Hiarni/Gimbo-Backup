using System.Management;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Disks.Vss;

/// <summary>Eine Schattenkopie eines Volumes.</summary>
public sealed class ShadowCopy
{
    public required string Id { get; init; }

    /// <summary>Volume-GUID-Pfad des Originals („\\?\Volume{…}\“).</summary>
    public required string Volume { get; init; }

    /// <summary>Gerät der Schattenkopie: „\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy12“ (ohne Backslash am Ende).</summary>
    public required string DeviceObject { get; init; }

    public DateTime Created { get; init; }
}

/// <summary>
/// Schattenkopien (VSS) mehrerer Volumes über WMI (Win32_ShadowCopy.Create, Kontext „ClientAccessible“). Nur im laufenden
/// Windows; dieser Ordner (Disks/Vss) ist der einzige Teil, der WMI braucht, und fehlt in der Rettungsumgebung.
/// Die Kopien entstehen je Volume nacheinander (WMI kann keinen gemeinsamen Satz), jede in sich stimmig.
/// Dispose löscht sie; nach einem Absturz räumt <see cref="CleanupStale"/> beim nächsten Start auf (Merkdatei im Arbeitsordner).
/// </summary>
public sealed class ShadowCopySet : IDisposable
{
    private readonly string _workDir;
    private readonly List<ShadowCopy> _copies = new();
    private readonly IRunLog? _log;
    private bool _disposed;

    private ShadowCopySet(string workDir, IRunLog? log)
    {
        _workDir = workDir;
        _log = log;
    }

    public IReadOnlyList<ShadowCopy> Copies => _copies;

    /// <summary>
    /// Legt für jedes Volume (GUID-Pfad, „C:“, „C:\“ oder ein Ordner darauf) eine Schattenkopie an. Schlägt eine fehl, werden die schon angelegten
    /// wieder gelöscht und die Ausnahme geworfen.
    /// </summary>
    public static async Task<ShadowCopySet> CreateAsync(IEnumerable<string> volumes, string workDir, IRunLog? log = null, CancellationToken ct = default)
    {
        var set = new ShadowCopySet(workDir, log);
        try
        {
            foreach (var v in volumes.Select(NormalizeVolume).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var copy = await Task.Run(() => CreateOne(v, workDir, log, ct), ct).ConfigureAwait(false);
                set._copies.Add(copy);
            }
            return set;
        }
        catch
        {
            set.Dispose();
            throw;
        }
    }

    internal static string NormalizeVolume(string v)
    {
        v = v.Trim();
        if (v.Length == 2 && v[1] == ':') v += "\\";
        if (!v.EndsWith('\\')) v += "\\";
        // Laufwerksbuchstaben und Ordner in den GUID-Pfad des Volumes wandeln, auf dem sie wirklich liegen; For() vergleicht dann eindeutig
        if (!v.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase) && Native.VolumeGuidForPath(v) is { } g) v = g;
        return v;
    }

    private static ShadowCopy CreateOne(string volume, string workDir, IRunLog? log, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            uint rv;
            string? id;
            using (var cls = new ManagementClass(@"\\.\root\cimv2", "Win32_ShadowCopy", null))
            using (var inParams = cls.GetMethodParameters("Create"))
            {
                inParams["Volume"] = volume;
                inParams["Context"] = "ClientAccessible";
                using var outParams = cls.InvokeMethod("Create", inParams, null);
                rv = Convert.ToUInt32(outParams["ReturnValue"]);
                id = outParams["ShadowID"] as string;
            }
            if (rv == 0 && !string.IsNullOrEmpty(id))
            {
                // zuerst merken: auch wenn danach etwas scheitert (oder der Prozess stirbt), räumt CleanupStale die Kopie weg
                try
                {
                    ShadowJournal.Add(workDir, new ShadowJournalEntry(id, volume, DateTime.UtcNow, Environment.ProcessId, ShadowJournal.CurrentProcessStartTicks()));
                }
                catch
                {
                    // nicht gemerkt: dann fände sie auch CleanupStale nie, also gleich wieder löschen
                    try { Delete(id); }
                    catch
                    {
                        // bleibt liegen; der Fehler beim Merken ist die eigentliche Ursache
                    }
                    throw;
                }
                ShadowCopy? copy;
                try { copy = Query(id); }
                catch
                {
                    copy = null;
                }
                if (copy == null)
                {
                    try
                    {
                        if (Delete(id)) ShadowJournal.Remove(workDir, [id]);
                    }
                    catch
                    {
                        // bleibt in der Merkdatei und wird beim nächsten Lauf entfernt
                    }
                    throw new IOException(L.T($"Schattenkopie {id} nach dem Anlegen nicht gefunden.", $"Shadow copy {id} not found after creation."));
                }
                log.Info(L.T($"Schattenkopie für {volume} angelegt: {copy.DeviceObject}", $"Shadow copy for {volume} created: {copy.DeviceObject}"));
                return copy;
            }
            // 9: gerade läuft schon eine Schattenkopie (z. B. Wiederherstellungspunkt) – kurz warten und erneut
            if ((rv is 9 or 12 or 13) && attempt < 6)
            {
                log.Info(L.T($"Schattenkopie für {volume}: Windows ist beschäftigt ({rv}), neuer Versuch …", $"Shadow copy for {volume}: Windows is busy ({rv}), retrying …"));
                Task.Delay(TimeSpan.FromSeconds(3 * attempt), ct).GetAwaiter().GetResult();
                continue;
            }
            throw new IOException(L.T($"Schattenkopie für {volume} fehlgeschlagen: {Describe(rv)}", $"Shadow copy for {volume} failed: {Describe(rv)}"));
        }
    }

    /// <summary>Rückgabewerte von Win32_ShadowCopy.Create.</summary>
    public static string Describe(uint rv) => rv switch
    {
        1 => L.T("Zugriff verweigert (Administratorrechte nötig)", "access denied (administrator rights needed)"),
        2 => L.T("ungültiger Parameter", "invalid parameter"),
        3 => L.T("Volume nicht gefunden", "volume not found"),
        4 => L.T("Volume unterstützt keine Schattenkopien", "volume does not support shadow copies"),
        5 => L.T("Kontext nicht unterstützt", "context not supported"),
        6 => L.T("zu wenig Speicherplatz für die Schattenkopie", "insufficient storage for the shadow copy"),
        7 => L.T("Volume wird gerade verwendet", "volume is in use"),
        8 => L.T("Höchstzahl an Schattenkopien erreicht", "maximum number of shadow copies reached"),
        9 => L.T("eine andere Schattenkopie wird gerade angelegt", "another shadow copy operation is in progress"),
        10 => L.T("vom Schattenkopie-Anbieter abgelehnt", "vetoed by the shadow copy provider"),
        11 => L.T("Schattenkopie-Anbieter nicht registriert", "shadow copy provider not registered"),
        12 => L.T("Fehler im Schattenkopie-Anbieter", "shadow copy provider failure"),
        _ => L.T($"unbekannter Fehler ({rv}); läuft der Dienst „Volumeschattenkopie“?", $"unknown error ({rv}); is the “Volume Shadow Copy” service running?"),
    };

    private static ShadowCopy? Query(string id)
    {
        using var s = new ManagementObjectSearcher(@"root\cimv2", $"SELECT ID, VolumeName, DeviceObject, InstallDate FROM Win32_ShadowCopy WHERE ID='{id.Replace("'", "")}'");
        foreach (ManagementObject o in s.Get())
        {
            using (o)
            {
                DateTime created = DateTime.Now;
                if (o["InstallDate"] is string d)
                {
                    try { created = ManagementDateTimeConverter.ToDateTime(d); }
                    catch (FormatException) { }
                }
                return new ShadowCopy
                {
                    Id = id,
                    Volume = o["VolumeName"] as string ?? "",
                    DeviceObject = (o["DeviceObject"] as string ?? "").TrimEnd('\\'),
                    Created = created,
                };
            }
        }
        return null;
    }

    private static bool Delete(string id)
    {
        using var s = new ManagementObjectSearcher(@"root\cimv2", $"SELECT ID FROM Win32_ShadowCopy WHERE ID='{id.Replace("'", "")}'");
        bool found = false;
        foreach (ManagementObject o in s.Get())
        {
            using (o)
            {
                o.Delete();
                found = true;
            }
        }
        return found;
    }

    /// <summary>Schattenkopie des Volumes (GUID-Pfad, „C:“, „C:\“).</summary>
    public ShadowCopy? For(string volume)
    {
        string v = NormalizeVolume(volume);
        return _copies.FirstOrDefault(c => string.Equals(c.Volume, v, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Pfad einer Datei in der Schattenkopie („C:\Users\x\a.pst“ → „\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy12\Users\x\a.pst“),
    /// um gesperrte Dateien zu lesen. Liegt das Volume nicht im Satz: null (sonst läse man wieder das gesperrte Original).
    /// </summary>
    public string? MapPath(string originalPath)
    {
        string full = Path.GetFullPath(originalPath);
        string? root = Native.VolumeRootForPath(full);
        if (root == null) return null;
        string? guid = Native.VolumeGuidForPath(root);
        var copy = guid != null ? For(guid) : null;
        return copy == null ? null : MapPath(full, root, copy.DeviceObject);
    }

    /// <summary>Reine Abbildung: Pfad unterhalb des Mount-Punkts <paramref name="volumeRoot"/> auf das Schattenkopie-Gerät.</summary>
    public static string MapPath(string fullPath, string volumeRoot, string deviceObject)
    {
        string root = volumeRoot.EndsWith('\\') ? volumeRoot : volumeRoot + "\\";
        string path = fullPath;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase)) path = path[4..];
        if (string.Equals(path.TrimEnd('\\') + "\\", root, StringComparison.OrdinalIgnoreCase)) return deviceObject.TrimEnd('\\') + "\\";
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"{fullPath} liegt nicht unter {volumeRoot}");
        return deviceObject.TrimEnd('\\') + "\\" + path[root.Length..];
    }

    /// <summary>
    /// Entfernt Schattenkopien aus der Merkdatei, deren Prozess nicht mehr läuft (Absturz, Stromausfall). Liefert die Anzahl
    /// gelöschter Kopien. Fehler werden protokolliert, nicht geworfen.
    /// </summary>
    public static int CleanupStale(string workDir, IRunLog? log = null)
    {
        int deleted = 0;
        try
        {
            var stale = ShadowJournal.Read(workDir).Where(e => !ShadowJournal.IsOwnerAlive(e)).ToList();
            var done = new List<string>();
            foreach (var e in stale)
            {
                try
                {
                    if (Delete(e.Id))
                    {
                        deleted++;
                        log.Info(L.T($"Übrig gebliebene Schattenkopie vom {e.CreatedUtc.ToLocalTime():g} entfernt.", $"Removed leftover shadow copy from {e.CreatedUtc.ToLocalTime():g}."));
                    }
                    done.Add(e.Id);
                }
                catch (Exception ex)
                {
                    log.Warn(L.T($"Übrig gebliebene Schattenkopie {e.Id} ließ sich nicht entfernen: {ex.Message}", $"Leftover shadow copy {e.Id} could not be removed: {ex.Message}"));
                }
            }
            if (done.Count > 0) ShadowJournal.Remove(workDir, done);
        }
        catch (Exception ex)
        {
            log.Warn(L.T($"Aufräumen alter Schattenkopien: {ex.Message}", $"Cleaning up old shadow copies: {ex.Message}"));
        }
        return deleted;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var removed = new List<string>();
        foreach (var c in _copies)
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    Delete(c.Id);
                    removed.Add(c.Id);
                    break;
                }
                catch (Exception ex) when (attempt < 3)
                {
                    _log.Info($"Schattenkopie {c.Id}: {ex.Message}");
                    Thread.Sleep(1000);
                }
                catch (Exception ex)
                {
                    // bleibt in der Merkdatei; der nächste Start räumt sie weg
                    _log.Warn(L.T($"Schattenkopie {c.Id} ließ sich nicht löschen: {ex.Message}", $"Shadow copy {c.Id} could not be deleted: {ex.Message}"));
                }
            }
        }
        try { if (removed.Count > 0) ShadowJournal.Remove(_workDir, removed); }
        catch
        {
            // Merkdatei nicht beschreibbar: beim nächsten Start findet CleanupStale nichts mehr Gültiges
        }
        _copies.Clear();
    }
}

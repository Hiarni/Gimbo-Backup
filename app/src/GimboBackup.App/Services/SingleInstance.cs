using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace GimboBackup.App.Services;

/// <summary>
/// Nur ein Programm gleichzeitig. Ein zweiter Start meldet sich beim ersten: "anzeigen" (normaler Start), "Automatik"
/// (Zeitplan, während das Programm schon im Infobereich läuft) oder ein Auftrag (Befehlszeile, Explorer), und beendet sich.
/// Aufträge liegen als kleine Dateien in %ProgramData%\GimboBackup\requests\(Sitzung) (nur Administratoren: das laufende Programm führt
/// sie mit vollen Rechten aus, und beide Starts laufen erhöht), das Signal sagt nur „sieh nach“.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    // Die Sperre: Name mit einem Schlüssel aus einer Datei, die nur Administratoren lesen (je Sitzung, siehe KeyFile). Einen
    // festen Namen könnte ein Programm ohne Adminrechte desselben Kontos vorher anlegen und halten (auch unter Global\), dann
    // beendete sich der Autostart als zweiter Start und geplante Läufe warteten vergeblich: keine Sicherung, ohne Meldung.
    // Gimbo legt die Sperre mit Administratoren als Besitzer an, was ein Konto ohne Adminrechte nicht kann; hat eine schon
    // bestehende einen anderen Besitzer, ist sie untergeschoben und es gibt einen neuen Schlüssel. Name und Datei stehen auch
    // in GimboBackup.iss.
    // Ebenso die drei Signale an das laufende Programm (gleicher Schlüssel, gleiche Rechte): mit festem Namen könnte ein
    // Programm ohne Adminrechte sie vorher anlegen, jemanden aussperren (dann ginge kein Auftrag mehr durch, jeder geplante
    // Lauf über --run scheiterte) oder die Signale selbst abfangen (dann wartete ein zweiter Start ewig).
    private const string MutexPrefix = @"Local\GimboBackup.Instanz.";
    private const string ShowPrefix = @"Local\GimboBackup.Anzeigen.";
    private const string AutoPrefix = @"Local\GimboBackup.Automatik.";
    private const string CommandPrefix = @"Local\GimboBackup.Auftrag.";
    private const string NoKey = "ohne-schluessel";
    // über alle Sitzungen (Benutzerwechsel): der Installer darf ein Gimbo einer anderen Sitzung nicht hart beenden, dort kann
    // gerade eine Wiederherstellung laufen. Nur sein Dasein zählt, darum nie besessen; der Name steht auch in GimboBackup.iss.
    private const string RunningName = @"Global\GimboBackup.Laeuft";

    private readonly Mutex _mutex;
    private readonly Mutex? _running;
    private readonly EventWaitHandle? _show;
    private readonly EventWaitHandle? _auto;
    private readonly EventWaitHandle? _command;
    private bool _owner;
    private RegisteredWaitHandle? _waitShow, _waitAuto, _waitCommand;

    public SingleInstance(TimeSpan wait = default)
    {
        (_mutex, _show, _auto, _command) = CreateHandles();
        try
        {
            _owner = _mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            _owner = true;
        }
        if (_owner)
            try
            {
                _running = new Mutex(false, RunningName);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            {
                // schon von jemand anderem angelegt (dann meldet der Installer ohnehin „läuft“): ohne weiter
            }
    }

    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);

    /// <summary>Schlüssel für den Namen der Sperre, je Sitzung (im geschützten Ordner, den der Start vorher absichert).</summary>
    private static string KeyFile => Path.Combine(GimboBackup.Core.Jobs.JobStore.Folder,
        "instanz-" + System.Diagnostics.Process.GetCurrentProcess().SessionId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".id");

    /// <summary>
    /// Die Sperre und die drei Signale öffnen oder anlegen, alle mit demselben Schlüssel im Namen: nur für Administratoren und
    /// SYSTEM, Besitzer Administratoren (beide Starts laufen erhöht). Ist eines davon untergeschoben, mit neuem Schlüssel noch
    /// einmal. Der zweite Start liest denselben Schlüssel und öffnet so die Signale des ersten.
    /// </summary>
    private static (Mutex, EventWaitHandle?, EventWaitHandle?, EventWaitHandle?) CreateHandles()
    {
        var mutexSecurity = new MutexSecurity();
        mutexSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        mutexSecurity.SetOwner(Admins);
        var eventSecurity = new EventWaitHandleSecurity();
        eventSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        eventSecurity.SetOwner(Admins);
        foreach (var sid in new[] { Admins, SystemSid })
        {
            mutexSecurity.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));
            eventSecurity.AddAccessRule(new EventWaitHandleAccessRule(sid, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        }
        string? discard = null;
        string suffix = NoKey;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            string? key = Key(discard);
            suffix = key ?? NoKey;
            var made = new List<WaitHandle>();
            try
            {
                var m = MutexAcl.Create(false, MutexPrefix + suffix, out bool createdNew, mutexSecurity);
                made.Add(m);
                if (createdNew || OwnedByAdmins(m.GetAccessControl))
                {
                    var events = new EventWaitHandle[3];
                    bool ok = true;
                    string[] prefixes = [ShowPrefix, AutoPrefix, CommandPrefix];
                    for (int i = 0; i < prefixes.Length && ok; i++)
                    {
                        var e = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, prefixes[i] + suffix, out bool newEvent, eventSecurity);
                        made.Add(e);
                        events[i] = e;
                        ok = newEvent || OwnedByAdmins(e.GetAccessControl);
                    }
                    if (ok) return (m, events[0], events[1], events[2]);
                }
            }
            catch (IOException ex) when (ex.HResult == unchecked((int)0x8007051B))
            {
                // Administratoren nicht als Besitzer setzbar (ohne Adminrechte gestartet): wie früher
                DisposeAll(made);
                break;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
            {
                // angelegt von jemand anderem, der uns aussperrt (oder als anderer Objekttyp): ebenfalls untergeschoben
            }
            DisposeAll(made);
            if (key == null) break;
            discard = key;
        }
        // Schlüsseldatei nicht nutzbar oder dreimal untergeschoben: wie früher über den Namen allein
        Mutex mutex;
        try
        {
            mutex = new Mutex(false, MutexPrefix + suffix);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            mutex = new Mutex(false); // lieber ohne Sperre als ohne Sicherung
        }
        return (mutex, PlainEvent(ShowPrefix + suffix), PlainEvent(AutoPrefix + suffix), PlainEvent(CommandPrefix + suffix));

        static EventWaitHandle? PlainEvent(string name)
        {
            try
            {
                return new EventWaitHandle(false, EventResetMode.AutoReset, name);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
            {
                return null; // ohne Benachrichtigung weiter
            }
        }

        static void DisposeAll(List<WaitHandle> handles)
        {
            foreach (var h in handles) h.Dispose();
        }
    }

    private static bool OwnedByAdmins(Func<NativeObjectSecurity> security)
    {
        try
        {
            var owner = security().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            return owner == Admins || owner == SystemSid;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Schlüssel lesen; fehlt er oder ist es der verworfene, einen neuen zufälligen schreiben. Unter exklusivem Griff, damit
    /// sich zwei gleichzeitige Starts auf denselben einigen. null: Datei nicht nutzbar.
    /// </summary>
    private static string? Key(string? discard)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var fs = new FileStream(KeyFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                string key = new StreamReader(fs, leaveOpen: true).ReadToEnd().Trim();
                if (key.Length == 32 && key.All(char.IsAsciiHexDigit) && key != discard) return key;
                key = System.Security.Cryptography.RandomNumberGenerator.GetHexString(32, lowercase: true);
                fs.SetLength(0);
                fs.Write(System.Text.Encoding.ASCII.GetBytes(key));
                fs.Flush(true);
                return key;
            }
            catch (DirectoryNotFoundException)
            {
                return null; // noch nie gestartet: den Ordner legt erst der abgesicherte Start an
            }
            catch (IOException) when (i < 20)
            {
                Thread.Sleep(50); // gerade von einem gleichzeitigen Start geöffnet
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    public bool IsFirst => _owner;

    /// <summary>Neustart: die Sperre freigeben, damit die neue Version starten kann (im selben Thread wie beim Anlegen).</summary>
    public void Release()
    {
        if (!_owner) return;
        _owner = false;
        try { _mutex.ReleaseMutex(); } catch { }
    }

    /// <summary>Die neue Version kam nicht hoch: die Sperre zurücknehmen und als laufendes Programm melden. false: ein anderes Programm hat sie.</summary>
    public bool Reacquire()
    {
        if (_owner) return true;
        try { _owner = _mutex.WaitOne(TimeSpan.FromSeconds(5)); }
        catch (AbandonedMutexException) { _owner = true; }
        if (_owner) PublishOwner();
        return _owner;
    }

    // je Sitzung wie die Sperre (Local\): ein zweites Admin-Konto, das in dieser Sitzung erhöht startet (Deinstallieren), muss
    // das laufende Programm erreichen, sonst wartete es vergeblich und löschte Dateien unter ihm weg
    private static readonly string RequestFolder =
        Path.Combine(GimboBackup.Core.Jobs.JobStore.Folder, "requests", System.Diagnostics.Process.GetCurrentProcess().SessionId.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void SignalFirst(bool auto = false)
    {
        try { (auto ? _auto : _show)?.Set(); } catch { }
    }

    /// <summary>Ein Auftrag. Reply: Kennung, unter der der zweite Start auf den Exitcode wartet (null = wartet nicht).</summary>
    private sealed record Request(string[] Args, string? Reply);

    /// <summary>
    /// Auftrag an das laufende Programm übergeben. Rückgabe: Kennung des Auftrags, null, wenn das nicht ging.
    /// wantReply: das laufende Programm schreibt nach dem Auftrag den Exitcode (abholen mit <see cref="WaitForReply"/>).
    /// </summary>
    public string? SendCommand(string[] args, bool wantReply = false)
    {
        try
        {
            // wer den Auftrag annimmt: auf genau diesen Prozess wartet WaitForReply (nicht auf irgendein Gimbo, z. B. nach Neustart)
            // (eine Datei eines beendeten Vorgängers zählt nicht: dann sähe WaitForReply ihn tot und meldete 1)
            _receiver = ReadOwner() is { } o && Alive(o) ? o : null;
            Directory.CreateDirectory(RequestFolder);
            string id = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}";
            string file = Path.Combine(RequestFolder, id + ".json");
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(new Request(args, wantReply ? id : null)));
            File.Move(file + ".tmp", file);
            return _command?.Set() == true ? id : null;
        }
        catch
        {
            return null;
        }
    }

    private static string ReplyFile(string id) => Path.Combine(RequestFolder, Path.GetFileName(id) + ".result");

    private static string OwnerFile => Path.Combine(RequestFolder, "owner.txt");

    private (int Pid, long StartTicks)? _receiver;

    /// <summary>Im ersten Programm: Prozess-Id und Startzeit ablegen, damit ein wartender zweiter Start merkt, wenn es endet.</summary>
    public void PublishOwner()
    {
        try
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            // nur Administratoren: Aufträge laufen hier mit vollen Rechten (auch die anderer Admin-Konten dieser Sitzung)
            GimboBackup.Core.Rescue.SecureFolder.AdminOnlyBelow(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), RequestFolder);
            File.WriteAllText(OwnerFile + ".tmp", $"{me.Id} {me.StartTime.ToUniversalTime().Ticks}");
            File.Move(OwnerFile + ".tmp", OwnerFile, overwrite: true);
        }
        catch
        {
            // dann wartet der zweite Start auf das Ende irgendeines Gimbo
        }
    }

    private static (int, long)? ReadOwner()
    {
        try
        {
            var parts = File.ReadAllText(OwnerFile).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 2 && int.TryParse(parts[0], out int pid) && long.TryParse(parts[1], out long ticks) ? (pid, ticks) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Läuft der Prozess noch, der den Auftrag angenommen hat? Gleiche Id und Startzeit (Ids werden wiederverwendet).</summary>
    private static bool Alive((int Pid, long StartTicks) owner)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(owner.Pid);
            return !p.HasExited && Math.Abs(p.StartTime.ToUniversalTime().Ticks - owner.StartTicks) < TimeSpan.TicksPerSecond;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Im laufenden Programm: Exitcode eines Auftrags für den wartenden zweiten Start hinterlegen.</summary>
    public static void Reply(string id, int code)
    {
        try
        {
            string file = ReplyFile(id);
            File.WriteAllText(file + ".tmp", code.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch
        {
            // der zweite Start bekommt dann 1, sobald das Programm endet
        }
    }

    /// <summary>Antwort auf die Bitte ums Beenden: eine Wiederherstellung oder ein Rettungsstick läuft, das Programm bleibt offen.</summary>
    public const int ExclusiveWork = 75;

    /// <summary>Hinterlegte Antwort abholen, ohne zu warten; null, wenn (noch) keine da ist.</summary>
    public static int? TakeReply(string id)
    {
        try
        {
            string file = ReplyFile(id);
            if (!File.Exists(file)) return null;
            int? code = int.TryParse(File.ReadAllText(file), out int c) ? c : null;
            File.Delete(file);
            return code;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Im zweiten Start: warten, bis das laufende Programm den Auftrag erledigt hat, und dessen Exitcode liefern.
    /// Endet das laufende Programm vorher (ohne Antwort), ist das Ergebnis 1.
    /// </summary>
    public int WaitForReply(string id)
    {
        string file = ReplyFile(id);
        while (true)
        {
            try
            {
                if (File.Exists(file))
                {
                    int code = int.TryParse(File.ReadAllText(file), out int c) ? c : 1;
                    try { File.Delete(file); } catch { }
                    return code;
                }
            }
            catch
            {
                // gerade beim Schreiben: gleich noch einmal
            }
            bool gone;
            if (_receiver is { } receiver)
            {
                Thread.Sleep(500);
                gone = !Alive(receiver);
            }
            else
            {
                // ohne Angabe zum Besitzer: auf das Ende irgendeines Gimbo warten
                try
                {
                    gone = _mutex.WaitOne(500);
                    if (gone) _mutex.ReleaseMutex();
                }
                catch (AbandonedMutexException)
                {
                    gone = true;
                    try { _mutex.ReleaseMutex(); } catch { }
                }
            }
            if (gone)
            {
                // das Programm, das den Auftrag hatte, ist beendet: eine Antwort kann noch knapp davor gekommen sein
                if (File.Exists(file)) continue;
                return 1;
            }
        }
    }

    private static readonly object TakeLock = new();

    /// <summary>Wartende Aufträge abholen (und löschen); ältere als zwei Minuten verfallen.</summary>
    private static List<Request> TakeCommands()
    {
        var list = new List<Request>();
        // Rückrufe des Thread-Pools können gleichzeitig laufen: sonst läse jeder dieselbe Datei und der doppelte Auftrag meldete früh 0
        lock (TakeLock)
        try
        {
            if (!Directory.Exists(RequestFolder)) return list;
            foreach (var f in Directory.GetFiles(RequestFolder, "*.json").Order())
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromMinutes(2)
                        && JsonSerializer.Deserialize<Request>(File.ReadAllText(f)) is { Args: not null } r)
                        list.Add(r);
                }
                catch
                {
                    // unlesbar: verwerfen
                }
                try { File.Delete(f); } catch { }
            }
        }
        catch
        {
            // ohne Aufträge weiter
        }
        return list;
    }

    /// <summary>Beim Start: liegengebliebene Aufträge verwerfen (sie gehörten zu einem früheren Lauf).</summary>
    public static void DropStaleCommands()
    {
        try
        {
            if (!Directory.Exists(RequestFolder)) return;
            foreach (var f in Directory.GetFiles(RequestFolder))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromMinutes(2)) File.Delete(f);
        }
        catch
        {
            // egal
        }
    }

    public void OnRequests(Action show, Action auto, Action<string[], string?> command)
    {
        if (_show != null) _waitShow = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);
        if (_auto != null) _waitAuto = ThreadPool.RegisterWaitForSingleObject(_auto, (_, _) => auto(), null, Timeout.Infinite, executeOnlyOnce: false);
        if (_command != null)
            _waitCommand = ThreadPool.RegisterWaitForSingleObject(_command, (_, _) =>
            {
                foreach (var r in TakeCommands()) command(r.Args, r.Reply);
            }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _waitShow?.Unregister(null);
        _waitAuto?.Unregister(null);
        _waitCommand?.Unregister(null);
        _show?.Dispose();
        _auto?.Dispose();
        _command?.Dispose();
        _running?.Dispose();
        if (_owner)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
    }
}

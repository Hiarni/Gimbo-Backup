using System.Diagnostics;
using System.Runtime.InteropServices;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Rescue;

/// <summary>Was die Rettungsumgebung drumherum braucht: Start vorbereiten, Netzwerk, BitLocker, Neustart, Eingabeaufforderung.</summary>
internal static partial class PeEnvironment
{
    public static bool IsPe { get; } = StoreFinder.IsRescueEnvironment();

    private static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    /// <summary>Beim Start in WinRE: Geräte und Netzwerk einrichten, Höchstleistung einschalten (Zurückschreiben geht schneller).</summary>
    public static void Prepare(string? keyboardLayout)
    {
        if (!IsPe) return;
        Run(Sys("wpeinit.exe"), "", 120_000);
        // Belegung des PCs für Kennwort- und Pfadeingaben; scheitert es, bleibt die von WinRE
        if (RescueConfig.KeyboardArgument(keyboardLayout) is { } kb) Run(Sys("wpeutil.exe"), "SetKeyboardLayout " + kb, 15_000);
        Run(Sys("powercfg.exe"), "/s 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", 15_000);
    }

    public static bool HasRecoveryMenu => IsPe && File.Exists(RecoveryMenu);

    private static string RecoveryMenu => Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, @"sources\recovery\recenv.exe");

    public static void OpenRecoveryMenu() => Run(RecoveryMenu, "", -1);

    public static void CommandPrompt()
    {
        try { Console.Clear(); } catch { }
        Console.WriteLine(L.T("Eingabeaufforderung. Mit „exit“ geht es zurück zu Gimbo Backup.", "Command prompt. Type “exit” to return to Gimbo Backup."));
        Run(Sys("cmd.exe"), "/k", -1, ownConsole: true);
    }

    public static void Reboot()
    {
        if (IsPe) Run(Sys("wpeutil.exe"), "reboot", 30_000);
        Environment.Exit(0);
    }

    public static void Shutdown()
    {
        if (IsPe) Run(Sys("wpeutil.exe"), "shutdown", 30_000);
        Environment.Exit(0);
    }

    /// <summary>Netzwerk starten (in WinRE nicht immer schon geschehen) und Ordner verbinden. null = verbunden, sonst Fehlertext.</summary>
    public static string? ConnectShare(string unc, string? user, string? password)
    {
        if (IsPe) Run(Sys("wpeutil.exe"), "InitializeNetwork", 120_000);
        string share = unc.TrimEnd('\\');
        int rc = Connect(share, user, password);
        // 1219: mit diesem Server schon unter anderen Anmeldedaten verbunden. Reicht deren Zugriff nicht, die alten Verbindungen trennen und neu anmelden.
        if (rc == 1219)
        {
            if (CanList(share)) return null;
            string server = Server(share);
            var before = Connected.Where(c => Server(c.Share).Equals(server, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var old in before) WNetCancelConnection2(old.Share, 0, true);
            WNetCancelConnection2($@"\\{server}\IPC$", 0, true);
            rc = Connect(share, user, password);
            // neue Anmeldung gescheitert (vertippt): die alten wiederherstellen, dort kann die schon gefundene Sicherung liegen
            if (rc != 0)
                foreach (var old in before) Connect(old.Share, old.User, old.Password);
            else
                Connected.RemoveAll(before.Contains);
        }
        if (rc == 0)
        {
            Connected.Add((share, user, password));
            return null;
        }
        return new System.ComponentModel.Win32Exception(rc).Message + $" ({rc})";
    }

    /// <summary>In dieser Sitzung verbundene Netzwerkordner mit ihrer Anmeldung (nur im Speicher).</summary>
    private static readonly List<(string Share, string? User, string? Password)> Connected = new();

    private static int Connect(string share, string? user, string? password)
    {
        var res = new NETRESOURCE { dwType = 1, lpRemoteName = share };
        return WNetAddConnection2(ref res, string.IsNullOrEmpty(password) ? null : password, string.IsNullOrEmpty(user) ? null : user, 0);
    }

    private static string Server(string unc) => unc.TrimStart('\\').Split('\\')[0];

    private static bool CanList(string folder)
    {
        try
        {
            _ = Directory.EnumerateFileSystemEntries(folder).Any();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>BitLocker-Laufwerk mit dem 48-stelligen Wiederherstellungsschlüssel entsperren. null = entsperrt, sonst Fehlertext.</summary>
    public static string? UnlockBitLocker(string letter, string key)
    {
        string bde = Sys("manage-bde.exe");
        if (!File.Exists(bde)) return L.T("BitLocker-Werkzeug (manage-bde) fehlt in dieser Umgebung.", "The BitLocker tool (manage-bde) is missing in this environment.");
        var r = SystemTools.RunAsync(bde, ["-unlock", letter, "-RecoveryPassword", key.Trim()], TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
        return r.Ok ? null : r.Tail(3);
    }

    /// <summary>Gesperrte BitLocker-Laufwerke (sichtbar, aber nicht lesbar).</summary>
    public static List<string> LockedVolumes()
    {
        var list = new List<string>();
        var catalog = Core.Disks.DiskCatalog.Read();
        foreach (var v in catalog.Volumes)
        {
            if (v.Letter == null || catalog.Locate(v) is not { } loc) continue;
            bool readable;
            try { readable = v.FileSystem.Length > 0 && Directory.Exists(v.Letter + "\\"); }
            catch { readable = false; }
            if (!readable && RescueBootEntry.IsBitLocker(loc.Disk.Number, loc.Partition.Offset)) list.Add(v.Letter);
        }
        return list;
    }

    private static void Run(string exe, string args, int timeoutMs, bool ownConsole = false)
    {
        try
        {
            if (!File.Exists(exe)) return;
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = !ownConsole && timeoutMs >= 0 };
            using var p = Process.Start(psi);
            if (p == null) return;
            if (timeoutMs < 0) p.WaitForExit();
            else if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } }
        }
        catch
        {
            // Hilfsprogramm fehlt oder scheitert: die Rettung geht trotzdem weiter
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NETRESOURCE
    {
        public int dwScope;
        public int dwType;
        public int dwDisplayType;
        public int dwUsage;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpLocalName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpRemoteName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpComment;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpProvider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2(ref NETRESOURCE res, string? password, string? user, int flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2(string name, int flags, [MarshalAs(UnmanagedType.Bool)] bool force);
}

/// <summary>Protokoll des Rettungswerkzeugs: Datei im Temp-Ordner, Warnungen und Fehler auch für die Abschlussanzeige.</summary>
internal sealed class RescueLog : IRunLog, IDisposable
{
    private readonly object _lock = new();
    private readonly StreamWriter? _file;

    public List<string> Problems { get; } = new();

    public string? Path { get; }

    /// <summary>Zusätzlich in die Konsole schreiben (Befehlszeilen-Modus).</summary>
    public bool Echo { get; init; }

    public RescueLog(string? path = null)
    {
        try
        {
            Path = path ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gimbo-rettung-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            _file = new StreamWriter(Path, append: true) { AutoFlush = true };
        }
        catch
        {
            Path = null;
        }
    }

    public void Write(LogLevel level, string text)
    {
        lock (_lock)
        {
            string tag = level switch { LogLevel.Warning => "WARN ", LogLevel.Error => "FEHLER", _ => "INFO " };
            try { _file?.WriteLine($"{DateTime.Now:HH:mm:ss} {tag} {text}"); } catch { }
            if (level != LogLevel.Info) Problems.Add(text);
            if (Echo) Console.WriteLine($"{tag} {text}");
        }
    }

    public void Dispose() => _file?.Dispose();
}

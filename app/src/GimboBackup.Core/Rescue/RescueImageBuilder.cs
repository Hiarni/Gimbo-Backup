using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Rescue;

/// <summary>Baut das Rettungs-Abbild aus einer Kopie der Windows-Wiederherstellungsumgebung (DISM, eigener Ordner, Original unberührt), in der das Rettungswerkzeug statt des Menüs startet; wiederverwendet, solange Quelle, Werkzeug und Einstellungen gleich sind.</summary>
public sealed class RescueImageBuilder(string workDir)
{
    public string WorkDir { get; } = workDir;

    public string WimPath => Path.Combine(WorkDir, "boot.wim");

    private string StampPath => Path.Combine(WorkDir, "boot.json");

    private string MountDir => Path.Combine(WorkDir, "mount");

    private string TempWim => Path.Combine(WorkDir, "boot.tmp.wim");

    private static readonly TimeSpan DismTimeout = TimeSpan.FromMinutes(30);

    /// <summary>Eigener DISM-Arbeitsordner: sonst kopiert DISM nach %TEMP%, und hinter der Junction eines normalen Kontos (RAM-Disk) scheitert es am geerbten Junction-Schutz (Fehler 448).</summary>
    private string[] Dism(params string[] args)
    {
        string scratch = Directory.CreateDirectory(Path.Combine(WorkDir, "scratch")).FullName;
        return ["/English", .. args, "/ScratchDir:" + scratch];
    }

    /// <summary>Standard-Arbeitsordner (ohne Leerzeichen, für DISM und den Starteintrag unproblematisch).</summary>
    public static string DefaultWorkDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GimboBackup", "Rettung");

    /// <summary>Arbeitsordner samt Elternordnern unter ProgramData nur für Administratoren, sonst könnte ein normales Konto sie vorher anlegen und den Arbeitsordner austauschen.</summary>
    public static void SecureWorkDir(string workDir) =>
        SecureFolder.AdminOnlyBelow(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), workDir);

    /// <summary>Liefert ein aktuelles Abbild (baut es, wenn nötig). Fortschritt 0 bis 1 in <see cref="RunProgress.Fraction"/>.</summary>
    public async Task<RescueBuildStamp> EnsureAsync(string toolExe, RescueConfig config, IProgress<RunProgress>? progress, IRunLog? log, CancellationToken ct)
    {
        // Vor dem Wiederverwenden: der Ordner darf nur Administratoren gehören, sonst könnte das Abbild untergeschoben sein
        SecureWorkDir(WorkDir);
        var winre = WinRe.Locate();
        if (!winre.Found || winre.WimPath == null) throw new IOException(winre.Note);
        var src = new FileInfo(winre.WimPath);
        var stamp = new RescueBuildStamp
        {
            SourceSize = src.Length,
            SourceTime = src.LastWriteTimeUtc,
            ToolHash = HashFile(toolExe),
            ConfigHash = HashConfig(config),
        };
        if (ReadStamp() is { } old && File.Exists(WimPath) && old.SourceSize == stamp.SourceSize && old.SourceTime == stamp.SourceTime
            && old.ToolHash == stamp.ToolHash && old.ConfigHash == stamp.ConfigHash && old.WinloadEfi.Length + old.WinloadExe.Length > 0)
        {
            log.Info(L.T("Rettungs-Abbild ist aktuell, wird wiederverwendet.", "Rescue image is up to date and reused."));
            progress?.Report(new RunProgress(RunPhase.Done, 1, 1));
            return old;
        }

        // Kopie plus eingehängtes, ausgepacktes Abbild (deutlich größer als die WIM-Datei) plus Puffer für DISM
        long need = src.Length * 4 + (1L << 30);
        string root = Path.GetPathRoot(WorkDir)!;
        if (Native.GetDiskFreeSpaceEx(root, out ulong free, out _, out _) && (long)free < need)
            throw new IOException(L.T($"Zu wenig Platz auf {root.TrimEnd('\\')}: für die Rettung werden etwa {Fmt.Bytes(need)} vorübergehend gebraucht.",
                                      $"Not enough space on {root.TrimEnd('\\')}: the rescue temporarily needs about {Fmt.Bytes(need)}."));

        await DiscardStaleMountAsync(log, ct).ConfigureAwait(false);
        TryDelete(TempWim);

        // 1. Kopie der Wiederherstellungsumgebung (0–25 %)
        log.Info(L.T($"Windows-Wiederherstellungsumgebung kopieren ({Fmt.Bytes(src.Length)})", $"Copying Windows recovery environment ({Fmt.Bytes(src.Length)})"));
        try
        {
            await CopyWithProgressAsync(src.FullName, TempWim, (d, t) => progress?.Report(new RunProgress(RunPhase.Copy, d / 4, t)), ct).ConfigureAwait(false);
            File.SetAttributes(TempWim, FileAttributes.Normal);
        }
        catch
        {
            TryDelete(TempWim); // eine halbe Kopie (0,5–1 GB) nicht liegen lassen
            throw;
        }

        // 2. Einhängen (25–45 %)
        progress?.Report(new RunProgress(RunPhase.Prepare, 25, 100));
        Directory.CreateDirectory(MountDir);
        string dismLog = Path.Combine(WorkDir, "dism.log");
        bool committed = false;
        try
        {
            // Auch ein abgebrochenes Einhängen (Zeitüberschreitung, Abbrechen) wird unten wieder verworfen
            await SystemTools.RunCheckedAsync("dism.exe", Dism("/Mount-Image", "/ImageFile:" + TempWim, "/Index:1", "/MountDir:" + MountDir, "/LogPath:" + dismLog),
                DismTimeout, log, ct).ConfigureAwait(false);

            // 3. Werkzeug und Start einbauen (45–50 %)
            progress?.Report(new RunProgress(RunPhase.Copy, 45, 100));
            string folder = Path.Combine(MountDir, RescueNames.ImageFolder);
            Directory.CreateDirectory(folder);
            WritePrivileged(Path.Combine(folder, RescueNames.ToolExe), File.ReadAllBytes(toolExe));
            WritePrivileged(Path.Combine(folder, RescueNames.ConfigFile), config.ToJson());
            // Statt des Wiederherstellungsmenüs startet das Rettungswerkzeug; das Menü bleibt von dort aus erreichbar.
            WritePrivileged(Path.Combine(MountDir, "Windows", "System32", "winpeshl.ini"),
                Encoding.ASCII.GetBytes("[LaunchApps]\r\n%SYSTEMDRIVE%\\" + RescueNames.ImageFolder + "\\" + RescueNames.ToolExe + "\r\n"));
            stamp.WinloadEfi = FirstExisting(MountDir, @"Windows\System32\winload.efi", @"Windows\System32\boot\winload.efi") ?? "";
            stamp.WinloadExe = FirstExisting(MountDir, @"Windows\System32\winload.exe", @"Windows\System32\boot\winload.exe") ?? "";
            if (stamp.WinloadEfi.Length + stamp.WinloadExe.Length == 0)
                throw new IOException(L.T("In der Wiederherstellungsumgebung fehlt der Windows-Lader (winload).", "The Windows loader (winload) is missing in the recovery environment."));

            // 4. Übernehmen (50–100 %)
            progress?.Report(new RunProgress(RunPhase.Commit, 50, 100));
            log.Info(L.T("Rettungs-Abbild schreiben", "Writing rescue image"));
            await SystemTools.RunCheckedAsync("dism.exe", Dism("/Unmount-Image", "/MountDir:" + MountDir, "/Commit", "/LogPath:" + dismLog),
                DismTimeout, log, ct).ConfigureAwait(false);
            committed = true;
        }
        finally
        {
            if (!committed)
            {
                var discard = await SystemTools.RunAsync("dism.exe", Dism("/Unmount-Image", "/MountDir:" + MountDir, "/Discard"), DismTimeout, CancellationToken.None).ConfigureAwait(false);
                // Gescheiterter Bau: Kopie (0,5–1 GB) und Einhängeordner nur entfernen, wenn sicher nichts mehr eingehängt ist, sonst räumt DiscardStaleMountAsync beim nächsten Lauf auf.
                if (!discard.Ok && MountDirEmpty())
                    await SystemTools.RunAsync("dism.exe", Dism("/Cleanup-Mountpoints"), DismTimeout, CancellationToken.None).ConfigureAwait(false);
                if (discard.Ok || MountDirEmpty())
                {
                    TryDeleteDir(MountDir);
                    TryDelete(TempWim);
                }
            }
        }
        TryDeleteDir(MountDir);
        File.Move(TempWim, WimPath, overwrite: true);
        File.WriteAllBytes(StampPath, JsonSerializer.SerializeToUtf8Bytes(stamp, RescueJson.Default.RescueBuildStamp));
        log.Info(L.T($"Rettungs-Abbild fertig ({Fmt.Bytes(new FileInfo(WimPath).Length)})", $"Rescue image ready ({Fmt.Bytes(new FileInfo(WimPath).Length)})"));
        progress?.Report(new RunProgress(RunPhase.Done, 100, 100));
        return stamp;
    }

    private RescueBuildStamp? ReadStamp()
    {
        try { return File.Exists(StampPath) ? JsonSerializer.Deserialize(File.ReadAllBytes(StampPath), RescueJson.Default.RescueBuildStamp) : null; }
        catch { return null; }
    }

    /// <summary>Ein abgebrochener Lauf kann das Abbild eingehängt lassen, und auch ein leerer Ordner kann bei DISM noch als eingehängt gelten (etwa nach Neustart): immer erst verwerfen, dann aufräumen.</summary>
    private async Task DiscardStaleMountAsync(IRunLog? log, CancellationToken ct)
    {
        if (!Directory.Exists(MountDir)) return;
        log.Info(L.T("Altes eingehängtes Rettungs-Abbild verwerfen", "Discarding old mounted rescue image"));
        await SystemTools.RunAsync("dism.exe", Dism("/Unmount-Image", "/MountDir:" + MountDir, "/Discard"), DismTimeout, ct).ConfigureAwait(false);
        await SystemTools.RunAsync("dism.exe", Dism("/Cleanup-Mountpoints"), DismTimeout, ct).ConfigureAwait(false);
        if (Directory.EnumerateFileSystemEntries(MountDir).Any())
            throw new IOException(L.T("Ein altes Rettungs-Abbild ist noch eingehängt. Bitte den PC neu starten und es dann noch einmal versuchen.",
                                      "An old rescue image is still mounted. Please restart the PC and try again."));
        TryDeleteDir(MountDir);
    }

    private static string? FirstExisting(string root, params string[] rel)
    {
        foreach (var r in rel)
            if (File.Exists(Path.Combine(root, r))) return "\\" + r;
        return null;
    }

    /// <summary>Schreibt auch, wo im Abbild nur TrustedInstaller schreiben darf: mit dem Wiederherstellungs-Recht (FILE_FLAG_BACKUP_SEMANTICS) gilt die Zugriffsliste nicht.</summary>
    internal static unsafe void WritePrivileged(string path, byte[] data)
    {
        try
        {
            File.WriteAllBytes(path, data);
            return;
        }
        catch (UnauthorizedAccessException)
        {
        }
        Native.EnsureBackupPrivileges();
        const uint GENERIC_WRITE = 0x40000000, CREATE_ALWAYS = 2, FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        using var h = Native.CreateFile(@"\\?\" + Path.GetFullPath(path), GENERIC_WRITE, 0, 0, CREATE_ALWAYS, FILE_FLAG_BACKUP_SEMANTICS, 0);
        if (h.IsInvalid) throw Native.Error(path);
        using var fs = new FileStream(h, FileAccess.Write);
        fs.Write(data);
    }

    private bool MountDirEmpty()
    {
        try { return !Directory.Exists(MountDir) || !Directory.EnumerateFileSystemEntries(MountDir).Any(); }
        catch { return false; }
    }

    /// <param name="mode">FileMode.CreateNew, wo eine schon vorhandene Datei nie weiterverwendet werden darf (Starteintrag).</param>
    /// <param name="durable">Bis auf die Platte schreiben (Starteintrag: ein Stromausfall darf kein halbes Abbild hinterlassen).</param>
    internal static async Task CopyWithProgressAsync(string from, string to, Action<long, long>? progress, CancellationToken ct, FileMode mode = FileMode.Create, bool durable = false)
    {
        const int Buffer = 4 << 20;
        await using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, Buffer, FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using var dst = new FileStream(to, mode, FileAccess.Write, FileShare.None, Buffer, FileOptions.Asynchronous);
        long total = src.Length, done = 0;
        dst.SetLength(total);
        var buf = new byte[Buffer];
        int n;
        while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            progress?.Invoke(done, total);
        }
        await dst.FlushAsync(ct).ConfigureAwait(false);
        if (durable) dst.Flush(true);
    }

    internal static string HashFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    private static string HashConfig(RescueConfig config)
    {
        var created = config.Created;
        config.Created = default;
        try { return Convert.ToHexString(SHA256.HashData(config.ToJson())); }
        finally { config.Created = created; }
    }

    internal static void TryDelete(string path)
    {
        try { if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } } catch { }
    }

    /// <summary>Löscht einen Ordnerbaum, aber nur Ordner, in denen kein Konto ohne Adminrechte etwas ändern kann: sonst könnte es mitten im Löschen einen Unterordner gegen eine Verknüpfung tauschen und das Löschen mit Adminrechten woandershin lenken. Verknüpfungen werden nur selbst entfernt.</summary>
    public static void TryDeleteDir(string path)
    {
        try
        {
            var top = new DirectoryInfo(path);
            if (!top.Exists) return;
            // Verknüpfung (Junction, symbolischer Link): nur sie selbst entfernen, nie im Ziel etwas ändern oder löschen
            if ((top.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                top.Delete(false);
                return;
            }
            DeleteLocked(top, SecureFolder.UnsplitAdmin());
        }
        catch { }
    }

    private static void DeleteLocked(DirectoryInfo dir, System.Security.Principal.SecurityIdentifier? self)
    {
        if (SecureFolder.Writable(dir.GetAccessControl(System.Security.AccessControl.AccessControlSections.Owner | System.Security.AccessControl.AccessControlSections.Access),
                                  SecureFolder.Change, self))
            return;
        foreach (var e in dir.EnumerateFileSystemInfos())
        {
            try
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if (e is DirectoryInfo link) link.Delete(false);
                    else e.Delete();
                }
                else if (e is DirectoryInfo d) DeleteLocked(d, self);
                else
                {
                    e.Attributes = FileAttributes.Normal;
                    e.Delete();
                }
            }
            catch
            {
                // was bleibt, lässt das Löschen des Ordners scheitern
            }
        }
        dir.Delete(false);
    }
}

using System.Globalization;
using System.Runtime.InteropServices;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Rescue;

/// <summary>Richtet einen Rettungsstick ein: löschen, eine FAT32-Partition (startet auf jedem UEFI-PC), Startmanager dieses Windows, eigenes Startmenü, Abbild; danach Abbild zurücklesen und vergleichen.</summary>
public static class RescueStick
{
    /// <summary>Darüber formatiert Windows kein FAT32: größere Sticks bekommen eine Partition dieser Größe.</summary>
    private const long MaxFat32 = 32000L << 20;

    /// <summary>Größere Platten sind meist Sicherungsplatten: nie anbieten, nie löschen. Dezimal wie auf der Packung („256 GB“ passt, „320 GB“-USB-Platten nicht); eigentlicher Schutz ist <see cref="BackupRefusal"/>, die Grenze fängt nur Unbekanntes ab.</summary>
    public const long MaxStickSize = 300_000_000_000L;

    /// <summary>Kleinere Platten tauchen gar nicht erst in der Auswahl auf (das Rettungs-Abbild braucht etwa 700 MB).</summary>
    public const long MinStickSize = 900L << 20;

    /// <summary>Darf diese Platte ein Rettungsstick werden? null = ja, sonst der Grund. allowVirtual nur für den Echttest mit VHDX.</summary>
    public static string? Refusal(DiskInfo disk, long wimSize, bool allowVirtual = false)
    {
        if (disk.IsSystem) return L.T("Auf dieser Platte läuft Windows.", "Windows runs on this disk.");
        if (disk.HasPageFile) return L.T("Auf dieser Platte liegt die Auslagerungsdatei.", "The page file is on this disk.");
        if (disk.HasBootPartition) return L.T("Hier liegt die Startpartition von Windows.", "The Windows boot partition is on this disk.");
        // dynamisch oder im Speicherpool: die Volumes hängen nicht sicher an den Partitionen, die Prüfung auf Sicherungen sähe sie nicht
        if (disk.Unsupported is { } unsupported) return unsupported;
        // offline (etwa ein Klon neben dem Original): ohne Volumes fände die Prüfung auf Sicherungen nichts
        if (disk.IsOffline) return L.T("Die Platte ist offline, ihr Inhalt lässt sich nicht prüfen.", "The disk is offline, its contents cannot be checked.");
        if (!disk.IsRemovable && disk.Bus != "USB" && !(allowVirtual && disk.IsVirtual)) return L.T("Das ist kein USB-Stick.", "This is not a USB stick.");
        if (disk.IsWriteProtected) return L.T("Der Stick ist schreibgeschützt.", "The stick is write-protected.");
        if (disk.Size < wimSize + (200L << 20)) return L.T($"Der Stick ist zu klein, gebraucht werden mindestens {Fmt.Bytes(wimSize + (200L << 20))}.", $"The stick is too small, at least {Fmt.Bytes(wimSize + (200L << 20))} is needed.");
        if (disk.Size >= MaxStickSize) return L.T($"Die Platte ist mit {Fmt.Bytes(disk.Size)} zu groß für einen Rettungsstick, vermutlich ist es eine USB-Platte.", $"At {Fmt.Bytes(disk.Size)} the disk is too large for a rescue stick, it is probably a USB disk.");
        return null;
    }

    /// <summary>Liegt auf der Platte ein Aufgabenziel (<paramref name="jobVolumes"/>, „\\?\Volume{…}\“) oder ein Sicherungsspeicher? null = nein, sonst der Grund; gesperrtes BitLocker gilt nie als leer. <paramref name="hasStore"/> und <paramref name="isBitLocker"/> nur für Tests.</summary>
    public static string? BackupRefusal(DiskInfo disk, IReadOnlyCollection<string> jobVolumes, Func<string, bool>? hasStore = null, Func<int, long, bool>? isBitLocker = null,
                                       IReadOnlyCollection<string>? programVolumes = null, CancellationToken ct = default)
    {
        // Gimbo läuft von dieser Platte (portabel vom Stick): gewaltsam ausgehängt fehlte dem laufenden Programm sein Code
        programVolumes ??= Imaging.WindowsRestore.ProgramPaths().Select(Jobs.RunOverlap.VolumeOf).OfType<string>().ToList();
        var program = new HashSet<string>(programVolumes.Select(NormalizeVolumeId), StringComparer.OrdinalIgnoreCase);
        string? unreadable = null;
        hasStore ??= root => StoreFinder.HasStore(root, out unreadable, ct);
        isBitLocker ??= RescueBootEntry.IsBitLocker;
        var keep = new HashSet<string>(jobVolumes.Select(NormalizeVolumeId), StringComparer.OrdinalIgnoreCase);
        foreach (var p in disk.Partitions)
        {
            // Ohne lesbares Dateisystem (gesperrtes BitLocker, auch ohne eingebundenes Volume): am Startsektor erkennen
            if ((p.Volume == null || p.Volume.FileSystem.Length == 0) && isBitLocker(disk.Number, p.Offset))
            {
                string locked = p.Volume is { } lv ? lv.Letter ?? (lv.Label.Length > 0 ? lv.Label : lv.Display) : p.Display;
                return L.T($"Auf {locked} ist ein gesperrtes BitLocker-Laufwerk. Erst entsperren, dann prüft Gimbo, ob Sicherungen darauf liegen.",
                           $"{locked} is a locked BitLocker drive. Unlock it first, then Gimbo checks whether backups are stored on it.");
            }
            if (p.Volume is not { } v) continue;
            string name = v.Letter ?? (v.Label.Length > 0 ? v.Label : v.Display);
            if (v.GuidPath.Length > 0 && program.Contains(NormalizeVolumeId(v.GuidPath)))
                return L.T($"Gimbo Backup läuft von {name}. Diese Platte kann nicht als Rettungsstick gelöscht werden.",
                           $"Gimbo Backup is running from {name}. This disk cannot be erased as a rescue stick.");
            if (v.GuidPath.Length > 0 && keep.Contains(NormalizeVolumeId(v.GuidPath)))
                return L.T($"Auf {name} sichert eine Aufgabe von Gimbo Backup. Diese Platte wird nie als Rettungsstick gelöscht.",
                           $"A Gimbo Backup task backs up to {name}. This disk is never erased as a rescue stick.");
            string root = v.GuidPath.Length > 0 ? v.GuidPath : v.Letter != null ? v.Letter + "\\" : "";
            if (root.Length > 0 && v.FileSystem.Length > 0 && hasStore(root))
                return unreadable != null
                    ? L.T($"Auf {name} kann Gimbo den Ordner {unreadable} nicht lesen und nicht prüfen, ob dort Sicherungen liegen. Diese Platte wird nicht gelöscht.",
                          $"On {name} Gimbo cannot read the folder {unreadable} to check for backups. This disk is not erased.")
                    : L.T($"Auf {name} liegen Sicherungen von Gimbo Backup. Diese Platte wird nie als Rettungsstick gelöscht.",
                           $"{name} holds Gimbo Backup backups. This disk is never erased as a rescue stick.");
        }
        return null;
    }

    /// <summary>Partitionen, deren Inhalt Windows nicht lesen kann (Linux, Mac, unformatiert, beschädigt): die Prüfung auf Sicherungen sieht dort nichts. Kein Grund abzulehnen (Linux-Live-Stick), aber vor dem Löschen zu sagen.</summary>
    public static List<string> UnreadableParts(DiskInfo disk) =>
        disk.Partitions.Where(p => p.Role is not (PartitionRole.Msr or PartitionRole.Extended) && string.IsNullOrEmpty(p.Volume?.FileSystem))
            .Select(p => (p.Volume?.Letter is { } letter ? letter.TrimEnd('\\') + " " : p.Number > 0 ? L.T($"Partition {p.Number} ", $"Partition {p.Number} ") : "") + $"({Fmt.Bytes(p.Length)})").ToList();

    private static string NormalizeVolumeId(string id) => id.Trim().TrimEnd('\\');

    /// <summary>Platten, die als Rettungsstick angeboten werden: Wechseldatenträger oder USB, die <see cref="Refusal"/> zulässt.</summary>
    public static List<DiskInfo> Candidates(DiskCatalogSnapshot catalog) =>
        catalog.Disks.Where(d => d.Size >= MinStickSize && Refusal(d, 0) == null).OrderBy(d => d.Number).ToList();

    /// <summary>Wie <see cref="Candidates(DiskCatalogSnapshot)"/>, ohne Platten mit Sicherungen; die kommen mit Grund in <paramref name="refused"/>, damit die Seite sagen kann, warum sie fehlen.</summary>
    public static List<DiskInfo> Candidates(DiskCatalogSnapshot catalog, IReadOnlyCollection<string> jobVolumes, out List<(DiskInfo Disk, string Reason)> refused, Func<string, bool>? hasStore = null, Func<int, long, bool>? isBitLocker = null,
                                          CancellationToken ct = default)
    {
        var ok = new List<DiskInfo>();
        refused = [];
        foreach (var d in Candidates(catalog))
        {
            if (BackupRefusal(d, jobVolumes, hasStore, isBitLocker, ct: ct) is { } why) refused.Add((d, why));
            else ok.Add(d);
        }
        return ok;
    }

    /// <summary>Ist das noch dieselbe Platte wie beim Auswählen (Nummer, Größe, Modell, Seriennummer)? Vor dem Löschen strenger: <see cref="DiskIdentity.Describes"/>.</summary>
    public static bool Matches(DiskInfo disk, DiskIdentity expected) =>
        disk.Number == expected.Number && Same(disk.Identity, expected);

    /// <summary>Gleiche Hardware (Größe, Modell, Seriennummer); Partitionstabelle und Kennungen dürfen sich ändern.</summary>
    public static bool Same(DiskIdentity a, DiskIdentity b) =>
        a.Size == b.Size && string.Equals(a.Model.Trim(), b.Model.Trim(), StringComparison.Ordinal) && string.Equals(a.Serial.Trim(), b.Serial.Trim(), StringComparison.Ordinal);

    /// <param name="jobVolumes">Volume-Kennungen der Ziele aller Aufgaben: Platten damit werden nie gelöscht.</param>
    public static async Task<string> CreateAsync(DiskIdentity expected, string wim, RescueBuildStamp stamp, IReadOnlyCollection<string> jobVolumes, IProgress<RunProgress>? progress, IRunLog? log, CancellationToken ct, bool allowVirtual = false)
    {
        if (RescuePlatform.Unsupported() is { } arch) throw new IOException(arch);
        // Unmittelbar vor dem Löschen: ist es noch derselbe Stick, den der Benutzer bestätigt hat, und liegen keine Sicherungen darauf?
        var catalog = DiskCatalog.Read();
        var disk = catalog.Disk(expected.Number);
        // Auch Datenträger-Kennung vergleichen: zwei gleiche Sticks ohne Seriennummer können während des Abbild-Baus getauscht werden
        if (disk == null || !expected.Describes(disk))
            throw new IOException(L.T("Der Stick wurde abgezogen oder gewechselt. Bitte ihn in der Liste neu wählen.", "The stick was removed or changed. Please choose it again in the list."));
        long wimSize = new FileInfo(wim).Length;
        if (Refusal(disk, wimSize, allowVirtual) is { } why) throw new IOException(why);
        if (BackupRefusal(disk, jobVolumes) is { } backup) throw new IOException(backup);
        string sdi = RescueBootEntry.BootSdi() ?? throw new IOException(L.T("boot.sdi fehlt in Windows\\Boot.", "boot.sdi is missing in Windows\\Boot."));
        var efiSource = EfiBootSource(catalog) ?? throw new IOException(L.T("Der UEFI-Startmanager von Windows wurde nicht gefunden.", "The Windows UEFI boot manager was not found."));
        if (stamp.WinloadEfi.Length == 0) throw new IOException(L.T("Der UEFI-Lader fehlt in der Wiederherstellungsumgebung.", "The UEFI loader is missing in the recovery environment."));

        // 1. Stick löschen und formatieren
        string letter = FreeLetter() ?? throw new IOException(L.T("Kein Laufwerksbuchstabe frei.", "No drive letter available."));
        log.Info(L.T($"Stick {disk.Model} ({Fmt.Bytes(disk.Size)}) löschen und als {letter} formatieren", $"Erasing stick {disk.Model} ({Fmt.Bytes(disk.Size)}) and formatting as {letter}"));
        progress?.Report(new RunProgress(RunPhase.Prepare, 0, 0));
        Erase(expected, log);
        // nicht in %TEMP%: ein ausgetauschtes Skript könnte diskpart eine andere Platte löschen lassen
        string scriptFile = AdminTemp.NewFile("gimbo-stick", ".txt");
        File.WriteAllText(scriptFile, StickScript(disk.Number, disk.Size, letter[0]));
        try
        {
            await SystemTools.RunCheckedAsync("diskpart.exe", ["/s", scriptFile], TimeSpan.FromMinutes(10), log, ct).ConfigureAwait(false);
        }
        finally
        {
            RescueImageBuilder.TryDelete(scriptFile);
        }
        string root = letter + "\\";
        for (int i = 0; i < 40 && !Directory.Exists(root); i++) await Task.Delay(250, ct).ConfigureAwait(false);
        if (!Directory.Exists(root)) throw new IOException(L.T($"Der formatierte Stick erscheint nicht als {letter}.", $"The formatted stick does not appear as {letter}."));

        // 2. Startdateien (UEFI, wenn vorhanden auch BIOS)
        string msBoot = Path.Combine(root, @"EFI\Microsoft\Boot");
        CopyTree(efiSource.Folder, msBoot, f => !Path.GetFileName(f).StartsWith("BCD", StringComparison.OrdinalIgnoreCase));
        string winBoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Boot");
        if (!efiSource.FromEsp)
        {
            CopyTree(Path.Combine(winBoot, "Fonts"), Path.Combine(msBoot, "Fonts"), _ => true);
            CopyTree(Path.Combine(winBoot, "Resources"), Path.Combine(msBoot, "Resources"), _ => true);
        }
        Directory.CreateDirectory(Path.Combine(root, @"EFI\Boot"));
        File.Copy(efiSource.BootManager, Path.Combine(root, @"EFI\Boot\bootx64.efi"), true);
        Directory.CreateDirectory(Path.Combine(root, "boot"));
        File.Copy(sdi, Path.Combine(root, @"boot\boot.sdi"), true);
        await WriteStoreAsync(Path.Combine(msBoot, "BCD"), stamp.WinloadEfi, log, ct).ConfigureAwait(false);
        string pcat = Path.Combine(winBoot, @"PCAT\bootmgr");
        if (File.Exists(pcat) && stamp.WinloadExe.Length > 0)
        {
            File.Copy(pcat, Path.Combine(root, "bootmgr"), true);
            CopyTree(Path.Combine(winBoot, "Fonts"), Path.Combine(root, @"boot\Fonts"), _ => true);
            await WriteStoreAsync(Path.Combine(root, @"boot\BCD"), stamp.WinloadExe, log, ct).ConfigureAwait(false);
        }

        // 3. Rettungs-Abbild (der größte Teil der Zeit), dann vom Stick zurücklesen und vergleichen
        // Erst unter vorläufigem Namen: ein abgebrochener oder fehlerhafter Stick hat nie ein halbes boot.wim, das zu starten versucht.
        Directory.CreateDirectory(Path.Combine(root, "sources"));
        string target = Path.Combine(root, @"sources\boot.wim");
        string partial = Path.Combine(root, @"sources\boot.wim.tmp");
        log.Info(L.T($"Rettungs-Abbild auf den Stick schreiben ({Fmt.Bytes(wimSize)})", $"Writing rescue image to the stick ({Fmt.Bytes(wimSize)})"));
        try
        {
            // Kopieren 0–75 %, Zurücklesen 75–100 % des Stick-Abschnitts
            await CopyWriteThroughAsync(wim, partial, (d, t) => progress?.Report(RescueProgress.Part(RunPhase.Copy, d, t, 0, 0.75)), ct).ConfigureAwait(false);
            log.Info(L.T("Stick prüfen", "Verifying stick"));
            var check = CompareUncached(wim, partial, (d, t) => progress?.Report(RescueProgress.Part(RunPhase.Verify, d, t, 0.75, 1)), ct);
            if (!check.Ok)
            {
                log.Warn(L.T($"Zurückgelesen: {check.BadMegabytes} MB anders als geschrieben, erster Fehler bei {Fmt.Bytes(check.FirstBad)} von {Fmt.Bytes(check.Length)}",
                             $"Read back: {check.BadMegabytes} MB differ from what was written, first error at {Fmt.Bytes(check.FirstBad)} of {Fmt.Bytes(check.Length)}"));
                throw new IOException(BadStickMessage(check));
            }
            File.Move(partial, target, overwrite: true);
        }
        catch
        {
            RescueImageBuilder.TryDelete(partial);
            throw;
        }
        File.WriteAllText(Path.Combine(root, "Gimbo Backup Rettung.txt"), L.T(
            "Rettungsstick von Gimbo Backup.\r\nZum Starten den PC einschalten und im Bootmenü (meist F12, F11 oder F8) diesen Stick wählen.\r\n",
            "Gimbo Backup rescue stick.\r\nTo start, switch on the PC and choose this stick in the boot menu (usually F12, F11 or F8).\r\n"));
        log.Info(L.T($"Rettungsstick {letter} fertig und geprüft.", $"Rescue stick {letter} ready and verified."));
        return letter;
    }

    /// <summary>Leert den Stick über ein Handle mit geprüfter Identität (diskpart wählt nur nach Nummer, die sich ändern kann): wie „clean“ erstes und letztes MiB nullen (auch GPT-Kopie), dann leere MBR-Tabelle.</summary>
    private static unsafe void Erase(DiskIdentity expected, IRunLog? log)
    {
        using var h = Imaging.PhysicalDiskTarget.OpenDiskForWrite(expected);
        using var locks = new VolumeLockSet();
        locks.LockDisk(expected.Number, force: true, log);
        using var dev = WindowsBlockDevice.FromHandle(h, @"\\.\PhysicalDrive" + expected.Number, writable: true);
        var zero = new byte[1 << 20];
        dev.Write(0, zero);
        dev.Write(dev.Length - zero.Length, zero);
        var create = DiskStructs.BuildCreateDisk(DiskStyle.Mbr, Guid.Empty, (uint)Random.Shared.Next(1, int.MaxValue));
        fixed (byte* p = create)
            if (!Native.DeviceIoControl(h, Native.IOCTL_DISK_CREATE_DISK, p, create.Length, null, 0, out _, 0))
                throw Native.Error(dev.Name + ": IOCTL_DISK_CREATE_DISK");
        Native.DeviceIoControl(h, Native.IOCTL_DISK_UPDATE_PROPERTIES, null, 0, null, 0, out _, 0);
    }

    /// <summary>diskpart-Skript für den geleerten Stick, bewusst ohne „clean“: hat inzwischen eine andere, volle Platte diese Nummer, scheitert „create partition“, statt sie zu löschen.</summary>
    internal static string StickScript(int number, long diskSize, char letter)
    {
        string size = diskSize > MaxFat32 + (64L << 20) ? " size=" + (MaxFat32 >> 20).ToString(CultureInfo.InvariantCulture) : "";
        return string.Join("\r\n",
            "rescan", // diskpart kennt sonst noch die alten Partitionen und meldet bei „create partition“ zu wenig Platz
            "select disk " + number.ToString(CultureInfo.InvariantCulture),
            "create partition primary" + size,
            "format fs=fat32 quick label=" + RescueNames.StickLabel,
            "active",
            "assign letter=" + letter,
            "exit") + "\r\n";
    }

    /// <summary>Eigenes Startmenü für den Stick: nur der Rettungs-Eintrag, ohne Wartezeit.</summary>
    private static async Task WriteStoreAsync(string store, string winload, IRunLog? log, CancellationToken ct)
    {
        string e = RescueNames.BootEntryId, o = RescueNames.RamdiskOptionsId;
        string ramdisk = $"ramdisk=[boot]\\sources\\boot.wim,{o}";
        var to = TimeSpan.FromMinutes(1);
        Task<string> B(params string[] a) => SystemTools.RunCheckedAsync("bcdedit.exe", ["/store", store, .. a], to, log, ct);
        await SystemTools.RunCheckedAsync("bcdedit.exe", ["/createstore", store], to, log, ct).ConfigureAwait(false);
        await B("/create", "{bootmgr}", "/d", "Gimbo Backup");
        await B("/set", "{bootmgr}", "device", "boot");
        await B("/set", "{bootmgr}", "timeout", "0");
        await B("/create", o, "/d", RescueNames.EntryName, "/device");
        await B("/set", o, "ramdisksdidevice", "boot");
        await B("/set", o, "ramdisksdipath", @"\boot\boot.sdi");
        await B("/create", e, "/d", RescueNames.EntryName, "/application", "osloader");
        await B("/set", e, "device", ramdisk);
        await B("/set", e, "osdevice", ramdisk);
        await B("/set", e, "path", winload);
        await B("/set", e, "systemroot", @"\Windows");
        await B("/set", e, "winpe", "yes");
        await B("/set", e, "detecthal", "yes");
        await B("/set", "{bootmgr}", "default", e);
        await B("/set", "{bootmgr}", "displayorder", e);
    }

    private sealed record EfiSource(string Folder, string BootManager, bool FromEsp);

    /// <summary>Startmanager, mit dem dieser PC gerade startet (passt sicher zu seinem Secure Boot), sonst der aus Windows\Boot\EFI.</summary>
    private static EfiSource? EfiBootSource(DiskCatalogSnapshot catalog)
    {
        foreach (var v in EfiVolumes(catalog))
        {
            try
            {
                string folder = Path.Combine(v.GuidPath, @"EFI\Microsoft\Boot");
                string mgr = Path.Combine(folder, "bootmgfw.efi");
                if (File.Exists(mgr)) return new EfiSource(folder, mgr, true);
            }
            catch
            {
                // EFI-Partition nicht lesbar: auf Windows\Boot ausweichen
            }
        }
        string win = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Boot\EFI");
        string m = Path.Combine(win, "bootmgfw.efi");
        return File.Exists(m) ? new EfiSource(win, m, false) : null;
    }

    /// <summary>EFI-Partitionen, die in Frage kommen: zuerst die, von der dieses Windows gestartet ist (sie kann auf einer anderen Platte liegen), dann die der Systemplatte.</summary>
    internal static List<VolumeInfo> EfiVolumes(DiskCatalogSnapshot catalog) =>
        catalog.Disks.SelectMany(d => d.Partitions.Where(p => p.Role == PartitionRole.Efi && p.Volume != null && (d.IsSystem || p.Volume.IsBoot)))
            .Select(p => p.Volume!).OrderByDescending(v => v.IsBoot).ToList();

    private static void CopyTree(string from, string to, Func<string, bool> include)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
            if (include(f)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from))
            CopyTree(d, Path.Combine(to, Path.GetFileName(d)), include);
    }

    private static async Task CopyWriteThroughAsync(string from, string to, Action<long, long> progress, CancellationToken ct)
    {
        const int Buffer = 4 << 20;
        await using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, Buffer, FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using var dst = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, Buffer, FileOptions.WriteThrough | FileOptions.Asynchronous);
        long total = src.Length, done = 0;
        dst.SetLength(total);
        var buf = new byte[Buffer];
        int n;
        while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            progress(done, total);
        }
        await dst.FlushAsync(ct).ConfigureAwait(false);
        dst.Flush(true);
    }

    /// <summary>Ergebnis des Zurücklesens: wie viele MB anders vom Stick kamen und wo der erste Fehler liegt.</summary>
    internal readonly record struct VerifyResult(long Length, long BadMegabytes, long FirstBad)
    {
        public bool Ok => BadMegabytes == 0;
    }

    internal static string BadStickMessage(VerifyResult r) => L.T(
        $"Der Stick hat einen Teil des Rettungs-Abbilds nicht richtig gespeichert: Beim Zurücklesen kamen {r.BadMegabytes} MB anders heraus, als geschrieben wurde (erste Stelle bei {Fmt.Bytes(r.FirstBad)}). " +
        "Kleine Dateien können auf so einem Stick trotzdem funktionieren, für die Rettung ist er aber nicht verlässlich. Bitte einen anderen Stick nehmen.",
        $"The stick did not store part of the rescue image correctly: reading it back, {r.BadMegabytes} MB came out different from what was written (first at {Fmt.Bytes(r.FirstBad)}). " +
        "Small files may still work on such a stick, but it is not reliable for the rescue. Please use another stick.");

    /// <summary>Vergleicht die Quelle blockweise mit der am Cache vorbei (FILE_FLAG_NO_BUFFERING) gelesenen Kopie: so zählt, was wirklich auf dem Stick steht.</summary>
    internal static unsafe VerifyResult CompareUncached(string source, string copy, Action<long, long> progress, CancellationToken ct)
    {
        const int Chunk = 4 << 20, Mb = 1 << 20;
        using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        using var h = File.OpenHandle(copy, FileMode.Open, FileAccess.Read, FileShare.Read, (FileOptions)0x20000000);
        long total = src.Length, pos = 0, bad = 0, first = -1;
        if (RandomAccess.GetLength(h) != total) return new VerifyResult(total, Math.Max(1, (total + Mb - 1) / Mb), 0);
        var want = new byte[Chunk];
        void* mem = NativeMemory.AlignedAlloc(Chunk, 4096);
        try
        {
            var got = new Span<byte>(mem, Chunk);
            while (pos < total)
            {
                ct.ThrowIfCancellationRequested();
                int len = (int)Math.Min(Chunk, total - pos);
                src.ReadExactly(want, 0, len);
                int n = 0;
                while (n < len)
                {
                    // ohne Zwischenspeicher nur ab Sektorgrenzen lesen: Kurzes Lesen kommt in ganzen Sektoren oder am Dateiende
                    int r = RandomAccess.Read(h, got[n..], pos + n);
                    if (r <= 0) break;
                    n += r;
                }
                for (int off = 0; off < len; off += Mb)
                {
                    int part = Math.Min(Mb, len - off);
                    if (off + part > n || !got.Slice(off, part).SequenceEqual(want.AsSpan(off, part)))
                    {
                        bad++;
                        if (first < 0)
                        {
                            int i = off;
                            while (i < off + part && i < n && got[i] == want[i]) i++;
                            first = pos + i;
                        }
                    }
                }
                pos += len;
                progress(pos, total);
            }
        }
        finally
        {
            NativeMemory.AlignedFree(mem);
        }
        return new VerifyResult(total, bad, Math.Max(first, 0));
    }

    private static string? FreeLetter() => ChooseLetter(Native.GetLogicalDrives(), SavedNetworkDrives());

    /// <summary>Freier Buchstabe: die erhöhte App sieht die Netzlaufwerke der normalen Sitzung nicht, darum fallen gespeicherte (<paramref name="network"/>) aus und gesucht wird K–W, dann J–D, X–Z zuletzt (Netzlaufwerke liegen meist hinten, neue Geräte vorne).</summary>
    internal static string? ChooseLetter(uint used, IEnumerable<char> network)
    {
        var taken = new HashSet<char>(network.Select(char.ToUpperInvariant));
        var order = Enumerable.Range('K', 'W' - 'K' + 1).Concat(Enumerable.Range('D', 'J' - 'D' + 1).Reverse()).Concat(Enumerable.Range('X', 3));
        foreach (int c in order)
            if ((used & (1u << (c - 'A'))) == 0 && !taken.Contains((char)c)) return (char)c + ":";
        return null;
    }

    /// <summary>Dauerhaft verbundene Netzlaufwerke dieses Benutzers (HKCU\Network\&lt;Buchstabe&gt;; die App läuft erhöht als derselbe Benutzer).</summary>
    private static List<char> SavedNetworkDrives()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Network");
            return k?.GetSubKeyNames().Where(n => n.Length == 1 && char.IsAsciiLetter(n[0])).Select(n => n[0]).ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }
}

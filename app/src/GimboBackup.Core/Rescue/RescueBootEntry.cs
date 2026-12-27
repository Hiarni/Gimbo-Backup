using System.Globalization;
using System.Text.RegularExpressions;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Rescue;

/// <summary>Startmenü-Eintrag „Gimbo Backup Rettung“: lädt das Abbild als RAM-Laufwerk aus einem versteckten Ordner auf unverschlüsseltem NTFS (meist C:); feste Kennungen, damit nur der eigene Eintrag angefasst wird.</summary>
public static partial class RescueBootEntry
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    /// <summary>Verkürzte Wartezeit des Startmenüs (ab Werk meist 30 Sekunden).</summary>
    public const int MenuSeconds = 5;

    private const string MenuFile = "bootmenu.txt";

    public static async Task<bool> ExistsAsync(CancellationToken ct = default) =>
        Listed(await EnumEntryAsync(ct).ConfigureAwait(false));

    // bcdedit meldet einen fehlenden Eintrag nicht immer per Fehlercode, darum zählt nur die ausgegebene GUID; /v zeigt echte GUIDs statt {default}.
    private static Task<ToolResult> EnumEntryAsync(CancellationToken ct) =>
        SystemTools.RunAsync("bcdedit.exe", ["/enum", RescueNames.BootEntryId, "/v"], Timeout, ct);

    private static bool Listed(ToolResult r) => r.Ok && r.Output.Contains(RescueNames.BootEntryId, StringComparison.OrdinalIgnoreCase);

    /// <summary>Laufwerk („C:“), auf dem das Abbild des vorhandenen Eintrags liegt; null = kein Eintrag oder nicht erkennbar.</summary>
    public static async Task<string?> HostLetterAsync(CancellationToken ct = default)
    {
        var en = await EnumEntryAsync(ct).ConfigureAwait(false);
        return Listed(en) ? HostLetter(en.Output) : null;
    }

    /// <summary>Laufwerksbuchstabe aus der Ausgabe von bcdedit („ramdisk=[C:]\GimboRescue\boot.wim,…“).</summary>
    internal static string? HostLetter(string enumOutput) =>
        RamdiskPath().Match(enumOutput) is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>Warnung, wenn das Laufwerk mit dem Abbild inzwischen BitLocker hat (der Startmanager kann es vor Windows nicht lesen); null = nichts zu melden.</summary>
    public static string? HostWarning(DiskCatalogSnapshot catalog, string? hostLetter, Func<int, long, bool>? isBitLocker = null)
    {
        if (hostLetter == null) return null;
        isBitLocker ??= IsBitLocker;
        var vol = catalog.Volumes.FirstOrDefault(v => string.Equals(v.Letter, hostLetter, StringComparison.OrdinalIgnoreCase));
        if (vol == null || catalog.Locate(vol) is not { } loc || !isBitLocker(loc.Disk.Number, loc.Partition.Offset)) return null;
        return L.T($"Laufwerk {hostLetter} ist inzwischen mit BitLocker verschlüsselt, davon kann die Rettung beim Einschalten nicht starten. Bitte den Starteintrag ausschalten und den Rettungsstick nehmen.",
                   $"Drive {hostLetter} is now encrypted with BitLocker, so the rescue cannot start from it at startup. Please switch off the boot entry and use the rescue stick.");
    }

    /// <summary>Laufwerk für das Abbild: unverschlüsseltes NTFS auf interner Platte mit genug Platz, Windows-Laufwerk zuerst (BitLocker kann der Startmanager vor Windows nicht lesen); null mit Begründung.</summary>
    public static VolumeInfo? ChooseHost(DiskCatalogSnapshot catalog, long need, out string reason)
    {
        reason = "";
        // Mit BitLocker auf dem Windows-Laufwerk kann jede Änderung am Startmenü beim nächsten Start nach dem Wiederherstellungsschlüssel fragen: dann nur der Stick.
        if (catalog.Volumes.FirstOrDefault(v => v.IsWindows) is { } win && catalog.Locate(win) is { } wl && IsBitLocker(wl.Disk.Number, wl.Partition.Offset))
        {
            reason = L.T("Windows ist mit BitLocker verschlüsselt. Ein zusätzlicher Starteintrag könnte dann beim Einschalten nach dem Wiederherstellungsschlüssel fragen. Nimm bitte den Rettungsstick.",
                         "Windows is encrypted with BitLocker. An additional boot entry could then ask for the recovery key at startup. Please use the rescue stick.");
            return null;
        }
        bool sawBitLocker = false, sawSmall = false;
        var candidates = catalog.Volumes
            .Where(v => v.Letter != null && v.FileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase) && !v.SpansDisks)
            .Select(v => (v, loc: catalog.Locate(v)))
            .Where(x => x.loc is { } l && !l.Disk.IsRemovable && l.Disk.Bus is not ("USB" or "VHD" or "Virtual" or "Spaces"))
            .OrderByDescending(x => x.v.IsWindows).ThenByDescending(x => x.v.Free);
        foreach (var (v, loc) in candidates)
        {
            if (v.Free < need) { sawSmall = true; continue; }
            if (IsBitLocker(loc!.Value.Disk.Number, loc.Value.Partition.Offset)) { sawBitLocker = true; continue; }
            return v;
        }
        reason = sawBitLocker
            ? L.T("Die Laufwerke dieses PCs sind mit BitLocker verschlüsselt. Davon kann Windows die Rettung beim Einschalten nicht laden. Nimm bitte den Rettungsstick.",
                  "This PC's drives are encrypted with BitLocker, so Windows cannot load the rescue from them at startup. Please use the rescue stick.")
            : sawSmall
                ? L.T($"Auf keinem internen Laufwerk sind {Fmt.Bytes(need)} frei.", $"No internal drive has {Fmt.Bytes(need)} free.")
                : L.T("Kein internes NTFS-Laufwerk für die Rettung gefunden.", "No internal NTFS drive found for the rescue.");
        return null;
    }

    /// <summary>BitLocker erkennt man am Startsektor der Partition; gelesen unterhalb der Verschlüsselung, direkt von der Platte.</summary>
    public static bool IsBitLocker(int disk, long offset)
    {
        try
        {
            const uint GENERIC_READ = 0x80000000, SHARE_RW = 3, OPEN_EXISTING = 3;
            using var h = Native.CreateFile(@"\\.\PhysicalDrive" + disk.ToString(CultureInfo.InvariantCulture), GENERIC_READ, SHARE_RW, 0, OPEN_EXISTING, 0, 0);
            if (h.IsInvalid) return false;
            var buf = new byte[4096];
            int n = RandomAccess.Read(h, buf, offset);
            return IsBitLockerBootSector(buf.AsSpan(0, n));
        }
        catch
        {
            return false;
        }
    }

    // Kennung von BitLocker in FAT32/exFAT-Laufwerken (BitLocker To Go), wie sie im Startsektor steht (GUID 4967D63B-2E29-4AD8-8399-F6A339E3D001)
    private static ReadOnlySpan<byte> BitLockerFatGuid => [0x3B, 0xD6, 0x67, 0x49, 0x29, 0x2E, 0xD8, 0x4A, 0x83, 0x99, 0xF6, 0xA3, 0x39, 0xE3, 0xD0, 0x01];

    /// <summary>BitLocker-Startsektor? NTFS trägt „-FVE-FS-“; FAT32/exFAT behalten „MSWIN4.1“ und tragen die BitLocker-GUID an Stelle 160 (ab Windows 7) oder 424 (BitLocker To Go).</summary>
    internal static bool IsBitLockerBootSector(ReadOnlySpan<byte> sector)
    {
        if (sector.Length >= 11 && sector.Slice(3, 8).SequenceEqual("-FVE-FS-"u8)) return true;
        foreach (int at in (ReadOnlySpan<int>)[160, 424])
            if (sector.Length >= at + 16 && sector.Slice(at, 16).SequenceEqual(BitLockerFatGuid)) return true;
        return false;
    }

    /// <summary>Legt den Eintrag an (ein vorhandener wird ersetzt). Kopiert das Abbild auf <paramref name="host"/>.</summary>
    public static async Task CreateAsync(string wim, RescueBuildStamp stamp, VolumeInfo host, IProgress<RunProgress>? progress, IRunLog? log, CancellationToken ct)
    {
        if (RescuePlatform.Unsupported() is { } arch) throw new IOException(arch);
        string letter = host.Letter ?? throw new ArgumentException("Laufwerksbuchstabe fehlt", nameof(host));
        bool uefi = SystemTools.IsUefi();
        string winload = uefi ? stamp.WinloadEfi : stamp.WinloadExe;
        if (winload.Length == 0)
            throw new IOException(uefi ? L.T("Der UEFI-Lader fehlt in der Wiederherstellungsumgebung.", "The UEFI loader is missing in the recovery environment.")
                                       : L.T("Der BIOS-Lader fehlt in der Wiederherstellungsumgebung.", "The BIOS loader is missing in the recovery environment."));
        string sdi = BootSdi() ?? throw new IOException(L.T("boot.sdi fehlt in Windows\\Boot.", "boot.sdi is missing in Windows\\Boot."));

        await RemoveAsync(log, ct).ConfigureAwait(false);

        string folder = letter + "\\" + RescueNames.BootFolder;
        string entry = RescueNames.BootEntryId, opts = RescueNames.RamdiskOptionsId;
        string ramdisk = $"ramdisk=[{letter}]\\{RescueNames.BootFolder}\\boot.wim,{opts}";
        try
        {
            // Nur Administratoren und SYSTEM dürfen das Abbild ändern (es startet später mit vollen Rechten)
            SecureFolder.AdminOnly(folder);
            // Ganz leer beginnen und nur neu anlegen (CreateNew): eine Datei, die schon vorher da war, wird nie weiterverwendet
            SecureFolder.Clear(folder);
            var di = new DirectoryInfo(folder);
            di.Attributes |= FileAttributes.Hidden | FileAttributes.System;
            log.Info(L.T($"Rettungs-Abbild nach {folder} kopieren", $"Copying rescue image to {folder}"));
            // Kopieren 0–90 %, Startmenü eintragen 90–100 % dieses Abschnitts
            await RescueImageBuilder.CopyWithProgressAsync(wim, Path.Combine(folder, "boot.wim"), (d, t) => progress?.Report(RescueProgress.Part(RunPhase.Copy, d, t, 0, 0.9)), ct, FileMode.CreateNew, durable: true).ConfigureAwait(false);
            string sdiCopy = Path.Combine(folder, "boot.sdi");
            File.Copy(sdi, sdiCopy, overwrite: false);
            using (var f = new FileStream(sdiCopy, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) f.Flush(true); // auch sie liest der Start

            progress?.Report(RescueProgress.Part(RunPhase.Commit, 1, 1, 0, 0.9));
            await Bcd(log, ct, "/create", opts, "/d", RescueNames.EntryName, "/device");
            await Bcd(log, ct, "/set", opts, "ramdisksdidevice", "partition=" + letter);
            await Bcd(log, ct, "/set", opts, "ramdisksdipath", $"\\{RescueNames.BootFolder}\\boot.sdi");
            await Bcd(log, ct, "/create", entry, "/d", RescueNames.EntryName, "/application", "osloader");
            await Bcd(log, ct, "/set", entry, "device", ramdisk);
            await Bcd(log, ct, "/set", entry, "osdevice", ramdisk);
            await Bcd(log, ct, "/set", entry, "path", winload);
            await Bcd(log, ct, "/set", entry, "systemroot", "\\Windows");
            await Bcd(log, ct, "/set", entry, "winpe", "yes");
            await Bcd(log, ct, "/set", entry, "detecthal", "yes");
            await Bcd(log, ct, "/displayorder", entry, "/addlast");

            // Mit zwei Einträgen zeigt Windows bei jedem Start das Menü, ab Werk 30 Sekunden lang: auf wenige Sekunden kürzen.
            int? old = await MenuTimeoutAsync(ct).ConfigureAwait(false);
            if (ShouldSetMenuTimeout(old))
            {
                // Erst den alten Wert merken, dann ändern: so geht er auch bei einem Abbruch dazwischen nicht verloren
                using (var w = new StreamWriter(new FileStream(Path.Combine(folder, MenuFile), FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                    w.Write(old?.ToString(CultureInfo.InvariantCulture) ?? "unset");
                await Bcd(log, ct, "/timeout", MenuSeconds.ToString(CultureInfo.InvariantCulture));
            }
            log.Info(L.T($"Starteintrag „{RescueNames.EntryName}“ angelegt (Abbild auf {letter}).", $"Boot entry “{RescueNames.EntryName}” created (image on {letter})."));
        }
        catch
        {
            // Aufräumen darf den eigentlichen Fehler nicht verdecken
            try { await RemoveAsync(log, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { log.Warn(ex.Message); }
            throw;
        }
    }

    private static IEnumerable<string> FixedRoots()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            bool isFixed = false;
            try { isFixed = d.DriveType == DriveType.Fixed; } catch { }
            if (isFixed) yield return d.RootDirectory.FullName;
        }
    }

    /// <summary>Abbild-Ordner auf diesen Laufwerken. Liegt auf einem anderen Laufwerk ein eigenes Windows, gehört der Ordner zu dessen Starteintrag und bleibt.</summary>
    internal static List<string> LeftoverFolders(IEnumerable<string> roots, string systemRoot)
    {
        var list = new List<string>();
        foreach (var root in roots)
        {
            string f = Path.Combine(root, RescueNames.BootFolder);
            if (!Directory.Exists(f)) continue;
            if (!root.Equals(systemRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(root, @"Windows\System32\config\SYSTEM"))) continue;
            list.Add(f);
        }
        return list;
    }

    /// <summary>Warnung, wenn das Abbild des Eintrags fehlt; null = vorhanden.</summary>
    public static string? MissingImage(string hostLetter) =>
        File.Exists($"{hostLetter}\\{RescueNames.BootFolder}\\boot.wim") ? null
            : L.T($"Das Abbild für den Starteintrag fehlt auf Laufwerk {hostLetter}, die Rettung startet so nicht. Bitte den Starteintrag aus- und wieder einschalten.",
                  $"The image for the boot entry is missing on drive {hostLetter}, so the rescue does not start. Please switch the boot entry off and on again.");

    /// <summary>Entfernt Eintrag, Abbild-Ordner und stellt die alte Wartezeit des Startmenüs wieder her. Ohne Eintrag passiert nichts.</summary>
    public static async Task RemoveAsync(IRunLog? log, CancellationToken ct)
    {
        string? folder = null;
        var en = await EnumEntryAsync(ct).ConfigureAwait(false);
        bool listed = Listed(en);
        // Ordner auch ohne Eintrag aufräumen (etwa nach einem abgebrochenen Anlegen)
        var folders = LeftoverFolders(FixedRoots(), Path.GetPathRoot(Environment.SystemDirectory)!);
        if (!listed && folders.Count > 0)
        {
            // Antwortet bcdedit gerade nicht, sieht das aus wie „kein Eintrag“: erst sichergehen (wirft, wenn das Startmenü nicht lesbar ist), sonst zeigt der Eintrag ins Leere
            await MenuTimeoutAsync(ct).ConfigureAwait(false);
            en = await EnumEntryAsync(ct).ConfigureAwait(false);
            listed = Listed(en);
        }
        if (listed && HostLetter(en.Output) is { } host) folder = host + "\\" + RescueNames.BootFolder;
        if (listed)
        {
            var del = await SystemTools.RunAsync("bcdedit.exe", ["/delete", RescueNames.BootEntryId, "/cleanup"], Timeout, ct).ConfigureAwait(false);
            // Scheitert das Löschen, bleibt alles, wie es ist (ohne Abbild und mit alter Wartezeit wäre der Eintrag kaputt, gemeldet aber „entfernt“); nur, wenn er noch gelistet ist.
            if (!del.Ok && Listed(await EnumEntryAsync(ct).ConfigureAwait(false)))
                throw new IOException(L.T($"Der Starteintrag ließ sich nicht entfernen: {del.Tail(2)}", $"The boot entry could not be removed: {del.Tail(2)}"));
        }
        await SystemTools.RunAsync("bcdedit.exe", ["/delete", RescueNames.RamdiskOptionsId], Timeout, ct).ConfigureAwait(false);

        if (folder != null && !folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Insert(0, folder);
        foreach (var f in folders)
        {
            // nur zurückstellen, wenn niemand die Wartezeit inzwischen selbst geändert hat
            if (RememberedTimeout(f) is { } restore && await MenuTimeoutAsync(ct).ConfigureAwait(false) == MenuSeconds
                && !(await SystemTools.RunAsync("bcdedit.exe", restore, Timeout, ct).ConfigureAwait(false)).Ok)
            {
                // die gemerkte Wartezeit geht mit dem Ordner weg: wenigstens sagen, wie sie von Hand zurückkommt
                string manual = "bcdedit " + string.Join(' ', restore);
                log.Warn(L.T($"Die Wartezeit des Startmenüs ließ sich nicht zurückstellen. Von Hand in einer Eingabeaufforderung als Administrator: {manual}",
                             $"The boot menu timeout could not be restored. By hand in an administrator command prompt: {manual}"));
            }
            RescueImageBuilder.TryDeleteDir(f);
        }
        if (listed) log.Info(L.T("Starteintrag entfernt.", "Boot entry removed."));
    }

    /// <summary>Jeder Wert außer <see cref="MenuSeconds"/> wird gesetzt und gemerkt: länger kürzt Gimbo, 0 (Menü übersprungen) zeigte den Eintrag nie.</summary>
    internal static bool ShouldSetMenuTimeout(int? current) => current != MenuSeconds;

    /// <summary>bcdedit-Argumente zum Zurückstellen der gemerkten Wartezeit, null = nichts tun; gelesen nur aus einem Ordner, in den allein Administratoren schreiben, oder aus Ordner und Datei im Besitz von Administratoren/SYSTEM (keine Verknüpfung), denn auf D: o. Ä. kann jedes Konto Ordner anlegen.</summary>
    internal static string[]? RememberedTimeout(string folder)
    {
        string menu = Path.Combine(folder, MenuFile);
        // Ohne UAC oder als eingebautes Administrator-Konto gehört die von Gimbo geschriebene Datei dem Konto selbst, nicht den Administratoren
        if (!SecureFolder.IsAdminOnly(folder) && (!SecureFolder.OwnedByAdmins(folder) || !SecureFolder.OwnedByAdmins(menu))) return null;
        try { return RestoreArgs(File.ReadAllText(menu)); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Inhalt von bootmenu.txt → bcdedit-Argumente: „unset“ oder 0–999 Sekunden; alles andere stellt nichts zurück.</summary>
    internal static string[]? RestoreArgs(string remembered)
    {
        string old = remembered.Trim();
        if (old == "unset") return ["/deletevalue", "{bootmgr}", "timeout"];
        return int.TryParse(old, NumberStyles.None, CultureInfo.InvariantCulture, out int s) && s <= 999
            ? ["/timeout", s.ToString(CultureInfo.InvariantCulture)] : null;
    }

    /// <summary>Wartezeit des Startmenüs in Sekunden (null = nicht gesetzt).</summary>
    private static async Task<int?> MenuTimeoutAsync(CancellationToken ct) =>
        MenuTimeout(await SystemTools.RunAsync("bcdedit.exe", ["/enum", "{bootmgr}"], Timeout, ct).ConfigureAwait(false));

    /// <summary>Scheitert bcdedit, ist die Wartezeit unbekannt, nicht „nicht gesetzt“: sonst löschte das Entfernen später den Wert des Benutzers.</summary>
    internal static int? MenuTimeout(ToolResult r)
    {
        if (!r.Ok)
            throw new IOException(L.T($"Das Startmenü ließ sich nicht lesen: {r.Tail(2)}", $"Could not read the boot menu: {r.Tail(2)}"));
        var m = TimeoutLine().Match(r.Output);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int s) ? s : null;
    }

    /// <summary>boot.sdi aus Windows (für UEFI und BIOS gleich).</summary>
    public static string? BootSdi()
    {
        string boot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Boot");
        foreach (var p in new[] { @"DVD\EFI\boot.sdi", @"DVD\PCAT\boot.sdi", @"DVD_EX\EFI\boot.sdi" })
            if (File.Exists(Path.Combine(boot, p))) return Path.Combine(boot, p);
        return null;
    }

    private static Task<string> Bcd(IRunLog? log, CancellationToken ct, params string[] args) =>
        SystemTools.RunCheckedAsync("bcdedit.exe", args, Timeout, log, ct);

    [GeneratedRegex(@"^timeout\s+(\d+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex TimeoutLine();

    [GeneratedRegex(@"ramdisk=\[([A-Za-z]:)\]\\" + RescueNames.BootFolder + @"\\", RegexOptions.IgnoreCase)]
    private static partial Regex RamdiskPath();
}

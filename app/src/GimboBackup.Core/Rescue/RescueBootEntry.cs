using System.Globalization;
using System.Text.RegularExpressions;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Rescue;

/// <summary>
/// Eintrag „Gimbo Backup Rettung“ im Startmenü von Windows: lädt das Rettungs-Abbild als RAM-Laufwerk. Das Abbild liegt in einem
/// versteckten Ordner auf einem unverschlüsselten NTFS-Laufwerk (meist C:). Feste Kennungen, damit nur der eigene Eintrag angefasst wird.
/// </summary>
public static partial class RescueBootEntry
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    /// <summary>So lange zeigt Windows das Startmenü, wenn Gimbo die Wartezeit verkürzt hat (vorher meist 30 Sekunden).</summary>
    public const int MenuSeconds = 5;

    private const string MenuFile = "bootmenu.txt";

    /// <summary>Nur für Tests: statt des Startmenüs dieses PCs eine BCD-Datei bearbeiten (null = das echte).</summary>
    public static string? TestStore { get; set; }

    private static string[] Args(params string[] a) => TestStore == null ? a : ["/store", TestStore, .. a];

    public static async Task<bool> ExistsAsync(CancellationToken ct = default) =>
        Listed(await EnumEntryAsync(ct).ConfigureAwait(false));

    // bcdedit meldet bei einem fehlenden Eintrag nicht immer einen Fehlercode, darum zählt nur, ob die GUID ausgegeben wird.
    // /v zeigt echte GUIDs statt Kürzeln wie {default}.
    private static Task<ToolResult> EnumEntryAsync(CancellationToken ct) =>
        SystemTools.RunAsync("bcdedit.exe", Args("/enum", RescueNames.BootEntryId, "/v"), Timeout, ct);

    private static bool Listed(ToolResult r) => r.Ok && r.Output.Contains(RescueNames.BootEntryId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Laufwerk für das Abbild: unverschlüsseltes NTFS auf einer internen Platte mit genug Platz, das Windows-Laufwerk zuerst.
    /// BitLocker-Laufwerke kann der Startmanager vor Windows nicht lesen. null mit Begründung, wenn keines passt.
    /// </summary>
    public static VolumeInfo? ChooseHost(DiskCatalogSnapshot catalog, long need, out string reason)
    {
        reason = "";
        // Mit BitLocker auf dem Windows-Laufwerk kann jede Änderung am Startmenü beim nächsten Start nach dem Wiederherstellungsschlüssel
        // fragen. Das soll die Rettung nie auslösen: dort bleibt es beim Stick.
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
            .Where(x => x.loc is { } l && !l.Disk.IsRemovable && !l.Disk.IsVirtual && l.Disk.Bus is not ("USB" or "VHD" or "Virtual" or "Spaces"))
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

    /// <summary>BitLocker erkennt man am Startsektor der Partition („-FVE-FS-“); gelesen unterhalb der Verschlüsselung, direkt von der Platte.</summary>
    public static bool IsBitLocker(int disk, long offset)
    {
        try
        {
            const uint GENERIC_READ = 0x80000000, SHARE_RW = 3, OPEN_EXISTING = 3;
            using var h = Native.CreateFile(@"\\.\PhysicalDrive" + disk.ToString(CultureInfo.InvariantCulture), GENERIC_READ, SHARE_RW, 0, OPEN_EXISTING, 0, 0);
            if (h.IsInvalid) return false;
            var buf = new byte[4096];
            int n = RandomAccess.Read(h, buf, offset);
            return n >= 11 && System.Text.Encoding.ASCII.GetString(buf, 3, 8) == "-FVE-FS-";
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Legt den Eintrag an (ein vorhandener wird ersetzt). Kopiert das Abbild auf <paramref name="host"/>.</summary>
    public static async Task CreateAsync(string wim, RescueBuildStamp stamp, VolumeInfo host, IProgress<RunProgress>? progress, IRunLog? log, CancellationToken ct)
    {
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
            var di = new DirectoryInfo(folder);
            di.Attributes |= FileAttributes.Hidden | FileAttributes.System;
            log.Info(L.T($"Rettungs-Abbild nach {folder} kopieren", $"Copying rescue image to {folder}"));
            // Kopieren 0–90 %, Startmenü eintragen 90–100 % dieses Abschnitts
            await RescueImageBuilder.CopyWithProgressAsync(wim, Path.Combine(folder, "boot.wim"), (d, t) => progress?.Report(RescueProgress.Part(RunPhase.Copy, d, t, 0, 0.9)), ct).ConfigureAwait(false);
            File.Copy(sdi, Path.Combine(folder, "boot.sdi"), true);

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
                File.WriteAllText(Path.Combine(folder, MenuFile), old?.ToString(CultureInfo.InvariantCulture) ?? "unset");
                await Bcd(log, ct, "/timeout", MenuSeconds.ToString(CultureInfo.InvariantCulture));
            }
            log.Info(L.T($"Starteintrag „{RescueNames.EntryName}“ angelegt (Abbild auf {letter}).", $"Boot entry “{RescueNames.EntryName}” created (image on {letter})."));
        }
        catch
        {
            await RemoveAsync(log, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Entfernt Eintrag, Abbild-Ordner und stellt die alte Wartezeit des Startmenüs wieder her. Ohne Eintrag passiert nichts.</summary>
    public static async Task RemoveAsync(IRunLog? log, CancellationToken ct)
    {
        string? folder = null;
        var en = await EnumEntryAsync(ct).ConfigureAwait(false);
        bool listed = Listed(en);
        if (listed && RamdiskPath().Match(en.Output) is { Success: true } m) folder = m.Groups[1].Value + "\\" + RescueNames.BootFolder;
        if (listed) await SystemTools.RunAsync("bcdedit.exe", Args("/delete", RescueNames.BootEntryId, "/cleanup"), Timeout, ct).ConfigureAwait(false);
        await SystemTools.RunAsync("bcdedit.exe", Args("/delete", RescueNames.RamdiskOptionsId), Timeout, ct).ConfigureAwait(false);

        // Ordner auch ohne Eintrag aufräumen (etwa nach einem abgebrochenen Anlegen)
        var folders = new List<string>();
        if (folder != null) folders.Add(folder);
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed) continue;
                string f = Path.Combine(d.RootDirectory.FullName, RescueNames.BootFolder);
                if (Directory.Exists(f) && !folders.Contains(f, StringComparer.OrdinalIgnoreCase)) folders.Add(f);
            }
            catch { }
        }
        foreach (var f in folders)
        {
            string menu = Path.Combine(f, MenuFile);
            if (File.Exists(menu))
            {
                string old = File.ReadAllText(menu).Trim();
                int? now = await MenuTimeoutAsync(ct).ConfigureAwait(false);
                if (now == MenuSeconds) // nur zurückstellen, wenn niemand sie inzwischen selbst geändert hat
                {
                    if (old == "unset") await SystemTools.RunAsync("bcdedit.exe", Args("/deletevalue", "{bootmgr}", "timeout"), Timeout, ct).ConfigureAwait(false);
                    else if (int.TryParse(old, NumberStyles.Integer, CultureInfo.InvariantCulture, out int s)) await SystemTools.RunAsync("bcdedit.exe", Args("/timeout", s.ToString(CultureInfo.InvariantCulture)), Timeout, ct).ConfigureAwait(false);
                }
            }
            RescueImageBuilder.TryDeleteDir(f);
        }
        if (listed) log.Info(L.T("Starteintrag entfernt.", "Boot entry removed."));
    }

    /// <summary>
    /// Wartezeit anpassen? Jeder andere Wert als <see cref="MenuSeconds"/> wird gesetzt und gemerkt: länger kürzt Gimbo,
    /// 0 (Menü wird übersprungen) würde den Eintrag nie zeigen. Beim Entfernen kommt der alte Wert zurück.
    /// </summary>
    internal static bool ShouldSetMenuTimeout(int? current) => current != MenuSeconds;

    /// <summary>Wartezeit des Startmenüs in Sekunden (null = nicht gesetzt).</summary>
    private static async Task<int?> MenuTimeoutAsync(CancellationToken ct)
    {
        var r = await SystemTools.RunAsync("bcdedit.exe", Args("/enum", "{bootmgr}"), Timeout, ct).ConfigureAwait(false);
        var m = TimeoutLine().Match(r.Output);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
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
        SystemTools.RunCheckedAsync("bcdedit.exe", Args(args), Timeout, log, ct);

    [GeneratedRegex(@"^timeout\s+(\d+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex TimeoutLine();

    [GeneratedRegex(@"ramdisk=\[([A-Za-z]:)\]\\" + RescueNames.BootFolder + @"\\", RegexOptions.IgnoreCase)]
    private static partial Regex RamdiskPath();
}

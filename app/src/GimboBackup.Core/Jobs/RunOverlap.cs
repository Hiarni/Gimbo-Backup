using System.Text.RegularExpressions;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Jobs;

/// <summary>Dürfen zwei Läufe gleichzeitig? Nicht, wenn einer in Ordner schreibt, die der andere liest oder schreibt.</summary>
public static class RunOverlap
{
    /// <summary>Ist ein beschriebener Ordner gleich einem berührten, liegt darin oder enthält ihn? (Pfade schon aufgelöst)</summary>
    public static bool Touches(IEnumerable<string> written, IEnumerable<string> touched)
    {
        var t = touched.Where(p => p.Length > 0).Select(Norm).ToList();
        return written.Where(p => p.Length > 0).Select(Norm).Any(w => t.Any(o => Inside(w, o) || Inside(o, w)));
    }

    /// <summary>Gelesene Ordner zählen nicht: eine Kette (Ziel der einen ist Quelle der nächsten) ist erlaubt, zwei Abbilder ins selbe Ziel auch (je eigener Speicherordner).</summary>
    public static BackupJob? Clash(bool image, IEnumerable<(string Path, string? VolumeId)> written, IEnumerable<BackupJob> others)
    {
        var mine = written.Where(w => w.Path.Length > 0).ToList();
        return others.FirstOrDefault(o => !(image && o.Kind == JobKind.Image) && Written(o).Any(t => t.Path.Length > 0 && mine.Any(w => SamePlace(w, t))));
    }

    /// <summary>Wie <see cref="Touches"/>, aber mit den gemerkten Laufwerken: zwei Wechselplatten am selben Buchstaben stören sich nicht, dieselbe Platte unter neuem Buchstaben schon. Das Systemlaufwerk wechselt nie, dort können andere Laufwerke in Ordnern hängen.</summary>
    private static bool SamePlace((string Path, string? VolumeId) a, (string Path, string? VolumeId) b)
    {
        string pa = Norm(a.Path), pb = Norm(b.Path);
        if (Swappable(pa) && Swappable(pb) && a.VolumeId is { Length: > 0 } va && b.VolumeId is { Length: > 0 } vb)
        {
            if (!va.TrimEnd('\\').Equals(vb.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
            pa = pa[2..];
            pb = pb[2..];
        }
        return Inside(pa, pb) || Inside(pb, pa);
    }

    private static bool Swappable(string p) => p.Length >= 2 && p[1] == ':' && char.IsAsciiLetter(p[0])
        && char.ToUpperInvariant(p[0]) != char.ToUpperInvariant(Environment.SystemDirectory[0]);

    /// <summary>Speicherordner „Ziel\Name“, nicht das ganze Ziel: ein Spiegel nach „E:\Dateien“ neben einem Abbild nach „E:\“ stört nicht.</summary>
    // shortcut: bei Namensgleichheit legt die App „Name (id)“ an, das wird hier nicht nachgebildet; bei Fehlalarmen den echten Ordner übergeben
    public static string ImageFolder(string target, string name) => target.Length == 0 ? "" : Path.Join(target, SafeName(name));

    /// <summary>Verbotene Zeichen als „_“, ohne Punkt am Ende.</summary>
    public static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        string s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return s.Length == 0 ? "Sicherung" : s;
    }

    /// <summary>Spiegel und Zwei-Wege löschen dort alles Fremde: gesperrt sind Windows, Programme, Gimbos Datenordner, ProgramData, Benutzerordner, die Wurzel des Systemlaufwerks und alles darüber.</summary>
    public static string? ProtectedTarget(string path)
    {
        if (path.Trim().Length == 0) return null;
        string p = Norm(LocalForm(path.Trim()));
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string windows = F(Environment.SpecialFolder.Windows);
        string[] deep = [windows, F(Environment.SpecialFolder.ProgramFiles), F(Environment.SpecialFolder.ProgramFilesX86), AppSettings.Folder,
                         Path.Combine(F(Environment.SpecialFolder.CommonApplicationData), "GimboBackup")];
        string[] exact = [F(Environment.SpecialFolder.CommonApplicationData), F(Environment.SpecialFolder.UserProfile), Path.GetPathRoot(windows) ?? ""];
        var deepN = deep.Where(f => f.Length > 0).Select(Norm).ToList();
        bool hit = deepN.Any(f => Inside(p, f)) || deepN.Concat(exact.Where(f => f.Length > 0).Select(Norm)).Any(f => Inside(f, p));
        return hit ? L.T($"„{path.Trim()}“ ist ein Ordner von Windows, Programmen oder Gimbo Backup (oder enthält einen). Ein Spiegel oder Zwei-Wege-Abgleich löschte dort alles, was nicht aus der anderen Seite kommt. Bitte einen eigenen Ordner wählen, z. B. auf einer zweiten Platte.",
                         $"“{path.Trim()}” is a folder of Windows, programs or Gimbo Backup (or contains one). A mirror or two-way sync would delete everything there that does not come from the other side. Please choose a folder of its own, e.g. on a second drive.")
                   : null;
    }

    /// <summary>Unter den löschend beschriebenen Ordnern (Ziele, bei Zwei-Wege auch Quellen); null: keiner.</summary>
    public static string? ProtectedTarget(SyncSettings s) => s.Mode == SyncMode.Update ? null
        : s.Pairs.SelectMany(p => s.Mode == SyncMode.TwoWay ? new[] { p.Target, p.Source } : [p.Target]).Select(ProtectedTarget).FirstOrDefault(r => r != null);

    /// <summary>„\\?\C:\x“ als „C:\x“, „\\?\UNC\srv\s“ als „\\srv\s“, Freigaben dieses PCs („\\localhost\C$\x“, „\\PC1\Sicherung\x“, eigene IP) als lokaler Pfad; sonst unverändert.</summary>
    public static string LocalForm(string path)
    {
        string p = path.Replace('/', '\\');
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) p = @"\\" + p[8..];
        else if (p.Length >= 6 && (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal)) && p[5] == ':') p = p[4..];
        var m = Regex.Match(p, @"^\\\\([^\\]+)\\([^\\]+)(?=\\|$)");
        if (!m.Success || !IsThisPc(m.Groups[1].Value)) return p;
        string share = m.Groups[2].Value, rest = p[m.Length..].TrimStart('\\');
        if (share.Length == 2 && char.IsAsciiLetter(share[0]) && share[1] == '$') return char.ToUpperInvariant(share[0]) + @":\" + rest;
        // sonst wäre der Speicher auf der eigenen Platte „Netzwerk“ und beim Wiederherstellen nicht geschützt
        return SharePath(share) is { Length: > 0 } local ? Path.Combine(local, rest) : p;
    }

    /// <summary>Lokaler Ordner einer Freigabe dieses PCs, null: keine solche. Für Tests ersetzbar.</summary>
    internal static Func<string, string?> SharePath { get; set; } = ShareFromRegistry;

    private static string? ShareFromRegistry(string share)
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Shares");
            if (k?.GetValue(share) is string[] lines)
                foreach (var l in lines)
                    if (l.StartsWith("Path=", StringComparison.OrdinalIgnoreCase)) return l[5..];
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    private static bool IsThisPc(string host)
    {
        host = host.ToLowerInvariant();
        if (host is "localhost" or "127.0.0.1" or "." ) return true;
        // MachineName ist der NetBIOS-Name (höchstens 15 Zeichen), der Hostname kann länger sein
        foreach (string me in new[] { Environment.MachineName, System.Net.Dns.GetHostName() }.Select(n => n.ToLowerInvariant()))
            if (host == me || host.StartsWith(me + ".", StringComparison.Ordinal)) return true;
        if (!System.Net.IPAddress.TryParse(host, out var ip)) return false;
        try
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(ip));
        }
        catch (System.Net.NetworkInformation.NetworkInformationException)
        {
            return false;
        }
    }

    /// <summary>Volume, auf dem der Pfad wirklich liegt (auch über subst, „\\?\C:\“, „\\localhost\C$\“); null im Netzwerk. Der Pfad muss nicht existieren.</summary>
    public static string? VolumeOf(string path)
    {
        try
        {
            string? probe = Path.GetFullPath(LocalForm(path.Trim()));
            if (probe.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            while (probe != null && !Directory.Exists(probe)) probe = Path.GetDirectoryName(probe);
            return probe == null ? null : Native.VolumeGuidForPath(probe);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>Bei gleichem Pfad bleibt die gemerkte Kennung, sonst bände schon das Ändern der Uhrzeit einen Spiegel still an einen anderen Stick; neu nur bei neuem Pfad, fehlender Kennung oder „Durchsuchen“.</summary>
    public static string? KeepVolumeId(string? oldPath, string? oldId, string newPath, string? currentId, bool repicked) =>
        !repicked && !string.IsNullOrEmpty(oldId) && !string.IsNullOrEmpty(oldPath) && Norm(oldPath).Equals(Norm(newPath), StringComparison.OrdinalIgnoreCase) ? oldId : currentId;

    /// <summary>Verbundene Netzlaufwerke („Z:\“) gehören der Anmeldung ohne Adminrechte: Gimbo und geplante Läufe sehen sie meist nicht.</summary>
    public static string? MappedDriveProblem(string path, Func<char, bool>? isMapped = null)
    {
        string p = LocalForm(path.Trim());
        if (p.Length < 2 || p[1] != ':' || !char.IsAsciiLetter(p[0])) return null;
        if (!(isMapped ?? IsMappedLetter)(char.ToUpperInvariant(p[0]))) return null;
        return L.T($"„{path.Trim()}“ liegt auf einem Netzlaufwerk. Netzlaufwerk-Buchstaben sieht Gimbo Backup mit Adminrechten nicht – bitte den Netzwerkpfad verwenden (\\\\server\\freigabe).",
                   $"“{path.Trim()}” is on a mapped network drive. Gimbo Backup runs with admin rights and cannot see mapped drive letters – please use the network path (\\\\server\\share).");
    }

    // dauerhafte Verbindungen der normalen Anmeldung stehen unter HKCU\Network; nicht dauerhafte bleiben unsichtbar (WNetGetConnection sähe nur die der Admin-Anmeldung)
    internal static bool IsMappedLetter(char letter)
    {
        try
        {
            var type = new DriveInfo(letter + @":\").DriveType;
            if (type != DriveType.NoRootDirectory) return type == DriveType.Network;
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Network\" + letter);
            return key != null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Liegt das Ziel eines Abbilds auf einem Laufwerk, das es selbst sichert (beim System: das Windows-Laufwerk)?</summary>
    // shortcut: ganze Platten (ImageSourceKind.Disk, legt die App nicht an) werden nicht verglichen
    public static bool ImageTargetOnSource(ImageSettings img, string target) =>
        VolumeOf(target) is { } tv && img.Sources.Any(s => tv.Equals(s.Kind == ImageSourceKind.System
            ? VolumeOf(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) : s.Id, StringComparison.OrdinalIgnoreCase));

    private static List<(string Path, string? VolumeId)> Written(BackupJob j) => j.Kind == JobKind.Image
        ? [(ImageFolder(j.Image.Target, j.Name), j.Image.TargetVolumeId)]
        : [.. j.Sync.Pairs.Select(p => (p.Target, p.TargetVolumeId)), (Path.IsPathFullyQualified(j.Sync.VersionFolder) ? j.Sync.VersionFolder : "", null),
           .. j.Sync.Mode == SyncMode.TwoWay ? j.Sync.Pairs.Select(p => (p.Source, p.SourceVolumeId)) : []];

    private static bool Inside(string inner, string outer) =>
        inner.Equals(outer, StringComparison.OrdinalIgnoreCase) || inner.StartsWith(outer + "\\", StringComparison.OrdinalIgnoreCase);

    private static string Norm(string p)
    {
        // wie bei ProtectedTarget: „\\localhost\D$\x“ und „\\?\D:\x“ sind „D:\x“
        p = LocalForm(p.Trim());
        try { p = Path.GetFullPath(p); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        return p.Replace('/', '\\').TrimEnd('\\');
    }
}

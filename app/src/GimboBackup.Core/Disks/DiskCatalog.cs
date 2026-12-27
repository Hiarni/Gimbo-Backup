using System.Runtime.InteropServices;
using GimboBackup.Core.Util;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Disks;

/// <summary>Liest Platten, Partitionen und Volumes über IOCTLs (ohne WMI, läuft auch in der Rettungsumgebung unter NativeAOT); ohne Adminrechte nur, was geht, vermerkt in <see cref="DiskCatalogSnapshot.Notes"/> bzw. <see cref="DiskInfo.LayoutKnown"/>.</summary>
public static unsafe class DiskCatalog
{
    /// <summary>So viele PhysicalDriveN werden höchstens probiert (Nummern können Lücken haben).</summary>
    private const int MaxDisks = 128;

    public static DiskCatalogSnapshot Read()
    {
        var snap = new DiskCatalogSnapshot();
        try { snap.Volumes = ReadVolumes(); }
        catch (Exception ex) { snap.Notes.Add(L.T("Volumes nicht lesbar: ", "Volumes not readable: ") + ex.Message); }

        bool layoutDenied = false;
        for (int n = 0; n < MaxDisks; n++)
        {
            var disk = ReadDisk(n, ref layoutDenied);
            if (disk != null) snap.Disks.Add(disk);
        }
        if (layoutDenied)
            snap.Notes.Add(L.T("Ohne Administratorrechte lassen sich nicht alle Partitionstabellen lesen; angezeigt wird, was Windows freigibt.",
                               "Without administrator rights not all partition tables can be read; showing what Windows allows."));

        Attach(snap);
        MarkSystem(snap);
        return snap;
    }

    /// <summary>Nur die Volumes (schnell, z. B. vor dem Schreiben).</summary>
    public static List<VolumeInfo> ReadVolumesOnly() => ReadVolumes();

    private static List<VolumeInfo> ReadVolumes()
    {
        var list = new List<VolumeInfo>();
        char* name = stackalloc char[512];
        nint find = Native.FindFirstVolume(name, 512);
        if (find == -1) return list;
        try
        {
            do
            {
                string guid = new(name);
                try { list.Add(ReadVolume(guid)); }
                catch
                {
                    // einzelnes Volume nicht lesbar: weglassen
                }
            } while (Native.FindNextVolume(find, name, 512));
        }
        finally { Native.FindVolumeClose(find); }
        return list;
    }

    private static VolumeInfo ReadVolume(string guid)
    {
        var v = new VolumeInfo { GuidPath = guid };
        // Mount-Punkte (Mehrfach-String)
        char* buf = stackalloc char[4096];
        if (Native.GetVolumePathNamesForVolumeName(guid, buf, 4096, out _))
        {
            int i = 0;
            while (i < 4096 && buf[i] != 0)
            {
                string mp = new(buf + i);
                v.MountPoints.Add(mp);
                i += mp.Length + 1;
            }
            v.MountPoints.Sort(StringComparer.OrdinalIgnoreCase);
        }
        char* label = stackalloc char[261];
        char* fs = stackalloc char[261];
        if (Native.GetVolumeInformation(guid, label, 261, out _, out _, out _, fs, 261))
        {
            v.Label = new string(label);
            v.FileSystem = new string(fs);
            if (v.FileSystem.Equals("RAW", StringComparison.OrdinalIgnoreCase)) v.FileSystem = "";
        }
        if (Native.GetDiskFreeSpaceEx(guid, out _, out ulong total, out ulong free))
        {
            v.Size = (long)total;
            v.Free = (long)free;
        }
        if (Native.GetDiskFreeSpace(guid, out uint spc, out uint bps, out _, out _)) v.ClusterSize = (int)(spc * bps);
        using (var h = Native.OpenQuery(Native.VolumeDevicePath(guid)))
        {
            if (!h.IsInvalid)
            {
                var ext = Native.QueryVariable(h, Native.IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, default, out _, 256);
                if (ext != null) v.Extents = DiskStructs.ParseDiskExtents(ext);
                // Größe ohne Dateisystem (RAW, BitLocker gesperrt): wenigstens die Länge des Volumes
                if (v.Size == 0) v.Size = WindowsBlockDevice.QueryLength(h) ?? v.Extents.Sum(e => e.Length);
            }
        }
        return v;
    }

    private static DiskInfo? ReadDisk(int n, ref bool layoutDenied)
    {
        using var h = Native.OpenQuery(@"\\.\PhysicalDrive" + n);
        if (h.IsInvalid) return null;
        var d = new DiskInfo { Number = n };

        // Nummer bestätigen (STORAGE_DEVICE_NUMBER: DeviceType@0, DeviceNumber@4)
        int* num = stackalloc int[3];
        if (Native.DeviceIoControl(h, Native.IOCTL_STORAGE_GET_DEVICE_NUMBER, null, 0, num, 12, out _, 0) && num[1] != n) return null;

        var desc = QueryProperty(h, 0); // StorageDeviceProperty
        if (desc != null)
        {
            var (vendor, product, serial, bus, removable) = DiskStructs.ParseDeviceDescriptor(desc);
            d.Model = string.Join(' ', new[] { vendor, product }.Where(s => s.Length > 0));
            d.Serial = serial;
            d.Bus = DiskStructs.BusName(bus);
            d.IsRemovable = removable;
            d.IsVirtual = bus is 14 or 15 || d.Model.Contains("Virtual Disk", StringComparison.OrdinalIgnoreCase);
            if (bus == 16) d.Unsupported = L.T("Speicherplatz (Speicherplätze): wird nicht unterstützt", "Storage Spaces virtual disk: not supported");
        }

        byte* g = stackalloc byte[256];
        if (Native.DeviceIoControl(h, Native.IOCTL_DISK_GET_DRIVE_GEOMETRY_EX, null, 0, g, 256, out int gret, 0) && gret >= 32)
        {
            d.SectorSize = *(int*)(g + 20);
            d.Size = *(long*)(g + 24);
            // MediaType 11 = RemovableMedia
            if (*(int*)(g + 8) == 11) d.IsRemovable = true;
        }
        else
        {
            d.Size = WindowsBlockDevice.QueryLength(h) ?? 0;
        }
        var (_, phys) = WindowsBlockDevice.QueryAlignment(h);
        d.PhysicalSectorSize = phys > 0 ? phys : d.SectorSize;

        var layoutBuf = Native.QueryVariable(h, Native.IOCTL_DISK_GET_DRIVE_LAYOUT_EX, default, out int lerr, 64 * 1024);
        if (layoutBuf != null)
        {
            var layout = DiskStructs.ParseLayout(layoutBuf);
            d.LayoutKnown = true;
            d.Style = layout.Style;
            d.DiskId = layout.DiskId;
            d.Signature = layout.Signature;
            foreach (var p in layout.Partitions)
            {
                var role = d.Style == DiskStyle.Gpt ? PartitionTypes.FromGpt(p.Type) : PartitionTypes.FromMbr(p.MbrType);
                d.Partitions.Add(new PartitionInfo
                {
                    Number = p.Number,
                    Offset = p.Offset,
                    Length = p.Length,
                    Type = p.Type,
                    Id = p.Id,
                    MbrType = p.MbrType,
                    MbrActive = p.MbrActive,
                    Name = p.Name,
                    Attributes = p.Attributes,
                    Role = role,
                    IsLogical = p.IsLogical,
                });
            }
            if (d.Unsupported == null && d.Partitions.Any(p => p.Role == PartitionRole.Dynamic))
                d.Unsupported = L.T("Dynamischer Datenträger: wird nicht unterstützt", "Dynamic disk: not supported");
            if (d.Unsupported == null && d.Partitions.Any(p => p.Role == PartitionRole.StoragePool))
                d.Unsupported = L.T("Mitglied eines Speicherpools (Speicherplätze): wird nicht unterstützt", "Member of a storage pool (Storage Spaces): not supported");
        }
        else if (lerr == Native.ERROR_ACCESS_DENIED)
        {
            layoutDenied = true;
        }

        // Attribute (GET_DISK_ATTRIBUTES: Version@0, Reserved@4, Attributes@8): 1 = offline, 2 = schreibgeschützt
        byte* attr = stackalloc byte[16];
        if (Native.DeviceIoControl(h, Native.IOCTL_DISK_GET_DISK_ATTRIBUTES, null, 0, attr, 16, out _, 0))
        {
            ulong a = *(ulong*)(attr + 8);
            d.IsOffline = (a & 1) != 0;
            d.IsReadOnly = (a & 2) != 0;
        }
        if (!Native.DeviceIoControl(h, Native.IOCTL_DISK_IS_WRITABLE, null, 0, null, 0, out _, 0)
            && Marshal.GetLastPInvokeError() == Native.ERROR_WRITE_PROTECT)
            d.IsWriteProtected = !d.IsReadOnly;
        return d;
    }

    private static byte[]? QueryProperty(SafeFileHandle h, int propertyId)
    {
        Span<byte> q = stackalloc byte[12];
        q.Clear();
        q[0] = (byte)propertyId;
        return Native.QueryVariable(h, Native.IOCTL_STORAGE_QUERY_PROPERTY, q, out _, 1024);
    }

    /// <summary>Volumes den Partitionen zuordnen (gleiche Platte, gleicher Offset); ohne Layout Partitionen aus den Volumes ableiten.</summary>
    internal static void Attach(DiskCatalogSnapshot snap)
    {
        foreach (var v in snap.Volumes)
        {
            foreach (var e in v.Extents)
            {
                var d = snap.Disk(e.Disk);
                if (d == null) continue;
                var p = d.Partitions.FirstOrDefault(x => x.Offset == e.Offset && !PartitionTypes.IsContainer(x.MbrType));
                if (p == null && !d.LayoutKnown)
                {
                    p = new PartitionInfo { Offset = e.Offset, Length = e.Length, Role = PartitionRole.Basic };
                    d.Partitions.Add(p);
                }
                if (p != null && p.Volume == null) p.Volume = v;
            }
        }
        foreach (var d in snap.Disks)
        {
            d.Partitions.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            if (d.Unsupported == null && d.Partitions.Any(p => p.Volume?.SpansDisks == true))
                d.Unsupported = L.T("Volume über mehrere Platten: wird nicht unterstützt", "Volume spanning several disks: not supported");
        }
    }

    /// <summary>Windows-Volume, Systemplatte, Startpartition und Platten mit Auslagerungsdatei kennzeichnen.</summary>
    internal static void MarkSystem(DiskCatalogSnapshot snap)
    {
        string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string? winVol = windir.Length > 0 ? Native.VolumeGuidForPath(windir) : null;
        // In der Rettungsumgebung läuft alles aus dem Arbeitsspeicher: ihre Startpartition darf überschrieben werden
        string? bootVol = Rescue.StoreFinder.IsRescueEnvironment() ? null : BootVolume(snap.Volumes);
        MarkSystem(snap, winVol, ActivePageFileRoots(), bootVol);
    }

    /// <summary>Ohne Gerätezugriff, für Tests.</summary>
    internal static void MarkSystem(DiskCatalogSnapshot snap, string? windowsVolume, IEnumerable<string> pageFileRoots, string? bootVolume)
    {
        foreach (var v in snap.Volumes)
        {
            if (windowsVolume != null && string.Equals(v.GuidPath, windowsVolume, StringComparison.OrdinalIgnoreCase))
            {
                v.IsWindows = true;
                foreach (var e in v.Extents) if (snap.Disk(e.Disk) is { } d) d.IsSystem = true;
            }
            if (bootVolume != null && string.Equals(v.GuidPath, bootVolume, StringComparison.OrdinalIgnoreCase))
            {
                v.IsBoot = true;
                foreach (var e in v.Extents) if (snap.Disk(e.Disk) is { } d) d.HasBootPartition = true;
            }
        }
        foreach (var letter in pageFileRoots)
        {
            var v = snap.FindVolume(letter);
            if (v == null) continue;
            v.HasPageFile = true;
            foreach (var e in v.Extents) if (snap.Disk(e.Disk) is { } d) d.HasPageFile = true;
        }
    }

    /// <summary>Volume der Startpartition des laufenden Windows: Gerätename aus HKLM\SYSTEM\Setup „SystemPartition“ („\Device\HarddiskVolume1“) verglichen mit dem jedes Volumes; null, wenn nicht ermittelbar.</summary>
    internal static string? BootVolume(IEnumerable<VolumeInfo> volumes)
    {
        string? device = null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\Setup");
            device = k?.GetValue("SystemPartition") as string;
        }
        catch
        {
            // Registry nicht lesbar: keine Angabe
        }
        if (string.IsNullOrWhiteSpace(device)) return null;
        foreach (var v in volumes)
            if (string.Equals(Native.DosDeviceOfVolume(v.GuidPath), device.Trim(), StringComparison.OrdinalIgnoreCase))
                return v.GuidPath;
        return null;
    }

    /// <summary>Laufwerke mit aktiver Auslagerungsdatei laut Registry („\??\C:\pagefile.sys“).</summary>
    internal static IEnumerable<string> ActivePageFileRoots()
    {
        string[]? files = null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            files = k?.GetValue("ExistingPageFiles") as string[];
        }
        catch
        {
            // Registry nicht lesbar: keine Angabe
        }
        return ParsePageFileRoots(files ?? []);
    }

    internal static List<string> ParsePageFileRoots(IEnumerable<string> entries)
    {
        var roots = new List<string>();
        foreach (var raw in entries)
        {
            string s = raw.Trim();
            if (s.StartsWith(@"\??\", StringComparison.Ordinal)) s = s[4..];
            if (s.Length >= 2 && char.IsAsciiLetter(s[0]) && s[1] == ':')
            {
                string root = char.ToUpperInvariant(s[0]) + ":\\";
                if (!roots.Contains(root)) roots.Add(root);
            }
        }
        return roots;
    }

    /// <summary>Liegt der Pfad auf einer Platte mit Lesekopf? false im Netzwerk oder wenn Windows es nicht sagt.</summary>
    public static bool IsRotational(string path)
    {
        if (Jobs.RunOverlap.VolumeOf(path) is not { } volume) return false;
        using var h = Native.OpenQuery(volume.TrimEnd('\\'));
        if (h.IsInvalid) return false;
        // StorageDeviceSeekPenaltyProperty: Version, Size, IncursSeekPenalty
        return QueryProperty(h, 7) is { Length: >= 9 } d && d[8] != 0;
    }

    /// <summary>Platten, auf denen ein Pfad liegt (z. B. das Repository); leer bei Netzwerkpfaden oder wenn unbekannt.</summary>
    public static HashSet<int> DisksForPath(string path, DiskCatalogSnapshot snap) => ExtentsForPath(path, snap).Select(e => e.Disk).ToHashSet();

    /// <summary>Lage des Volumes, auf dem ein Pfad liegt (Platte, Offset, Länge); leer bei Netzwerkpfaden oder wenn unbekannt.</summary>
    public static List<VolumeExtent> ExtentsForPath(string path, DiskCatalogSnapshot snap) => Locate(path, snap).Extents;

    /// <summary>Liegt der Pfad auf diesem PC, ohne dass sich seine Platte bestimmen lässt (VeraCrypt-Container, RAM-Disk)? Dann kann er auf jeder Platte liegen.</summary>
    public static bool PlacementUnknown(string path, DiskCatalogSnapshot snap) => Locate(path, snap) is { Local: true, Extents.Count: 0 };

    private static (List<VolumeExtent> Extents, bool Local) Locate(string path, DiskCatalogSnapshot snap)
    {
        if (string.IsNullOrWhiteSpace(path)) return ([], false);
        // „\\localhost\E$\…“ liegt auf E: dieses PCs, nicht im Netzwerk: sonst schützte das Wiederherstellen die Platte des Speichers nicht
        path = Jobs.RunOverlap.LocalForm(path.Trim());
        if (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal)) return ([], false); // Netzwerk
        string? full;
        try { full = ResolveSubst(Path.GetFullPath(path), Native.DosDeviceTarget); }
        catch { return ([], false); }
        if (full.StartsWith(@"\\", StringComparison.Ordinal) && !full.StartsWith(@"\\?\", StringComparison.Ordinal)) return ([], false); // subst auf Netzwerk
        if (Native.GetDriveType(Path.GetPathRoot(full) ?? "") == 4) return ([], false); // Netzlaufwerk (DRIVE_REMOTE)
        // Pfad muss nicht existieren: zum nächsten vorhandenen Elternordner gehen
        string? probe = full;
        while (probe != null && !Directory.Exists(probe) && !File.Exists(probe)) probe = Path.GetDirectoryName(probe);
        string? guid = Native.VolumeGuidForPath(probe ?? full);
        var v = guid != null ? snap.FindVolume(guid) : null;
        return (v != null ? WithHostDisks(v.Extents, snap, Native.VirtualDiskHostVolumes) : [], true);
    }

    /// <summary>Liegt das Volume auf einer eingebundenen VHD(X), gehören die Volumes mit deren Datei (samt Eltern) dazu, sonst wäre deren Platte beim Wiederherstellen ungeschützt; Datei nicht zu finden: alle echten Platten gelten als belegt.</summary>
    internal static List<VolumeExtent> WithHostDisks(IEnumerable<VolumeExtent> extents, DiskCatalogSnapshot snap, Func<int, List<string>?> hostVolumes)
    {
        var all = extents.ToList();
        foreach (int n in all.Select(e => e.Disk).Distinct().ToList())
        {
            if (snap.Disk(n) is not { IsVirtual: true } d) continue;
            var raw = hostVolumes(n);
            // Datei auf einer Freigabe: keine lokale Platte zu schützen
            var hosts = raw?.Where(h => !(h.StartsWith(@"\\", StringComparison.Ordinal) && !h.StartsWith(@"\\?\", StringComparison.Ordinal)))
                .Select(snap.FindVolume).ToList();
            if (raw is { Count: > 0 } && hosts!.All(h => h != null)) all.AddRange(hosts!.SelectMany(h => h!.Extents));
            else if (d.Bus == "VHD") all.AddRange(snap.Disks.Where(x => !x.IsVirtual).Select(x => new VolumeExtent(x.Number, 0, x.Size)));
        }
        return all;
    }

    /// <summary>subst-Pfad zum echten Pfad („S:\x“ mit S: → „\??\D:\Daten“ ergibt „D:\Daten\x“, „\??\UNC\nas\x“ ergibt „\\nas\x“, verschachtelt aufgelöst); sonst findet Windows kein Volume und die Platte des Sicherungsspeichers wäre beim Wiederherstellen ungeschützt.</summary>
    public static string ResolveSubst(string fullPath, Func<string, string?> dosDeviceTarget)
    {
        string p = fullPath;
        for (int depth = 0; depth < 8; depth++)
        {
            if (p.Length < 2 || !char.IsAsciiLetter(p[0]) || p[1] != ':') return p;
            string? target = dosDeviceTarget(p[..2]);
            if (target == null || !target.StartsWith(@"\??\", StringComparison.Ordinal)) return p;
            string real = target[4..].TrimEnd('\\');
            if (real.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase)) real = @"\\" + real[4..];
            else if (real.Length < 2 || !char.IsAsciiLetter(real[0]) || real[1] != ':') return p;
            string rest = p[2..].TrimStart('\\');
            p = rest.Length > 0 ? real + "\\" + rest : (real.Length == 2 ? real + "\\" : real);
        }
        return p;
    }
}

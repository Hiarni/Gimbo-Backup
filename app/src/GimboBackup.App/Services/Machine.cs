using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

/// <summary>Ein Laufwerk (Partition mit Dateisystem) zur Auswahl als Quelle oder Ziel.</summary>
public sealed record VolumeChoice(string Id, string Letter, string Label, string FileSystem, long Size, long Free, bool IsSystem, bool IsRemovable, int Disk)
{
    public string Root => Letter.Length > 0 ? Letter.TrimEnd('\\') + "\\" : Id;

    public string Display => $"{(Letter.Length > 0 ? Letter.TrimEnd('\\') + " " : "")}{(Label.Length > 0 ? Label : L.T("Ohne Namen", "Unnamed"))}";

    public string Detail => L.T($"{FileSystem} · {Fmt.Bytes(Size)} · {Fmt.Bytes(Free)} frei", $"{FileSystem} · {Fmt.Bytes(Size)} · {Fmt.Bytes(Free)} free")
                            + (IsSystem ? " · Windows" : "") + (IsRemovable ? L.T(" · Wechseldatenträger", " · removable") : "");

    public double UsedFraction => Size <= 0 ? 0 : Math.Clamp(1 - Free / (double)Size, 0, 1);

    /// <summary>Länge der Partition unter dem Laufwerk (0 = unbekannt); das Dateisystem ist meist etwas kleiner.</summary>
    public long PartitionLength { get; init; }

    /// <summary>USB-Stick oder Speicherkarte: Windows legt dort keine Schattenkopie an.</summary>
    public bool NoShadowCopy { get; init; }

    public bool HasPageFile { get; init; }

    /// <summary>Hier liegt Gimbo Backup selbst bzw. seine Einstellungen und Arbeitsdateien.</summary>
    public bool HoldsProgram { get; init; }
}

public sealed record DiskChoice(int Number, string Id, string Model, long Size, bool IsSystem, bool IsRemovable, string Bus, IReadOnlyList<VolumeChoice> Volumes)
{
    /// <summary>Merkmale zum Wiedererkennen beim Schreiben (null = unbekannt, z. B. Demo oder ohne Plattenliste: dann kein Zurückschreiben).</summary>
    public Core.Disks.DiskIdentity? Identity { get; init; }

    /// <summary>Hier liegt die Startpartition des laufenden Windows.</summary>
    public bool HoldsBoot { get; init; }

    public bool HasPageFile { get; init; }

    /// <summary>Hier liegt Gimbo Backup selbst bzw. seine Einstellungen und Arbeitsdateien.</summary>
    public bool HoldsProgram { get; init; }

    /// <summary>Kurzer Grund, warum die Platte nicht beschrieben werden kann (Speicherplätze, dynamisch, schreibgeschützt); null = geht.</summary>
    public string? Unsupported { get; init; }

    public string Display => $"{L.T("Platte", "Disk")} {Number} · {Model}";

    public string Detail => $"{Fmt.Bytes(Size)} · {Bus}" + (IsSystem ? " · Windows" : "") + " · " + string.Join(", ", Volumes.Select(v => v.Display));
}

/// <summary>Platten und Laufwerke dieses PCs (echt oder Demo).</summary>
public interface IMachine
{
    Task<IReadOnlyList<DiskChoice>> DisksAsync();

    IReadOnlyList<VolumeChoice> Volumes();
}

/// <summary>Laufwerke über die .NET-Laufwerksliste; die Plattenliste liefert der Kern (DiskCatalog), wenn verfügbar.</summary>
public sealed class RealMachine : IMachine
{
    /// <summary>Vom Kern gesetzt (Platten mit Partitionen über WMI/IOCTL); ohne: je Laufwerk eine gedachte Platte.</summary>
    public static Func<IReadOnlyList<VolumeChoice>, IReadOnlyList<DiskChoice>>? DiskSource { get; set; }

    public async Task<IReadOnlyList<DiskChoice>> DisksAsync()
    {
        var volumes = await Task.Run(Volumes);
        if (DiskSource is { } src)
        {
            try { return await Task.Run(() => src(volumes)); }
            catch { /* unten ohne Plattenzuordnung */ }
        }
        return volumes.Select((v, i) => new DiskChoice(i, v.Id, v.Display, v.Size, v.IsSystem, v.IsRemovable, "", [v])).ToList();
    }

    public IReadOnlyList<VolumeChoice> Volumes()
    {
        var list = new List<VolumeChoice>();
        string sys = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                // erst der Typ: IsReady wartet bei DVD-Laufwerken und Netzlaufwerken (schlafendes NAS) sekundenlang
                if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady) continue;
                string letter = d.Name.TrimEnd('\\'), id = VolumeId(d.Name) ?? d.Name;
                bool system = d.Name.Equals(sys, StringComparison.OrdinalIgnoreCase);
                // USB-Platten und -SSDs melden sich als „fest“, wechseln aber wie Sticks den Buchstaben: wie in der Plattenliste zählt Bus USB mit
                bool removable = !system && (d.DriveType == DriveType.Removable || UsbCache.GetOrAdd(id, _ => OnUsb(letter)));
                list.Add(new VolumeChoice(id, letter, d.VolumeLabel, d.DriveFormat, d.TotalSize, d.AvailableFreeSpace, system, removable, -1));
            }
            catch
            {
                // Laufwerk gerade nicht lesbar (z. B. BitLocker gesperrt): auslassen
            }
        }
        return list;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> UsbCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Hängt das Laufwerk („E:“) an USB? Fragt die Platte darunter (STORAGE_DEVICE_DESCRIPTOR); unbekannt: nein.</summary>
    private static bool OnUsb(string letter)
    {
        using var h = CreateFile(@"\\.\" + letter, 0, 7, 0, 3, 0, 0); // nur abfragen, alle Freigaben, OPEN_EXISTING
        if (h.IsInvalid) return false;
        var query = new byte[12]; // StorageDeviceProperty, PropertyStandardQuery
        var desc = new byte[1024];
        return DeviceIoControl(h, 0x002D1400, query, query.Length, desc, desc.Length, out int ret, 0) // IOCTL_STORAGE_QUERY_PROPERTY
            && Core.Disks.DiskStructs.BusName(Core.Disks.DiskStructs.ParseDeviceDescriptor(desc.AsSpan(0, ret)).BusType) == "USB";
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);

    /// <summary>„\\?\Volume{…}\“ zu einem Laufwerksbuchstaben (bleibt gleich, auch wenn sich der Buchstabe ändert).</summary>
    public static string? VolumeId(string root)
    {
        var sb = new char[64];
        return GetVolumeNameForVolumeMountPoint(root.TrimEnd('\\') + "\\", sb, (uint)sb.Length) ? new string(sb).TrimEnd('\0') : null;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, [System.Runtime.InteropServices.Out] char[] volumeName, uint length);
}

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

    /// <summary>Hier liegt eine aktive Auslagerungsdatei.</summary>
    public bool HasPageFile { get; init; }

    /// <summary>Hier liegt Gimbo Backup selbst bzw. seine Einstellungen und Arbeitsdateien.</summary>
    public bool HoldsProgram { get; init; }
}

/// <summary>Eine Platte mit ihren Laufwerken.</summary>
public sealed record DiskChoice(int Number, string Id, string Model, long Size, bool IsSystem, bool IsRemovable, string Bus, IReadOnlyList<VolumeChoice> Volumes)
{
    /// <summary>Merkmale zum Wiedererkennen beim Schreiben (null = unbekannt, z. B. Demo oder ohne Plattenliste: dann kein Zurückschreiben).</summary>
    public Core.Disks.DiskIdentity? Identity { get; init; }

    /// <summary>Hier liegt die Startpartition des laufenden Windows.</summary>
    public bool HoldsBoot { get; init; }

    /// <summary>Hier liegt eine aktive Auslagerungsdatei.</summary>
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
        var volumes = Volumes();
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
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                string letter = d.Name.TrimEnd('\\');
                list.Add(new VolumeChoice(VolumeId(d.Name) ?? d.Name, letter, d.VolumeLabel, d.DriveFormat, d.TotalSize, d.AvailableFreeSpace,
                    d.Name.Equals(sys, StringComparison.OrdinalIgnoreCase), d.DriveType == DriveType.Removable, -1));
            }
            catch
            {
                // Laufwerk gerade nicht lesbar (z. B. BitLocker gesperrt): auslassen
            }
        }
        return list;
    }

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

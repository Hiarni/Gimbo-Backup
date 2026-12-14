using System.ComponentModel;
using System.Runtime.InteropServices;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Imaging.Vhdx;

/// <summary>
/// VHDX-Datei über virtdisk.dll: dynamisch anlegen, öffnen, anhängen (als Platte einbinden), Gerätepfad ermitteln, trennen.
/// Ohne „dauerhaft“ angehängt: stürzt das Programm ab, trennt Windows die Platte beim Schließen des Handles von selbst.
/// </summary>
public sealed unsafe partial class VirtualDisk : IDisposable
{
    private const uint DeviceVhdx = 3;
    private static readonly Guid VendorMicrosoft = new("ec984aec-a0f9-47e9-901f-71415a66345b");

    [StructLayout(LayoutKind.Sequential)]
    private struct VIRTUAL_STORAGE_TYPE
    {
        public uint DeviceId;
        public Guid VendorId;
    }

    // CREATE_VIRTUAL_DISK_PARAMETERS, Version 2 (die Union ist 8-Byte-ausgerichtet: Daten ab Offset 8)
    [StructLayout(LayoutKind.Sequential)]
    private struct CREATE_PARAMS_V2
    {
        public int Version;
        public int Pad0;
        public Guid UniqueId;
        public ulong MaximumSize;
        public uint BlockSizeInBytes;
        public uint SectorSizeInBytes;
        public uint PhysicalSectorSizeInBytes;
        public int Pad1;
        public nint ParentPath;
        public nint SourcePath;
        public int OpenFlags;
        public VIRTUAL_STORAGE_TYPE ParentType;
        public VIRTUAL_STORAGE_TYPE SourceType;
        public Guid ResiliencyGuid;
    }

    // OPEN_VIRTUAL_DISK_PARAMETERS, Version 2: Version@0, GetInfoOnly@4, ReadOnly@8, ResiliencyGuid@12
    [StructLayout(LayoutKind.Sequential)]
    private struct OPEN_PARAMS_V2
    {
        public int Version;
        public int GetInfoOnly;
        public int ReadOnly;
        public Guid ResiliencyGuid;
    }

    [LibraryImport("virtdisk.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CreateVirtualDisk(VIRTUAL_STORAGE_TYPE* type, string path, int accessMask, nint securityDescriptor, int flags,
        int providerFlags, void* parameters, nint overlapped, out nint handle);

    [LibraryImport("virtdisk.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int OpenVirtualDisk(VIRTUAL_STORAGE_TYPE* type, string path, int accessMask, int flags, void* parameters, out nint handle);

    [LibraryImport("virtdisk.dll")]
    private static partial int AttachVirtualDisk(nint handle, nint securityDescriptor, int flags, int providerFlags, void* parameters, nint overlapped);

    [LibraryImport("virtdisk.dll")]
    private static partial int DetachVirtualDisk(nint handle, int flags, int providerFlags);

    [LibraryImport("virtdisk.dll")]
    private static partial int GetVirtualDiskPhysicalPath(nint handle, ref int sizeInBytes, char* path);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint h);

    private const int AttachReadOnly = 1, AttachNoDriveLetter = 2;

    private nint _handle;

    private VirtualDisk(nint handle, string path)
    {
        _handle = handle;
        FilePath = path;
    }

    public string FilePath { get; }

    public bool IsAttached { get; private set; }

    /// <summary>„\\.\PhysicalDriveN“ nach dem Anhängen.</summary>
    public string? PhysicalPath { get; private set; }

    public int DiskNumber => PhysicalPath != null && int.TryParse(PhysicalPath.AsSpan(PhysicalPath.LastIndexOf("Drive", StringComparison.OrdinalIgnoreCase) + 5), out int n) ? n : -1;

    private static Win32Exception Fail(int code, string what) =>
        new(code, $"{what}: {new Win32Exception(code).Message} ({code})");

    /// <summary>VHDX-Blockgröße: kleiner als der Standard (32 MiB), sonst belegt jeder verstreute Block 32 MiB in der Datei.</summary>
    internal const int BlockBytes = 1 << 20;

    /// <summary>Legt eine dynamisch wachsende VHDX an (wirft, wenn die Datei schon existiert).</summary>
    public static VirtualDisk Create(string path, long size, int logicalSector = 512, int physicalSector = 4096)
    {
        if (File.Exists(path)) throw new IOException(L.T($"{path} gibt es schon.", $"{path} already exists."));
        if (size % (1 << 20) != 0) size += (1 << 20) - size % (1 << 20);
        var type = new VIRTUAL_STORAGE_TYPE { DeviceId = DeviceVhdx, VendorId = VendorMicrosoft };
        // großzügiger, genullter Puffer: neuere Windows-Versionen kennen längere Parameter-Strukturen
        byte* buf = stackalloc byte[512];
        new Span<byte>(buf, 512).Clear();
        var p = (CREATE_PARAMS_V2*)buf;
        p->Version = 2;
        p->UniqueId = Guid.NewGuid();
        p->MaximumSize = (ulong)size;
        p->BlockSizeInBytes = BlockBytes;
        p->SectorSizeInBytes = (uint)logicalSector;
        p->PhysicalSectorSizeInBytes = (uint)Math.Max(physicalSector, logicalSector);
        int r = CreateVirtualDisk(&type, path, 0, 0, 0, 0, buf, 0, out nint h);
        if (r != 0) throw Fail(r, L.T($"VHDX anlegen ({path})", $"Create VHDX ({path})"));
        return new VirtualDisk(h, path);
    }

    public static VirtualDisk Open(string path, bool readOnly)
    {
        var type = new VIRTUAL_STORAGE_TYPE { DeviceId = DeviceVhdx, VendorId = VendorMicrosoft };
        byte* buf = stackalloc byte[64];
        new Span<byte>(buf, 64).Clear();
        var p = (OPEN_PARAMS_V2*)buf;
        p->Version = 2;
        p->ReadOnly = readOnly ? 1 : 0;
        int r = OpenVirtualDisk(&type, path, 0, 0, buf, out nint h);
        if (r != 0) throw Fail(r, L.T($"VHDX öffnen ({path})", $"Open VHDX ({path})"));
        return new VirtualDisk(h, path);
    }

    /// <summary>Als Platte einbinden. assignLetters: Windows vergibt Laufwerksbuchstaben (zum Stöbern), sonst keine.</summary>
    public void Attach(bool readOnly, bool assignLetters)
    {
        byte* buf = stackalloc byte[16];
        new Span<byte>(buf, 16).Clear();
        *(int*)buf = 1; // ATTACH_VIRTUAL_DISK_VERSION_1
        int flags = (readOnly ? AttachReadOnly : 0) | (assignLetters ? 0 : AttachNoDriveLetter);
        int r = AttachVirtualDisk(_handle, 0, flags, 0, buf, 0);
        if (r != 0) throw Fail(r, L.T($"VHDX anhängen ({FilePath})", $"Attach VHDX ({FilePath})"));
        IsAttached = true;
        int size = 520 * 2;
        char* path = stackalloc char[520];
        r = GetVirtualDiskPhysicalPath(_handle, ref size, path);
        if (r != 0) throw Fail(r, L.T("Gerätepfad der VHDX", "Device path of the VHDX"));
        PhysicalPath = new string(path);
    }

    public void Detach()
    {
        if (!IsAttached) return;
        int r = DetachVirtualDisk(_handle, 0, 0);
        if (r != 0) throw Fail(r, L.T($"VHDX trennen ({FilePath})", $"Detach VHDX ({FilePath})"));
        IsAttached = false;
        PhysicalPath = null;
    }

    public void Dispose()
    {
        if (_handle == 0) return;
        try { Detach(); }
        catch
        {
            // Schließen des Handles trennt ohnehin (nicht dauerhaft angehängt)
        }
        CloseHandle(_handle);
        _handle = 0;
    }
}

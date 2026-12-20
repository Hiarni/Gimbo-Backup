using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Sync;

// Windows-Aufrufe des Abgleichs. Alles über LibraryImport (ohne Laufzeit-Marshalling, NativeAOT-tauglich).
// Pfade kommen immer mit \\?\-Präfix an (SyncPaths.Long), damit lange Pfade gehen.
internal static unsafe partial class SyncNative
{
    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_PATH_NOT_FOUND = 3;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_NOT_SAME_DEVICE = 17;
    public const int ERROR_NOT_READY = 21;
    public const int ERROR_SHARING_VIOLATION = 32;
    public const int ERROR_LOCK_VIOLATION = 33;
    public const int ERROR_HANDLE_DISK_FULL = 39;
    public const int ERROR_BAD_NETPATH = 53;
    public const int ERROR_BAD_NET_NAME = 67;
    public const int ERROR_FILE_EXISTS = 80;
    public const int ERROR_DISK_FULL = 112;
    public const int ERROR_DIR_NOT_EMPTY = 145;
    public const int ERROR_ALREADY_EXISTS = 183;
    public const int ERROR_REQUEST_ABORTED = 1235;
    public const int ERROR_CANCELLED = 1223;

    public const uint MOVEFILE_REPLACE_EXISTING = 0x1;
    public const uint MOVEFILE_COPY_ALLOWED = 0x2;
    public const uint MOVEFILE_WRITE_THROUGH = 0x8;

    public const uint COPY_FILE_FAIL_IF_EXISTS = 0x1;
    public const uint COPY_FILE_ALLOW_DECRYPTED_DESTINATION = 0x8;
    public const uint COPY_FILE_NO_BUFFERING = 0x1000;

    public const int COPYFILE2_CALLBACK_CHUNK_FINISHED = 2;
    public const int COPYFILE2_CALLBACK_STREAM_STARTED = 3;
    public const int COPYFILE2_CALLBACK_STREAM_FINISHED = 4;
    public const int COPYFILE2_CALLBACK_POLL_CONTINUE = 5;
    public const int COPYFILE2_PROGRESS_CONTINUE = 0;
    public const int COPYFILE2_PROGRESS_CANCEL = 1;

    public const uint FILE_WRITE_ATTRIBUTES = 0x100;
    public const uint FILE_SHARE_ALL = 0x7;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    public const int FileBasicInfoClass = 0;
    public const int FileRenameInfoClass = 3;
    public const int FileAttributeTagInfoClass = 9;
    public const int FileRenameInfoExClass = 22;

    public const uint DRIVE_REMOVABLE = 2;
    public const uint DRIVE_FIXED = 3;
    public const uint DRIVE_REMOTE = 4;

    /// <summary>Abstand FILETIME (ab 1601) zu DateTime-Ticks (ab Jahr 1).</summary>
    public const long FileTimeOffset = 504911232000000000L;

    [StructLayout(LayoutKind.Sequential)]
    public struct CopyFile2ExtendedParameters
    {
        public uint Size;
        public uint CopyFlags;
        public int* Cancel;
        public delegate* unmanaged[Stdcall]<CopyFile2Message*, nint, int> ProgressRoutine;
        public nint CallbackContext;
    }

    /// <summary>Nur die Felder, die gebraucht werden (Kopf + StreamStarted/ChunkFinished/StreamFinished, gleiche Lage).</summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct CopyFile2Message
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public uint StreamNumber;
        [FieldOffset(16)] public nint SourceFile;
        [FieldOffset(24)] public nint DestinationFile;
        [FieldOffset(72)] public ulong TotalBytesTransferred;
        [FieldOffset(64)] public ulong TotalFileSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct FileAttributeData
    {
        public uint Attributes;
        public long Creation;
        public long LastAccess;
        public long LastWrite;
        public uint SizeHigh;
        public uint SizeLow;

        public readonly long Size => ((long)SizeHigh << 32) | SizeLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    /// <summary>FILE_RENAME_INFO; der Name folgt ab FileName (Puffer entsprechend größer anlegen).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FileRenameInfo
    {
        public uint Flags;
        public nint RootDirectory;
        public uint FileNameLength;
        public char FileName;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct ByHandleFileInformation
    {
        public uint Attributes;
        public long Creation;
        public long LastAccess;
        public long LastWrite;
        public uint VolumeSerialNumber;
        public uint SizeHigh;
        public uint SizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Win32FindData
    {
        public uint Attributes;
        public long Creation;
        public long LastAccess;
        public long LastWrite;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Reserved0;
        public uint Reserved1;
        public fixed char FileName[260];
        public fixed char AlternateFileName[14];
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int CopyFile2(string existingFileName, string newFileName, CopyFile2ExtendedParameters* extendedParameters);

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool MoveFileEx(string existingFileName, string newFileName, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CreateHardLink(string fileName, string existingFileName, nint securityAttributes);

    [LibraryImport("kernel32.dll", EntryPoint = "DeleteFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteFile(string fileName);

    [LibraryImport("kernel32.dll", EntryPoint = "RemoveDirectoryW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveDirectory(string path);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateDirectoryW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CreateDirectory(string path, nint securityAttributes);

    [LibraryImport("kernel32.dll", EntryPoint = "SetFileAttributesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetFileAttributes(string fileName, uint attributes);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetFileAttributesEx(string fileName, int infoLevel, out FileAttributeData data);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string fileName, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, void* info, uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetFileInformationByRawHandle(nint handle, int infoClass, void* info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FlushFileBuffers(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DuplicateHandle(nint sourceProcess, nint source, nint targetProcess, out nint target, uint access,
        [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation info);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, void* info, uint size);

    /// <summary>Reparse-Kennung am offenen Griff (0 = kein Reparse-Punkt); false, wenn nicht abfragbar.</summary>
    public static bool TryReparseTag(SafeFileHandle h, out uint tag)
    {
        uint* info = stackalloc uint[2]; // FILE_ATTRIBUTE_TAG_INFO: Attribute, Kennung
        tag = 0;
        if (GetFileInformationByHandleEx(h, FileAttributeTagInfoClass, info, 8))
        {
            if ((info[0] & (uint)FileAttributes.ReparsePoint) != 0) tag = info[1];
            return true;
        }
        // FAT32/exFAT kennen die Abfrage nicht (ungültige Funktion/Parameter, nicht unterstützt), aber auch keine Reparse-Punkte:
        // dann genügt das Attribut; trägt ein solches Dateisystem doch eines, bleibt die Kennung unbekannt
        return Marshal.GetLastPInvokeError() is 1 or 50 or 87
               && GetFileInformationByHandle(h, out var basic) && (basic.Attributes & (uint)FileAttributes.ReparsePoint) == 0;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    public static partial uint GetFinalPathNameByHandle(SafeFileHandle handle, char* path, uint pathSize, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "FindFirstFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindFirstFileEx(string fileName, int infoLevel, Win32FindData* data, int searchOp, nint filter, uint flags);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FindClose(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetVolumeInformation(string rootPathName, char* volumeName, uint volumeNameSize, uint* serial, uint* maxComponent, uint* flags, char* fileSystemName, uint fileSystemNameSize);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint GetDriveType(string rootPathName);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetDiskFreeSpaceEx(string directoryName, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);

    [LibraryImport("advapi32.dll", EntryPoint = "GetNamedSecurityInfoW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GetNamedSecurityInfo(string objectName, int objectType, uint securityInfo, nint* owner, nint* group, nint* dacl, nint* sacl, nint* securityDescriptor);

    [LibraryImport("advapi32.dll")]
    public static partial int GetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInfo, nint* owner, nint* group, nint* dacl, nint* sacl, nint* securityDescriptor);

    [LibraryImport("advapi32.dll", EntryPoint = "SetNamedSecurityInfoW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SetNamedSecurityInfo(string objectName, int objectType, uint securityInfo, nint owner, nint group, nint dacl, nint sacl);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSecurityDescriptorControl(nint securityDescriptor, out ushort control, out uint revision);

    [LibraryImport("kernel32.dll")]
    public static partial nint LocalFree(nint mem);

    /// <summary>HRESULT aus CopyFile2 in einen Win32-Fehlercode übersetzen (sonst das HRESULT selbst).</summary>
    // Maske als int: mit uint-Literal würde zu long erweitert und der Vergleich nie zutreffen
    public static int Win32FromHResult(int hr) => (hr & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? hr & 0xFFFF : hr;

    /// <summary>Attribute, Größe und Zeiten einer Datei ohne FileInfo-Objekt; false, wenn sie fehlt (error = Win32-Code).</summary>
    public static bool TryStat(string longPath, out FileAttributeData data, out int error)
    {
        if (GetFileAttributesEx(longPath, 0, out data))
        {
            error = 0;
            return true;
        }
        error = Marshal.GetLastPInvokeError();
        return false;
    }

    public static long TicksFromFileTime(long fileTime) => fileTime + FileTimeOffset;

    public static long FileTimeFromTicks(long ticks) => ticks - FileTimeOffset;
}

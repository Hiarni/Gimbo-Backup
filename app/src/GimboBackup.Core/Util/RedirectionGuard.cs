using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GimboBackup.Core.Util;

/// <summary>
/// Schutz vor umgelenkten Pfaden: Gimbo läuft immer mit vollen Rechten, ein Programm ohne Adminrechte in derselben Sitzung
/// könnte sonst einen Ordner gegen eine Junction tauschen, und Gimbo schriebe oder löschte am Ziel.
/// </summary>
public static unsafe partial class RedirectionGuard
{
    private const int ProcessRedirectionTrustPolicy = 16;
    private const uint EnforceRedirectionTrust = 1;

    /// <summary>„Pfad enthält einen nicht vertrauenswürdigen Bereitstellungspunkt“: Junction eines Kontos ohne Adminrechte.</summary>
    public const int ERROR_UNTRUSTED_MOUNT_POINT = 448;

    /// <summary>
    /// Ab jetzt folgt dieser Prozess keiner Junction mehr, die ein Konto ohne Adminrechte angelegt hat (Windows meldet dann
    /// <see cref="ERROR_UNTRUSTED_MOUNT_POINT"/>). False, wenn Windows das nicht kennt (ältere Versionen).
    /// </summary>
    public static bool Enable()
    {
        uint flags = EnforceRedirectionTrust;
        return SetProcessMitigationPolicy(ProcessRedirectionTrustPolicy, &flags, sizeof(uint));
    }

    /// <summary>Ist der Schutz an? null: Windows kennt ihn nicht.</summary>
    public static bool? IsOn()
    {
        uint flags = 0;
        return GetProcessMitigationPolicy(-1 /* eigener Prozess */, ProcessRedirectionTrustPolicy, &flags, sizeof(uint))
            ? (flags & EnforceRedirectionTrust) != 0
            : null;
    }

    /// <summary>Wirklicher Ort hinter einem Griff (alle Verknüpfungen aufgelöst, mit \\?\ davor); null, wenn nicht ermittelbar.</summary>
    internal static string? FinalPath(SafeFileHandle h)
    {
        // Ist der Puffer zu klein, nennt Windows die nötige Größe: einmal damit nachfassen (lange Pfade, manche NAS)
        uint size = 1024;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var buf = new char[size];
            uint n;
            fixed (char* p = buf) n = Sync.SyncNative.GetFinalPathNameByHandle(h, p, size, 0);
            if (n == 0) return null;
            if (n < size) return new string(buf, 0, (int)n);
            size = n;
        }
        return null;
    }

    /// <summary>Wirklicher Ort eines Ordners (folgt Verknüpfungen); null, wenn er fehlt oder nicht lesbar ist.</summary>
    internal static string? FinalDirectory(string dir)
    {
        using var h = Sync.SyncNative.CreateFile(dir, 0, Sync.SyncNative.FILE_SHARE_ALL, 0, Sync.SyncNative.OPEN_EXISTING, Sync.SyncNative.FILE_FLAG_BACKUP_SEMANTICS, 0);
        return h.IsInvalid ? null : FinalPath(h);
    }

    /// <summary>Liegt die Datei hinter dem Griff wirklich direkt in <paramref name="finalDir"/> (aus <see cref="FinalDirectory"/>)?</summary>
    internal static bool DirectlyIn(SafeFileHandle h, string finalDir) =>
        FinalPath(h) is { } f && string.Equals(Path.GetDirectoryName(f)?.TrimEnd('\\'), finalDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessMitigationPolicy(int policy, void* buffer, nuint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessMitigationPolicy(nint process, int policy, void* buffer, nuint length);
}

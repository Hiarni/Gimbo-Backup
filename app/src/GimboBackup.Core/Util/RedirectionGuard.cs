using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Principal;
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
    internal static string? FinalPath(SafeFileHandle h, uint flags = 0)
    {
        // Ist der Puffer zu klein, nennt Windows die nötige Größe: einmal damit nachfassen (lange Pfade, manche NAS)
        uint size = 1024;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var buf = new char[size];
            uint n;
            fixed (char* p = buf) n = Sync.SyncNative.GetFinalPathNameByHandle(h, p, size, flags);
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
        return h.IsInvalid ? null : FinalRoot(h);
    }

    // wirklicher Ort einer Wurzel (DOS-Form) → ihre NT-Form, siehe Matches
    private static readonly ConcurrentDictionary<string, string> NtRoots = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Wie <see cref="FinalPath"/> für einen Ordner, unter dem geprüft wird; merkt sich dazu seine NT-Form.</summary>
    internal static string? FinalRoot(SafeFileHandle h)
    {
        string? dos = FinalPath(h);
        if (dos != null && FinalPath(h, 2 /* VOLUME_NAME_NT */) is { } nt) NtRoots[dos.TrimEnd('\\')] = nt.TrimEnd('\\');
        return dos;
    }

    /// <summary>
    /// Führt der Weg zu <paramref name="path"/> über eine Verknüpfung (symbolischer Link, Junction, Bereitstellungspunkt), die nicht
    /// Administratoren, SYSTEM oder TrustedInstaller gehört? Ein Programm ohne Adminrechte könnte sonst den gewählten Ordner
    /// umbenennen und an seine Stelle eine Verknüpfung etwa nach C:\Programme legen. Auch ein subst-Laufwerk wird bis zu seinem
    /// Ordner verfolgt. final: wirklicher Ort (<see cref="FinalDirectory"/>); gleich dem Pfad heißt keine Verknüpfung.
    /// Liefert 0 (in Ordnung, auch wenn ein Teil noch fehlt), <see cref="ERROR_UNTRUSTED_MOUNT_POINT"/> (fremde oder nicht prüfbare
    /// Verknüpfung) oder den Win32-Fehler, mit dem sich ein Teil des Wegs nicht öffnen ließ (kein Zugriff, nicht bereit, Netz weg).
    /// </summary>
    // shortcut: Verknüpfungen im Ziel einer Administrator-Verknüpfung und ein Tausch zwischen dieser Prüfung und dem Ermitteln
    // von final werden nicht erkannt, Ziel per FSCTL_GET_REPARSE_POINT nachgehen, falls Admins auf von Benutzern beschreibbare Orte verweisen
    internal static int CheckPath(string path, string? final)
    {
        string p = Sync.SyncPaths.Plain(path).TrimEnd('\\');
        if (final != null && Same(Sync.SyncPaths.Plain(final), p)) return 0;
        for (int substs = 0; substs < 8; substs++)
        {
            string? root = Path.GetPathRoot(p);
            if (string.IsNullOrEmpty(root)) return ERROR_UNTRUSTED_MOUNT_POINT;
            for (int i = root.Length; i < p.Length;)
            {
                if (p[i] == '\\')
                {
                    i++;
                    continue;
                }
                int end = p.IndexOf('\\', i);
                if (end < 0) end = p.Length;
                int err = StepError(p[..end]);
                if (err != 0) return err;
                i = end;
            }
            // subst-Laufwerk („\??\C:\Ordner“): dessen Ordner ebenso prüfen; Netzlaufwerke nennen hier ein Gerät, keinen Pfad
            if (root.Length < 2 || root[1] != ':' || Disks.Native.DosDeviceTarget(root[..2]) is not { } t || !t.StartsWith(@"\??\", StringComparison.Ordinal)) return 0;
            t = t[4..];
            if (t.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase)) t = @"\\" + t[4..];
            p = (t.TrimEnd('\\') + "\\" + p[root.Length..]).TrimEnd('\\');
        }
        return ERROR_UNTRUSTED_MOUNT_POINT;
    }

    private const uint MountPointTag = 0xA0000003; // IO_REPARSE_TAG_MOUNT_POINT: Junction oder Bereitstellungspunkt eines Laufwerks

    private static int StepError(string path)
    {
        bool junction;
        using (var h = Sync.SyncNative.CreateFile(Sync.SyncPaths.Long(path), 0, Sync.SyncNative.FILE_SHARE_ALL, 0, Sync.SyncNative.OPEN_EXISTING,
                   Sync.SyncNative.FILE_FLAG_BACKUP_SEMANTICS | Sync.SyncNative.FILE_FLAG_OPEN_REPARSE_POINT, 0))
        {
            if (h.IsInvalid)
            {
                // fehlt der Ordner (wird erst angelegt), kann ab hier keine Verknüpfung liegen
                int err = Marshal.GetLastPInvokeError();
                return err is Sync.SyncNative.ERROR_FILE_NOT_FOUND or Sync.SyncNative.ERROR_PATH_NOT_FOUND ? 0 : err;
            }
            if (!Sync.SyncNative.TryReparseTag(h, out uint tag)) return ERROR_UNTRUSTED_MOUNT_POINT;
            if (!Sync.SyncScanner.IsNameSurrogate(tag)) return 0;
            junction = tag == MountPointTag && !IsVolumeMountPoint(h);
        }
        if (junction && IsOn() == true)
        {
            // Windows legt im Profil Junctions an, die dem Benutzer gehören („Eigene Dateien“, „Anwendungsdaten“); sie tragen das
            // Vertrauens-Merkmal, das der eingeschaltete Schutz prüft: ihm folgen heißt, Windows vertraut ihr
            using var t = Sync.SyncNative.CreateFile(Sync.SyncPaths.Long(path), 0, Sync.SyncNative.FILE_SHARE_ALL, 0, Sync.SyncNative.OPEN_EXISTING,
                Sync.SyncNative.FILE_FLAG_BACKUP_SEMANTICS, 0);
            if (!t.IsInvalid) return 0;
            if (Marshal.GetLastPInvokeError() == ERROR_UNTRUSTED_MOUNT_POINT) return ERROR_UNTRUSTED_MOUNT_POINT;
        }
        // Besitzer nur für Verknüpfungen lesen: Rechte lesen darf man auf manchem NAS-Ordner nicht, der sonst gut geht
        return Rescue.SecureFolder.IsTrustedOwner(LinkOwner(path), null) ? 0 : ERROR_UNTRUSTED_MOUNT_POINT;
    }

    /// <summary>Bereitstellungspunkt eines Laufwerks („\??\Volume{…}“) statt einer Junction auf einen Ordner? Nicht lesbar: ja.</summary>
    private static bool IsVolumeMountPoint(SafeFileHandle h)
    {
        const int size = 16 * 1024; // MAXIMUM_REPARSE_DATA_BUFFER_SIZE
        byte* buf = stackalloc byte[size]; // REPARSE_DATA_BUFFER: Kopf 8, Versatz und Länge des Zielnamens, ab 16 die Namen
        if (!Disks.Native.DeviceIoControl(h, 0x900A8 /* FSCTL_GET_REPARSE_POINT */, null, 0, buf, size, out int got, 0) || got < 16) return true;
        ushort offset = *(ushort*)(buf + 8), length = *(ushort*)(buf + 10);
        return 16 + offset + length > got
               || new ReadOnlySpan<char>(buf + 16 + offset, length / 2).StartsWith(@"\??\Volume{", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Besitzer des Eintrags selbst (bei einer Verknüpfung nicht der ihres Ziels); null, wenn nicht lesbar.</summary>
    internal static SecurityIdentifier? LinkOwner(string path)
    {
        using var h = Sync.SyncNative.CreateFile(Sync.SyncPaths.Long(path), 0x20000 /* READ_CONTROL */, Sync.SyncNative.FILE_SHARE_ALL, 0, Sync.SyncNative.OPEN_EXISTING,
            Sync.SyncNative.FILE_FLAG_BACKUP_SEMANTICS | Sync.SyncNative.FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) return null;
        nint owner = 0, sd = 0;
        if (Sync.SyncNative.GetSecurityInfo(h, 1 /* SE_FILE_OBJECT */, 1 /* OWNER_SECURITY_INFORMATION */, &owner, null, null, null, &sd) != 0) return null;
        try
        {
            return owner == 0 ? null : new SecurityIdentifier(owner);
        }
        finally
        {
            Sync.SyncNative.LocalFree(sd);
        }
    }

    /// <summary>Liegt die Datei hinter dem Griff wirklich direkt in <paramref name="finalDir"/> (aus <see cref="FinalDirectory"/>)?</summary>
    internal static bool DirectlyIn(SafeFileHandle h, string finalDir) =>
        FinalPath(h) is { } f && string.Equals(Path.GetDirectoryName(f)?.TrimEnd('\\'), finalDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Element öffnen und prüfen, dass es wirklich bei <paramref name="expected"/> liegt (wirklicher Ort der Wurzel plus relativer
    /// Pfad; null: ungeprüft). Solange der Griff offen ist, lässt sich kein Ordner darüber umbenennen.
    /// Ohne holdDir (Löschen, Verschieben): das Element selbst, nicht das Ziel, falls es eine Verknüpfung ist – die zu entfernen ist harmlos.
    /// holdDir (Ordner, in dem geschrieben wird): der Verknüpfung folgen, damit sie als „woanders“ auffällt, und auch den Ordner
    /// selbst sperren – ein Griff ohne Lesezugriff zählt bei der Freigabe-Prüfung nicht, darum mit Lesezugriff und ohne FILE_SHARE_DELETE.
    /// null: nicht zu öffnen (error = Win32-Code) oder liegt woanders (error = 0).
    /// </summary>
    internal static SafeFileHandle? Pin(string longPath, string? expected, bool holdDir, out int error)
    {
        var h = Open(holdDir ? 1u /* FILE_LIST_DIRECTORY */ : 0);
        error = h.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
        if (error == Sync.SyncNative.ERROR_ACCESS_DENIED && holdDir)
        {
            // Ablage ohne Leserecht (NAS): Durchqueren zählt wie Lesen bei der Freigabe-Prüfung und sperrt den Ordner ebenso
            h.Dispose();
            h = Open(0x20 /* FILE_TRAVERSE */ | 0x100000 /* SYNCHRONIZE */);
            error = h.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
        }
        if (h.IsInvalid)
        {
            h.Dispose();
            return null;
        }
        if (expected == null || IsAt(h, expected)) return h;
        h.Dispose();
        return null;

        SafeFileHandle Open(uint access) => Sync.SyncNative.CreateFile(longPath, access, holdDir ? 3u /* READ | WRITE */ : Sync.SyncNative.FILE_SHARE_ALL, 0,
            Sync.SyncNative.OPEN_EXISTING, Sync.SyncNative.FILE_FLAG_BACKUP_SEMANTICS | (holdDir ? 0 : Sync.SyncNative.FILE_FLAG_OPEN_REPARSE_POINT), 0);
    }

    /// <summary>Liegt das Element hinter dem Griff genau bei <paramref name="expected"/> (\\?\-Pfad ohne Verknüpfungen)?</summary>
    internal static bool IsAt(SafeFileHandle h, string expected)
    {
        string? dos = FinalPath(h);
        // meist passt schon die DOS-Form: die NT-Form (eine zweite Abfrage je Datei) nur, wenn nicht
        return Same(dos, expected) || Matches(dos, FinalPath(h, 2 /* VOLUME_NAME_NT */), expected);
    }

    /// <summary>Prüfung von <see cref="IsAt"/> mit DOS- und NT-Form des Elements (null: nicht ermittelbar).</summary>
    internal static bool Matches(string? dos, string? nt, string expected)
    {
        // Schattenkopien haben keinen Laufwerksbuchstaben: die DOS-Form scheitert dort oder nennt etwas anderes, dann zählt die
        // NT-Form, wie sie die Kopie anspricht (\\?\GLOBALROOT\Device\…); beide nennen nur den wirklichen Ort
        if (Same(dos, expected) || (nt != null && Same(@"\\?\GLOBALROOT" + nt, expected))) return true;
        // shortcut: nennt das Dateisystem gar keinen Ort, bleibt das Element ungeprüft wie unter einer Wurzel ohne wirklichen Ort
        // (sonst überspränge der Abgleich dort alles), prüfen, falls solche Dateisysteme Links bekommen
        if (dos == null && nt == null) return true;
        // DOS-Form nur für die Wurzel (WinFsp/rclone, Google Drive, altes SMB, WebDAV): NT-Form der Wurzel plus relativer Pfad
        return dos == null && NtOf(expected) is { } want && Same(nt, want);
    }

    /// <summary>NT-Form eines erwarteten Orts über die längste gemerkte Wurzel davor; null, wenn keine passt.</summary>
    private static string? NtOf(string expected)
    {
        string e = expected.TrimEnd('\\');
        string? best = null;
        foreach (var root in NtRoots.Keys)
            if (root.Length > (best?.Length ?? -1) && e.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (e.Length == root.Length || e[root.Length] == '\\'))
                best = root;
        return best != null && NtRoots.TryGetValue(best, out var nt) ? nt + e[best.Length..] : null;
    }

    // TrimEnd: eine Laufwerkswurzel endet auf \, ihr relativer Pfad ist leer
    private static bool Same(string? f, string expected) =>
        f != null && string.Equals(f.TrimEnd('\\'), expected.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessMitigationPolicy(int policy, void* buffer, nuint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessMitigationPolicy(nint process, int policy, void* buffer, nuint length);
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

internal static partial class Power
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetSuspendState([MarshalAs(UnmanagedType.Bool)] bool hibernate, [MarshalAs(UnmanagedType.Bool)] bool force, [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    public static void KeepAwake(bool on)
    {
        try { SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous); } catch { }
    }

    public static bool Sleep() => Suspend(false);

    public static bool Hibernate() => Suspend(true);

    private static bool Suspend(bool hibernate)
    {
        try { return SetSuspendState(hibernate, false, false); } catch { return false; }
    }

    private const uint ShutdownPoweroff = 0x8;
    // geplant, Anwendung, Wartung: so steht es in der Ereignisanzeige
    private const uint ReasonPlannedMaintenance = 0x80000000 | 0x00040000 | 0x1;

    [LibraryImport("advapi32.dll", EntryPoint = "InitiateShutdownW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint InitiateShutdown(string? machine, string? message, uint gracePeriod, uint flags, uint reason);

    // wie TOKEN_PRIVILEGES: die LUID liegt bei Offset 4
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivilege { public int Count; public long Luid; public int Attributes; }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, int access, out nint token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValue(string? system, string name, out long luid);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, ref TokenPrivilege state, int len, nint prev, nint retLen);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint h);

    /// <summary>Windows fährt nicht herunter, solange ein anderer Benutzer angemeldet ist (ohne SHUTDOWN_FORCE_OTHERS).</summary>
    public const uint UsersLoggedOn = 1190;

    /// <summary>
    /// In 15 s herunterfahren, ohne Programme zu zwingen: wer ungesicherte Daten hat (oder Windows-Sitzungsende ablehnt), darf
    /// es aufhalten. shutdown.exe /t setzte immer /f und beendete auch Programme mit offenen Änderungen. Rückgabe: 0 oder Fehlercode.
    /// </summary>
    public static uint Shutdown()
    {
        try
        {
            // das Recht zum Herunterfahren haben auch Administratoren nur ausgeschaltet
            using var me = Process.GetCurrentProcess();
            if (OpenProcessToken(me.Handle, 0x20 | 0x8, out var token))
            {
                try
                {
                    if (LookupPrivilegeValue(null, "SeShutdownPrivilege", out long luid))
                    {
                        var tp = new TokenPrivilege { Count = 1, Luid = luid, Attributes = 2 };
                        AdjustTokenPrivileges(token, false, ref tp, 0, 0, 0);
                    }
                }
                finally { CloseHandle(token); }
            }
            return InitiateShutdown(null, L.T("Gimbo Backup: Pflege erledigt, der PC wird heruntergefahren.", "Gimbo Backup: maintenance done, shutting down the PC."),
                                    15, ShutdownPoweroff, ReasonPlannedMaintenance);
        }
        catch
        {
            return uint.MaxValue;
        }
    }
}

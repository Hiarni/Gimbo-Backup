using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GimboBackup.Core.Util;

/// <summary>
/// Ein Hilfsprogramm (z. B. chkdsk) anhalten und fortsetzen: Windows friert alle seine Threads ein, laufende Lese- und
/// Schreibvorgänge enden vorher noch. Beenden geht auch im angehaltenen Zustand.
/// </summary>
public static class ProcessPause
{
    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr process);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr process);

    public static bool Suspend(Process p)
    {
        try { return !p.HasExited && NtSuspendProcess(p.Handle) == 0; }
        catch { return false; }
    }

    public static bool Resume(Process p)
    {
        try { return !p.HasExited && NtResumeProcess(p.Handle) == 0; }
        catch { return false; }
    }
}

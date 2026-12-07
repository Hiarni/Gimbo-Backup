using System.Runtime;
using System.Runtime.InteropServices;

namespace GimboBackup.App.Services;

/// <summary>
/// Gibt ungenutzten Speicher an Windows zurück, wenn Gimbo nur im Infobereich wartet: aufräumen, große Blöcke zusammenschieben,
/// freie Seiten abgeben. Läuft nur, wenn nichts zu tun ist; beim nächsten Öffnen holt sich das Programm, was es braucht.
/// </summary>
internal static class MemoryTrim
{
    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    public static void Now()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            EmptyWorkingSet(GetCurrentProcess());
        }
        catch
        {
            // nur eine Ersparnis
        }
    }
}

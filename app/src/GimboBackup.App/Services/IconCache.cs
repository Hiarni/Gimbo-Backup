using System.Runtime.InteropServices;
using GimboBackup.Core.Settings;

namespace GimboBackup.App.Services;

/// <summary>
/// Windows merkt sich die Symbole von Programmen (Startmenü, angeheftet in der Taskleiste). Tauscht ein Update nur die EXE,
/// zeigt Windows sonst weiter das alte Icon. Beim ersten Start einer neuen Version einmal um Neuladen bitten (wie Gimbo Defragger).
/// </summary>
public static partial class IconCache
{
    private const int ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    public static void RefreshOnce(AppSettings settings, string version)
    {
        if (settings.IconsRefreshedFor == version) return;
        settings.IconsRefreshedFor = version;
        settings.Save();
        _ = Task.Run(() =>
        {
            try { SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        });
    }
}

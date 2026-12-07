using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace GimboBackup.App.Services;

/// <summary>
/// Dateien und Ordner aus dem Explorer ins Fenster ziehen. Gimbo läuft als Administrator, der Explorer nicht: Windows blockiert
/// dann das übliche Ziehen (OLE). Die ältere Dateiablage (WM_DROPFILES) lässt sich für das eigene Fenster ausdrücklich erlauben.
/// </summary>
public static partial class FileDrop
{
    private const int WM_DROPFILES = 0x0233, WM_COPYDATA = 0x004A, WM_COPYGLOBALDATA = 0x0049, MSGFLT_ALLOW = 1;

    [LibraryImport("shell32.dll")]
    private static partial void DragAcceptFiles(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool accept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr hDrop, uint index, StringBuilder? file, uint size);

    [LibraryImport("shell32.dll")]
    private static partial void DragFinish(IntPtr hDrop);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, uint action, IntPtr changeInfo);

    /// <summary>Fenster für die Dateiablage öffnen; <paramref name="dropped"/> bekommt die Pfade.</summary>
    public static void Enable(Window window, Action<string[]> dropped)
    {
        void Hook()
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            try
            {
                ChangeWindowMessageFilterEx(hwnd, WM_DROPFILES, MSGFLT_ALLOW, IntPtr.Zero);
                ChangeWindowMessageFilterEx(hwnd, WM_COPYDATA, MSGFLT_ALLOW, IntPtr.Zero);
                ChangeWindowMessageFilterEx(hwnd, WM_COPYGLOBALDATA, MSGFLT_ALLOW, IntPtr.Zero);
                DragAcceptFiles(hwnd, true);
            }
            catch
            {
                return; // ohne Ablage weiter
            }
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg != WM_DROPFILES) return IntPtr.Zero;
                handled = true;
                var list = new List<string>();
                try
                {
                    uint n = DragQueryFileW(wParam, 0xFFFFFFFF, null, 0);
                    for (uint i = 0; i < n; i++)
                    {
                        uint len = DragQueryFileW(wParam, i, null, 0);
                        var sb = new StringBuilder((int)len + 1);
                        if (DragQueryFileW(wParam, i, sb, (uint)sb.Capacity) > 0) list.Add(sb.ToString());
                    }
                }
                finally
                {
                    DragFinish(wParam);
                }
                if (list.Count > 0) dropped(list.ToArray());
                return IntPtr.Zero;
            });
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Hook();
        else window.SourceInitialized += (_, _) => Hook();
    }
}

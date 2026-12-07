using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GimboBackup.App.Services;

/// <summary>Bildschirm-Helfer für die Fenster am Infobereich (Karte, Hinweis): alles in echten Pixeln, damit es bei
/// mehreren Bildschirmen mit unterschiedlicher Skalierung passt.</summary>
public static partial class TrayNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public int dwFlags;
    }

    public static Point Cursor()
    {
        GetCursorPos(out var p);
        return p;
    }

    /// <summary>Linke, rechte oder mittlere Maustaste ist gedrückt oder wurde seit der letzten Abfrage gedrückt.</summary>
    public static bool AnyMouseButtonDown() =>
        (GetAsyncKeyState(0x01) & 0x8001) != 0 | (GetAsyncKeyState(0x02) & 0x8001) != 0 | (GetAsyncKeyState(0x04) & 0x8001) != 0;

    /// <summary>Bildschirm- und Arbeitsbereich (ohne Taskleiste) des Bildschirms, auf dem der Punkt liegt.</summary>
    public static (Rect Monitor, Rect Work) MonitorAt(Point p)
    {
        var mon = MonitorFromPoint(p, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref info)) return (info.rcMonitor, info.rcWork);
        var wa = SystemParameters.WorkArea;
        var r = new Rect { Left = (int)wa.Left, Top = (int)wa.Top, Right = (int)wa.Right, Bottom = (int)wa.Bottom };
        return (r, r);
    }

    /// <summary>Lage und Seite der Taskleiste (Hauptbildschirm) und ob sie automatisch ausgeblendet wird; null, wenn Windows nichts meldet.</summary>
    public static Taskbar? TaskbarInfo()
    {
        try
        {
            var data = new AppBarData { cbSize = Marshal.SizeOf<AppBarData>() };
            if (SHAppBarMessage(5 /* ABM_GETTASKBARPOS */, ref data) == IntPtr.Zero || data.rc.Width <= 0 || data.rc.Height <= 0) return null;
            var edge = data.uEdge switch
            {
                0 /* ABE_LEFT */ => Edge.Left,
                1 /* ABE_TOP */ => Edge.Top,
                2 /* ABE_RIGHT */ => Edge.Right,
                _ => Edge.Bottom,
            };
            var state = new AppBarData { cbSize = Marshal.SizeOf<AppBarData>() };
            var autoHide = (SHAppBarMessage(4 /* ABM_GETSTATE */, ref state).ToInt64() & 1 /* ABS_AUTOHIDE */) != 0;
            return new Taskbar(data.rc, edge, autoHide);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Arbeitsbereich (ohne Taskleiste) des Bildschirms, auf dem das Fenster liegt (sonst der nächste), in Pixeln; null, wenn Windows nichts meldet.</summary>
    public static Rect? WorkAreaOf(IntPtr hwnd)
    {
        try
        {
            var mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref info) && info.rcWork.Width > 0 && info.rcWork.Height > 0) return info.rcWork;
        }
        catch
        {
        }
        return null;
    }

    /// <summary>Größe kleiner Symbole (Infobereich) in Pixeln für die Skalierung des Fensters; 0, wenn unbekannt.</summary>
    public static int SmallIconPx(IntPtr hwnd)
    {
        try
        {
            var dpi = hwnd == IntPtr.Zero ? 0u : GetDpiForWindow(hwnd);
            return dpi > 0 ? GetSystemMetricsForDpi(49 /* SM_CXSMICON */, dpi) : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static Rect WindowRect(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        GetWindowRect(h, out var r);
        return r;
    }

    public static void MoveTo(Window w, int x, int y)
    {
        var h = new WindowInteropHelper(w).Handle;
        SetWindowPos(h, new IntPtr(-1) /* HWND_TOPMOST */, x, y, 0, 0, 0x0001 /* NOSIZE */ | 0x0010 /* NOACTIVATE */);
    }

    /// <summary>Fenster, das beim Klick nicht aktiviert wird und nicht in Alt+Tab erscheint.</summary>
    public static void MakeToolWindow(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        var ex = GetWindowLongPtr(h, -20 /* GWL_EXSTYLE */).ToInt64();
        ex |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000080 /* WS_EX_TOOLWINDOW */;
        SetWindowLongPtr(h, -20, new IntPtr(ex));
    }

    public static double Scale(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        try
        {
            var dpi = h == IntPtr.Zero ? 0u : GetDpiForWindow(h);
            if (dpi > 0) return dpi / 96d;
        }
        catch
        {
        }
        return 1;
    }

    /// <summary>Ob Windows (nicht das Programm) hell eingestellt ist: Hinweise von Windows folgen dieser Einstellung.</summary>
    public static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public Rect rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point p);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point p, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}

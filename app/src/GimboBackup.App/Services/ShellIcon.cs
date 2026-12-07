using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GimboBackup.App.Services;

/// <summary>
/// Symbol im Infobereich über Shell_NotifyIcon (Version 4). Mit NIF_SHOWTIP zeigt Windows beim Darüberfahren den normalen
/// Tooltip (Name und Stand); die Karte des Programms kommt erst beim Linksklick. Rechtsklick kommt als WM_CONTEXTMENU.
/// Ein unsichtbares Fenster (kein reines Nachrichtenfenster) empfängt die Meldungen, auch „TaskbarCreated“
/// nach einem Neustart des Explorers, und dient vor dem Menü als Vordergrundfenster (sonst schließt es beim Klick daneben nicht).
/// </summary>
internal sealed class ShellIcon : IDisposable, IShellIconCalls
{
    private const int CallbackMessage = 0x8000 + 0x4B1; // WM_APP + x
    private const uint IconId = 1;

    private const int NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    private const int NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifShowTip = 0x80;
    private const int NotifyIconVersion4 = 4;

    public const int WmMouseMove = 0x0200, WmLButtonUp = 0x0202, WmLButtonDblClk = 0x0203, WmRButtonUp = 0x0205, WmContextMenu = 0x007B;
    public const int NinSelect = 0x400, NinKeySelect = 0x401, NinPopupOpen = 0x406, NinPopupClose = 0x407;
    private const int WmSettingChange = 0x001A, WmDisplayChange = 0x007E, WmDpiChanged = 0x02E0;

    private readonly HwndSource _window;
    private readonly int _taskbarCreated;
    private readonly TrayIconKeeper _keeper;
    private readonly DispatcherTimer _retry;
    private IntPtr _icon;
    private string _tip;

    /// <summary>Meldung (WM_MOUSEMOVE, WM_CONTEXTMENU, NIN_…) und Bildschirmpunkt in Pixeln.</summary>
    public event Action<int, int, int>? Message;

    /// <summary>Ob das Symbol wirklich im Infobereich ist, hat sich geändert (z. B. erst nach einem neuen Versuch angelegt).</summary>
    public event Action<bool>? AddedChanged;

    /// <summary>Skalierung oder Anzeige geändert, Explorer neu gestartet: die Größe des Symbols kann jetzt eine andere sein.</summary>
    public event Action? IconSizeMayHaveChanged;

    public ShellIcon(IntPtr icon, string tip, Action<string>? log = null)
    {
        _icon = icon;
        _tip = tip;
        _window = new HwndSource(new HwndSourceParameters("GimboTrayHost") { Width = 0, Height = 0, WindowStyle = 0, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */ });
        _window.AddHook(Hook);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        // Läuft das Programm mit Adminrechten, käme „TaskbarCreated“ vom Explorer sonst nicht an (UIPI).
        if (_taskbarCreated != 0)
        {
            try { ChangeWindowMessageFilterEx(_window.Handle, _taskbarCreated, 1 /* MSGFLT_ALLOW */, IntPtr.Zero); } catch { }
        }
        _keeper = new TrayIconKeeper(this, () => TimeSpan.FromMilliseconds(Environment.TickCount64), Schedule) { Log = log };
        _retry = new DispatcherTimer(DispatcherPriority.Background);
        _retry.Tick += (_, _) => { _retry.Stop(); _keeper.Retry(); };
        _keeper.AddedChanged += a => AddedChanged?.Invoke(a);
    }

    public IntPtr Handle => _window.Handle;

    /// <summary>Ob das Symbol gezeigt werden soll (Wunsch). Ob es wirklich da ist: <see cref="Added"/>.</summary>
    public bool Visible
    {
        get => _keeper.Wanted;
        set => _keeper.SetWanted(value);
    }

    /// <summary>Ob das Symbol wirklich im Infobereich ist.</summary>
    public bool Added => _keeper.Added;

    public string Tip
    {
        get => _tip;
        set
        {
            if (_tip == value) return;
            _tip = value;
            _keeper.Refresh();
        }
    }

    /// <summary>Neues Bild für das Symbol (z. B. in anderer Größe). Das alte Bild erst danach freigeben.</summary>
    public void SetIcon(IntPtr icon)
    {
        _icon = icon;
        _keeper.Refresh();
    }

    private void Schedule(TimeSpan? next)
    {
        _retry.Stop();
        if (next is not { } d) return;
        _retry.Interval = d;
        _retry.Start();
    }

    bool IShellIconCalls.Add() => Update(NimAdd);

    bool IShellIconCalls.Modify() => Update(NimModify);

    bool IShellIconCalls.Delete()
    {
        var data = Data(0);
        return Shell_NotifyIcon(NimDelete, ref data);
    }

    void IShellIconCalls.SetVersion()
    {
        var data = Data(0);
        data.uVersionOrTimeout = NotifyIconVersion4;
        Shell_NotifyIcon(NimSetVersion, ref data);
    }

    private bool Update(int what)
    {
        var data = Data(NifMessage | NifIcon | NifTip | NifShowTip);
        return Shell_NotifyIcon(what, ref data);
    }

    private NotifyIconData Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = _window.Handle,
        uID = IconId,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = _tip.Length > 127 ? _tip[..127] : _tip,
        szInfo = "",
        szInfoTitle = "",
    };

    /// <summary>Lage des Symbols in Bildschirmpixeln (auch im Überlaufbereich), null wenn unbekannt.</summary>
    public TrayNative.Rect? Bounds()
    {
        if (!Added) return null;
        var id = new NotifyIconIdentifier { cbSize = Marshal.SizeOf<NotifyIconIdentifier>(), hWnd = _window.Handle, uID = IconId };
        return Shell_NotifyIconGetRect(ref id, out var r) == 0 && r.Right > r.Left ? r : null;
    }

    /// <summary>Macht das Fenster (z. B. das Popup des Menüs) zum Vordergrundfenster, damit es Tastatur bekommt und beim Klick
    /// daneben schließt. Ohne Fenster: das unsichtbare Fenster des Symbols.</summary>
    public void TakeForeground(IntPtr window = default) => SetForegroundWindow(window == IntPtr.Zero ? _window.Handle : window);

    /// <summary>Nach dem Schließen des Menüs: WM_NULL an das eigene Fenster, damit der Wechsel des Vordergrunds sauber abgeschlossen
    /// wird (sonst öffnet das Menü beim nächsten Mal teils nicht oder schließt sofort).</summary>
    public void AfterMenu() => PostMessage(_window.Handle, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            // Version 4: LOWORD(lParam) = Meldung, wParam = Ankerpunkt (x, y) in Bildschirmpixeln.
            var what = (int)((long)lParam & 0xFFFF);
            var x = (short)((long)wParam & 0xFFFF);
            var y = (short)(((long)wParam >> 16) & 0xFFFF);
            Message?.Invoke(what, x, y);
            handled = true;
        }
        else if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            // Explorer neu gestartet: Symbol neu anlegen, wenn es gewünscht ist (auch wenn das erste Anlegen gescheitert war).
            _keeper.TaskbarCreated();
            IconSizeMayHaveChanged?.Invoke();
        }
        else if (msg is WmDpiChanged or WmSettingChange or WmDisplayChange)
        {
            IconSizeMayHaveChanged?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _retry.Stop();
        _keeper.Dispose();
        _window.RemoveHook(Hook);
        _window.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersionOrTimeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier id, out TrayNative.Rect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, int msg, int action, IntPtr changeFilterStruct);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}

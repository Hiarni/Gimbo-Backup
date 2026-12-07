using System.Windows.Interop;
using System.Windows.Threading;

namespace GimboBackup.App.Services;

/// <summary>
/// Meldet, wenn Laufwerke dazukommen oder verschwinden (USB-Platte eingesteckt, Laufwerk eingebunden). Windows schickt das an
/// alle Fenster der obersten Ebene; ein unsichtbares eigenes Fenster hört auch zu, wenn Gimbo nur im Infobereich läuft.
/// Mehrere Meldungen kurz hintereinander (eine Platte mit mehreren Partitionen) ergeben einen Aufruf.
/// </summary>
public sealed class DriveWatcher : IDisposable
{
    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004;

    private readonly HwndSource _window;
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(1.5) };

    public DriveWatcher(Action changed)
    {
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            changed();
        };
        _window = new HwndSource(new HwndSourceParameters("GimboDriveWatch") { Width = 0, Height = 0, WindowStyle = 0, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */ });
        _window.AddHook(Hook);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DEVICECHANGE && (int)wParam is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE)
        {
            _settle.Stop();
            _settle.Start();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _settle.Stop();
        _window.RemoveHook(Hook);
        _window.Dispose();
    }
}

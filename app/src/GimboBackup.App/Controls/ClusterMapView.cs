using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GimboBackup.Core.Model;

namespace GimboBackup.App.Controls;

/// <summary>Aussehen der Kästchen.</summary>
public enum MapStyle
{
    /// <summary>Leichter Verlauf, kleine runde Ecken (erster Entwurf).</summary>
    Classic,
    /// <summary>Ganz flach, eckig, feine Fugen.</summary>
    Flat,
    /// <summary>Flach mit weich gerundeten Ecken.</summary>
    Soft,
    /// <summary>Füllstand: Kategorie füllt das Kästchen von unten nach Belegung.</summary>
    Level,
    /// <summary>Runde Punkte.</summary>
    Dots,
}

/// <summary>
/// Die Kästchen-Karte: jedes Kästchen steht für einen gleich großen Bereich des Laufwerks und zeigt die vorherrschende
/// Kategorie. Gezeichnet wird in ein Bitmap, und nur Kästchen, die sich geändert haben, werden neu gemalt.
/// </summary>
public sealed class ClusterMapView : FrameworkElement
{
    public static readonly DependencyProperty BlockSizeProperty = DependencyProperty.Register(
        nameof(BlockSize), typeof(int), typeof(ClusterMapView),
        new FrameworkPropertyMetadata(10, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ClusterMapView)d).Relayout()));

    public int BlockSize
    {
        get => (int)GetValue(BlockSizeProperty);
        set => SetValue(BlockSizeProperty, value);
    }

    public static readonly DependencyProperty MapStyleProperty = DependencyProperty.Register(
        nameof(MapStyle), typeof(MapStyle), typeof(ClusterMapView),
        new FrameworkPropertyMetadata(MapStyle.Flat, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ClusterMapView)d).Relayout(requestMap: false)));

    public MapStyle MapStyle
    {
        get => (MapStyle)GetValue(MapStyleProperty);
        set => SetValue(MapStyleProperty, value);
    }

    public static readonly DependencyProperty HighlightKindProperty = DependencyProperty.Register(
        nameof(HighlightKind), typeof(ClusterKind?), typeof(ClusterMapView),
        new FrameworkPropertyMetadata(null, (d, _) => ((ClusterMapView)d).Redraw()));

    /// <summary>
    /// Hervorgehobene Kategorie (Maus über der Legende oder dort festgehalten): Kästchen, die etwas davon enthalten, zeigen
    /// die Kategorie in voller Farbe, alle anderen treten zurück. null = normale Karte.
    /// </summary>
    public ClusterKind? HighlightKind
    {
        get => (ClusterKind?)GetValue(HighlightKindProperty);
        set => SetValue(HighlightKindProperty, value);
    }

    private const int Gap = 2;
    private WriteableBitmap? _bmp;
    private int _cols, _rows, _cellPx, _gapPx;
    private ClusterMap? _map;
    private int _drawnVersion = -1;
    private byte[] _lastState = [];
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _resize;
    private int _hoverCell = -1;
    private int _pulse;
    private long _seenVersion = -1;

    public ClusterMapView()
    {
        // nie über die Kachel hinaus zeichnen, auch nicht in einem Zwischenzustand (z. B. kurz nach einem DPI-Wechsel)
        ClipToBounds = true;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(80) };
        _timer.Tick += (_, _) => Tick();
        _resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _resize.Tick += (_, _) => { _resize.Stop(); Relayout(); };
        Loaded += (_, _) => { if (IsVisible) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        // unsichtbar (andere Seite, Fenster im Infobereich): nicht neu zeichnen
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && IsLoaded) _timer.Start();
            else _timer.Stop();
        };
        SizeChanged += (_, _) => { _resize.Stop(); _resize.Start(); };
        // eigener Tooltip, der mit der Maus mitwandert (der von WPF bleibt dort stehen, wo er aufging)
        _tip.PlacementTarget = this;
        // Inhalt erst erzeugen, wenn die Maus kurz auf einem Kästchen ruht: die Dateisuche ist auf großen Laufwerken teuer
        _tipDelay.Tick += (_, _) =>
        {
            _tipDelay.Stop();
            ShowTipForHover();
        };
        Unloaded += (_, _) => HideTip();
        IsVisibleChanged += (_, _) => { if (!IsVisible) HideTip(); };
    }

    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Relative };
    private readonly DispatcherTimer _tipDelay = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>Abstand des Tooltips zum Mauszeiger: nah genug zum Mitlesen, weit genug, dass das Kästchen sichtbar bleibt.</summary>
    private const double TipOffsetX = 16, TipOffsetY = 22;

    private void PlaceTip(Point p)
    {
        _tip.HorizontalOffset = p.X + TipOffsetX;
        _tip.VerticalOffset = p.Y + TipOffsetY;
    }

    private void HideTip()
    {
        _tipDelay.Stop();
        _tip.IsOpen = false;
    }

    // zuletzt erzeugter Tooltip-Inhalt: für dasselbe Kästchen derselben Karte im selben Stand nicht neu suchen
    private int _tipCell = -1;
    private ClusterMap? _tipMap;
    private int _tipVersion = -1;

    /// <summary>Tooltip für das Kästchen unter der Maus füllen und zeigen (oder schließen, wenn es nichts zu zeigen gibt).</summary>
    private void ShowTipForHover()
    {
        var map = _map;
        int c = _hoverCell;
        if (c < 0 || map == null || Describe == null || !IsMouseOver)
        {
            HideTip();
            return;
        }
        if (c != _tipCell || !ReferenceEquals(map, _tipMap) || map.Version != _tipVersion || _tip.Content == null)
        {
            _tip.Content = Describe(map, c);
            _tipCell = c;
            _tipMap = map;
            _tipVersion = map.Version;
        }
        if (_tip.Content != null) _tip.IsOpen = true;
        else HideTip();
    }

    /// <summary>Wird gerufen, wenn die Karte eine neue Kästchenzahl braucht (Größe geändert).</summary>
    public event Func<int, ClusterMap?>? MapRequested;

    /// <summary>Liefert den Tooltip-Inhalt für ein Kästchen.</summary>
    public Func<ClusterMap, int, object?>? Describe { get; set; }

    /// <summary>Anzahl Kästchen, die gerade Platz haben.</summary>
    public int Capacity => _cols * _rows;

    public void SetMap(ClusterMap? map)
    {
        _map = map;
        _drawnVersion = -1;
        _lastState = [];
        Redraw(full: true);
    }

    /// <summary>Neu aufteilen (Größe, Kästchengröße, Stil oder DPI geändert).</summary>
    /// <param name="requestMap">Neue Karte anfordern. Ohne nur dann, wenn sich die Kästchenzahl geändert hat
    /// (ein reiner Stilwechsel ändert höchstens die Fuge, die Karte selbst bleibt gültig).</param>
    public void Relayout(bool requestMap = true)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        int oldCells = _cols * _rows;
        _cellPx = Math.Max(3, (int)Math.Round(BlockSize * dpi.DpiScaleX));
        double gap = MapStyle == MapStyle.Flat ? 1 : MapStyle == MapStyle.Dots ? 1.5 : Gap;
        _gapPx = Math.Max(1, (int)Math.Round(gap * dpi.DpiScaleX * Math.Min(1, BlockSize / 8.0)));
        int pw = (int)(w * dpi.DpiScaleX), ph = (int)(h * dpi.DpiScaleY);
        _cols = Math.Max(1, (pw + _gapPx) / (_cellPx + _gapPx));
        _rows = Math.Max(1, (ph + _gapPx) / (_cellPx + _gapPx));
        int bw = _cols * (_cellPx + _gapPx) - _gapPx, bh = _rows * (_cellPx + _gapPx) - _gapPx;
        _bmp = new WriteableBitmap(Math.Max(1, bw), Math.Max(1, bh), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Bgra32, null);
        if (requestMap || _cols * _rows != oldCells || _map == null)
        {
            var m = MapRequested?.Invoke(_cols * _rows);
            if (m != null) _map = m;
        }
        _drawnVersion = -1;
        _lastState = [];
        Redraw(full: true);
        InvalidateVisual();
    }

    private void Tick()
    {
        if (_map == null || _bmp == null) return;
        bool busy = _map.Busy.Length > 0;
        if (busy) _pulse = (_pulse + 1) % 12;
        if (_map.Version != _drawnVersion || busy) Redraw(full: false);
        // ohne Lauf ändert sich die Karte selten: seltener nachsehen, spart Rechenzeit
        var want = TimeSpan.FromMilliseconds(busy || _map.Version != _seenVersion ? 80 : 400);
        _seenVersion = _map.Version;
        if (_timer.Interval != want) _timer.Interval = want;
    }

    private static uint Bgra(Color c, byte a = 255) => (uint)(a << 24 | c.R << 16 | c.G << 8 | c.B);

    /// <summary>Hervorhebung: im Dunklen weiß, im Hellen fast schwarz.</summary>
    private static Color Highlight => Palette.Light ? Color.FromRgb(0x10, 0x14, 0x1C) : Colors.White;

    /// <summary>Alles neu zeichnen (z. B. nach einem Designwechsel).</summary>
    public void Redraw()
    {
        _lastState = [];
        Redraw(full: true);
        InvalidateVisual();
    }

    private unsafe void Redraw(bool full)
    {
        if (_bmp == null) return;
        int cells = _cols * _rows;
        var map = _map;
        if (_lastState.Length != cells) { _lastState = new byte[cells]; Array.Fill(_lastState, (byte)255); full = true; }

        // gerade bearbeitete Kästchen
        HashSet<int>? busyCells = null;
        if (map != null && map.Busy.Length > 0)
        {
            busyCells = new HashSet<int>();
            foreach (var r in map.Busy)
            {
                int a = map.CellOf(r.Lcn), b = map.CellOf(Math.Max(r.Lcn, r.End - 1));
                for (int c = a; c <= b && busyCells.Count < 4000; c++) busyCells.Add(c);
            }
        }

        _bmp.Lock();
        try
        {
            byte* basePtr = (byte*)_bmp.BackBuffer;
            int stride = _bmp.BackBufferStride;
            if (full)
            {
                // Hintergrund transparent (die Karte liegt auf einer Kachel)
                for (int y = 0; y < _bmp.PixelHeight; y++)
                    new Span<uint>(basePtr + y * stride, _bmp.PixelWidth).Clear();
            }
            int version = map?.Version ?? 0;
            var hk = HighlightKind;
            var freeColor = Palette.Of(ClusterKind.Free);
            for (int i = 0; i < cells; i++)
            {
                byte state;
                Color color;
                double fill = 0;
                bool used = false;
                if (map != null && i >= map.Cells) continue; // nach dem Ende des Laufwerks: leer lassen
                if (map == null)
                {
                    state = 254;
                    color = Palette.Of(ClusterKind.Free);
                }
                else
                {
                    ClusterKind kind;
                    bool hit = false;
                    lock (map.Sync)
                    {
                        kind = map.Dominant(i, out fill);
                        if (hk is { } h) hit = map.Count(i, h) > 0;
                    }
                    used = kind is not (ClusterKind.Free or ClusterKind.MftZone);
                    // Stufen der Belegung (Füllstand feiner), damit nur geänderte Kästchen neu gezeichnet werden
                    int level = !used ? 0 : MapStyle == MapStyle.Level ? (int)Math.Round(fill * 9) : (int)Math.Round(fill * 4);
                    bool isBusy = busyCells != null && busyCells.Contains(i);
                    state = isBusy ? (byte)(200 + _pulse) : (byte)((int)kind * 10 + level);
                    color = Palette.Of(kind);
                    if (MapStyle != MapStyle.Level && level < 4 && used)
                        color = Palette.Mix(freeColor, color, 0.55 + 0.45 * fill);
                    if (hk is { } hl && !isBusy)
                    {
                        // Hervorheben: enthält das Kästchen die Kategorie, in ihrer Farbe voll zeigen, sonst stark zurücknehmen
                        if (hit)
                        {
                            color = Palette.Of(hl);
                            fill = 1;
                            used = true;
                            state = 100;
                        }
                        else
                        {
                            color = Palette.Mix(color, freeColor, 0.78);
                            state = (byte)(110 + (int)kind);
                        }
                    }
                    if (isBusy) color = Palette.Mix(color, Highlight, 0.55 + 0.35 * Math.Abs(Math.Sin(_pulse * Math.PI / 12)));
                }
                if (i == _hoverCell) { color = Palette.Mix(color, Highlight, 0.45); state = 253; }
                if (!full && _lastState[i] == state && state < 200) continue;
                _lastState[i] = state;
                DrawCell(basePtr, stride, i, color, fill, used);
            }
            _bmp.AddDirtyRect(new Int32Rect(0, 0, _bmp.PixelWidth, _bmp.PixelHeight));
            _drawnVersion = version;
        }
        finally { _bmp.Unlock(); }
    }

    private unsafe void DrawCell(byte* basePtr, int stride, int i, Color color, double fill, bool used)
    {
        int cx = i % _cols, cy = i / _cols;
        int x0 = cx * (_cellPx + _gapPx), y0 = cy * (_cellPx + _gapPx);
        int s = _cellPx;
        switch (MapStyle)
        {
            case MapStyle.Flat:
                for (int y = 0; y < s; y++)
                {
                    uint* row = (uint*)(basePtr + (y0 + y) * stride) + x0;
                    for (int x = 0; x < s; x++) row[x] = Bgra(color);
                }
                return;
            case MapStyle.Soft:
            case MapStyle.Dots:
                {
                    // flach mit weich gerundeten Ecken (Weich) bzw. als Kreis (Punkte), Kanten geglättet
                    double r = MapStyle == MapStyle.Dots ? s / 2.0 : Math.Max(1.2, s * 0.22);
                    for (int y = 0; y < s; y++)
                    {
                        uint* row = (uint*)(basePtr + (y0 + y) * stride) + x0;
                        for (int x = 0; x < s; x++)
                        {
                            double px = x + 0.5, py = y + 0.5;
                            double qx = Math.Max(Math.Max(r - px, px - (s - r)), 0), qy = Math.Max(Math.Max(r - py, py - (s - r)), 0);
                            double d = Math.Sqrt(qx * qx + qy * qy) - r; // < 0 innen
                            double a = Math.Clamp(0.5 - d, 0, 1);
                            row[x] = a <= 0 ? 0u : Bgra(color, (byte)(255 * a));
                        }
                    }
                    return;
                }
            case MapStyle.Level:
                {
                    // Füllstand: Grund in Freifarbe, die Kategorie füllt von unten so hoch, wie das Kästchen belegt ist
                    var back = Palette.Of(ClusterKind.Free);
                    int h = used ? Math.Clamp((int)Math.Round(fill * s), 1, s) : 0;
                    for (int y = 0; y < s; y++)
                    {
                        uint px = Bgra(y >= s - h ? color : back);
                        uint* row = (uint*)(basePtr + (y0 + y) * stride) + x0;
                        for (int x = 0; x < s; x++) row[x] = px;
                    }
                    return;
                }
        }
        // leichter Verlauf von oben (heller) nach unten, abgerundete Ecken ab 6 px
        var top = Palette.Mix(color, Colors.White, 0.10);
        var bottom = Palette.Mix(color, Colors.Black, 0.10);
        bool round = s >= 6;
        for (int y = 0; y < s; y++)
        {
            uint px = Bgra(Palette.Mix(top, bottom, s > 1 ? (double)y / (s - 1) : 0));
            uint* row = (uint*)(basePtr + (y0 + y) * stride) + x0;
            for (int x = 0; x < s; x++)
            {
                if (round && (y == 0 || y == s - 1) && (x == 0 || x == s - 1))
                {
                    row[x] = Bgra(color, 90); // Ecke halb durchsichtig
                    continue;
                }
                row[x] = px;
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_bmp == null) return;
        // Width/Height sind DIP aus der DPI, mit der das Bitmap angelegt wurde: passt auch, wenn sich die DPI inzwischen geändert hat
        dc.DrawImage(_bmp, new Rect(0, 0, _bmp.Width, _bmp.Height));
    }

    /// <summary>Fenster auf einen Bildschirm mit anderer Skalierung gezogen: Kästchen in Pixeln neu aufteilen.
    /// Die Größe in DIP bleibt dabei gleich, SizeChanged kommt also nicht.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        HideTip();
        _hoverCell = -1; // die Aufteilung ändert sich, die alte Nummer zeigt auf ein anderes Kästchen
        Relayout();
    }

    private int CellAt(Point p)
    {
        if (_cellPx == 0) return -1;
        var dpi = VisualTreeHelper.GetDpi(this);
        int x = (int)(p.X * dpi.DpiScaleX), y = (int)(p.Y * dpi.DpiScaleY);
        int cx = x / (_cellPx + _gapPx), cy = y / (_cellPx + _gapPx);
        if (cx < 0 || cy < 0 || cx >= _cols || cy >= _rows) return -1;
        int i = cy * _cols + cx;
        return _map != null && i < _map.Cells ? i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        PlaceTip(p);
        int c = CellAt(p);
        if (c == _hoverCell) return;
        _hoverCell = c;
        Redraw(full: false);
        if (c < 0 || _map == null || Describe == null)
        {
            HideTip();
            return;
        }
        // Inhalt erst nach einer kurzen Pause auf dem Kästchen suchen, nicht für jedes überquerte Kästchen.
        // Ist der Tooltip schon offen, zieht er in festen Abständen nach (höchstens 10 Suchen je Sekunde): den laufenden
        // Timer nicht neu starten, sonst feuert er bei zügiger Mausbewegung nie und zeigt weiter das erste Kästchen
        if (_tip.IsOpen)
        {
            if (!_tipDelay.IsEnabled)
            {
                _tipDelay.Interval = TimeSpan.FromMilliseconds(100);
                _tipDelay.Start();
            }
            return;
        }
        _tipDelay.Stop();
        _tipDelay.Interval = TimeSpan.FromMilliseconds(250);
        _tipDelay.Start();
    }

    /// <summary>Ein Kästchen wurde angeklickt.</summary>
    public event Action<ClusterMap, int>? CellClicked;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        int c = CellAt(e.GetPosition(this));
        if (c < 0 || _map == null) return;
        // Tooltip schließen, sonst liegt er über dem Menü
        HideTip();
        var map = _map;
        _hoverCell = -1;
        CellClicked?.Invoke(map, c);
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        HideTip();
        _hoverCell = -1;
        Redraw(full: false);
    }
}

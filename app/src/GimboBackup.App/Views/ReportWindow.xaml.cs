using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GimboBackup.App.Controls;
using GimboBackup.App.Services;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;
using Microsoft.Web.WebView2.Core;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace GimboBackup.App.Views;

/// <summary>Bericht in WebView2: darf nur sich selbst anzeigen (Links nach außen in den Browser, keine Entwicklerwerkzeuge); Hell/Dunkel folgt der App, die Design-Knöpfe des Berichts sind ausgeblendet.</summary>
public partial class ReportWindow
{
    private static readonly Dictionary<string, ReportWindow> OpenWindows = new(StringComparer.OrdinalIgnoreCase);
    private static Task<CoreWebView2Environment>? _environment;
    private static bool? _available;

    private static readonly double[] ZoomSteps = [0.5, 0.67, 0.75, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0];

    private readonly string _path;
    private readonly Uri _uri;
    private string? _themeScript;
    private bool _shown;
    private bool _closed;
    private string? _pdf;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    /// <summary>Browser-Daten (Zoom, Zwischenspeicher) nicht neben der EXE und nicht unter ProgramData: WebView2 startet seinen Browser auch aus einem erhöhten Programm ohne Adminrechte. Demo: unter Temp.</summary>
    internal static string DataFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GimboBackup", "WebView2");

    /// <summary>Ist die WebView2-Runtime da (in Windows 11 immer, in Windows 10 meist mit Edge)?</summary>
    public static bool Available
    {
        get
        {
            if (_available is { } a) return a;
            try { _available = !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
            catch { _available = false; }
            return _available.Value;
        }
    }

    /// <summary>Bericht zeigen: im eigenen Fenster, wenn gewünscht und möglich, sonst im Standardbrowser.</summary>
    public static void Show(string path, bool inApp)
    {
        var app = Application.Current;
        if (app != null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => Show(path, inApp));
            return;
        }
        if (!File.Exists(path))
        {
            Dialog.Info(L.T("Der Bericht ist nicht mehr da (gelöscht oder verschoben).", "The report is gone (deleted or moved)."), DialogKind.Warning);
            return;
        }
        try
        {
            if (inApp && Open(path)) return;
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        try { Services.Explorer.Open(path); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }

    /// <summary>Öffnet den Bericht (oder holt sein schon offenes Fenster nach vorn). False, wenn WebView2 fehlt.</summary>
    public static bool Open(string path)
    {
        if (!Available) return false;
        string full = Path.GetFullPath(path);
        if (OpenWindows.TryGetValue(full, out var open))
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return true;
        }
        var w = new ReportWindow(full, ReportFiles.Read(full));
        OpenWindows[full] = w;
        w.Closed += (_, _) => OpenWindows.Remove(full);
        w.Show();
        w.Activate();
        return true;
    }

    private readonly TaskCompletionSource<bool> _loaded = new();

    /// <summary>Nur für den Screenshot-Modus: Fenster anlegen, ohne es in die Liste offener Berichte aufzunehmen.</summary>
    internal static ReportWindow ForScreenshot(string path) => new(Path.GetFullPath(path), ReportFiles.Read(path));

    /// <summary>WebView2 zeichnet außerhalb von WPF: die Seite wird eigens aufgenommen und in das Fensterbild gesetzt.</summary>
    internal async Task SaveScreenshotAsync(string file)
    {
        await Task.WhenAny(_loaded.Task, Task.Delay(15000));
        await Task.Delay(600);
        var root = (FrameworkElement)VisualTreeHelper.GetChild(this, 0);
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var web = new System.Windows.Media.Imaging.BitmapImage();
        using (var ms = new MemoryStream())
        {
            // unter Last kommt das Bild manchmal noch in der Startgröße: warten, bis das Seitenverhältnis passt
            for (int i = 0; i < 20; i++)
            {
                ms.SetLength(0);
                await Web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Position = 0;
                var size = System.Windows.Media.Imaging.BitmapFrame.Create(ms);
                if (Math.Abs((double)size.PixelWidth / size.PixelHeight - Web.ActualWidth / Web.ActualHeight) < 0.02) break;
                await Task.Delay(300);
            }
            ms.Position = 0;
            web.BeginInit();
            web.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            web.StreamSource = ms;
            web.EndInit();
        }
        var at = Web.TransformToAncestor(root).Transform(new Point(0, 0));
        var area = new Rect(at, new Size(Web.ActualWidth, Web.ActualHeight));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var back = Design.Brush("Bg0");
            dc.DrawRectangle(back, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.PushClip(new RectangleGeometry(area, 7, 7));
            dc.DrawImage(web, area);
            dc.Pop();
        }
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(file);
        enc.Save(fs);
    }

    /// <summary>Nur für den Screenshot-Modus: Suchbegriff setzen, damit die Trefferanzeige zu sehen ist.</summary>
    internal async Task SearchForScreenshotAsync(string term)
    {
        await Task.WhenAny(_loaded.Task, Task.Delay(15000));
        Search.Text = term;
        await Task.Delay(800);
    }

    private ReportWindow(string path, ReportFile? meta)
    {
        _path = path;
        _uri = new Uri(path);
        InitializeComponent();
        string subject = meta?.Subject ?? Path.GetFileNameWithoutExtension(path);
        Title = L.T("Bericht · ", "Report · ") + subject;
        Head.Text = subject;
        Head.ToolTip = path;
        if (meta != null)
        {
            Badge.Symbol = meta.Kind switch
            {
                ReportKind.Sync => SymbolRegular.FolderSync24,
                ReportKind.Image => SymbolRegular.Storage24,
                _ => SymbolRegular.DocumentBulletList24,
            };
            string kind = meta.Kind switch { ReportKind.Sync => L.T("Abgleich", "Sync"), ReportKind.Image => L.T("Abbild", "Image"), _ => L.T("Bericht", "Report") };
            Sub.Text = $"{kind} · {meta.Created.ToString(L.German ? "dd.MM.yyyy · HH:mm" : "yyyy-MM-dd · HH:mm", L.Culture)}";
            if (OutcomeOf(meta.Outcome) is { } o)
            {
                Outcome.Text = JobViewModelText(o);
                Outcome.Tone = o switch { RunOutcome.Success => UiTone.Ok, RunOutcome.Warning => UiTone.Warn, RunOutcome.Failed => UiTone.Error, _ => UiTone.Neutral };
                Outcome.Visibility = Visibility.Visible;
            }
        }
        else Sub.Text = Path.GetFileName(path);

        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 40);
        Height = Math.Min(Height, area.Height - 40);

        _statusTimer.Tick += (_, _) => { _statusTimer.Stop(); Status.Visibility = Visibility.Collapsed; };
        Loaded += async (_, _) => await InitAsync();
        PreviewKeyDown += OnKeys;
        ThemeBrushes.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            ThemeBrushes.Changed -= OnThemeChanged;
            _statusTimer.Stop();
            try { Web.Dispose(); } catch { }
        };
    }

    private static RunOutcome? OutcomeOf(string outcome) => outcome switch
    {
        "success" => RunOutcome.Success,
        "warning" => RunOutcome.Warning,
        "failed" => RunOutcome.Failed,
        "cancelled" => RunOutcome.Cancelled,
        "skipped" => RunOutcome.Skipped,
        _ => null,
    };

    private static string JobViewModelText(RunOutcome o) => ViewModels.JobViewModel.OutcomeText(o);

    /// <summary>Seitengrund, solange der Bericht lädt.</summary>
    private static System.Drawing.Color PageColor => Design.Brush("Bg0").Color is var c ? System.Drawing.Color.FromArgb(c.R, c.G, c.B) : default;

    /// <summary>Design der App für das Berichtsskript. Berichte vor „Warm“ bekommen das helle Design, dessen Farben <see cref="AppStyle"/> ersetzt.</summary>
    private string ReportTheme => Design.Current switch { Look.Dark => "dark", Look.Warm when KnowsWarm => "warm", _ => "light" };

    private bool? _knowsWarm;

    private bool KnowsWarm
    {
        get
        {
            try { return _knowsWarm ??= File.ReadLines(_path).Take(400).Any(l => l.Contains("[data-theme=warm]", StringComparison.Ordinal)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } // das Laden meldet es
        }
    }

    /// <summary>Was älteren Berichten fehlt: warme Farben und helle Farben beim Drucken.</summary>
    private string AppStyle => (Design.Current == Look.Warm && !KnowsWarm ? ":root[data-theme=light]{" + ReportWriter.WarmVars + "}" : "") + ReportWriter.PrintStyle;

    private async Task InitAsync()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            _environment ??= CoreWebView2Environment.CreateAsync(null, DataFolder,
                new CoreWebView2EnvironmentOptions { Language = L.German ? "de-DE" : "en-US" });
            var env = await _environment;
            // Hintergrund wie die App: kein weißes Aufblitzen im dunklen Design, bevor der Bericht gezeichnet ist
            Web.DefaultBackgroundColor = PageColor;
            await Web.EnsureCoreWebView2Async(env);
            var core = Web.CoreWebView2;
            var s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.AreHostObjectsAllowed = false;
            s.IsWebMessageEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.IsPasswordAutosaveEnabled = false;
            s.IsZoomControlEnabled = true;
            // Strg+F, Strg+P usw. übernimmt das Fenster selbst (eigene Suche, Druckvorschau)
            s.AreBrowserAcceleratorKeysEnabled = false;

            core.NavigationStarting += (_, e) =>
            {
                if (IsOwn(e.Uri)) return;
                e.Cancel = true;
                OpenExternal(e.Uri);
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                OpenExternal(e.Uri);
            };
            // der Bericht ist in sich geschlossen (Bilder als data:): jedes Nachladen und jeder Rahmen wird abgewiesen, damit ein untergeschobener Bericht nichts holen oder melden kann
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!IsOwn(e.Request.Uri) && !e.Request.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (_shown) return;
                _shown = true;
                if (!e.IsSuccess)
                {
                    LoadingText.Text = L.T("Der Bericht konnte nicht geladen werden.", "The report could not be loaded.");
                    return;
                }
                Loading.Visibility = Visibility.Collapsed;
                Web.Visibility = Visibility.Visible;
                Web.Focus();
                _loaded.TrySetResult(true);
            };
            Web.ZoomFactorChanged += (_, _) => ZoomText.Content = $"{Math.Round(Web.ZoomFactor * 100):0} %";
            try
            {
                core.Find.MatchCountChanged += (_, _) => ShowCount();
                core.Find.ActiveMatchIndexChanged += (_, _) => ShowCount();
            }
            catch
            {
                Search.IsEnabled = false; // sehr alte Runtime ohne Suche
            }

            await SetThemeScriptAsync();
            Web.Source = _uri;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            // während des Ladens geschlossen: kein Browser und kein zweites Close; ein wirklich gescheiterter Start wird trotzdem vergessen
            if (_closed)
            {
                if (_environment?.IsFaulted == true) _environment = null;
                return;
            }
            _environment = null; // sonst bliebe ein gescheiterter Start bis zum Neustart der App gemerkt
            LoadingText.Text = L.T("Der Bericht lässt sich hier nicht anzeigen. Er wird im Browser geöffnet.", "The report cannot be shown here. It is opened in the browser.");
            OpenInBrowser();
            Close();
        }
    }

    private bool IsOwn(string uri)
    {
        if (uri == "about:blank") return true;
        return Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.IsFile
               && string.Equals(Path.GetFullPath(u.LocalPath), _path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Nur Webseiten und Mail gehen nach außen; alles andere (fremde Dateien, Skript-Adressen) wird nicht geöffnet.</summary>
    private static void OpenExternal(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "mailto")) return;
        try { Services.Explorer.Open(u.AbsoluteUri); }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    /// <summary>Vor dem ersten Zeichnen das Design der App setzen (das Berichtsskript liest es aus localStorage) und die Design-Knöpfe ausblenden: kein Aufblitzen.</summary>
    private async Task SetThemeScriptAsync()
    {
        var core = Web.CoreWebView2;
        if (core == null) return;
        if (_themeScript != null) core.RemoveScriptToExecuteOnDocumentCreated(_themeScript);
        _themeScript = await core.AddScriptToExecuteOnDocumentCreatedAsync(
            "(function(){try{localStorage.setItem('gimbo-report-theme','" + ReportTheme + "');}catch(e){}" +
            "document.addEventListener('DOMContentLoaded',function(){var s=document.createElement('style');" +
            "s.textContent='.themes{display:none!important}';document.head.appendChild(s);" +
            "var w=document.createElement('style');w.id='gimbo-app';w.textContent='" + AppStyle + "';document.head.appendChild(w);});})();");
    }

    private async void OnThemeChanged()
    {
        try
        {
            if (Web.CoreWebView2 == null) return;
            Web.DefaultBackgroundColor = PageColor;
            await SetThemeScriptAsync();
            await Web.CoreWebView2.ExecuteScriptAsync(
                $"window.gimboTheme && gimboTheme('{ReportTheme}'); var w = document.getElementById('gimbo-app'); if (w) w.textContent = '{AppStyle}';");
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    private async void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => await FindAsync();

    private async Task FindAsync()
    {
        var core = Web.CoreWebView2;
        if (core == null) return;
        try
        {
            string term = Search.Text;
            if (term.Length == 0)
            {
                core.Find.Stop();
                Count.Text = "";
                BtnPrev.IsEnabled = BtnNext.IsEnabled = false;
                return;
            }
            var o = core.Environment.CreateFindOptions();
            o.FindTerm = term;
            o.SuppressDefaultFindDialog = true;
            o.ShouldHighlightAllMatches = true;
            await core.Find.StartAsync(o);
            ShowCount();
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    private void ShowCount()
    {
        var core = Web.CoreWebView2;
        if (core == null || Search.Text.Length == 0)
        {
            Count.Text = "";
            return;
        }
        int n = core.Find.MatchCount, i = core.Find.ActiveMatchIndex;
        Count.Text = n <= 0 ? L.T("keine Treffer", "no matches") : i > 0 ? L.T($"{i} von {n}", $"{i} of {n}") : n.ToString(L.Culture);
        BtnPrev.IsEnabled = BtnNext.IsEnabled = n > 1;
    }

    private void FindStep(bool back)
    {
        var core = Web.CoreWebView2;
        if (core == null || Search.Text.Length == 0) return;
        try
        {
            if (back) core.Find.FindPrevious();
            else core.Find.FindNext();
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    private void OnPrev(object sender, RoutedEventArgs e) => FindStep(back: true);

    private void OnNext(object sender, RoutedEventArgs e) => FindStep(back: false);

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            FindStep(back: (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            e.Handled = true;
        }
    }

    private void OnKeys(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.Control; // AltGr ist Strg+Alt: damit tippt man „~“ und „}“
        if (ctrl && key == Key.F)
        {
            Search.Focus();
            Search.SelectAll();
        }
        else if (ctrl && key == Key.P) Print();
        else if (ctrl && key == Key.S) _ = SavePdfAsync();
        else if (ctrl && key is Key.OemPlus or Key.Add) Zoom(+1);
        else if (ctrl && key is Key.OemMinus or Key.Subtract) Zoom(-1);
        else if (ctrl && key is Key.D0 or Key.NumPad0) Web.ZoomFactor = 1;
        else if (key == Key.F3) FindStep(back: (mods & ModifierKeys.Shift) != 0);
        else if (key == Key.Escape)
        {
            if (Search.Text.Length > 0) Search.Text = "";
            else Close();
        }
        else return;
        e.Handled = true;
    }

    private void Zoom(int dir)
    {
        double now = Web.ZoomFactor;
        double next = dir > 0 ? ZoomSteps.FirstOrDefault(z => z > now + 0.001, ZoomSteps[^1]) : ZoomSteps.LastOrDefault(z => z < now - 0.001, ZoomSteps[0]);
        Web.ZoomFactor = next;
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => Zoom(+1);

    private void OnZoomOut(object sender, RoutedEventArgs e) => Zoom(-1);

    private void OnZoomReset(object sender, RoutedEventArgs e) => Web.ZoomFactor = 1;

    private void Print()
    {
        try { Web.CoreWebView2?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }

    private void OnPrint(object sender, RoutedEventArgs e) => Print();

    private async void OnPdf(object sender, RoutedEventArgs e) => await SavePdfAsync();

    private bool _pdfBusy;

    private async Task SavePdfAsync()
    {
        var core = Web.CoreWebView2;
        if (core == null || _pdfBusy) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("Bericht als PDF speichern", "Save report as PDF"),
            Filter = "PDF (*.pdf)|*.pdf",
            FileName = Path.GetFileNameWithoutExtension(_path) + ".pdf",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        _pdfBusy = true;
        try
        {
            var settings = core.Environment.CreatePrintSettings();
            settings.ShouldPrintBackgrounds = true;
            settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = 0.4;
            bool ok = await core.PrintToPdfAsync(dlg.FileName, settings);
            if (ok)
            {
                _pdf = dlg.FileName;
                Status.Content = L.T("PDF gespeichert · öffnen", "PDF saved · open");
                Status.ToolTip = dlg.FileName;
                Status.Visibility = Visibility.Visible;
                _statusTimer.Stop();
                _statusTimer.Start();
            }
            else Dialog.Info(L.T("Das PDF konnte nicht gespeichert werden.", "The PDF could not be saved."), DialogKind.Warning);
        }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
        finally { _pdfBusy = false; }
    }

    private void OnStatus(object sender, RoutedEventArgs e)
    {
        if (_pdf == null || !File.Exists(_pdf)) return;
        try { Services.Explorer.Open(_pdf); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }

    private void OpenInBrowser()
    {
        try { Services.Explorer.Open(_path); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }

    private void OnBrowser(object sender, RoutedEventArgs e) => OpenInBrowser();

    private void OnFolder(object sender, RoutedEventArgs e)
    {
        try { Services.Explorer.Select(_path); }
        catch (Exception ex) { Dialog.Info(ex.Message, DialogKind.Warning); }
    }
}

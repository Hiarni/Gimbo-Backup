using System.Runtime.InteropServices;
using System.Text;
using GimboBackup.Core.Util;

namespace GimboBackup.Rescue;

/// <summary>Konsolen-Vollbild nur mit den 16 Farben (Töne wie in der App, siehe <see cref="SetColors"/>) und Zeichen jeder Konsolenschrift, damit es in der Rettungsumgebung gleich aussieht; Menüs über Tasten, die auf jeder Belegung gleich liegen, Texteingaben hängen an der Belegung, darum stellt <see cref="PeEnvironment.Prepare"/> die des PCs ein.</summary>
internal static partial class Tui
{
    public const ConsoleColor Accent = ConsoleColor.Blue;
    public const ConsoleColor AccentDark = ConsoleColor.DarkBlue;

    private static string _step = "";

    public static int Width => Math.Max(60, SafeWidth());

    public static void Init()
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        try { Console.InputEncoding = Encoding.UTF8; } catch { }
        try { Console.Title = L.T("Gimbo Backup Rettung", "Gimbo Backup Rescue"); } catch { }
        try
        {
            nint w = GetConsoleWindow();
            if (w != 0) ShowWindow(w, 3); // SW_MAXIMIZE
        }
        catch { }
        try
        {
            SetColors();
            Console.BackgroundColor = ConsoleColor.Black;
            Console.ForegroundColor = ConsoleColor.Gray;
        }
        catch { }
    }

    /// <summary>Bildschirm leeren und Kopfzeile zeichnen. step: „Schritt 2 von 4 · Stand wählen“.</summary>
    public static void Header(string step = "")
    {
        _step = step;
        try { Console.Clear(); } catch { }
        int w = Width;
        string left = "  Gimbo Backup  ·  " + L.T("Rettung", "Rescue");
        string right = Environment.MachineName + "  " + DateTime.Now.ToString("t", L.Culture) + "  ";
        Bar(left, right, ConsoleColor.White, AccentDark, w);
        if (step.Length > 0)
        {
            Console.WriteLine();
            Write("  " + step, ConsoleColor.Cyan);
            Console.WriteLine();
        }
        Console.WriteLine();
    }

    private static void Bar(string left, string right, ConsoleColor fg, ConsoleColor bg, int w)
    {
        string line = left.Length + right.Length < w ? left + new string(' ', w - left.Length - right.Length) + right : Fit(left, w);
        var (f, b) = (Console.ForegroundColor, Console.BackgroundColor);
        Console.ForegroundColor = fg;
        Console.BackgroundColor = bg;
        Console.Write(line.Length >= w ? line[..(w - 1)] : line);
        Console.ForegroundColor = f;
        Console.BackgroundColor = b;
        Console.WriteLine();
    }

    public static void Write(string text, ConsoleColor color)
    {
        var f = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write(text);
        Console.ForegroundColor = f;
    }

    public static void Line(string text = "", ConsoleColor color = ConsoleColor.Gray)
    {
        foreach (var l in Wrap(text, Width - 4))
        {
            Write("  " + l, color);
            Console.WriteLine();
        }
    }

    public static void Title(string text)
    {
        Write("  " + text, ConsoleColor.White);
        Console.WriteLine();
        Console.WriteLine();
    }

    public static void Muted(string text) => Line(text, ConsoleColor.DarkGray);

    public static void Ok(string text) => Line(text, ConsoleColor.Green);

    public static void Warn(string text) => Line(text, ConsoleColor.Yellow);

    public static void Error(string text) => Line(text, ConsoleColor.Red);

    public sealed record Item(string Text, string? Detail = null, bool Enabled = true, ConsoleColor? Color = null);

    /// <summary>Auswahlliste: Pfeile/Bild, Enter wählt, Esc = -1, Ziffern 1–9 springen (digits false: ohne Nummern, für Ziele mit eigenen Nummern); <paramref name="draw"/> zeichnet bei jedem Neuzeichnen den Teil darüber.</summary>
    public static int Menu(Action draw, IReadOnlyList<Item> items, int selected = 0, string? hint = null, bool digits = true)
    {
        if (items.Count == 0) return -1;
        selected = Math.Clamp(selected, 0, items.Count - 1);
        if (!items[selected].Enabled) selected = Next(items, selected, 1);
        DropPendingKeys();
        while (true)
        {
            draw();
            int top = SafeTop();
            int room = Math.Max(4, SafeHeight() - top - 4);
            int perItem = items.Any(i => i.Detail != null) ? 2 : 1;
            int visible = Math.Max(1, room / perItem);
            int first = Math.Clamp(selected - visible / 2, 0, Math.Max(0, items.Count - visible));
            if (first > 0) Muted("   …");
            for (int i = first; i < Math.Min(items.Count, first + visible); i++)
            {
                var it = items[i];
                bool sel = i == selected;
                string num = digits && i < 9 ? (i + 1) + " " : "  ";
                // Zeilen gleich breit auffüllen: ohne Bildschirm-Löschen (Abschlussmenü) überschreibt so jede den Balken der vorher gewählten
                string text = Fit($" {num} {it.Text} ", Width - 6);
                text = text.PadRight(Math.Min(Width - 6, Math.Max(text.Length, 40)));
                if (sel)
                {
                    var (f, b) = (Console.ForegroundColor, Console.BackgroundColor);
                    Console.Write("  ");
                    Console.BackgroundColor = AccentDark;
                    Console.ForegroundColor = ConsoleColor.White;
                    Console.Write(text);
                    Console.BackgroundColor = b;
                    Console.ForegroundColor = f;
                    Console.Write(new string(' ', Math.Max(0, Width - 6 - text.Length)));
                    Console.WriteLine();
                }
                else
                {
                    Write("  " + text.PadRight(Width - 6), !it.Enabled ? ConsoleColor.DarkGray : it.Color ?? ConsoleColor.Gray);
                    Console.WriteLine();
                }
                if (it.Detail != null)
                {
                    Write("      " + Fit(it.Detail, Width - 10).PadRight(Width - 10), ConsoleColor.DarkGray);
                    Console.WriteLine();
                }
            }
            if (first + visible < items.Count) Muted("   …");
            Console.WriteLine();
            Muted(hint ?? L.T("↑ ↓ wählen · Enter bestätigen · Esc zurück", "↑ ↓ select · Enter confirm · Esc back"));

            var key = ReadKey();
            switch (key.Key)
            {
                case ConsoleKey.UpArrow: selected = Next(items, selected, -1); break;
                case ConsoleKey.DownArrow: selected = Next(items, selected, 1); break;
                case ConsoleKey.PageUp: selected = Next(items, Math.Max(0, selected - visible + 1), -1, includeSelf: true); break;
                case ConsoleKey.PageDown: selected = Next(items, Math.Min(items.Count - 1, selected + visible - 1), 1, includeSelf: true); break;
                case ConsoleKey.Home: selected = Next(items, 0, 1, includeSelf: true); break;
                case ConsoleKey.End: selected = Next(items, items.Count - 1, -1, includeSelf: true); break;
                case ConsoleKey.Enter:
                    if (items[selected].Enabled) return selected;
                    break;
                case ConsoleKey.Escape:
                case ConsoleKey.Backspace:
                    return -1;
                default:
                    if (digits && key.KeyChar is >= '1' and <= '9')
                    {
                        int n = key.KeyChar - '1';
                        if (n < items.Count && items[n].Enabled) return n;
                    }
                    break;
            }
        }
    }

    private static int Next(IReadOnlyList<Item> items, int from, int dir, bool includeSelf = false)
    {
        int i = includeSelf ? from : from + dir;
        for (; i >= 0 && i < items.Count; i += dir)
            if (items[i].Enabled) return i;
        return from;
    }

    /// <summary>Textzeile eingeben (Esc = null). secret: Zeichen als ● anzeigen.</summary>
    public static string? Prompt(string label, bool secret = false, string initial = "")
    {
        DropPendingKeys();
        Write("  " + label + " ", ConsoleColor.White);
        var sb = new StringBuilder(initial);
        if (!secret) Console.Write(initial);
        try { Console.CursorVisible = true; } catch { }
        try
        {
            while (true)
            {
                var k = ReadKey();
                if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); return sb.ToString(); }
                if (k.Key == ConsoleKey.Escape) { Console.WriteLine(); return null; }
                if (k.Key == ConsoleKey.Backspace)
                {
                    if (sb.Length > 0)
                    {
                        sb.Length--;
                        Console.Write("\b \b");
                    }
                    continue;
                }
                if (k.KeyChar >= ' ')
                {
                    sb.Append(k.KeyChar);
                    Console.Write(secret ? '*' : k.KeyChar);
                }
            }
        }
        finally
        {
            try { Console.CursorVisible = false; } catch { }
        }
    }

    /// <summary>Wartet auf Enter (oder Esc).</summary>
    public static void Pause(string? text = null)
    {
        Console.WriteLine();
        Muted(text ?? L.T("Weiter mit Enter", "Press Enter to continue"));
        DropPendingKeys();
        while (ReadKey().Key is not (ConsoleKey.Enter or ConsoleKey.Escape)) { }
    }

    /// <summary>Vorher gedrückte Tasten verwerfen (etwa während eines stundenlangen Zurückschreibens), sonst wählte ein liegengebliebenes Enter sofort „Neu starten“, ohne dass jemand die Warnungen sieht.</summary>
    private static void DropPendingKeys()
    {
        try { while (Console.KeyAvailable) Console.ReadKey(intercept: true); }
        catch (InvalidOperationException) { } // umgeleitete Eingabe
    }

    /// <summary>Fortschrittsbalken in der aktuellen Zeile (überschreibt sich selbst).</summary>
    public static void Progress(double fraction, string text)
    {
        int w = Width;
        int barW = Math.Clamp(w - 40, 20, 60);
        int fill = (int)Math.Round(Math.Clamp(fraction, 0, 1) * barW);
        try
        {
            Console.Write("\r  ");
            var f = Console.ForegroundColor;
            Console.ForegroundColor = Accent;
            Console.Write(new string('█', fill));
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write(new string('░', barW - fill));
            Console.ForegroundColor = ConsoleColor.White;
            string rest = $" {fraction * 100,5:0.0} %  " + text;
            Console.Write(Fit(rest, w - barW - 4).PadRight(w - barW - 4));
            Console.ForegroundColor = f;
        }
        catch
        {
            // Fenster während des Zeichnens verkleinert
        }
    }

    public static ConsoleKeyInfo ReadKey()
    {
        try { return Console.ReadKey(intercept: true); }
        catch (InvalidOperationException)
        {
            // ohne Konsole (Umleitung): Zeile lesen und als Enter werten
            Console.ReadLine();
            return new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false);
        }
    }

    public static string Fit(string text, int max)
    {
        if (max <= 1) return "";
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    public static IEnumerable<string> Wrap(string text, int width)
    {
        width = Math.Max(20, width);
        foreach (var para in text.Replace("\r", "").Split('\n'))
        {
            if (para.Length == 0) { yield return ""; continue; }
            var line = new StringBuilder();
            foreach (var word in para.Split(' '))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    yield return line.ToString();
                    line.Clear();
                }
                if (line.Length > 0) line.Append(' ');
                line.Append(word);
            }
            yield return line.ToString();
        }
    }

    private static int SafeWidth()
    {
        try { return Console.WindowWidth; } catch { return 100; }
    }

    private static int SafeHeight()
    {
        try { return Console.WindowHeight; } catch { return 30; }
    }

    private static int SafeTop()
    {
        try { return Console.CursorTop; } catch { return 0; }
    }

    // Reihenfolge wie ConsoleColor, RRGGBB
    private static readonly uint[] Palette =
    [
        0x07080C, 0x2A3142, 0x12723F, 0x0B7F8D, 0x6B2A33, 0x6D3FE0, 0xA96300, 0xAEB5C6,
        0x7E879F, 0x4F8BEF, 0x3DD68C, 0xD5DAE4, 0xF0525F, 0x8B5CF6, 0xF5B83D, 0xF2F4F8,
    ];

    /// <summary>Die 16 Farben der Konsole auf die Töne der App stellen; kann die Konsole das nicht, bleiben ihre eigenen.</summary>
    private static unsafe void SetColors()
    {
        nint h = GetStdHandle(-11); // STD_OUTPUT_HANDLE
        var info = new BufferInfo { Size = (uint)sizeof(BufferInfo) };
        if (!GetConsoleScreenBufferInfoEx(h, ref info)) return;
        for (int i = 0; i < Palette.Length; i++)
            info.Colors[i] = (Palette[i] & 0xFF) << 16 | Palette[i] & 0xFF00 | Palette[i] >> 16;
        // Windows gibt den Rand einschließlich zurück, erwartet ihn aber ausschließlich: sonst schrumpft das Fenster um eine Zeile und Spalte
        info.Right++;
        info.Bottom++;
        SetConsoleScreenBufferInfoEx(h, ref info);
    }

    /// <summary>CONSOLE_SCREEN_BUFFER_INFOEX</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct BufferInfo
    {
        public uint Size;
        public short BufferX, BufferY, CursorX, CursorY;
        public ushort Attributes;
        public short Left, Top, Right, Bottom, MaxX, MaxY;
        public ushort PopupAttributes;
        public int FullscreenSupported;
        public fixed uint Colors[16];
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int id);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleScreenBufferInfoEx(nint handle, ref BufferInfo info);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleScreenBufferInfoEx(nint handle, ref BufferInfo info);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hWnd, int cmd);
}

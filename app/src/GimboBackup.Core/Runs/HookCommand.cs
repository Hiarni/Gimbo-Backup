using System.Text;

namespace GimboBackup.Core.Runs;

/// <summary>
/// Befehle davor und danach laufen über cmd.exe mit Administratorrechten, auch bei geplanten Läufen. Liegt das Programm oder
/// Skript, das sie starten, dort, wo ein Konto ohne Adminrechte es ändern kann (C:\Users\…\pre.cmd), bekäme dieses Konto beim
/// nächsten Lauf volle Rechte. Hier: welche Dateien ein Befehl startet (grob wie cmd: das erste Wort jedes Teilbefehls, über
/// den Arbeitsordner, PATH und PATHEXT; bei Interpretern wie powershell oder python dazu das Skript) und ob eine davon
/// ungeschützt liegt.
/// </summary>
public static partial class HookCommand
{
    private const string DefaultPathExt = ".COM;.EXE;.BAT;.CMD;.VBS;.VBE;.JS;.JSE;.WSF;.WSH;.MSC";

    /// <summary>Programme, die eine Datei aus ihren Argumenten ausführen: dann zählt auch die erste vorhandene Datei dort.</summary>
    private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
        { "powershell", "pwsh", "wscript", "cscript", "python", "pythonw", "py", "node", "java", "javaw", "mshta", "perl", "ruby", "php", "rundll32" };

    // Befehle, die cmd selbst erledigt (keine Datei). „call“ und „start“ starten eine und werden eigens behandelt; „if“ und
    // „for“ fehlen absichtlich: was sie ausführen, lässt sich hier nicht sicher lesen, sie gelten damit als nicht prüfbar
    private static readonly HashSet<string> BuiltIns = new(StringComparer.OrdinalIgnoreCase)
    {
        "assoc", "break", "cls", "color", "copy", "date", "del", "dir", "echo", "endlocal", "erase", "exit", "ftype",
        "md", "mkdir", "mklink", "move", "pause", "prompt", "rd", "rem", "ren", "rename", "rmdir", "set",
        "setlocal", "shift", "time", "title", "type", "ver", "verify", "vol",
    };

    // Ändern, wo cmd die folgenden Programme sucht (anderer Arbeitsordner, anderes PATH): die Prüfung kennt nur den
    // ursprünglichen Stand, nach „cd /d D:\Daten“ fände cmd ein D:\Daten\robocopy.com zuerst. Darum nicht prüfbar, wie if/for;
    // „set“ nur, wenn es PATH oder PATHEXT setzt
    private static readonly HashSet<string> ChangeLookup = new(StringComparer.OrdinalIgnoreCase)
        { "cd", "chdir", "pushd", "popd", "path" };

    /// <summary>
    /// Die erste Datei, die der Befehl startet und die ein Konto ohne Adminrechte ändern kann oder sich nicht prüfen lässt
    /// (auch: Programm nicht gefunden, dann der Name aus dem Befehl). null = alles geschützt oder kein Befehl.
    /// </summary>
    public static string? Unsafe(string command, string workDir, Func<string, bool>? writable = null)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        writable ??= Rescue.SecureFolder.UserWritable;
        foreach (var (file, found) in Programs(command, workDir))
        {
            if (!found) return file;
            try
            {
                if (writable(file)) return file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException
                                           or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                return file;
            }
        }
        return null;
    }

    /// <summary>
    /// Was der Befehl startet: (Pfad, true) oder, wenn das Programm nicht zu finden ist, (Name aus dem Befehl, false).
    /// pathVar/pathExt: für Tests, sonst die Umgebung dieses Programms (die erbt cmd.exe).
    /// </summary>
    internal static List<(string File, bool Found)> Programs(string command, string workDir, string? pathVar = null, string? pathExt = null)
    {
        pathVar ??= Environment.GetEnvironmentVariable("PATH") ?? "";
        pathExt ??= Environment.GetEnvironmentVariable("PATHEXT") is { Length: > 0 } pe ? pe : DefaultPathExt;
        var list = new List<(string, bool)>();
        foreach (var seg in Segments(Environment.ExpandEnvironmentVariables(command)))
            Collect(seg, workDir, pathVar, pathExt, list);
        return list;
    }

    private static void Collect(List<(string Text, bool Quoted)> seg, string workDir, string pathVar, string pathExt, List<(string, bool)> list)
    {
        // „@befehl“ wie in Batchdateien: das @ gehört nicht zum Namen
        if (seg.Count > 0 && !seg[0].Quoted && seg[0].Text.StartsWith('@'))
            seg = [(seg[0].Text.TrimStart('@'), false), .. seg.Skip(1)];
        seg = seg.Where(t => t.Quoted || t.Text.Length > 0).ToList();
        if (seg.Count == 0) return;
        var (first, quoted) = seg[0];
        if (!quoted && first.Equals("call", StringComparison.OrdinalIgnoreCase))
        {
            Collect(seg[1..], workDir, pathVar, pathExt, list);
            return;
        }
        if (!quoted && first.Equals("start", StringComparison.OrdinalIgnoreCase))
        {
            // vor dem Programm: Schalter (/d nimmt den Ordner mit, in dem das Programm gesucht wird) und höchstens ein Fenstertitel
            // in Anführungszeichen, auch nach Schaltern (wie cmd: das erste Wort in Anführungszeichen ist der Titel)
            int i = 1;
            bool title = false;
            string dir = workDir;
            while (i < seg.Count)
            {
                // /d"C:\Ordner" (angehängt, in Anführungszeichen) ist der Ordner, kein Titel
                if (seg[i].Text.StartsWith("/d", StringComparison.OrdinalIgnoreCase) && seg[i].Text.Length > 2)
                {
                    dir = Full(seg[i].Text[2..], workDir) ?? workDir;
                    i++;
                }
                else if (seg[i].Quoted && !title) { title = true; i++; }
                else if (!seg[i].Quoted && seg[i].Text.StartsWith('/'))
                {
                    if (seg[i].Text.Equals("/d", StringComparison.OrdinalIgnoreCase) && i + 1 < seg.Count)
                    {
                        dir = Full(seg[i + 1].Text, workDir) ?? workDir;
                        i += 2;
                    }
                    else i++;
                }
                else break;
            }
            if (i < seg.Count) Collect(seg[i..], dir, pathVar, pathExt, list);
            return;
        }
        if (!quoted && (ChangeLookup.Contains(first) || first.Equals("set", StringComparison.OrdinalIgnoreCase) && SetsLookup(seg)))
        {
            list.Add((first, false));
            return;
        }
        if (!quoted && BuiltIns.Contains(first)) return;

        list.Add(Resolve(first, workDir, pathVar, pathExt) is { } exe ? (exe, true) : (first, false));
        string name;
        try { name = Path.GetFileNameWithoutExtension(first); }
        catch (ArgumentException) { return; }
        if (name.Equals("cmd", StringComparison.OrdinalIgnoreCase))
        {
            // cmd /c …: was danach steht, ist selbst ein Befehl (ein einzelnes Wort in Anführungszeichen ohne diese, wie cmd es
            // liest); mit eigenen Teilbefehlen, ^ hat die äußere Zerlegung schon entfernt. /r wirkt wie /c, auch angehängt (/cbefehl)
            int k = seg.FindIndex(1, t => !t.Quoted && t.Text.Length >= 2 && t.Text[0] == '/' && char.ToLowerInvariant(t.Text[1]) is 'c' or 'k' or 'r');
            if (k < 0)
            {
                if (seg.Skip(1).Any(t => !t.Text.StartsWith('/'))) list.Add((first, false)); // cmd mit Argumenten, aber ohne /c: unklar
                return;
            }
            var rest = (seg[k].Text.Length > 2 ? [(seg[k].Text[2..], false)] : new List<(string Text, bool Quoted)>()).Concat(seg.Skip(k + 1)).ToList();
            if (rest.Count == 0) return;
            // mehrere Wörter in Anführungszeichen: cmd entfernt dann das erste und das letzte Anführungszeichen, und das erste Wort
            // zerfällt an seinem Leerzeichen – was dann startet, lässt sich nicht sicher sagen
            if (rest.Count > 1 && rest[0].Quoted && rest[0].Text.Contains(' ') && rest.Skip(1).Any(t => t.Quoted))
            {
                list.Add((rest[0].Text, false));
                return;
            }
            string inner = rest.Count == 1 && rest[0].Quoted ? rest[0].Text
                : string.Join(' ', rest.Select(t => t.Quoted ? "\"" + t.Text + "\"" : t.Text));
            foreach (var s in Segments(inner)) Collect(s, workDir, pathVar, pathExt, list);
            return;
        }
        if (!Interpreters.Contains(name)) return;
        bool powershell = name.Equals("powershell", StringComparison.OrdinalIgnoreCase) || name.Equals("pwsh", StringComparison.OrdinalIgnoreCase);
        // das Skript: erstes Argument, das eine vorhandene Datei ist (Schalter wie -File übersprungen; rundll32: Datei vor dem Komma)
        foreach (var (arg, argQuoted) in seg.Skip(1))
        {
            if (!argQuoted && (arg.StartsWith('/') || arg.StartsWith('-'))) continue;
            string file = name.Equals("rundll32", StringComparison.OrdinalIgnoreCase) && arg.IndexOf(',') is var comma and > 0 ? arg[..comma] : arg;
            if (Full(file, workDir) is { } script && File.Exists(script))
            {
                list.Add((script, true));
                break;
            }
        }
        // powershell -Command "& 'C:\x.ps1'": Skripte und Programme, die der Befehlstext aufruft (Wörter mit Leerzeichen in
        // Anführungszeichen bleiben ganz; ein Argument, das selbst in Anführungszeichen stand, ist ein Wort)
        if (powershell)
        {
            var exts = pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Append(".ps1").ToArray();
            foreach (var (arg, argQuoted) in seg.Skip(1))
            {
                IEnumerable<string> words = argQuoted && exts.Any(e => arg.EndsWith(e, StringComparison.OrdinalIgnoreCase))
                    ? [arg]
                    : PsWord().Matches(arg).Select(m => m.Value.Trim('\'', '"'));
                foreach (var w in words)
                {
                    if (!exts.Any(e => w.EndsWith(e, StringComparison.OrdinalIgnoreCase))) continue;
                    // ohne Pfad sucht powershell nur in PATH (nicht im Arbeitsordner); nicht gefunden: ein Befehl von powershell selbst
                    (string, bool)? hit = w.IndexOfAny(['\\', '/', ':']) >= 0
                        ? Full(w, workDir) is { } p ? (File.Exists(p) ? (p, true) : (w, false)) : (w, false)
                        : Resolve(w, workDir, pathVar, pathExt) is { } r ? (r, true) : null;
                    if (hit is { } h && !list.Contains(h)) list.Add(h);
                }
            }
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"'[^']*'|""[^""]*""|[^\s;&(){}|]+")]
    private static partial System.Text.RegularExpressions.Regex PsWord();

    /// <summary>„set PATH=…“, „set "PathExt=…"“, „set /p PATH=“: setzt die Variable, nach der cmd Programme sucht.</summary>
    private static bool SetsLookup(List<(string Text, bool Quoted)> seg)
    {
        foreach (var (arg, argQuoted) in seg.Skip(1))
        {
            if (!argQuoted && arg.StartsWith('/')) continue;
            int eq = arg.IndexOf('=');
            if (eq < 0) return false;
            string name = arg[..eq].Trim();
            return name.Equals("PATH", StringComparison.OrdinalIgnoreCase) || name.Equals("PATHEXT", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    /// <summary>Programm finden wie cmd: mit Pfad dort, sonst im Arbeitsordner und dann in PATH; je Ordner erst der Name, dann mit PATHEXT.</summary>
    internal static string? Resolve(string name, string workDir, string pathVar, string pathExt)
    {
        var exts = pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool withPath = name.IndexOfAny(['\\', '/', ':']) >= 0;
        IEnumerable<string> dirs = withPath
            ? [""]
            : new[] { workDir }.Concat(pathVar.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(d => d.Trim('"')));
        foreach (var dir in dirs)
        {
            if (Full(withPath ? name : Path.Combine(dir, name), workDir) is not { } full) continue;
            if (Path.HasExtension(name) && File.Exists(full)) return full;
            foreach (var ext in exts)
                if (File.Exists(full + ext)) return full + ext;
        }
        return null;
    }

    private static string? Full(string path, string workDir)
    {
        try
        {
            return path.Length == 0 ? null : Path.GetFullPath(path, workDir);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// Befehl in Teilbefehle (getrennt durch &amp;, |, Klammern) und diese in Wörter zerlegen; Anführungszeichen fassen zusammen
    /// und fallen weg. Quoted: das Wort stand (teils) in Anführungszeichen. Wie cmd: ^ nimmt das nächste Zeichen wörtlich
    /// (a ^&amp; b trennt nicht), Umleitungen samt Ziel fallen weg (&gt;nul, 2&gt;&amp;1, &gt; log.txt): das Ziel ist weder Programm noch
    /// Skript, und das &amp; in 2&gt;&amp;1 trennt keinen Befehl ab.
    /// </summary>
    internal static List<List<(string Text, bool Quoted)>> Segments(string command)
    {
        var segments = new List<List<(string, bool)>>();
        var tokens = new List<(string, bool)>();
        var sb = new StringBuilder();
        bool inQuote = false, quoted = false, any = false;
        int n = command.Length;
        for (int i = 0; i < n; i++)
        {
            char c = command[i];
            if (c == '"')
            {
                inQuote = !inQuote;
                quoted = any = true;
            }
            else if (inQuote)
            {
                sb.Append(c);
                any = true;
            }
            else if (c == '^')
            {
                // wörtlich; ^ am Zeilenende verbindet nur die Zeilen
                if (i + 1 < n && command[i + 1] is not ('\r' or '\n'))
                {
                    sb.Append(command[++i]);
                    any = true;
                }
                else if (i + 1 < n)
                {
                    i++;
                    if (command[i] == '\r' && i + 1 < n && command[i + 1] == '\n') i++;
                }
            }
            else if (c is ' ' or '\t')
                EndToken();
            else if (c is '>' or '<')
                i = SkipRedirection(i) - 1;
            else if (c is '&' or '|' or '(' or ')' or '\r' or '\n')
                EndSegment();
            else
            {
                sb.Append(c);
                any = true;
            }
        }
        EndSegment();
        return segments;

        // Umleitung ab Position at (dem > oder <) überspringen, Rückgabe: Position dahinter. Eine Ziffer direkt davor ist die
        // Nummer des Datenstroms (2>…) und gehört dazu; anderes direkt davor ist ein eigenes Wort (echo a>nul)
        int SkipRedirection(int at)
        {
            if (!quoted && sb.Length == 1 && char.IsAsciiDigit(sb[0]))
            {
                sb.Clear();
                any = false;
            }
            else
                EndToken();
            char op = command[at++];
            if (at < n && command[at] == op) at++; // >>
            if (at < n && command[at] == '&')
            {
                // auf einen anderen Datenstrom (2>&1, >&2, <&3): kein Ziel, das & trennt nichts ab
                at++;
                while (at < n && char.IsAsciiDigit(command[at])) at++;
                return at;
            }
            while (at < n && command[at] is ' ' or '\t') at++;
            // das Ziel: ein Wort (Anführungszeichen und ^ wie sonst), endet vor Leerzeichen und Trennzeichen
            bool q = false;
            while (at < n)
            {
                char d = command[at];
                if (d == '"') q = !q;
                else if (!q && d == '^') at++;
                else if (!q && d is ' ' or '\t' or '&' or '|' or '(' or ')' or '<' or '>' or '\r' or '\n') break;
                at++;
            }
            return Math.Min(at, n);
        }

        void EndToken()
        {
            if (any) tokens.Add((sb.ToString(), quoted));
            sb.Clear();
            quoted = any = false;
        }

        void EndSegment()
        {
            EndToken();
            if (tokens.Count > 0) segments.Add(tokens);
            tokens = [];
        }
    }
}

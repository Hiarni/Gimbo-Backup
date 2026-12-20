using System.Text;
using Word = (string Text, bool Quoted, string Raw);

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
        { "powershell", "pwsh", "wscript", "cscript", "python", "pythonw", "py", "node", "java", "javaw", "mshta", "perl", "ruby", "php", "rundll32", "msiexec", "regsvr32" };

    // Befehle, die cmd selbst erledigt (keine Datei). „call“ und „start“ starten eine und werden eigens behandelt; „if“ und
    // „for“ fehlen absichtlich: was sie ausführen, lässt sich hier nicht sicher lesen, sie gelten damit als nicht prüfbar
    private static readonly HashSet<string> BuiltIns = new(StringComparer.OrdinalIgnoreCase)
    {
        "assoc", "break", "cls", "color", "copy", "date", "del", "dir", "echo", "endlocal", "erase", "exit", "ftype",
        "md", "mkdir", "mklink", "move", "pause", "prompt", "rd", "rem", "ren", "rename", "rmdir", "set", "goto",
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

    private const int MaxDepth = 32;

    private static void Collect(List<Word> seg, string workDir, string pathVar, string pathExt, List<(string, bool)> list, int depth = 0)
    {
        // „@befehl“ wie in Batchdateien: das @ gehört nicht zum Namen
        if (seg.Count > 0 && !seg[0].Quoted && seg[0].Text.StartsWith('@'))
            seg = [(seg[0].Text.TrimStart('@'), false, seg[0].Raw.TrimStart('@')), .. seg.Skip(1)];
        seg = seg.Where(t => t.Quoted || t.Text.Length > 0).ToList();
        if (seg.Count == 0) return;
        var (first, quoted, _) = seg[0];
        // verschachtelt ohne Ende (call call …, cmd /c cmd /c …): nicht prüfbar
        if (depth > MaxDepth)
        {
            list.Add((first, false));
            return;
        }
        if (!quoted && first.Equals("call", StringComparison.OrdinalIgnoreCase))
        {
            Collect(seg[1..], workDir, pathVar, pathExt, list, depth + 1);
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
            if (i < seg.Count) Collect(seg[i..], dir, pathVar, pathExt, list, depth + 1);
            return;
        }
        // cmd trennt den Namen eines eingebauten Befehls an diesen Zeichen ab (echo. cd.. set/p); eine vorhandene Datei dieses
        // Namens (echo.cmd) geht aber vor
        string cut = first.Split(BuiltInEnd)[0];
        bool builtIn = !quoted && (cut == first || Resolve(first, workDir, pathVar, pathExt) == null);
        if (builtIn && (ChangeLookup.Contains(cut) || cut.Equals("set", StringComparison.OrdinalIgnoreCase) && SetsLookup(seg)))
        {
            list.Add((first, false));
            return;
        }
        // „:“ am Anfang ist Sprungmarke oder Kommentar (::)
        if (!quoted && first.StartsWith(':') || builtIn && BuiltIns.Contains(cut)) return;

        list.Add(Resolve(first, workDir, pathVar, pathExt) is { } exe ? (exe, true) : (first, false));
        string name;
        try { name = Path.GetFileNameWithoutExtension(first); }
        catch (ArgumentException) { return; }
        if (name.Equals("cmd", StringComparison.OrdinalIgnoreCase))
        {
            // cmd /c …: was danach steht, ist selbst ein Befehl, gelesen wie cmd es tut (aus dem Text mit Anführungszeichen; ^ hat die
            // äußere Zerlegung schon entfernt). /r wirkt wie /c, auch angehängt (/cbefehl)
            int k = seg.FindIndex(1, t => !t.Quoted && t.Text.Length >= 2 && t.Text[0] == '/' && char.ToLowerInvariant(t.Text[1]) is 'c' or 'k' or 'r');
            if (k < 0)
            {
                if (seg.Skip(1).Any(t => !t.Text.StartsWith('/'))) list.Add((first, false)); // cmd mit Argumenten, aber ohne /c: unklar
                return;
            }
            // ohne /d führt cmd zuerst den AutoRun-Befehl aus HKCU aus – den darf jedes Programm des Kontos setzen
            if (!seg.Take(k).Any(t => !t.Quoted && t.Text.Equals("/d", StringComparison.OrdinalIgnoreCase)) && UserAutoRun() is { Length: > 0 })
                list.Add((AutoRunKey, false));
            var rawRest = (seg[k].Raw.Length > 2 ? [seg[k].Raw[2..]] : new List<string>()).Concat(seg.Skip(k + 1).Select(t => t.Raw)).ToList();
            if (rawRest.Count == 0) return;
            string inner = InnerCommand(string.Join(' ', rawRest), workDir, pathVar, pathExt);
            foreach (var s in Segments(inner)) Collect(s, workDir, pathVar, pathExt, list, depth + 1);
            return;
        }
        if (!Interpreters.Contains(name)) return;
        if (name.Equals("powershell", StringComparison.OrdinalIgnoreCase) || name.Equals("pwsh", StringComparison.OrdinalIgnoreCase))
        {
            Powershell(seg, first, name.Equals("pwsh", StringComparison.OrdinalIgnoreCase), workDir, pathVar, pathExt, list);
            return;
        }
        // das Skript: erstes Argument, das eine vorhandene Datei ist (Schalter übersprungen; rundll32: Datei vor dem Komma)
        foreach (var (arg, argQuoted, _) in seg.Skip(1))
        {
            if (!argQuoted && (arg.StartsWith('/') || arg.StartsWith('-'))) continue;
            string file = name.Equals("rundll32", StringComparison.OrdinalIgnoreCase) && arg.IndexOf(',') is var comma and > 0 ? arg[..comma] : arg;
            if (Full(file, workDir) is { } script && File.Exists(script))
            {
                list.Add((script, true));
                break;
            }
        }
    }

    /// <summary>
    /// powershell/pwsh, bewusst vorsichtig statt genau nachgebaut: in allen Argumenten zählt jede vorhandene Programm-, Skript-
    /// oder Bibliotheksdatei (auch nach Start-Process, als Argument oder unter -WorkingDirectory); lieber einmal zu streng als
    /// ein ungeprüfter Start mit vollen Rechten. Schalter (-EncodedCommand, -NoProfile, -File) gelten bis zu -Command/-File;
    /// was danach steht, gehört dem Befehl oder Skript (ein -e dort ist kein -EncodedCommand).
    /// </summary>
    private static void Powershell(List<Word> seg, string first, bool pwsh, string workDir, string pathVar, string pathExt, List<(string, bool)> list)
    {
        // powershell nimmt / und Gedankenstriche wie -, und Anführungszeichen um einen Schalter entfernt schon die Zerlegung
        var x = seg.Select(t => t.Text.Length > 0 && t.Text[0] is '/' or '–' or '—' or '―' ? "-" + t.Text[1..] : t.Text).ToList();
        // Schalterbereich: bis zum ersten Wort, das weder Schalter noch Wert direkt nach einem Schalter ist (eher zu weit als zu
        // kurz); danach beginnt der Befehlstext, dessen -File, -f oder /e gehören nicht powershell
        int end = 1;
        while (end < seg.Count && (x[end].StartsWith('-') || x[end - 1].StartsWith('-'))) end++;
        int cmdAt = Enumerable.Range(1, end - 1).FirstOrDefault(i => IsPrefix(x[i], "-command") || IsPrefix(x[i], "-file"));
        int limit = cmdAt > 0 ? cmdAt + 1 : end;
        var switches = x.Take(limit).Skip(1).ToList();
        // verschlüsselt oder über die Standardeingabe (-Command -, -File -): nicht prüfbar
        if (switches.Any(IsEncodedSwitch) || switches.Contains("-") || cmdAt > 0 && cmdAt + 1 < seg.Count && seg[cmdAt + 1] is { Text: "-", Quoted: false })
        {
            list.Add((first, false));
            return;
        }
        // ohne -NoProfile lädt powershell das Profil aus „Dokumente“ (darf jedes Programm des Kontos schreiben); nur vorhandene zählen
        if (!switches.Any(s => s.Length >= 4 && IsPrefix(s, "-noprofile")))
            foreach (var profile in UserProfiles(pwsh))
                if (File.Exists(profile) && !list.Contains((profile, true))) list.Add((profile, true));
        // -File: das Skript danach; fehlt es, ist das nicht prüfbar
        if (cmdAt > 0 && IsPrefix(x[cmdAt], "-file") && cmdAt + 1 < seg.Count)
        {
            string f = seg[cmdAt + 1].Text;
            list.Add(Full(f, workDir) is { } p && File.Exists(p) ? (p, true) : (f, false));
        }
        // -WorkingDirectory/-wd: relative Pfade (.\x.ps1) auch dort suchen
        var dirs = new List<string> { workDir };
        for (int i = 1; i + 1 < limit; i++)
            if ((x[i].Equals("-wd", StringComparison.OrdinalIgnoreCase) || x[i].Length >= 3 && IsPrefix(x[i], "-workingdirectory"))
                && Full(seg[i + 1].Text, workDir) is { } wd)
                dirs.Add(wd);
        var exts = pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat([".ps1", ".psm1", ".psd1", ".dll"]).ToArray();
        foreach (var (arg, argQuoted, _) in seg.Skip(1))
        {
            // ein Argument in Anführungszeichen kann selbst ein Pfad mit Leerzeichen sein; sonst die Wörter darin (Wörter mit
            // Leerzeichen in Anführungszeichen bleiben ganz). Platzhalter und Adressen zählen nicht
            IEnumerable<string> words = (argQuoted ? [arg] : Array.Empty<string>())
                .Concat(PsWord().Matches(arg).Select(m => m.Value.Trim('\'', '"')));
            foreach (var w in words)
            {
                if (w.Contains("://") || w.IndexOfAny(['*', '?']) >= 0 || !exts.Any(e => w.EndsWith(e, StringComparison.OrdinalIgnoreCase))) continue;
                // ohne Pfad sucht powershell nur in PATH (nicht im Arbeitsordner); nicht gefunden: ein Befehl von powershell selbst
                IEnumerable<string?> hits = w.IndexOfAny(['\\', '/', ':']) >= 0
                    ? dirs.Select(d => Full(w, d) is { } p && File.Exists(p) ? p : null)
                    : [Resolve(w, workDir, pathVar, pathExt)];
                foreach (var hit in hits)
                    if (hit != null && !list.Contains((hit, true))) list.Add((hit, true));
            }
        }
    }

    private static bool IsPrefix(string x, string full) => x.Length >= 2 && full.StartsWith(x, StringComparison.OrdinalIgnoreCase);

    private const string AutoRunKey = @"HKCU\Software\Microsoft\Command Processor\AutoRun";

    /// <summary>AutoRun-Befehl von cmd für dieses Konto (null: keiner). Austauschbar für Tests.</summary>
    internal static Func<string?> UserAutoRun = () =>
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Command Processor");
            return key?.GetValue("AutoRun") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return "?"; }
    };

    /// <summary>Profile von powershell (false) bzw. pwsh (true) im Benutzerordner. Austauschbar für Tests.</summary>
    internal static Func<bool, IEnumerable<string>> UserProfiles = pwsh =>
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (docs.Length == 0) return [];
        string dir = Path.Combine(docs, pwsh ? "PowerShell" : "WindowsPowerShell");
        return [Path.Combine(dir, "profile.ps1"), Path.Combine(dir, "Microsoft.PowerShell_profile.ps1")];
    };

    private static readonly char[] BuiltInEnd = ['.', ':', '/', '\\', '[', ']', '+', ',', ';', '='];

    /// <summary>-EncodedCommand und jede Abkürzung davon (-e, -en, -enc …), sowie -ec (/ und Gedankenstriche schon zu - gemacht).</summary>
    private static bool IsEncodedSwitch(string x) =>
        x.Length >= 2 && x[0] == '-' && ("-encodedcommand".StartsWith(x, StringComparison.OrdinalIgnoreCase)
                                         || x.Equals("-ec", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Was cmd /c ausführt (Regel von cmd): genau zwei Anführungszeichen ohne Sonderzeichen dazwischen, mit Leerzeichen, und
    /// dazwischen steht eine Programmdatei – dann bleibt alles, wie es ist; sonst fallen bei einem Anführungszeichen am Anfang das
    /// erste und das letzte weg.
    /// </summary>
    internal static string InnerCommand(string text, string workDir, string pathVar, string pathExt)
    {
        text = text.TrimStart();
        if (!text.StartsWith('"')) return text;
        int count = text.Count(c => c == '"');
        if (count == 2)
        {
            int close = text.IndexOf('"', 1);
            string between = text[1..close];
            if (between.IndexOfAny(['&', '<', '>', '(', ')', '@', '^', '|']) < 0 && between.Any(char.IsWhiteSpace)
                && Resolve(between, workDir, pathVar, pathExt) != null)
                return text;
        }
        int last = text.LastIndexOf('"');
        return last == 0 ? text[1..] : text[1..last] + text[(last + 1)..];
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"'[^']*'|""[^""]*""|[^\s;&(){}|]+")]
    private static partial System.Text.RegularExpressions.Regex PsWord();

    /// <summary>„set PATH=…“, „set "PathExt=…"“, „set /p PATH=“: setzt die Variable, nach der cmd Programme sucht.</summary>
    private static bool SetsLookup(List<Word> seg)
    {
        foreach (var (arg, argQuoted, _) in seg.Skip(1))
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
    internal static List<List<Word>> Segments(string command)
    {
        var segments = new List<List<Word>>();
        var tokens = new List<Word>();
        var sb = new StringBuilder();
        var raw = new StringBuilder(); // das Wort mit seinen Anführungszeichen (für ein inneres cmd /c), ^ schon entfernt
        bool inQuote = false, quoted = false, any = false;
        int depth = 0; // offene Klammerblöcke
        int n = command.Length;
        for (int i = 0; i < n; i++)
        {
            char c = command[i];
            if (c == '"')
            {
                inQuote = !inQuote;
                quoted = any = true;
                raw.Append(c);
            }
            else if (inQuote)
            {
                sb.Append(c);
                raw.Append(c);
                any = true;
            }
            else if (c == '^')
            {
                // wörtlich; ^ am Zeilenende verbindet nur die Zeilen
                if (i + 1 < n && command[i + 1] is not ('\r' or '\n'))
                {
                    sb.Append(command[++i]);
                    raw.Append(command[i]);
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
            // ( beginnt einen Block nur am Anfang eines Befehls oder nach if …, for … do, else; ) schließt nur einen offenen.
            // Sonst sind es gewöhnliche Zeichen (echo fertig (ok))
            else if (c is '&' or '|' or '\r' or '\n' || c == '(' && !any && OpensBlock() || c == ')' && depth > 0)
            {
                if (c == '(') depth++;
                else if (c == ')') depth--;
                EndSegment();
            }
            else
            {
                sb.Append(c);
                raw.Append(c);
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
                raw.Clear();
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

        bool OpensBlock() =>
            tokens.Count == 0
            || tokens[0].Text.Equals("if", StringComparison.OrdinalIgnoreCase) || tokens[0].Text.Equals("for", StringComparison.OrdinalIgnoreCase)
            || tokens[^1].Text.Equals("else", StringComparison.OrdinalIgnoreCase) || tokens[^1].Text.Equals("do", StringComparison.OrdinalIgnoreCase);

        void EndToken()
        {
            if (any) tokens.Add((sb.ToString(), quoted, raw.ToString()));
            sb.Clear();
            raw.Clear();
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

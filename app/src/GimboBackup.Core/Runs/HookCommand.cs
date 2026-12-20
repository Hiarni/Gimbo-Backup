using System.Text;

namespace GimboBackup.Core.Runs;

/// <summary>
/// Befehle davor und danach laufen über cmd.exe mit Administratorrechten, auch bei geplanten Läufen. Liegt das Programm oder
/// Skript, das sie starten, dort, wo ein Konto ohne Adminrechte es ändern kann (C:\Users\…\pre.cmd), bekäme dieses Konto beim
/// nächsten Lauf volle Rechte. Hier: welche Dateien ein Befehl startet (grob wie cmd: das erste Wort jedes Teilbefehls, über
/// den Arbeitsordner, PATH und PATHEXT; bei Interpretern wie powershell oder python dazu das Skript) und ob eine davon
/// ungeschützt liegt.
/// </summary>
public static class HookCommand
{
    private const string DefaultPathExt = ".COM;.EXE;.BAT;.CMD;.VBS;.VBE;.JS;.JSE;.WSF;.WSH;.MSC";

    /// <summary>Programme, die eine Datei aus ihren Argumenten ausführen: dann zählt auch die erste vorhandene Datei dort.</summary>
    private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
        { "cmd", "powershell", "pwsh", "wscript", "cscript", "python", "pythonw", "py" };

    // Befehle, die cmd selbst erledigt (keine Datei). „call“ und „start“ starten eine und werden eigens behandelt; „if“ und
    // „for“ fehlen absichtlich: was sie ausführen, lässt sich hier nicht sicher lesen, sie gelten damit als nicht prüfbar
    private static readonly HashSet<string> BuiltIns = new(StringComparer.OrdinalIgnoreCase)
    {
        "assoc", "break", "cd", "chdir", "cls", "color", "copy", "date", "del", "dir", "echo", "endlocal", "erase", "exit", "ftype",
        "md", "mkdir", "mklink", "move", "path", "pause", "popd", "prompt", "pushd", "rd", "rem", "ren", "rename", "rmdir", "set",
        "setlocal", "shift", "time", "title", "type", "ver", "verify", "vol",
    };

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
            // ein Fenstertitel in Anführungszeichen und Schalter (/d nimmt einen Ordner mit) stehen vor dem Programm
            int i = seg.Count > 1 && seg[1].Quoted ? 2 : 1;
            while (i < seg.Count && !seg[i].Quoted && seg[i].Text.StartsWith('/'))
                i += seg[i].Text.Equals("/d", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            if (i < seg.Count) Collect(seg[i..], workDir, pathVar, pathExt, list);
            return;
        }
        if (!quoted && BuiltIns.Contains(first)) return;

        list.Add(Resolve(first, workDir, pathVar, pathExt) is { } exe ? (exe, true) : (first, false));
        string name;
        try { name = Path.GetFileNameWithoutExtension(first); }
        catch (ArgumentException) { return; }
        if (!Interpreters.Contains(name)) return;
        // das Skript: erstes Argument, das eine vorhandene Datei ist (Schalter wie -File oder /c übersprungen)
        foreach (var (arg, argQuoted) in seg.Skip(1))
        {
            if (!argQuoted && (arg.StartsWith('/') || arg.StartsWith('-'))) continue;
            if (Full(arg, workDir) is { } script && File.Exists(script))
            {
                list.Add((script, true));
                break;
            }
        }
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
    /// und fallen weg. Quoted: das Wort stand (teils) in Anführungszeichen.
    /// </summary>
    internal static List<List<(string Text, bool Quoted)>> Segments(string command)
    {
        var segments = new List<List<(string, bool)>>();
        var tokens = new List<(string, bool)>();
        var sb = new StringBuilder();
        bool inQuote = false, quoted = false, any = false;
        foreach (char c in command)
        {
            if (c == '"')
            {
                inQuote = !inQuote;
                quoted = any = true;
            }
            else if (!inQuote && c is ' ' or '\t')
                EndToken();
            else if (!inQuote && c is '&' or '|' or '(' or ')' or '\r' or '\n')
                EndSegment();
            else
            {
                sb.Append(c);
                any = true;
            }
        }
        EndSegment();
        return segments;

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

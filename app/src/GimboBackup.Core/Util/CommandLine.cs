namespace GimboBackup.Core.Util;

public enum CliAction
{
    None,
    Help,
    /// <summary>Eine oder mehrere Aufgaben starten (Name oder Id).</summary>
    Run,
    /// <summary>Alle aktiven Aufgaben starten.</summary>
    RunAll,
    /// <summary>Aufgaben mit Zustand auflisten.</summary>
    List,
}

/// <summary>Ein Auftrag von der Befehlszeile oder aus der Aufgabenplanung.</summary>
public sealed record CliCommand
{
    public CliAction Action { get; init; }

    /// <summary>Namen oder Ids der Aufgaben.</summary>
    public List<string> Jobs { get; init; } = new();

    /// <summary>Auslöser für den Verlauf: schedule, logon, cli …</summary>
    public string Trigger { get; init; } = "cli";

    /// <summary>Nach getaner Arbeit beenden (nur, wenn dieser Start das Programm geöffnet hat).</summary>
    public bool Exit { get; init; }

    public string? Error { get; init; }
}

/// <summary>Liest Aufträge wie <c>gimbo-backup --run "System" --exit</c>, <c>--run-all</c>, <c>--list</c>.</summary>
public static class CommandLine
{
    /// <summary>Schalter des Programms selbst, die kein Auftrag sind (mit Anzahl folgender Werte).</summary>
    private static readonly Dictionary<string, int> Internal = new(StringComparer.OrdinalIgnoreCase)
    {
        ["--demo"] = 0, ["--tray"] = 0, ["-ToastActivated"] = 0, ["--restart"] = 0, ["--restart-neu"] = 0, ["--screenshots"] = 1, ["--lang"] = 1,
        // Hilfsskript von 1.0.3 nach einem Update über winget: still übergehen
        ["--nach-winget-update"] = 1,
    };

    public static bool IsHelp(string a) => a is "-h" or "-?" or "/?" or "/h" || a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a.Equals("--hilfe", StringComparison.OrdinalIgnoreCase);

    public static CliCommand Parse(IReadOnlyList<string> args)
    {
        var action = CliAction.None;
        var jobs = new List<string>();
        string trigger = "cli";
        bool exit = false;
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            if (IsHelp(a)) return new CliCommand { Action = CliAction.Help };
            if (Internal.TryGetValue(a, out int skip))
            {
                i += skip;
                continue;
            }
            switch (a.ToLowerInvariant())
            {
                case "--run" or "--start" or "--sichern":
                    action = CliAction.Run;
                    // alle folgenden Werte ohne „--“ sind Aufgaben
                    while (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        jobs.Add(args[++i]);
                    break;
                case "--run-all" or "--alle":
                    action = CliAction.RunAll;
                    break;
                case "--list" or "--liste":
                    action = CliAction.List;
                    break;
                case "--trigger":
                    if (i + 1 < args.Count) trigger = args[++i].ToLowerInvariant();
                    break;
                case "--exit" or "--beenden":
                    exit = true;
                    break;
                default:
                    return new CliCommand
                    {
                        Action = CliAction.Help,
                        Error = L.T($"Unbekannte Angabe: {a}", $"Unknown argument: {a}"),
                    };
            }
        }
        if (action == CliAction.Run && jobs.Count == 0)
            return new CliCommand { Action = CliAction.Help, Error = L.T("--run braucht den Namen einer Aufgabe.", "--run needs the name of a task.") };
        return new CliCommand { Action = action, Jobs = jobs, Trigger = trigger, Exit = exit };
    }

    /// <summary>Argumente für die Übergabe an ein schon laufendes Gimbo.</summary>
    public static string[] ForwardArgs(CliCommand cmd) => cmd.Action switch
    {
        CliAction.Run => ["--run", .. cmd.Jobs, "--trigger", cmd.Trigger],
        CliAction.RunAll => ["--run-all", "--trigger", cmd.Trigger],
        CliAction.List => ["--list"],
        _ => [],
    };

    public static string Help => L.T(
        """
        Gimbo Backup – Befehlszeile

          --run <Aufgabe> [<Aufgabe> …]   Aufgaben starten (Name oder Id)
          --run-all                       alle aktiven Aufgaben starten
          --list                          Aufgaben mit letztem Ergebnis auflisten
          --exit                          danach beenden (wenn Gimbo dafür gestartet wurde)
          --tray                          nur im Infobereich starten

        Beispiel:  gimbo-backup --run "System" --exit
        """,
        """
        Gimbo Backup – command line

          --run <task> [<task> …]   start tasks (name or id)
          --run-all                 start all enabled tasks
          --list                    list tasks with their last result
          --exit                    exit afterwards (if Gimbo was started for it)
          --tray                    start in the notification area only

        Example:  gimbo-backup --run "System" --exit
        """);
}

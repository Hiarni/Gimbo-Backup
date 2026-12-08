using GimboBackup.Core.Settings;
using GimboBackup.Core.Util;

namespace GimboBackup.App.Services;

public enum TrayPhase
{
    Ready,
    Starting,
    Running,
    Waiting,
    Paused,
}

/// <summary>Eine laufende Datei für Karte und Menü.</summary>
public sealed record TraySlot(string File, double Percent, bool Indeterminate, double Speed, string Fps, double EtaSeconds)
{
    /// <summary>Was gerade geschieht („Kopiert“), in welcher Farbe, mit welcher Datei, und die Zähler je Art.</summary>
    public string Activity { get; init; } = "";
    public Controls.UiTone ActivityTone { get; init; } = Controls.UiTone.Accent;
    public string Current { get; init; } = "";
    public string Tally { get; init; } = "";

    public string PercentText => Indeterminate ? "" : Math.Floor(Math.Clamp(Percent, 0, 100)).ToString("0", L.Culture) + "\u00A0%";

    /// <summary>„3,9× · 141 fps · noch 00:07:37“</summary>
    public string Detail
    {
        get
        {
            var parts = new List<string>();
            if (Speed > 0) parts.Add(Speed.ToString("N1", L.Culture) + "×");
            if (Fps.Length > 0) parts.Add(Fps);
            if (EtaSeconds >= 1 && !double.IsNaN(EtaSeconds)) parts.Add(L.T("noch ", "") + Fmt.Time(EtaSeconds) + L.T("", " left"));
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>Zähler eines Laufs für Karte, Hinweis und Hinweisbild.</summary>
public sealed record RunCounts(int Compressed, int Ok, int Skipped, int Errors, string Gain, bool Compress = true)
{
    public bool Any => Compressed + Ok + Skipped + Errors > 0;
    public bool HasGain => Gain.Length > 0 && Gain != "0 MB";
}

/// <summary>Momentaufnahme des Programms für Karte und Menü am Infobereich. Reine Daten, damit Karte, Menü und
/// Screenshot-Modus ohne laufenden Lauf (und ohne echte Einstellungen) gezeigt werden können.</summary>
public sealed record TrayState
{
    public TrayPhase Phase { get; init; }
    public string Stage { get; init; } = "";
    public bool AutoPaused { get; init; }

    /// <summary>Wegen Akkubetrieb pausiert: geht am Netz von selbst weiter (hat Vorrang vor <see cref="AutoPaused"/>).</summary>
    public bool BatteryPaused { get; init; }
    public string Profile { get; init; } = "";
    public double ListPercent { get; init; }
    public int Done { get; init; }
    public int Total { get; init; }

    /// <summary>Davon in der Warteschlange.</summary>
    public int Waiting { get; init; }
    public double? RemainingSeconds { get; init; }
    public IReadOnlyList<TraySlot> Slots { get; init; } = [];

    /// <summary>Zähler des laufenden oder letzten Laufs. Compress: Komprimieren (sonst z. B. Prüflauf, dann ohne „komprimiert“).</summary>
    public RunCounts Counts { get; init; } = new(0, 0, 0, 0, "");

    public string Status { get; init; } = "";
    public string LastRun { get; init; } = "";
    public string Update { get; init; } = "";
    public string OtherWork { get; init; } = "";

    // Menü
    public bool CanStart { get; init; }
    public bool CanPause { get; init; }

    /// <summary>Der Menüpunkt setzt fort statt zu pausieren (wie „Alle fortsetzen“ im Fenster).</summary>
    public bool PauseIsResume { get; init; }
    public bool CanStop { get; init; }
    public bool CanCancel { get; init; }
    public bool PauseOnUse { get; init; }
    public AfterRunAction AfterRun { get; init; }
    public IReadOnlyList<string> Profiles { get; init; } = [];
    public bool CanSwitchProfile { get; init; }
    public bool HasTarget { get; init; }

    public bool Active => Phase is not TrayPhase.Ready;

    /// <summary>Kopf-Abzeichen: „Kodieren · NVIDIA“, „Pausiert“, „Bereit“.</summary>
    public string PhaseText => Phase switch
    {
        TrayPhase.Paused => BatteryPaused ? L.T("Pausiert · Akkubetrieb", "Paused · on battery")
            : AutoPaused ? L.T("Pausiert · PC in Benutzung", "Paused · PC in use") : L.T("Pausiert", "Paused"),
        TrayPhase.Starting => L.T("Startet", "Starting"),
        TrayPhase.Waiting => L.T("Wartet", "Waiting"),
        TrayPhase.Running => (Stage.Length > 0 ? Stage : L.T("Läuft", "Running")) + (Profile.Length > 0 ? " · " + Profile : ""),
        _ => L.T("Bereit", "Ready"),
    };

    public string FilesText
    {
        get
        {
            int waiting = Math.Clamp(Waiting, 0, Total);
            int running = Math.Max(0, Total - waiting);
            var text = L.T($"{N(running)} {(running == 1 ? "Aufgabe läuft" : "Aufgaben laufen")}", $"{N(running)} {(running == 1 ? "task running" : "tasks running")}");
            return waiting > 0 ? text + " · " + L.T($"{N(waiting)} {(waiting == 1 ? "wartet" : "warten")}", $"{N(waiting)} queued") : text;
        }
    }

    public string RemainingText(DateTime now)
    {
        if (RemainingSeconds is not { } left || left <= 0 || double.IsNaN(left) || Phase == TrayPhase.Paused) return "";
        // Riesige Werte (Schätzung ganz am Anfang) ließen AddSeconds werfen: auf 99 Tage begrenzen.
        left = Math.Min(left, TrayEstimate.MaxSeconds);
        var end = now.AddSeconds(left);
        var at = Fmt.EndAt(now, end);
        return L.T($"noch ca. {Fmt.Time(left)} · fertig gegen {at}", $"about {Fmt.Time(left)} left · done around {at}");
    }

    public string MenuStatus => Phase switch
    {
        TrayPhase.Ready => L.T("Bereit", "Ready") + (Profile.Length > 0 ? " · " + Profile : ""),
        TrayPhase.Paused => L.T("Pausiert", "Paused"),
        TrayPhase.Starting => L.T("Startet …", "Starting …"),
        TrayPhase.Waiting => L.T("Wartet", "Waiting"),
        _ => (Stage.Length > 0 ? Stage : L.T("Läuft", "Running")) + (Total > 1 ? L.T($" · {N(Total)} Aufgaben", $" · {N(Total)} tasks") : ""),
    };

    private static string N(int n) => n.ToString("N0", Fmt.De);
}

/// <summary>Was Karte und Menü am Infobereich vom Programm brauchen. Das Programm liefert echte Daten,
/// der Screenshot-Modus Beispieldaten.</summary>
public interface ITrayHost
{
    TrayState State();
    void Open();
    void Start();
    void PauseResume();
    void StopAfterCurrent();
    void Cancel();
    void SetPauseOnUse(bool on);
    void SetAfterRun(AfterRunAction action);
    void SelectProfile(string name);
    void OpenTargetFolder();
    void OpenLog();
    void OpenConvert();
    void Exit();
}


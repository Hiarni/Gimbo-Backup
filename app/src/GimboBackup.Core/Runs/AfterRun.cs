using GimboBackup.Core.Settings;

namespace GimboBackup.Core.Runs;

/// <summary>Was nach dem letzten Lauf passiert („Danach“ in den Optionen bzw. einmalig im Infobereich).</summary>
public static class AfterRun
{
    /// <summary>Echtzeit, Leerlauf und „Laufwerk angeschlossen“ brauchen das laufende Programm: danach weder beenden noch ausschalten.</summary>
    public static bool KeepsAppRunning(string trigger) => trigger is "realtime" or "idle" or "drive";

    /// <summary>
    /// Die Aktion und, wenn ein gewähltes Ausschalten ausfällt, warum (für den Hinweis). busy: Grund, den PC anzulassen
    /// (Wiederherstellung läuft, PC benutzt), oder null; nur gefragt bei Energiesparen, Ruhezustand und Herunterfahren.
    /// </summary>
    public static (AfterRunAction Action, string? Skipped) Decide(AfterRunAction chosen, string trigger, bool ok, bool demo, Func<string?> busy)
    {
        if (demo || !ok || KeepsAppRunning(trigger)) return (AfterRunAction.Nothing, null);
        if (chosen is AfterRunAction.Nothing or AfterRunAction.CloseApp) return (chosen, null);
        return busy() is { } why ? (AfterRunAction.Nothing, why) : (chosen, null);
    }
}

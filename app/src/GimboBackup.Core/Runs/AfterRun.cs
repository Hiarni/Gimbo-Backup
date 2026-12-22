using GimboBackup.Core.Settings;

namespace GimboBackup.Core.Runs;

/// <summary>Was nach dem letzten Lauf passiert („Danach“ in den Optionen bzw. einmalig im Infobereich).</summary>
public static class AfterRun
{
    /// <summary>Echtzeit, Leerlauf und „Laufwerk angeschlossen“ brauchen das laufende Programm: danach weder beenden noch ausschalten.</summary>
    public static bool KeepsAppRunning(string trigger) => trigger is "realtime" or "idle" or "drive";

    /// <summary>Aktion und, wenn ein gewähltes Ausschalten ausfällt, warum; busy (Wiederherstellung läuft, PC benutzt) wird nur bei Energiesparen, Ruhezustand und Herunterfahren gefragt, ownWork (Gimbo arbeitet selbst noch) nur beim Beenden.</summary>
    public static (AfterRunAction Action, string? Skipped) Decide(AfterRunAction chosen, string trigger, bool ok, bool demo, Func<string?> busy, Func<string?> ownWork)
    {
        if (demo || !ok || KeepsAppRunning(trigger)) return (AfterRunAction.Nothing, null);
        if (chosen == AfterRunAction.Nothing) return (chosen, null);
        return (chosen == AfterRunAction.CloseApp ? ownWork() : busy()) is { } why ? (AfterRunAction.Nothing, why) : (chosen, null);
    }
}

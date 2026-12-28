namespace GimboBackup.Core.Runs;

/// <summary>Wann sich das Programm nach einem Lauf von selbst beendet: nur für den Lauf gestartet („--exit“, Aufgabenplanung) oder „Danach: Programm beenden“. Offene Hinweise halten es auf, ein geöffnetes Hauptfenster hebt es auf.</summary>
public sealed class ExitPlan
{
    /// <summary>Das Hauptfenster war schon zu sehen: ein nur für den Lauf gestartetes Programm bleibt dann.</summary>
    public bool WindowShown { get; private set; }

    /// <summary>Nur für den Lauf gestartet: beenden, sobald nichts mehr läuft.</summary>
    public bool WhenIdle { get; set; }

    /// <summary>„--exit“: auf Hinweise nur kurz warten, ein Skript wartet auf das Ende.</summary>
    public bool Soon { get; set; }

    /// <summary>„Danach: Programm beenden“, sobald der Hinweis zum Lauf gesehen ist.</summary>
    public bool AfterNotices { get; set; }

    public bool Pending => AfterNotices || WhenIdle && !WindowShown;

    public TimeSpan? NoticeLimit => Soon ? TimeSpan.FromSeconds(15) : null;

    /// <summary>Der Nutzer arbeitet wieder mit dem Programm: es darf ihm nicht zugehen.</summary>
    public void OnWindowShown()
    {
        WindowShown = true;
        AfterNotices = false;
    }

    /// <summary>busy: Lauf, Update, Dialog oder Beenden im Gang; ownWork: Wiederherstellen oder Rettungsstick; otherWindow: etwa ein Bericht; batteryWait: ein Termin wartet auf Netzstrom.</summary>
    public bool ShouldExit(bool busy, bool notices, bool ownWork, bool otherWindow, bool batteryWait)
    {
        if (busy || notices) return false;
        if (AfterNotices && ownWork) AfterNotices = false;
        return !otherWindow && (AfterNotices || WhenIdle && !WindowShown && !batteryWait);
    }
}

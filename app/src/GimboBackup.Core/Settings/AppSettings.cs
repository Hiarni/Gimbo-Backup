using System.Text.Json;
using System.Text.Json.Serialization;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Util;

// Die Einstellungen laufen nur in der App (nicht in der Rettungsumgebung): JSON per Reflection ist hier in Ordnung.
#pragma warning disable IL2026, IL3050, IL2055, IL2067, IL2070, IL2071, IL2072

namespace GimboBackup.Core.Settings;

public enum AfterRunAction
{
    Nothing,
    CloseApp,
    Sleep,
    Hibernate,
    Shutdown,
}

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

public sealed class AppSettings
{
    public UiLanguage Language { get; set; } = UiLanguage.Auto;

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    // ---------------- Start und Infobereich ----------------

    /// <summary>Mit Windows starten (Aufgabe in der Aufgabenplanung, damit keine UAC-Abfrage kommt). Standard an: nur dann
    /// laufen Echtzeit-Abgleich und „Laufwerk angeschlossen“.</summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>Beim Start mit Windows nur im Infobereich.</summary>
    public bool StartMinimized { get; set; } = true;

    /// <summary>Schließen-Knopf versteckt das Fenster im Infobereich statt das Programm zu beenden.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Symbol im Infobereich zeigen.</summary>
    public bool TrayIcon { get; set; } = true;

    /// <summary>Hinweise als Windows-Benachrichtigung (Ergebnis, Warnungen, Updates).</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>Benachrichtigungen nur bei Warnungen und Fehlern (erfolgreiche Läufe still).</summary>
    public bool NotifyOnlyProblems { get; set; }

    /// <summary>Zusätzlich aufs Handy: ntfy-Adresse (https://ntfy.sh/thema) oder ein anderer Dienst, der reinen Text per POST annimmt (Discord-Webhooks nicht, die brauchen JSON); leer = aus.</summary>
    public string PushUrl { get; set; } = "";

    // ---------------- Ablauf ----------------

    /// <summary>Automatische Läufe pausieren, solange jemand am PC arbeitet.</summary>
    public bool PauseWhenUserActive { get; set; }

    /// <summary>Automatische Läufe bei Spielen und Filmen im Vollbild pausieren.</summary>
    public bool PauseOnFullscreen { get; set; } = true;

    /// <summary>Im Akkubetrieb pausieren.</summary>
    public bool PauseOnBattery { get; set; } = true;

    /// <summary>Automatische Läufe mit niedriger Ein-/Ausgabe-Priorität (bremst andere Programme nicht).</summary>
    public bool BackgroundPriority { get; set; } = true;

    /// <summary>Auch von Hand gestartete Läufe schonend im Hintergrund.</summary>
    public bool BackgroundPriorityManual { get; set; }

    /// <summary>Aufgaben mit verschiedenen Zielen gleichzeitig laufen lassen (sonst nacheinander).</summary>
    public bool ParallelJobs { get; set; }

    public AfterRunAction After { get; set; } = AfterRunAction.Nothing;

    /// <summary>Warnen, wenn eine Aufgabe zu lange nicht erfolgreich lief (Tage je Aufgabe).</summary>
    public bool WarnStale { get; set; } = true;

    /// <summary>Verlauf nach so vielen Tagen von selbst löschen (0 = nie).</summary>
    public int HistoryKeepDays { get; set; } = 365;

    // ---------------- Berichte ----------------

    /// <summary>Nach jedem Lauf einen Bericht (HTML) speichern: was neu, ersetzt, verschoben, gelöscht wurde.</summary>
    public bool ReportAfterRun { get; set; } = true;

    /// <summary>Nur wenn der Lauf etwas geändert hat oder Probleme hatte (keine Berichte für „alles aktuell“).</summary>
    public bool ReportOnlyChanges { get; set; } = true;

    /// <summary>Bericht nach einem von Hand gestarteten Lauf gleich öffnen.</summary>
    public bool ReportOpenManual { get; set; }

    /// <summary>Berichte im eigenen Fenster von Gimbo Backup öffnen (Suche, Zoom, Drucken, PDF); aus: im Standardbrowser.</summary>
    public bool ReportInApp { get; set; } = true;

    /// <summary>Ordner für Berichte; leer = %APPDATA%\GimboBackup\reports (bis 1.1.6: Dokumente\Gimbo Backup\Berichte).</summary>
    public string? ReportFolder { get; set; }

    /// <summary>Berichte nach so vielen Tagen von selbst löschen (0 = nie).</summary>
    public int ReportKeepDays { get; set; } = 365;

    /// <summary>Im Lauf-Feld die aktuelle Datei mit Ziel zeigen.</summary>
    public bool ShowCurrentFile { get; set; } = true;

    // ---------------- Ausnahmen (zählen nicht als Fehler) ----------------

    /// <summary>Dateien in Benutzung oder gesperrt.</summary>
    public bool IgnoreInUse { get; set; }

    /// <summary>Zugriff verweigert.</summary>
    public bool IgnoreAccessDenied { get; set; }

    /// <summary>Dateien, die während des Laufs verschwinden oder sich ändern.</summary>
    public bool IgnoreChangedDuringRun { get; set; }

    /// <summary>Ordner, die sich beim Einlesen nicht lesen lassen.</summary>
    public bool IgnoreUnreadable { get; set; }

    /// <summary>Schattenkopie nicht möglich.</summary>
    public bool IgnoreShadowCopy { get; set; }

    /// <summary>Die eingestellten Ausnahmen zusammengefasst.</summary>
    [JsonIgnore]
    public Runs.ProblemKinds IgnoredProblems =>
        (IgnoreInUse ? Runs.ProblemKinds.InUse : 0)
        | (IgnoreAccessDenied ? Runs.ProblemKinds.AccessDenied : 0)
        | (IgnoreChangedDuringRun ? Runs.ProblemKinds.Vanished | Runs.ProblemKinds.ChangedDuringRun : 0)
        | (IgnoreUnreadable ? Runs.ProblemKinds.Unreadable : 0)
        | (IgnoreShadowCopy ? Runs.ProblemKinds.ShadowCopy : 0);

    // ---------------- Update ----------------

    public bool UpdateCheck { get; set; } = true;

    public bool AutoUpdate { get; set; }

    public DateTime LastUpdateCheck { get; set; }

    /// <summary>Für diese Version hat Windows die Programmsymbole schon neu geladen (siehe IconCache).</summary>
    public string? IconsRefreshedFor { get; set; }

    // ---------------- Rettung ----------------

    /// <summary>Eintrag „Gimbo Backup Rettung“ im Startmenü von Windows (Bootmenü) eingerichtet.</summary>
    public bool RescueBootEntry { get; set; }

    /// <summary>Wann das Rettungsmedium zuletzt erstellt wurde (Hinweis, wenn Windows seitdem groß aktualisiert wurde).</summary>
    public DateTime RescueCreated { get; set; }

    /// <summary>Stand der Windows-Wiederherstellungsumgebung beim Erstellen des Sticks (Größe und Zeit), um eine Erneuerung zu erkennen.</summary>
    public string? RescueSource { get; set; }

    /// <summary>Kennung des Rettungswerkzeugs auf dem zuletzt erstellten Stick (SHA-256), um ein neueres Werkzeug zu erkennen.</summary>
    public string? RescueStickTool { get; set; }

    /// <summary>Kennung des Rettungswerkzeugs im Starteintrag (SHA-256); weicht sie ab, sollte der Eintrag neu gebaut werden.</summary>
    public string? RescueBootTool { get; set; }

    // ---------------- Fenster ----------------

    public Guid? LastJob { get; set; }

    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1380;
    public double WindowHeight { get; set; } = 880;
    public bool WindowMaximized { get; set; }

    /// <summary>Unsinnige Werte (Handeingabe, alte Versionen) auf einen gültigen Bereich bringen.</summary>
    public void Normalize()
    {
        HistoryKeepDays = Math.Clamp(HistoryKeepDays, 0, 3650);
        ReportKeepDays = Math.Clamp(ReportKeepDays, 0, 3650);
        if (!Enum.IsDefined(Language)) Language = UiLanguage.Auto;
        if (!Enum.IsDefined(Theme)) Theme = ThemeChoice.System;
        if (!Enum.IsDefined(After)) After = AfterRunAction.Nothing;
        PushUrl ??= "";
    }

    // ---------------- Laden und Speichern ----------------

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        // Handbearbeitung: ein Komma am Ende oder ein Kommentar macht die Datei nicht unlesbar
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        // Unbekannte Enum-Namen (etwa aus einer neueren Version nach einem Downgrade) verwerfen nicht die ganze Datei
        Converters = { new TolerantEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>Speichern aus mehreren Threads nicht ineinander laufen lassen (gemeinsame .tmp-Datei).</summary>
    private static readonly object SaveLock = new();

    /// <summary>
    /// Neustart: nach dem Freigeben der Einzelinstanz hat die neue Version Einstellungen und Aufgaben gelesen. Das alte Programm
    /// speichert dann nichts mehr (auch keine Aufgaben), sonst überschriebe es ihren Stand.
    /// </summary>
    public static volatile bool SavingPaused;

    /// <summary>
    /// Einstellungen, Verlauf, Protokolle, Stände und Arbeitsordner: im geschützten Ordner des Kontos unter ProgramData (beim Start
    /// abgesichert). %APPDATA% kann ein Programm ohne Adminrechte umbenennen und mit Verknüpfungen neu anlegen.
    /// </summary>
    public static string Folder => Jobs.JobStore.UserFolder;

    /// <summary>Ort bis 1.1.16; nur noch zum einmaligen Übernehmen.</summary>
    public static string LegacyFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GimboBackup");

    public static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>
    /// Einmalig, solange es hier noch keine Einstellungen gibt: Einstellungen und Verlauf (samt .bak) aus <paramref name="oldFolder"/>
    /// kopieren, nie einer Verknüpfung folgend. Protokolle, Zwei-Wege-Stände und Arbeitsordner bleiben dort: ohne Stand vereinigt
    /// der erste Zwei-Wege-Lauf nur und löscht nichts. Der Inhalt wird beim Laden wie jede Datei geprüft.
    /// </summary>
    public static void MigrateFrom(string oldFolder, string newFolder)
    {
        try
        {
            // GetAttributes statt Directory.Exists: ein Fehler (etwa 448, Junction eines normalen Kontos) landet so in der Debug-Ausgabe
            if (File.Exists(Path.Combine(newFolder, "settings.json"))
                || (File.GetAttributes(oldFolder) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory) return;
            // settings.json zuletzt: scheitert vorher etwas, versucht es der nächste Start noch einmal
            foreach (var name in new[] { "history.json", "history.json.bak", "settings.json.bak", "settings.json" })
            {
                string from = Path.Combine(oldFolder, name), to = Path.Combine(newFolder, name);
                if (File.Exists(from) && !File.Exists(to) && (File.GetAttributes(from) & FileAttributes.ReparsePoint) == 0) File.Copy(from, to);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // dann mit Standardwerten weiter; die alten Dateien bleiben liegen
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    /// <summary>Für Tests und Screenshots: anderer Speicherort.</summary>
    public static string? OverridePath { get; set; }

    private static string Target => OverridePath ?? FilePath;

    /// <summary>Die Datei war da, ließ sich aber nicht lesen (auch die Sicherung nicht): dann nichts an Windows-Aufgaben ändern.</summary>
    [JsonIgnore]
    public bool LoadFailed { get; private set; }

    /// <summary>Die Einstellungsdatei war unlesbar und wurde hierhin weggesichert (null: alles in Ordnung).
    /// Damit kann die Oberfläche einmal darauf hinweisen, dass Einstellungen zurückgesetzt oder aus der Sicherung geholt wurden.</summary>
    [JsonIgnore]
    public string? BrokenCopy { get; private set; }

    /// <summary>Die Einstellungen kamen aus der Sicherung (.bak), weil die eigentliche Datei unlesbar war.</summary>
    [JsonIgnore]
    public bool RestoredFromBackup { get; private set; }

    /// <summary>Die Zieldatei war beim Laden unlesbar: beim nächsten Speichern nicht über die (gute) Sicherung kopieren.</summary>
    private bool _targetUnreadable;

    /// <summary>Eine unlesbare Datei ließ sich nicht wegsichern: die Sicherung in dieser Sitzung gar nicht anfassen.</summary>
    private bool _keepBackup;

    public static AppSettings Load()
    {
        string? broken = null;
        bool targetUnreadable = false, copyFailed = false;
        foreach (var file in new[] { Target, Target + ".bak" })
        {
            if (!File.Exists(file)) continue;
            try
            {
                if (JsonSerializer.Deserialize<AppSettings>(SafeFile.ReadShared(file), Json) is { } s)
                {
                    s.Normalize();
                    s._targetUnreadable = targetUnreadable;
                    s._keepBackup = copyFailed;
                    s.RestoredFromBackup = targetUnreadable;
                    s.BrokenCopy = broken;
                    return s;
                }
            }
            catch
            {
                // kaputte Datei: unten wegsichern und die Sicherung versuchen
            }
            // unlesbar (Ausnahme oder "null"): einmal wegsichern, damit sie beim Speichern nicht verloren geht
            var copy = SaveBrokenCopy(file);
            copyFailed |= copy is null;
            if (file == Target)
            {
                targetUnreadable = true;
                broken = copy;
            }
            else
            {
                broken ??= copy;
            }
        }
        return new AppSettings
        {
            LoadFailed = File.Exists(Target),
            _targetUnreadable = targetUnreadable,
            _keepBackup = copyFailed,
            BrokenCopy = broken,
        };
    }

    /// <summary>Kopiert eine unlesbare Datei nach "&lt;Datei&gt;.defekt-&lt;Zeitstempel&gt;", außer es gibt schon eine Kopie mit gleichem Inhalt.</summary>
    private static string? SaveBrokenCopy(string file)
    {
        try
        {
            var bytes = File.ReadAllBytes(file);
            var dir = Path.GetDirectoryName(Path.GetFullPath(file))!;
            var name = Path.GetFileName(file);
            foreach (var old in Directory.EnumerateFiles(dir, name + ".defekt-*"))
            {
                try
                {
                    if (File.ReadAllBytes(old).AsSpan().SequenceEqual(bytes)) return old;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            var copy = Path.Combine(dir, $"{name}.defekt-{DateTime.Now:yyyyMMdd-HHmmss}");
            File.WriteAllBytes(copy, bytes);
            return copy;
        }
        catch
        {
            // nicht lesbar oder nicht beschreibbar: die Sicherung wird beim Speichern trotzdem geschont
            return null;
        }
    }

    public void Save()
    {
        if (SavingPaused) return;
        lock (SaveLock)
        {
            Normalize();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(Target))!);
                string tmp = Target + ".tmp";
                string bak = Target + ".bak";
                // Durchschreiben: nach einem Stromausfall kurz nach dem Speichern stünde sonst eine Datei voller Nullbytes da
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(fs, this, Json);
                    fs.Flush(true);
                }
                if (File.Exists(Target) && !_targetUnreadable && !_keepBackup)
                {
                    try
                    {
                        // letzte gute Fassung als Sicherung behalten: umbenennen statt kopieren, die alte Datei ist längst auf der Platte
                        File.Replace(tmp, Target, bak, ignoreMetadataErrors: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // z. B. gesperrte oder schreibgeschützte Sicherung: wie früher kopieren und ersetzen
                        if (File.Exists(Target))
                        {
                            try { File.Copy(Target, bak, true); }
                            catch (Exception cx) when (cx is IOException or UnauthorizedAccessException) { }
                        }
                        File.Move(tmp, Target, true);
                    }
                }
                else
                {
                    // Zieldatei fehlt oder war unlesbar: die (gute) Sicherung nicht mit der kaputten Datei überschreiben.
                    // Danach ist die Zieldatei gut, und das Original liegt als .defekt-Kopie daneben.
                    // War sie beim Laden nur länger gesperrt, fehlt die Kopie noch: jetzt nachholen, sonst geht sie verloren
                    if (_targetUnreadable && BrokenCopy == null && File.Exists(Target)) BrokenCopy = SaveBrokenCopy(Target);
                    File.Move(tmp, Target, true);
                }
                LoadFailed = false;
                _targetUnreadable = false;
            }
            catch
            {
                // Einstellungen sind nicht kritisch
            }
        }
    }
}

/// <summary>
/// Liest Enums als Namen wie <see cref="JsonStringEnumConverter"/>, wirft bei unbekannten Namen aber nicht: dann kommt ein
/// nicht definierter Wert heraus, den <see cref="AppSettings.Normalize"/> auf den Standard setzt bzw. verwirft.
/// So macht ein einzelner neuer Wert (etwa nach einem Downgrade) nicht die ganze Datei unlesbar.
/// </summary>
internal sealed class TolerantEnumConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert))!;

    private sealed class Converter<T> : JsonConverter<T> where T : struct, Enum
    {
        /// <summary>Kein Enum der Einstellungen nutzt diesen Wert: steht für „unbekannt“.</summary>
        private static readonly T Unknown = (T)Enum.ToObject(typeof(T), int.MinValue);

        public override bool HandleNull => true;

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    return Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var v) ? v : Unknown;
                case JsonTokenType.Number:
                    return reader.TryGetInt32(out var n) ? (T)Enum.ToObject(typeof(T), n) : Unknown;
                default:
                    reader.Skip();
                    return Unknown;
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (Enum.IsDefined(value)) writer.WriteStringValue(value.ToString());
            else writer.WriteNumberValue(Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}

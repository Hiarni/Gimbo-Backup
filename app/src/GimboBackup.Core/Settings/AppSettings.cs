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
    Warm,
}

public sealed class AppSettings
{
    public UiLanguage Language { get; set; } = UiLanguage.Auto;

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>Seitenleiste mit Namen unter den Symbolen; aus: schmal, nur Symbole.</summary>
    public bool SidebarLabels { get; set; } = true;

    /// <summary>Standard an: nur dann laufen Echtzeit-Abgleich und „Laufwerk angeschlossen“.</summary>
    public bool StartWithWindows { get; set; } = true;

    public bool StartMinimized { get; set; } = true;

    public bool CloseToTray { get; set; } = true;

    public bool TrayIcon { get; set; } = true;

    public bool Notifications { get; set; } = true;

    public bool NotifyOnlyProblems { get; set; }

    /// <summary>ntfy-Adresse oder ein Dienst, der reinen Text per POST annimmt (Discord-Webhooks nicht, die brauchen JSON); leer = aus.</summary>
    public string PushUrl { get; set; } = "";

    public bool PauseWhenUserActive { get; set; }

    public bool PauseOnFullscreen { get; set; } = true;

    public bool PauseOnBattery { get; set; } = true;

    public bool BackgroundPriority { get; set; } = true;

    public bool BackgroundPriorityManual { get; set; }

    public bool ParallelJobs { get; set; }

    public AfterRunAction After { get; set; } = AfterRunAction.Nothing;

    public bool WarnStale { get; set; } = true;

    /// <summary>0 = nie.</summary>
    public int HistoryKeepDays { get; set; } = 365;

    public bool ReportAfterRun { get; set; } = true;

    public bool ReportOnlyChanges { get; set; } = true;

    public bool ReportOpenManual { get; set; }

    public bool ReportInApp { get; set; } = true;

    /// <summary>Leer = „reports“ im Datenordner (ProgramData\GimboBackup\SID des Kontos).</summary>
    public string? ReportFolder { get; set; }

    /// <summary>0 = nie.</summary>
    public int ReportKeepDays { get; set; } = 365;

    public bool ShowCurrentFile { get; set; } = true;

    public bool IgnoreInUse { get; set; }

    public bool IgnoreAccessDenied { get; set; }

    public bool IgnoreChangedDuringRun { get; set; }

    public bool IgnoreUnreadable { get; set; }

    public bool IgnoreShadowCopy { get; set; }

    [JsonIgnore]
    public Runs.ProblemKinds IgnoredProblems =>
        (IgnoreInUse ? Runs.ProblemKinds.InUse : 0)
        | (IgnoreAccessDenied ? Runs.ProblemKinds.AccessDenied : 0)
        | (IgnoreChangedDuringRun ? Runs.ProblemKinds.Vanished | Runs.ProblemKinds.ChangedDuringRun : 0)
        | (IgnoreUnreadable ? Runs.ProblemKinds.Unreadable : 0)
        | (IgnoreShadowCopy ? Runs.ProblemKinds.ShadowCopy : 0);

    /// <summary>Ordner, die kein Ordner-Abgleich anfasst (vollständige Pfade, samt Unterordnern).</summary>
    public List<string> ExcludedFolders { get; set; } = new();

    /// <summary>Volume-IDs je ausgelassenem Ordner auf Wechseldatenträgern: ihr Buchstabe kann sich ändern, und zwei Sticks können denselben Pfad haben.</summary>
    public Dictionary<string, List<string>> ExcludedFolderVolumes { get; set; } = new();

    public void AddExcludedFolders(IEnumerable<string> folders, Func<string, string?> volumeId)
    {
        foreach (var f in Sync.FolderExclusions.Clean(folders))
        {
            ExcludedFolders.Add(f);
            if (volumeId(f) is not { Length: > 0 } id) continue;
            if (VolumesOf(f) is not { } ids) ExcludedFolderVolumes[f] = ids = [];
            if (!ids.Contains(id, StringComparer.OrdinalIgnoreCase)) ids.Add(id);
        }
        CleanExcludedFolders();
    }

    public void RemoveExcludedFolder(string? folder)
    {
        ExcludedFolders.RemoveAll(f => f == folder);
        CleanExcludedFolders();
    }

    /// <summary>Ausgelassene Ordner am jetzigen Ort; <paramref name="resolve"/> rechnet Pfad und Volume-ID auf den jetzigen Buchstaben um.</summary>
    public List<string> ExcludedFoldersNow(Func<string, string?, string> resolve) =>
        ExcludedFolders.SelectMany(f => VolumesOf(f) is { } ids ? ids.Select(id => resolve(f, id)) : [f]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private List<string>? VolumesOf(string folder) => ExcludedFolderVolumes.FirstOrDefault(v => v.Key.Equals(folder, StringComparison.OrdinalIgnoreCase)).Value;

    private void CleanExcludedFolders()
    {
        ExcludedFolders = Sync.FolderExclusions.Clean(ExcludedFolders);
        ExcludedFolderVolumes = (ExcludedFolderVolumes ?? []).Where(v => v.Value is { Count: > 0 } && ExcludedFolders.Contains(v.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(v => v.Key, v => v.Value);
    }

    public bool UpdateCheck { get; set; } = true;

    public bool AutoUpdate { get; set; }

    public DateTime LastUpdateCheck { get; set; }

    /// <summary>Für diese Version hat Windows die Programmsymbole schon neu geladen (siehe IconCache).</summary>
    public string? IconsRefreshedFor { get; set; }

    public bool RescueBootEntry { get; set; }

    /// <summary>Für den Hinweis, wenn Windows seitdem groß aktualisiert wurde.</summary>
    public DateTime RescueCreated { get; set; }

    /// <summary>Größe und Zeit der Windows-Wiederherstellungsumgebung beim Erstellen des Sticks, um eine Erneuerung zu erkennen.</summary>
    public string? RescueSource { get; set; }

    /// <summary>SHA-256 des Rettungswerkzeugs auf dem zuletzt erstellten Stick, um ein neueres zu erkennen.</summary>
    public string? RescueStickTool { get; set; }

    /// <summary>SHA-256 des Rettungswerkzeugs im Starteintrag; weicht es ab, den Eintrag neu bauen.</summary>
    public string? RescueBootTool { get; set; }

    public Guid? LastJob { get; set; }

    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1380;
    public double WindowHeight { get; set; } = 880;
    public bool WindowMaximized { get; set; }

    public void Normalize()
    {
        HistoryKeepDays = Math.Clamp(HistoryKeepDays, 0, 3650);
        ReportKeepDays = Math.Clamp(ReportKeepDays, 0, 3650);
        if (!Enum.IsDefined(Language)) Language = UiLanguage.Auto;
        if (!Enum.IsDefined(Theme)) Theme = ThemeChoice.System;
        if (!Enum.IsDefined(After)) After = AfterRunAction.Nothing;
        PushUrl ??= "";
        CleanExcludedFolders();
    }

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

    /// <summary>Nach einem Neustart hat die neue Version schon gelesen: das alte Programm speichert nichts mehr, sonst überschriebe es ihren Stand.</summary>
    public static volatile bool SavingPaused;

    /// <summary>Geschützter Ordner des Kontos: %APPDATA% kann ein Programm ohne Adminrechte umbenennen und mit Verknüpfungen neu anlegen.</summary>
    public static string Folder => Jobs.JobStore.UserFolder;

    /// <summary>Alter Ort, nur zum einmaligen Übernehmen.</summary>
    public static string LegacyFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GimboBackup");

    public static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>Einmalig, nie einer Verknüpfung folgend; Zwei-Wege-Stände bleiben dort (ohne Stand vereinigt der erste Lauf nur und löscht nichts).</summary>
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
                if (!File.Exists(from) || File.Exists(to) || (File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0) continue;
                if (!name.StartsWith("settings", StringComparison.Ordinal)) File.Copy(from, to);
                else if (Sanitized(File.ReadAllText(from)) is { } text) File.WriteAllText(to, text);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // dann mit Standardwerten weiter; die alten Dateien bleiben liegen
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    /// <summary>Der alte Ordner ist für jedes Programm des Kontos beschreibbar: nichts übernehmen, das Ergebnisse umleitet, Fehler verschweigt
    /// oder Updates abschaltet. null, wenn die Datei nicht lesbar ist (dann gelten die Standardwerte).</summary>
    internal static string? Sanitized(string json)
    {
        AppSettings? s;
        try { s = JsonSerializer.Deserialize<AppSettings>(json, Json); }
        catch (JsonException) { return null; }
        if (s == null) return null;
        var d = new AppSettings();
        s.PushUrl = d.PushUrl;
        s.ReportFolder = d.ReportFolder;
        s.UpdateCheck = d.UpdateCheck;
        s.LastUpdateCheck = d.LastUpdateCheck; // ein Datum in der Zukunft schaltete die Update-Suche still ab
        s.WarnStale = d.WarnStale;
        s.Notifications = d.Notifications;
        s.IgnoreInUse = d.IgnoreInUse;
        s.IgnoreAccessDenied = d.IgnoreAccessDenied;
        s.IgnoreChangedDuringRun = d.IgnoreChangedDuringRun;
        s.IgnoreUnreadable = d.IgnoreUnreadable;
        s.IgnoreShadowCopy = d.IgnoreShadowCopy;
        return JsonSerializer.Serialize(s, Json);
    }

    /// <summary>Für Tests und Screenshots: anderer Speicherort.</summary>
    public static string? OverridePath { get; set; }

    private static string Target => OverridePath ?? FilePath;

    /// <summary>Datei da, aber unlesbar (auch die Sicherung): dann nichts an Windows-Aufgaben ändern.</summary>
    [JsonIgnore]
    public bool LoadFailed { get; private set; }

    /// <summary>Wohin die unlesbare Datei weggesichert wurde (null: alles in Ordnung), für einen einmaligen Hinweis.</summary>
    [JsonIgnore]
    public string? BrokenCopy { get; private set; }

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
                        // z. B. gesperrte oder schreibgeschützte Sicherung: kopieren und ersetzen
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
                    // Zieldatei fehlte oder war unlesbar: die gute Sicherung nicht mit der kaputten überschreiben; war sie beim Laden nur gesperrt, die .defekt-Kopie jetzt nachholen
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

/// <summary>Wirft bei unbekannten Enum-Namen nicht, sondern liefert einen undefinierten Wert, den Normalize auf den Standard setzt: so macht ein neuer Wert nicht die ganze Datei unlesbar.</summary>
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

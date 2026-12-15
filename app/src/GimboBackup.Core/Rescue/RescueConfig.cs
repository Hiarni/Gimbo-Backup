using System.Text.Json;
using System.Text.Json.Serialization;

namespace GimboBackup.Core.Rescue;

/// <summary>
/// Was das Rettungswerkzeug beim Start wissen soll: Sprache und wo die Sicherungsspeicher dieses PCs liegen. Liegt als
/// <c>\Gimbo\rescue.json</c> in der Rettungsumgebung. Laufwerksbuchstaben sind dort andere, darum zählt die Seriennummer des Volumes.
/// </summary>
public sealed class RescueConfig
{
    public int Format { get; set; } = 1;

    public string AppVersion { get; set; } = "";

    public DateTime Created { get; set; }

    /// <summary>„de“ oder „en“.</summary>
    public string Language { get; set; } = "de";

    /// <summary>Name des PCs, für den die Rettung gebaut wurde.</summary>
    public string Machine { get; set; } = "";

    /// <summary>Zeitzone des PCs (die Rettungsumgebung kennt sie nicht und zeigt Zeiten sonst verschoben).</summary>
    public string TimeZone { get; set; } = "";

    /// <summary>
    /// Tastaturbelegung des PCs (KLID wie „00000407“). Die Rettung ersetzt das Wiederherstellungsmenü samt dessen Belegungs-Auswahl,
    /// Kennwörter und Pfade würden sonst mit der Belegung von WinRE getippt. Leer (ältere Rettungen) = nichts ändern.
    /// </summary>
    public string KeyboardLayout { get; set; } = "";

    public List<RescueStoreHint> Stores { get; set; } = new();

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, RescueJson.Default.RescueConfig);

    public static RescueConfig? FromJson(byte[] data)
    {
        try { return JsonSerializer.Deserialize(data, RescueJson.Default.RescueConfig); }
        catch (JsonException) { return null; }
    }

    /// <summary>Argument für „wpeutil SetKeyboardLayout“ (Sprache:KLID, „0407:00000407“); null, wenn die Kennung fehlt oder ungültig ist.</summary>
    public static string? KeyboardArgument(string? klid) =>
        klid is { Length: 8 } && klid.All(char.IsAsciiHexDigit) ? klid[4..] + ":" + klid : null;
}

/// <summary>Ein bekannter Sicherungsspeicher (Abbild-Aufgabe).</summary>
public sealed class RescueStoreHint
{
    public string JobName { get; set; } = "";

    /// <summary>Pfad wie auf dem PC („E:\Gimbo Backup\Windows-System“ oder „\\nas\sicherung\…“).</summary>
    public string Path { get; set; } = "";

    /// <summary>Seriennummer des Volumes, auf dem der Speicher liegt (0 = Netzwerk oder unbekannt).</summary>
    public uint VolumeSerial { get; set; }

    public string VolumeLabel { get; set; } = "";

    /// <summary>Pfad innerhalb des Volumes ohne Laufwerk („Gimbo Backup\Windows-System“).</summary>
    public string RelativePath { get; set; } = "";

    public bool Encrypted { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(RescueConfig))]
[JsonSerializable(typeof(RescueBuildStamp))]
public partial class RescueJson : JsonSerializerContext;

/// <summary>Merkzettel zu einem gebauten Rettungs-Abbild: aus welcher Quelle, mit welchem Werkzeug. Gleich = nicht neu bauen.</summary>
public sealed class RescueBuildStamp
{
    public long SourceSize { get; set; }

    public DateTime SourceTime { get; set; }

    public string ToolHash { get; set; } = "";

    public string ConfigHash { get; set; } = "";

    /// <summary>Pfad von winload im Abbild (für den Starteintrag), z. B. „\Windows\System32\winload.efi“.</summary>
    public string WinloadEfi { get; set; } = "";

    public string WinloadExe { get; set; } = "";
}

/// <summary>Feste Namen in und um die Rettungsumgebung.</summary>
public static class RescueNames
{
    /// <summary>Ordner im Abbild (X:\Gimbo).</summary>
    public const string ImageFolder = "Gimbo";

    public const string ToolExe = "GimboRescue.exe";

    public const string ConfigFile = "rescue.json";

    /// <summary>Ordner auf dem Laufwerk für den Starteintrag (versteckt).</summary>
    public const string BootFolder = "GimboRescue";

    /// <summary>Volume-Bezeichnung des Rettungssticks (FAT32: höchstens 11 Zeichen).</summary>
    public const string StickLabel = "GIMBORESCUE";

    /// <summary>Kennungen im Startmenü von Windows (BCD): fest, damit Gimbo seinen Eintrag sicher wiederfindet.</summary>
    public const string BootEntryId = "{6b7e2a51-3c9d-4f1e-9a62-0d4c8e5f7b13}";

    public const string RamdiskOptionsId = "{6b7e2a52-3c9d-4f1e-9a62-0d4c8e5f7b13}";

    public static string EntryName => Util.L.T("Gimbo Backup Rettung", "Gimbo Backup Rescue");
}

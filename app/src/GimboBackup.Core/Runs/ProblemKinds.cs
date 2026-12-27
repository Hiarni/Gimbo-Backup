using System.ComponentModel;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Runs;

/// <summary>Erwartbare Probleme, die als Ausnahme einstellbar sind: weiter in Bericht und Protokoll, aber nicht als Fehler.</summary>
[Flags]
public enum ProblemKinds
{
    None = 0,
    /// <summary>Datei in Benutzung oder gesperrt (ein anderes Programm hält sie offen).</summary>
    InUse = 1,
    AccessDenied = 2,
    /// <summary>Datei während des Laufs verschwunden (gelöscht oder umbenannt).</summary>
    Vanished = 4,
    /// <summary>Datei während des Laufs geändert (übersprungen, folgt beim nächsten Lauf).</summary>
    ChangedDuringRun = 8,
    /// <summary>Ordner beim Einlesen nicht lesbar.</summary>
    Unreadable = 16,
    /// <summary>Schattenkopie (für gesperrte Dateien) nicht möglich.</summary>
    ShadowCopy = 32,
}

/// <summary>Einordnung von Fehlern in <see cref="ProblemKinds"/> und Texte dazu.</summary>
public static class Problems
{
    /// <summary>Win32-Fehlercode in einer Ausnahme (0 = keiner bekannt).</summary>
    public static int CodeOf(Exception ex) => ex switch
    {
        CodedIOException c => c.Code,
        Win32Exception w => w.NativeErrorCode,
        UnauthorizedAccessException => 5,
        FileNotFoundException => 2,
        DirectoryNotFoundException => 3,
        // .NET kennt nicht jeden Win32-Fehler (etwa 448) und liefert dann nur ein IOException mit HRESULT 0x8007xxxx
        IOException { HResult: var h } when (h & 0xFFFF0000) == 0x80070000 => h & 0xFFFF,
        _ => 0,
    };

    /// <summary>Fehler, die auf ein abgezogenes Laufwerk oder ein getrenntes NAS hindeuten.</summary>
    internal static bool DeviceMayBeGone(int code) => code is
        2 or 3          // nicht gefunden: so meldet sich ein abgezogenes USB-Laufwerk
        or 21 or 55 or 433 or 1006 or 1117 or 1167            // nicht bereit, Gerät fehlt oder antwortet nicht
        or 51 or 53 or 54 or 59 or 64 or 65 or 67 or 121 or 1231 or 1232 or 1236; // Netz oder Freigabe weg

    /// <summary>Anhang an Meldungen zu <see cref="RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT"/> (Junction eines normalen Kontos).</summary>
    public static string UntrustedMountHint => L.T(
        " – führt über eine Verknüpfung (Junction, symbolischer Link), die nicht von einem Administrator angelegt wurde: bitte den echten Ordner angeben oder die Verknüpfung in einer Eingabeaufforderung als Administrator neu anlegen",
        " – leads through a link (junction, symbolic link) that was not created by an administrator: please enter the real folder or recreate the link in a command prompt run as administrator");

    /// <summary>Meldung einer Ausnahme, bei Fehler 448 mit Erklärung.</summary>
    public static string Explain(Exception ex) =>
        ex.Message + (CodeOf(ex) == RedirectionGuard.ERROR_UNTRUSTED_MOUNT_POINT ? UntrustedMountHint : "");

    /// <summary>Art eines Fehlers; None = gewöhnlicher Fehler (zählt immer).</summary>
    public static ProblemKinds Classify(Exception ex) => CodeOf(ex) switch
    {
        32 or 33 => ProblemKinds.InUse,          // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        5 or 1920 or 1921 => ProblemKinds.AccessDenied, // ERROR_ACCESS_DENIED, ERROR_CANT_ACCESS_FILE, ERROR_CANT_RESOLVE_FILENAME
        2 or 3 => ProblemKinds.Vanished,         // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND
        _ => ProblemKinds.None,
    };

    public static string Name(ProblemKinds k) => k switch
    {
        ProblemKinds.InUse => L.T("Datei in Benutzung", "File in use"),
        ProblemKinds.AccessDenied => L.T("Zugriff verweigert", "Access denied"),
        ProblemKinds.Vanished => L.T("Während des Laufs verschwunden", "Disappeared during the run"),
        ProblemKinds.ChangedDuringRun => L.T("Während des Laufs geändert", "Changed during the run"),
        ProblemKinds.Unreadable => L.T("Ordner nicht lesbar", "Folder not readable"),
        ProblemKinds.ShadowCopy => L.T("Schattenkopie nicht möglich", "Shadow copy not possible"),
        _ => L.T("Fehler", "Error"),
    };
}

/// <summary>Ein-/Ausgabefehler mit Win32-Code (damit er sich als Ausnahme einordnen lässt).</summary>
public sealed class CodedIOException(int code, string message) : IOException(message)
{
    public int Code { get; } = code;
}

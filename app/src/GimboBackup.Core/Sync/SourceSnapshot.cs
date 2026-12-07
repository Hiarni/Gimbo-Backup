using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Sync;

/// <summary>
/// Momentaufnahme einer Quelle (z. B. Volumeschattenkopie), über die gesperrte Dateien (Outlook, Datenbanken) gelesen werden.
/// Lebt bis zum Ende des Laufs.
/// </summary>
public interface ISourceSnapshot : IDisposable
{
    /// <summary>Pfad der Datei in der Momentaufnahme (null = nicht enthalten).</summary>
    string? Map(string originalFullPath);
}

/// <summary>
/// Liefert bei Bedarf eine Momentaufnahme für eine Quelle. Der Abgleich fragt erst, wenn eine Datei gesperrt ist, und je
/// Quell-Wurzel höchstens einmal pro Lauf. Die echte Anbindung (VSS) wird von außen eingesetzt.
/// </summary>
public interface ISourceSnapshotProvider
{
    /// <summary>Momentaufnahme für den Ordner (bzw. sein Laufwerk) anlegen; null, wenn nicht möglich.</summary>
    ISourceSnapshot? CreateSnapshot(string sourceRoot, IRunLog? log, CancellationToken ct);
}

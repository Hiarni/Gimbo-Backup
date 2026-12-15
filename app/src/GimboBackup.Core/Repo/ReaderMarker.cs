using System.Text.Json;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>
/// Lesemarke: Solange ein Vorgang Stände liest (Wiederherstellen, Durchsuchen, Prüfen), liegt unter „locks\readers“ eine
/// offen gehaltene Datei (nur Lesen geteilt, DeleteOnClose). Aufräumen und Aufbewahrung lassen dann alles stehen, was ein
/// Leser noch brauchen könnte, und holen es beim nächsten Mal nach. Endet der Prozess, verschwindet die Datei von selbst;
/// bleibt sie nach einem Stromausfall liegen, lässt sie sich löschen und gilt damit als verwaist. Das Löschen scheitert nur,
/// solange irgendwer (auch ein anderer Rechner über die Freigabe) sie offen hält.
/// Ältere Versionen kennen den Ordner nicht und lassen ihn in Ruhe.
/// </summary>
internal sealed class ReaderMarker : IDisposable
{
    private readonly FileStream _fs;
    private int _disposed;

    private ReaderMarker(FileStream fs) => _fs = fs;

    public static string Folder(string repoFolder) => Path.Combine(repoFolder, RepoFormat.ReadersDir);

    /// <summary>Legt eine Lesemarke an. null, wenn das Ziel schreibgeschützt ist (z. B. Rettungsumgebung): Lesen geht trotzdem.</summary>
    public static ReaderMarker? TryCreate(string repoFolder, string purpose)
    {
        try
        {
            string dir = Folder(repoFolder);
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, RepoFormat.NewName() + RepoFormat.ReaderExt);
            var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 1, FileOptions.DeleteOnClose);
            try
            {
                // nur zur Auskunft (wer liest hier?); ausgewertet wird allein, ob die Datei offen ist
                var info = new RepoLockInfo
                {
                    Machine = Environment.MachineName,
                    ProcessId = Environment.ProcessId,
                    User = Environment.UserName,
                    Purpose = purpose,
                    Created = DateTime.UtcNow,
                };
                fs.Write(JsonSerializer.SerializeToUtf8Bytes(info, GimboJson.Default.RepoLockInfo));
                fs.Flush();
            }
            catch (IOException)
            {
                // Inhalt ist Nebensache
            }
            return new ReaderMarker(fs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Zahl der lebenden Lesemarken. Verwaiste (von niemandem mehr offen gehalten) werden dabei gelöscht. Eine Datei, deren
    /// Löschen schon schwebt oder die sich mangels Rechten nicht löschen lässt, zählt nur, solange sie jünger ist als
    /// <see cref="DeniedMaxAge"/>.
    /// </summary>
    public static int CountLive(string repoFolder)
    {
        string dir = Folder(repoFolder);
        if (!Directory.Exists(dir)) return 0;
        int live = 0;
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(dir, "*" + RepoFormat.ReaderExt).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
        foreach (var f in files)
        {
            try
            {
                File.Delete(f);
            }
            catch (FileNotFoundException)
            {
                // gerade beendet
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (IOException)
            {
                // Freigabeverletzung: jemand hält sie offen, liest also gerade
                live++;
            }
            catch (UnauthorizedAccessException)
            {
                // Keine Rechte (Marke eines anderen PCs auf der Freigabe) oder Löschen schwebt: als lebend zählen, sonst räumte
                // das Aufräumen Packs weg, die dort gerade zurückgeschrieben werden. Marken werden nicht aufgefrischt, darum
                // gilt erst eine sehr alte als Rest; ein einziger Rest blockiert so nicht für immer.
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < DeniedMaxAge) live++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // nicht einmal die Zeit lesbar: als Rest behandeln
                }
            }
        }
        return live;
    }

    /// <summary>Wie lange eine nicht löschbare Lesemarke als lebend gilt.</summary>
    internal static readonly TimeSpan DeniedMaxAge = TimeSpan.FromDays(2);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            _fs.Dispose(); // DeleteOnClose entfernt die Datei
        }
        catch
        {
            // Ziel weg: dort verfällt die Marke mit der Sitzung
        }
    }
}

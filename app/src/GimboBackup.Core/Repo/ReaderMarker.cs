using System.Text.Json;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>Lesemarke: offen gehaltene Datei unter „locks\readers“ (DeleteOnClose); solange sie lebt, lassen Aufräumen und Aufbewahrung alles stehen. Nach einem Stromausfall lässt sie sich löschen und gilt damit als verwaist.</summary>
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

    /// <summary>Zahl lebender Lesemarken, verwaiste werden gelöscht. Nicht löschbare zählen nur bis <see cref="DeniedMaxAge"/>.</summary>
    public static int CountLive(string repoFolder)
    {
        string dir = Folder(repoFolder);
        int live = 0;
        IEnumerable<string> files;
        // ohne Exists-Abkürzer: das liefert bei jedem Fehler (Netz, Rechte) „nein“ und hieße „niemand liest“
        try
        {
            files = Directory.EnumerateFiles(dir, "*" + RepoFormat.ReaderExt).ToList();
        }
        catch (DirectoryNotFoundException) when (Directory.Exists(repoFolder))
        {
            return 0; // noch nie gelesen
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // im Zweifel liest jemand (wie bei einer nicht löschbaren Marke): Aufräumen wird nur verschoben
            return 1;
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
                // Keine Rechte (Marke eines anderen PCs) oder Löschen schwebt: als lebend zählen, sonst räumte das Aufräumen Packs weg, die gerade gelesen werden; erst eine sehr alte gilt als Rest.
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

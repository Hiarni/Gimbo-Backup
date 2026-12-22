using System.Runtime.InteropServices;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Repo;

/// <summary>Erst ganz in eine Temp-Datei, FlushFileBuffers, dann mit MOVEFILE_WRITE_THROUGH umbenennen: nach Stromausfall ganz oder gar nicht, und bei Rückkehr ist auch das Umbenennen auf der Platte.</summary>
internal static partial class Durable
{
    private const uint MOVEFILE_REPLACE_EXISTING = 0x1;
    private const uint MOVEFILE_WRITE_THROUGH = 0x8;

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string existing, string target, uint flags);

    public static string TempPath(string path) => path + "." + RepoFormat.NewName()[..8] + RepoFormat.TmpExt;

    /// <summary>Name aus <see cref="TempPath"/> („Name.xxxxxxxx.tmp“)? Fremde *.tmp im Speicherordner räumt niemand weg.</summary>
    public static bool IsTempName(string file)
    {
        string n = Path.GetFileName(file);
        int end = n.Length - RepoFormat.TmpExt.Length;
        return end > 9 && n.EndsWith(RepoFormat.TmpExt, StringComparison.OrdinalIgnoreCase) && n[end - 9] == '.'
               && !n.AsSpan(end - 8, 8).ContainsAnyExcept("0123456789abcdef");
    }

    /// <summary>Schreibt <paramref name="data"/> atomar nach <paramref name="path"/>. overwrite false: Ziel darf nicht existieren.</summary>
    public static void WriteAtomic(string path, ReadOnlySpan<byte> data, bool overwrite)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = TempPath(path);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
            {
                fs.Write(data);
                fs.Flush(true);
            }
            Move(tmp, path, overwrite);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    public static void Move(string from, string to, bool overwrite)
    {
        uint flags = MOVEFILE_WRITE_THROUGH | (overwrite ? MOVEFILE_REPLACE_EXISTING : 0);
        if (MoveFileEx(Extended(from), Extended(to), flags)) return;
        int err = Marshal.GetLastPInvokeError();
        // 80 = ERROR_FILE_EXISTS, 183 = ERROR_ALREADY_EXISTS
        if (err is 80 or 183)
            throw new IOException(L.T("Datei existiert bereits: ", "File already exists: ") + to, ExistsHResult);
        throw new IOException(L.T("Umbenennen fehlgeschlagen: ", "Rename failed: ") + to + " (" + Marshal.GetPInvokeErrorMessage(err) + ")",
            unchecked((int)0x80070000) | err);
    }

    /// <summary>HResult der Meldung „Datei existiert bereits“ aus <see cref="Move"/> (ERROR_FILE_EXISTS).</summary>
    public const int ExistsHResult = unchecked((int)0x80070050);

    public static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Lange Pfade für die direkte Windows-Funktion (die .NET-Dateifunktionen machen das selbst).
    private static string Extended(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.Length < 240 || full.StartsWith(@"\\?\", StringComparison.Ordinal)) return full;
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }
}

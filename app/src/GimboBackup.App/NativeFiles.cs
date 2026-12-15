using System.Runtime.CompilerServices;

namespace GimboBackup.App;

/// <summary>
/// Übergang von 1.1.16: deren Update tauscht nur die EXE, die DLLs von WPF und WebView2 fehlten dann daneben und das Programm
/// startete nicht (das alte nähme das Update zurück). Die EXE trägt sie darum mit (EmbedNativeFiles im csproj) und legt fehlende
/// vor dem ersten Zugriff auf WPF neben sich, also in den Programmordner, den nur Administratoren ändern dürfen.
/// </summary>
// shortcut: die EXE trägt die DLLs doppelt; entfernen (samt EmbedNativeFiles), wenn kein Update von 1.1.16 mehr kommt
internal static class NativeFiles
{
    private const string Prefix = "native/";

#pragma warning disable CA2255 // läuft vor Main und damit vor WPF, das die DLLs sofort lädt
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Restore()
    {
        var asm = typeof(NativeFiles).Assembly;
        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            string target = Path.Combine(AppContext.BaseDirectory, name[Prefix.Length..]);
            if (File.Exists(target)) continue;
            try
            {
                // erst vollständig, dann unter dem echten Namen: eine halbe DLL bliebe sonst liegen und ließe jeden Start scheitern
                using (var src = asm.GetManifestResourceStream(name)!)
                using (var dst = new FileStream(target + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
                    src.CopyTo(dst);
                File.Move(target + ".new", target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // dann scheitert WPF gleich mit einer eigenen Meldung
            }
        }
    }
}

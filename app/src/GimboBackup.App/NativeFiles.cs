using System.Runtime.CompilerServices;

namespace GimboBackup.App;

/// <summary>Das Update alter Versionen tauscht nur die EXE: sie trägt darum die DLLs von WPF und WebView2 mit (EmbedNativeFiles) und legt fehlende vor dem ersten WPF-Zugriff in den Programmordner.</summary>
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

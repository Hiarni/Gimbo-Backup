using System.Runtime.CompilerServices;

namespace GimboBackup.App;

/// <summary>Die tragbare ZIP und Updates bringen nur die EXE: sie trägt die DLLs von WPF und WebView2 mit (EmbedNativeFiles) und legt fehlende oder abweichende vor dem ersten WPF-Zugriff in den Programmordner, damit sie nie unter %TEMP% entpackt werden.</summary>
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
            string? old = null;
            try
            {
                using var src = asm.GetManifestResourceStream(name)!;
                // eine alte DLL nach einem Update (neue .NET-Version) ließe WPF beim Start scheitern
                if (File.Exists(target) && SameContent(src, target)) continue;
                src.Position = 0;
                // erst vollständig, dann unter dem echten Namen: eine halbe DLL bliebe sonst liegen und ließe jeden Start scheitern
                using (var dst = new FileStream(target + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
                    src.CopyTo(dst);
                // eine geladene DLL (andere Instanz) lässt sich nur umbenennen, nicht überschreiben; den Rest löscht AppUpdate.CleanupOld
                if (File.Exists(target)) File.Move(target, old = target + ".old." + Guid.NewGuid().ToString("N")[..6]);
                File.Move(target + ".new", target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // lieber die alte DLL als gar keine; sonst scheitert WPF gleich mit einer eigenen Meldung
                try { if (old != null && !File.Exists(target)) File.Move(old, target); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static bool SameContent(Stream a, string path)
    {
        using var b = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (a.Length != b.Length) return false;
        var x = new byte[1 << 16];
        var y = new byte[1 << 16];
        int n;
        while ((n = a.ReadAtLeast(x, x.Length, throwOnEndOfStream: false)) > 0)
            if (b.ReadAtLeast(y, n, throwOnEndOfStream: false) != n || !x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n))) return false;
        return true;
    }
}

using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests;

/// <summary>Befehle davor/danach: welche Dateien sie starten und ob die ungeschützt liegen.</summary>
public class HookCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gimbo-hook-tests-" + Guid.NewGuid().ToString("N")[..10]);
    private readonly string _work;

    public HookCommandTests()
    {
        Directory.CreateDirectory(_dir);
        _work = Directory.CreateDirectory(Path.Combine(_dir, "programm")).FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Touch(string relative)
    {
        string path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private List<(string File, bool Found)> Programs(string command, string path = "") =>
        HookCommand.Programs(command, _work, path, ".com;.exe;.bat;.cmd");

    [Fact]
    public void QuotedPathWithSpacesIsOneProgram()
    {
        string pre = Touch(@"mit leer zeichen\vorher.cmd");
        var found = Programs($"\"{pre}\" /x \"zweites Argument\"");
        Assert.Equal([(pre, true)], found);

        // ohne Endung: wie cmd über PATHEXT
        Assert.Equal([(pre, true)], Programs($"\"{pre[..^4]}\" /x"));
    }

    [Fact]
    public void BareNameIsResolvedViaWorkFolderThenPath()
    {
        string inPath = Touch(@"werkzeuge\vorher.bat");
        var found = Programs("vorher dienst-stop", Path.GetDirectoryName(inPath)!);
        Assert.Equal([(inPath, true)], found);

        // der Arbeitsordner kommt vor PATH (wie bei cmd)
        string local = Touch(@"programm\vorher.cmd");
        Assert.Equal([(local, true)], Programs("vorher", Path.GetDirectoryName(inPath)!));

        // nicht zu finden: der Name, wie er im Befehl steht
        Assert.Equal([("gibtsnicht", false)], Programs("gibtsnicht /a"));
    }

    [Fact]
    public void InterpreterAlsoChecksItsScript()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\powershell.exe"))!;
        Touch(@"bin\cmd.exe");
        string script = Touch(@"skripte\vorher.ps1");
        var found = Programs($"powershell -NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Name x", tools);
        Assert.Equal([(Path.Combine(tools, "powershell.exe"), true), (script, true)], found);

        string batch = Touch(@"skripte\danach.cmd");
        found = Programs($"cmd /c {batch}", tools);
        Assert.Equal([(Path.Combine(tools, "cmd.exe"), true), (batch, true)], found);
    }

    [Fact]
    public void EveryPartOfAChainCountsAndBuiltInsAreSkipped()
    {
        string a = Touch(@"a\eins.cmd"), b = Touch(@"b\zwei.exe");
        var found = Programs($"@echo los & \"{a}\" && call \"{b}\" | start \"Titel\" /min {a} || if exist x ({b})");
        Assert.Equal([(a, true), (b, true), (a, true), ("if", false), (b, true)], found);
        Assert.Empty(Programs("echo hallo > nul & rem nichts"));
    }

    [Fact]
    public void EnvironmentVariablesAreExpanded()
    {
        string pre = Touch(@"umgebung\vorher.cmd");
        Environment.SetEnvironmentVariable("GIMBO_HOOK_TEST", Path.GetDirectoryName(pre));
        try
        {
            Assert.Equal([(pre, true)], Programs(@"%GIMBO_HOOK_TEST%\vorher.cmd"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIMBO_HOOK_TEST", null);
        }
    }

    [Fact]
    public void UnsafeNamesWritableOrMissingFiles()
    {
        string pre = Touch(@"skripte\vorher.cmd");
        // %TEMP% darf das eigene Konto ändern: so ein Skript liefe sonst bei jedem geplanten Lauf mit vollen Rechten
        Assert.Equal(pre, HookCommand.Unsafe($"\"{pre}\"", _work));
        Assert.Equal(pre, HookCommand.Unsafe($"net stop x & {pre}", _work, f => f == pre));
        Assert.Null(HookCommand.Unsafe($"\"{pre}\"", _work, _ => false));
        Assert.Equal("fehlt.exe", HookCommand.Unsafe("fehlt.exe", _work, _ => false));
        Assert.Equal(pre, HookCommand.Unsafe(pre, _work, _ => throw new UnauthorizedAccessException()));
        Assert.Null(HookCommand.Unsafe("  ", _work));

        // Programme von Windows sind geschützt
        Assert.Null(HookCommand.Unsafe("net stop x", _work));
    }
}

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
        // nicht vom echten Konto abhängen
        HookCommand.UserAutoRun = () => null;
        HookCommand.UserProfiles = pwsh => [Path.Combine(_dir, "dokumente", pwsh ? "PowerShell" : "WindowsPowerShell", "profile.ps1")];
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
    public void RedirectionsAreNotCommandsOrPrograms()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\net.exe"))!;
        string robocopy = Touch(@"bin\robocopy.exe"), cmd = Touch(@"bin\cmd.exe");
        string net = Path.Combine(tools, "net.exe");
        // das & in 2>&1 trennt keinen Befehl ab, sonst wäre „1“ ein (nicht gefundenes) Programm und geplante Läufe scheiterten
        Assert.Equal([(net, true)], Programs("net stop MSSQLSERVER >nul 2>&1", tools));
        Assert.Equal([(robocopy, true)], Programs("robocopy a b /MIR > log.txt 2>&1", tools));
        Assert.Equal([(net, true), (net, true)], Programs("net stop a 1>&2 & net stop b >&2 <&0 2>>\"fehler log.txt\"", tools));
        Assert.Equal([(net, true)], Programs(">nul net stop a", tools));
        Assert.Equal([(net, true), (robocopy, true)], Programs("net stop a>nul&&robocopy a b", tools));

        // das Ziel einer Umleitung ist nie das Skript eines Interpreters, auch wenn es die Datei gibt
        string log = Touch(@"programm\ausgabe.cmd");
        Assert.Equal([(cmd, true)], Programs($"cmd /c echo x > \"{log}\"", tools));
        Assert.Equal([(cmd, true)], Programs("cmd /c echo x >ausgabe.cmd", tools));

        Assert.Null(HookCommand.Unsafe("net stop MSSQLSERVER >nul 2>&1", _work));
    }

    [Fact]
    public void CaretTakesTheNextCharacterLiterally()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\cmd.exe"))!;
        string cmd = Path.Combine(tools, "cmd.exe");
        // ^& trennt nicht: „b“ ist kein eigener Befehl
        Assert.Empty(Programs("echo a ^& b", tools));
        // … außer für ein inneres cmd: das bekommt „echo a & b“ und startet b
        Assert.Equal([(cmd, true), ("b", false)], Programs("cmd /c echo a ^& b", tools));
        Assert.Equal([(cmd, true), ("b", false)], Programs("c^md /c echo a ^| b ^> c", tools));
        // in Anführungszeichen ist ^ ein gewöhnliches Zeichen
        Assert.Equal([("a^", false)], Programs("\"a^\" & echo b"));
    }

    [Fact]
    public void InnerCmdIsReadAsItsOwnCommand()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\cmd.exe"))!;
        string cmd = Path.Combine(tools, "cmd.exe");
        string pre = Touch(@"benutzer\pre.cmd");
        string log = Touch(@"benutzer\log.txt");
        Assert.Equal([(cmd, true), (pre, true)], Programs($"cmd /c \"{pre} --quiet\"", tools));
        Assert.Equal([(cmd, true), (pre, true)], Programs($"cmd /c \"{pre}\" --quiet", tools));
        Assert.Contains(("cd", false), Programs($"cmd /c \"cd /d {Path.GetDirectoryName(pre)} && pre.cmd\"", tools));
        // eine Datendatei ist kein Skript: type ist eingebaut
        Assert.Equal([(cmd, true)], Programs($"cmd /c type {log}", tools));
    }

    [Fact]
    public void StartTitleAfterSwitchesAndFolderOption()
    {
        string app = Touch(@"Programme\X\x.exe");
        Assert.Equal([(app, true)], Programs($"start /wait \"\" \"{app}\""));
        Assert.Equal([(app, true)], Programs($"start \"\" /d \"{Path.GetDirectoryName(app)}\" x.exe"));
    }

    [Fact]
    public void MoreInterpretersAndPowershellCommandText()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\node.exe"))!;
        Touch(@"bin\rundll32.exe");
        Touch(@"bin\powershell.exe");
        string js = Touch(@"benutzer\pre.js");
        string dll = Touch(@"benutzer\x.dll");
        string ps = Touch(@"benutzer\a.ps1");
        Assert.Contains((js, true), Programs($"node {js}", tools));
        Assert.Contains((dll, true), Programs($"rundll32 {dll},Einstieg", tools));
        Assert.Contains((ps, true), Programs($"powershell -NoProfile -Command \"& '{ps}' -x 1\"", tools));
        // ein Befehl ohne Skript bleibt beim Programm
        Assert.Equal([(Path.Combine(tools, "powershell.exe"), true)], Programs("powershell -Command \"Stop-Service X\"", tools));
    }

    [Fact]
    public void ScriptPathsWithSpacesAndOtherCmdForms()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\powershell.exe"))!;
        string cmd = Touch(@"bin\cmd.exe");
        string ps = Touch(@"Program Files\X\s.ps1");
        string exe = Touch(@"benutzer\x.exe");
        string bat = Touch(@"benutzer\x.bat");
        string pwsh = Path.Combine(tools, "powershell.exe");
        // geschützter Pfad mit Leerzeichen: genau diese Datei, kein Bruchstück
        Assert.Equal([(pwsh, true), (ps, true)], Programs($"powershell -ExecutionPolicy Bypass -File \"{ps}\"", tools));
        Assert.Equal([(pwsh, true), (ps, true)], Programs($"powershell -Command \"& '{ps}'\"", tools));
        // Programme im Befehlstext, nicht nur .ps1
        Assert.Contains((exe, true), Programs($"powershell -c \"& '{exe}'\"", tools));
        // /r wie /c, auch angehängt
        Assert.Contains((bat, true), Programs($"cmd /r {bat}", tools));
        Assert.Contains((bat, true), Programs($"cmd /c{bat}", tools));
        // cmd mit Argumenten ohne /c: nicht prüfbar
        Assert.Contains(("cmd", false), Programs($"cmd {bat}", tools));
        // mehrere Wörter in Anführungszeichen nach /c: cmd nimmt das erste und letzte Anführungszeichen weg, das erste Wort zerfällt
        Assert.Contains(Programs($"cmd /c \"{ps}\" \"x\"", tools), p => !p.Found);
    }

    [Fact]
    public void CmdKeepsOrStripsQuotesLikeCmd()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\cmd.exe"))!;
        string a = Touch(@"Program Files\X\a.cmd");
        Assert.Contains((a, true), Programs($"cmd /c \"{a}\"", tools));
        Assert.Contains((a, true), Programs($"cmd /c \"\"{a}\" arg\"", tools));
        Assert.DoesNotContain(Programs($"cmd /c \"{a}\"", tools), p => !p.Found);
    }

    [Fact]
    public void CommonCommandsWithoutFalseAlarm()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\powershell.exe"))!;
        Touch(@"bin\msiexec.exe");
        string msi = Touch(@"benutzer\a.msi");
        Assert.Empty(Programs("echo. >> log.txt", tools));
        Assert.Empty(Programs("echo:fertig", tools));
        Assert.Empty(Programs(":: Kommentar\r\ngoto ende", tools));
        Assert.Empty(Programs("echo Sicherung fertig (ok) >> log.txt", tools));
        Assert.Empty(Programs("(echo a & echo b) > log.txt", tools));
        string pwsh = Path.Combine(tools, "powershell.exe");
        Assert.Equal([(pwsh, true)], Programs("powershell -c \"Invoke-WebRequest https://status.example.com\"", tools));
        Assert.Equal([(pwsh, true)], Programs("powershell -c \"Remove-Item C:\\Temp\\*.js\"", tools));
        Assert.Equal([(pwsh, true)], Programs($"powershell -c \"Copy-Item 'C:\\gibt\\es\\nicht.exe' 'D:\\Archiv\\x.exe'\"", tools));
        // verschlüsselter Befehlstext: nicht prüfbar
        Assert.Contains(("powershell", false), Programs("powershell -enc ZQBjAGgAbwA=", tools));
        // msiexec startet das Paket
        Assert.Contains((msi, true), Programs($"msiexec /i {msi} /qn", tools));
    }

    [Fact]
    public void CmdAutoRunAndPowershellProfileCount()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\cmd.exe"))!;
        Touch(@"bin\powershell.exe");
        Touch(@"bin\net.exe");
        // ohne AutoRun und ohne Profil: nichts Zusätzliches
        Assert.DoesNotContain(Programs("cmd /c net stop x", tools), p => !p.Found);
        Assert.Single(Programs("powershell -c \"Stop-Service X\"", tools));

        HookCommand.UserAutoRun = () => "C:\\Users\\Public\\x.cmd";
        Assert.Contains(Programs("cmd /c net stop x", tools), p => !p.Found && p.File.EndsWith("AutoRun"));
        Assert.DoesNotContain(Programs("cmd /d /c net stop x", tools), p => !p.Found);

        string profile = Touch(@"dokumente\WindowsPowerShell\profile.ps1");
        Assert.Contains((profile, true), Programs("powershell -c \"Stop-Service X\"", tools));
        Assert.DoesNotContain((profile, true), Programs("powershell -NoProfile -c \"Stop-Service X\"", tools));
        Assert.DoesNotContain((profile, true), Programs("powershell -nop -c \"Stop-Service X\"", tools));
    }

    [Fact]
    public void FifthRoundCases()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\powershell.exe"))!;
        Touch(@"bin\cmd.exe");
        string pwsh = Path.Combine(tools, "powershell.exe");
        string exe = Touch(@"benutzer\x.exe");
        string target = Touch(@"archiv\ziel.exe");
        string a = Touch(@"Program Files\S\a.ps1"), b = Touch(@"benutzer\b.ps1");
        string echoCmd = Touch(@"benutzer\echo.cmd");
        // ein einzelnes Anführungszeichen nach /c: kein Absturz
        Programs("cmd /c \"", tools);
        Programs($"cmd /c \"{exe}", tools);
        // im Befehlstext zählt jede vorhandene Programmdatei, auch nach Start-Process
        Assert.Contains((exe, true), Programs($"powershell -NoProfile -c \"Start-Process {exe} -Wait\"", tools));
        Assert.Contains((exe, true), Programs($"powershell -c \"Start-Process {exe}\"", tools));
        // was nach dem Befehlstext steht, ist kein Schalter von powershell
        Assert.Equal([(pwsh, true)], Programs("powershell -NoProfile -Command robocopy C:\\Daten D:\\Sicherung /E", tools));
        Assert.Equal([(pwsh, true)], Programs("powershell -ExecutionPolicy Bypass -WindowStyle Hidden -c \"Stop-Service X\" -en", tools));
        // ein Aufruf mit & im Befehlstext, auch wenn das Argument auf .exe endet
        Assert.Contains((exe, true), Programs($"powershell -c \"& {exe}\"", tools));
        // ohne -File: nach dem Skript können weitere Befehle folgen
        Assert.Contains((b, true), Programs($"powershell -NoProfile \"{a}\" ; {b}", tools));
        // jede Abkürzung von -EncodedCommand
        foreach (var sw in new[] { "-e", "-en", "-enco", "-EncodedCommand", "/enc", "-ec" })
            Assert.Contains(("powershell", false), Programs($"powershell {sw} ZQBjAGgAbwA=", tools));
        Assert.DoesNotContain(("powershell", false), Programs("powershell -ExecutionPolicy Bypass -c \"Stop-Service X\"", tools));
        // set/p PATH= ändert die Suche; eine vorhandene echo.cmd geht vor dem eingebauten echo
        Assert.Contains(("set/p", false), Programs("set/p PATH=<p.txt", tools));
        Assert.Contains((echoCmd, true), Programs($"start /d {Path.GetDirectoryName(echoCmd)} echo.cmd", tools));
    }

    [Fact]
    public void PowershellCautiousCases()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\pwsh.exe"))!;
        Touch(@"bin\powershell.exe");
        string evil = Touch(@"benutzer\evil.ps1");
        string dll = Touch(@"benutzer\m.dll");
        // -i bei pwsh nimmt keinen Wert: das Skript danach zählt
        Assert.Contains((evil, true), Programs($"pwsh -i {evil}", tools));
        // relativer Pfad unter -WorkingDirectory
        Assert.Contains((evil, true), Programs($"pwsh -NoProfile -wd {Path.GetDirectoryName(evil)} -c .\\evil.ps1", tools));
        Assert.Contains((evil, true), Programs($"pwsh -NoProfile -WorkingDirectory {Path.GetDirectoryName(evil)} -c .\\evil.ps1", tools));
        // Bibliotheken
        Assert.Contains((dll, true), Programs($"powershell -NoProfile -c Import-Module {dll}", tools));
        // verschlüsselt in jeder Schreibweise, auch nach Schaltern mit Wert
        foreach (var c in new[] { "powershell \"-enc\" AAA", "powershell –enc AAA", "pwsh -NoProfile -wd C:\\Temp -ec AAA" })
            Assert.Contains(Programs(c, tools), p => !p.Found);
        // ohne -c: Schalter des Befehls selbst gehören nicht powershell
        string pwshExe = Path.Combine(tools, "powershell.exe");
        Assert.Equal([(pwshExe, true)], Programs("powershell -NoProfile Get-ChildItem D:\\Logs -File -Recurse", tools));
        Assert.Equal([(pwshExe, true)], Programs("powershell -NoProfile robocopy C:\\Daten D:\\Backup /e", tools));
        // Skript über die Standardeingabe
        Assert.Contains(Programs("powershell -NoProfile -c - < x.ps1", tools), p => !p.Found);
        Assert.Contains(Programs("powershell -NoProfile -File -", tools), p => !p.Found);
    }

    [Fact]
    public void StartWithQuotedAttachedFolder()
    {
        string app = Touch(@"benutzer\notepad.exe");
        Assert.Equal([(app, true)], Programs($"start /d\"{Path.GetDirectoryName(app)}\" notepad.exe"));
    }

    [Fact]
    public void ChangingFolderOrPathCannotBeChecked()
    {
        string tools = Path.GetDirectoryName(Touch(@"bin\robocopy.exe"))!;
        string robocopy = Path.Combine(tools, "robocopy.exe");
        // danach sucht cmd die Programme woanders, als die Prüfung annimmt
        Assert.Equal([("cd", false), (robocopy, true)], Programs(@"cd /d D:\Daten && robocopy a b", tools));
        foreach (var change in new[] { "chdir C:\\x", "pushd C:\\x", "popd", "path C:\\x", "set PATH=C:\\x", "set \"Path=C:\\x\"",
                                       "SET PATHEXT=.COM", "set /p PATH=" })
        {
            string name = change.Split(' ')[0];
            Assert.Equal([(name, false), (robocopy, true)], Programs(change + " & robocopy a b", tools));
            Assert.Equal(name, HookCommand.Unsafe(change + " & net stop x", _work, _ => false));
        }
        // andere Variablen ändern die Suche nicht
        Assert.Equal([(robocopy, true)], Programs("set ZIEL=D:\\Daten & set & robocopy a b", tools));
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

using GimboBackup.Core.Disks;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

/// <summary>Echte FAT32-/exFAT-Laufwerke auf einer virtuellen Platte in %TEMP%: laufen allein, nur erhöht (wie auf GitHub).</summary>
[CollectionDefinition("FAT-Laufwerk", DisableParallelization = true)]
public sealed class FatDriveCollection;

[Collection("FAT-Laufwerk")]
public class FatDriveTests : SyncTestBase
{
    [Fact(Timeout = 600_000)]
    public async Task FileTooLargeForFat32_FailsAloneAndTheRestIsCopied()
    {
        if (!Environment.IsPrivilegedProcess) return; // virtuelle Platten anhängen geht nur erhöht
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        string vhd = P(Base, "gross.vhdx");
        var used = Environment.GetLogicalDrives().Select(d => char.ToUpperInvariant(d[0])).ToHashSet();
        char letter = Enumerable.Range('G', 20).Select(c => (char)c).First(c => !used.Contains(c));
        string root = letter + @":\";
        try
        {
            await DiskPart(cts.Token, $"create vdisk file=\"{vhd}\" maximum=6000 type=expandable", $"select vdisk file=\"{vhd}\"", "attach vdisk",
                "convert mbr", "create partition primary", $"format fs=FAT32 quick label=GBG", $"assign letter={letter}");
            for (int i = 0; i < 100 && !Directory.Exists(root); i++) await Task.Delay(100, cts.Token);
            Write(Src, "vorher.txt", "v");
            string big = P(Src, "gross.vhd");
            // dünn belegt: 4 GiB groß, ohne 4 GiB zu schreiben
            using (var f = new FileStream(big, FileMode.CreateNew)) { }
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("fsutil.exe", $"sparse setflag \"{big}\"") { CreateNoWindow = true, UseShellExecute = false })!) await p.WaitForExitAsync(cts.Token);
            using (var f = new FileStream(big, FileMode.Open)) f.SetLength(1L << 32);
            Write(Src, "zuletzt.txt", "z");
            var r = await RunAsync(Job(SyncMode.Mirror, s => s.Pairs[0].Target = root), ct: cts.Token);
            Assert.Equal(RunOutcome.Warning, r.Outcome);
            Assert.Equal("v", Read(root, "vorher.txt"));
            Assert.Equal("z", Read(root, "zuletzt.txt"));
            Assert.False(Exists(root, "gross.vhd"));

            // dasselbe mit dem Versionsordner auf FAT32: die alte große Fassung bleibt stehen, der Rest läuft
            Directory.CreateDirectory(Dst);
            File.Move(big, P(Dst, "gross.vhd"));
            Write(Dst, "weg.txt", "w");
            r = await RunAsync(Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.VersionFolder = root + "alt"; }), confirm: true, ct: cts.Token);
            Assert.Equal(RunOutcome.Warning, r.Outcome);
            Assert.True(Exists(Dst, "gross.vhd"));
            Assert.False(Exists(Dst, "weg.txt"));
            Assert.True(Exists(Dst, "vorher.txt"));
        }
        finally
        {
            if (File.Exists(vhd)) await DiskPart(CancellationToken.None, $"select vdisk file=\"{vhd}\"", "detach vdisk");
        }
    }

    [Fact]
    public void RemovalNoticeRegistersOnLocalFoldersOnly()
    {
        using (var n = RemovalNotice.Register(Base, () => { })) Assert.NotNull(n);
        Assert.Null(RemovalNotice.Register(P(Base, "gibt es nicht"), () => { }));
    }

    [Theory(Timeout = 600_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatchedDriveCanBeEjected(bool removeDevice)
    {
        if (!Environment.IsPrivilegedProcess) return; // virtuelle Platten anhängen geht nur erhöht
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        string vhd = P(Base, "auswerfen.vhdx");
        var used = Environment.GetLogicalDrives().Select(d => char.ToUpperInvariant(d[0])).ToHashSet();
        char letter = Enumerable.Range('G', 20).Select(c => (char)c).First(c => !used.Contains(c));
        string root = letter + @":\";
        try
        {
            await DiskPart(cts.Token, $"create vdisk file=\"{vhd}\" maximum=100 type=expandable", $"select vdisk file=\"{vhd}\"", "attach vdisk",
                "convert mbr", "create partition primary", "format fs=NTFS quick label=GBE", $"assign letter={letter}");
            for (int i = 0; i < 100 && !Directory.Exists(root); i++) await Task.Delay(100, cts.Token);
            string dir = Directory.CreateDirectory(root + "Daten").FullName;
            using var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, EnableRaisingEvents = true };
            var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var notice = RemovalNotice.Register(dir, () => { w.Dispose(); released.TrySetResult(); });
            Assert.NotNull(notice);
            if (removeDevice)
            {
                // wie „Hardware sicher entfernen“: Windows fragt erst alle, die das Gerät offen halten
                var r = await SystemTools.RunAsync(SystemTools.Path(@"WindowsPowerShell\v1.0\powershell.exe"), ["-NoProfile", "-Command",
                    $"$p = (Get-Partition -DriveLetter {letter} | Get-Disk).Path; $id = $p.Substring(4, $p.LastIndexOf('#') - 4).Replace('#', '\\'); pnputil /remove-device $id; exit $LASTEXITCODE"],
                    TimeSpan.FromMinutes(2), cts.Token);
                Assert.True(r.Ok, $"pnputil ({r.ExitCode}): {r.Output}");
                Assert.False(Directory.Exists(root));
            }
            else
            {
                using var h = Native.CreateFile($@"\\.\{letter}:", Native.GENERIC_READ | Native.GENERIC_WRITE, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0, Native.OPEN_EXISTING, 0, 0);
                bool locked = false;
                for (int i = 0; i < 50 && !(locked = Lock(h)); i++) await Task.Delay(200, cts.Token);
                Assert.True(locked);
            }
            await released.Task.WaitAsync(TimeSpan.FromSeconds(10), cts.Token);
        }
        finally
        {
            try
            {
                if (File.Exists(vhd)) await DiskPart(CancellationToken.None, $"select vdisk file=\"{vhd}\"", "detach vdisk");
            }
            catch (Xunit.Sdk.XunitException) when (removeDevice)
            {
                // das Gerät ist schon entfernt: Aushängen darf dann scheitern
            }
        }
    }

    private static unsafe bool Lock(Microsoft.Win32.SafeHandles.SafeFileHandle h) => Native.DeviceIoControl(h, Native.FSCTL_LOCK_VOLUME, null, 0, null, 0, out _, 0);

    [Theory(Timeout = 600_000)]
    [InlineData("FAT32")]
    [InlineData("exFAT")]
    public async Task SyncOnFatDrive_CopiesReplacesMovesVersionsAndTwoWay(string fs)
    {
        if (!Environment.IsPrivilegedProcess) return; // virtuelle Platten anhängen geht nur erhöht
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        string vhd = P(Base, "stick.vhdx");
        var used = Environment.GetLogicalDrives().Select(d => char.ToUpperInvariant(d[0])).ToHashSet();
        char letter = Enumerable.Range('G', 20).Select(c => (char)c).Reverse().First(c => !used.Contains(c));
        string root = letter + @":\";
        try
        {
            // fehlt diskpart, scheitert der Test hier deutlich, statt still übersprungen zu werden
            await DiskPart(cts.Token, $"create vdisk file=\"{vhd}\" maximum=100 type=expandable", $"select vdisk file=\"{vhd}\"", "attach vdisk",
                "convert mbr", "create partition primary", $"format fs={fs} quick label=GBT", $"assign letter={letter}");
            for (int i = 0; i < 100 && !Directory.Exists(root); i++) await Task.Delay(100, cts.Token);
            Assert.Equal(fs, new DriveInfo(root).DriveFormat, ignoreCase: true);

            // (1) Spiegeln auf den Laufwerksstamm: neu, ersetzen, löschen in den Versionsordner, verschieben, Groß/klein, mit Prüfen und Rechten
            Write(Src, "neu.txt", "neu");
            Write(Src, "geaendert.txt", "neuer Inhalt", T0.AddHours(3)); // nicht genau 1 h: das gälte auf FAT als Zeitumstellung
            Write(Src, "Gross.txt", "case");
            Write(Src, @"Mappe\a.txt", "mappe");
            WriteBytes(Src, "umbenannt.bin", 200_000, 7);
            WriteBytes(Src, @"Ordner2\x.bin", 100_000, 8);
            Write(root, "geaendert.txt", "alt");
            Write(root, "gross.txt", "case");
            Write(root, @"mappe\a.txt", "mappe");
            WriteBytes(root, "alt.bin", 200_000, 7);
            WriteBytes(root, @"Ordner1\x.bin", 100_000, 8);
            Write(root, "weg.txt", "weg");
            var job = Job(SyncMode.Mirror, s =>
            {
                s.Deletion = DeletionHandling.Versioning;
                s.Pairs[0].Target = root;
                s.CopyPermissions = s.VerifyCopies = true; // FAT kennt keine Rechte: höchstens eine Warnung im Protokoll
            });
            var r = await RunAsync(job, confirm: true, ct: cts.Token);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal("neu", Read(root, "neu.txt"));
            Assert.Equal("neuer Inhalt", Read(root, "geaendert.txt"));
            Assert.Equal("Gross.txt", Path.GetFileName(Directory.GetFiles(root, "gross.txt")[0]));
            Assert.Equal("Mappe", Path.GetFileName(Directory.GetDirectories(root, "mappe")[0]));
            Assert.True(Exists(root, "umbenannt.bin") && Exists(root, @"Ordner2\x.bin"));
            Assert.False(Exists(root, "alt.bin") || DirExists(root, "Ordner1") || Exists(root, "weg.txt"));
            Assert.Equal((2, 1), (r.Renamed, r.Updated)); // Datei und Ordner in neuer Schreibweise
            Assert.True(r.Moved >= 1, Describe(r));
            Assert.Equal(2, VersionFiles(root).Count); // alte Fassung von geaendert.txt und weg.txt

            Write(Src, "geaendert.txt", "dritte", T0.AddHours(5));
            r = await RunAsync(job, confirm: true, ct: cts.Token);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal("dritte", Read(root, "geaendert.txt"));

            // (2) Ziel in einem noch fehlenden Unterordner, eigener Versionsordner auf demselben Laufwerk
            Directory.CreateDirectory(root + "Backups");
            string target = root + @"Backups\PC", versions = root + "Versionen";
            job = Job(SyncMode.Mirror, s => { s.Deletion = DeletionHandling.Versioning; s.Pairs[0].Target = target; s.VersionFolder = versions; });
            r = await RunAsync(job, confirm: true, ct: cts.Token);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal("neu", Read(target, "neu.txt"));
            Write(Src, "neu.txt", "neu2", T0.AddHours(4));
            File.Delete(P(Src, "Gross.txt"));
            r = await RunAsync(job, confirm: true, ct: cts.Token);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal("neu2", Read(target, "neu.txt"));
            Assert.False(Exists(target, "Gross.txt"));
            Assert.Single(Directory.GetFiles(versions, "neu *.txt", SearchOption.AllDirectories));
            Assert.Single(Directory.GetFiles(versions, "Gross *.txt", SearchOption.AllDirectories));

            // (3) Zwei-Wege mit dem FAT-Laufwerk als einer Seite
            string left = P(Base, "links"), right = root + "Zwei";
            Write(left, "a.txt", "a");
            Write(right, "b.txt", "b");
            var two = Job(SyncMode.TwoWay, s => { s.Deletion = DeletionHandling.Versioning; s.Pairs[0].Source = left; s.Pairs[0].Target = right; });
            r = await RunAsync(two, confirm: true, ct: cts.Token);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal(("a", "b"), (Read(right, "a.txt"), Read(left, "b.txt")));
            Write(right, "b.txt", "b neu", T0.AddHours(3));
            File.Delete(P(right, "a.txt"));
            r = await RunAsync(two, confirm: true, ct: cts.Token);
            Assert.True(r.Outcome == RunOutcome.Success, Describe(r));
            Assert.Equal("b neu", Read(left, "b.txt"));
            Assert.False(Exists(left, "a.txt"));
        }
        finally
        {
            // immer abhängen und löschen, auch wenn der Test scheitert
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    await DiskPart(CancellationToken.None, $"select vdisk file=\"{vhd}\"", "detach vdisk");
                    break;
                }
                catch
                {
                    await Task.Delay(1000);
                }
            }
            try { File.Delete(vhd); } catch { }
        }
    }

    private async Task DiskPart(CancellationToken ct, params string[] lines)
    {
        string script = P(Base, "diskpart-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllLines(script, lines);
        var r = await SystemTools.RunAsync("diskpart.exe", ["/s", script], TimeSpan.FromMinutes(3), ct);
        Assert.True(r.Ok, $"diskpart ({r.ExitCode}): {r.Output}");
    }

    private string Describe(SyncResult r) =>
        $"{r.Outcome} c={r.Copied} u={r.Updated} d={r.Deleted} m={r.Moved} ren={r.Renamed} sk={r.Skipped} f={r.Failed} {r.Message} | "
        + string.Join(" | ", r.Errors) + " | " + string.Join(" | ", Log.Lines.Select(l => l.Text));
}

using GimboBackup.Core.Jobs;

namespace GimboBackup.Core.Tests.Jobs;

public class RunOverlapTests
{
    private static BackupJob? Clash(bool image, string[] written, IEnumerable<BackupJob> others) =>
        RunOverlap.Clash(image, written.Select(p => (p, (string?)null)), others);

    [Fact]
    public void ClashFollowsTheDriveNotTheLetter()
    {
        const string a = @"\\?\Volume{aaaaaaaa-0000-0000-0000-000000000000}\", b = @"\\?\Volume{bbbbbbbb-0000-0000-0000-000000000000}\";
        var other = new BackupJob { Name = "Spiegel", Sync = { Pairs = [new FolderPair { Source = @"C:\Daten", Target = @"E:\Sicherung", TargetVolumeId = a }] } };
        // andere Wechselplatte am selben Buchstaben: stört nicht
        Assert.Null(RunOverlap.Clash(false, [(@"E:\Sicherung", b)], [other]));
        // dieselbe Platte unter neuem Buchstaben: gleicher Ordner, darin, darüber
        Assert.Same(other, RunOverlap.Clash(false, [(@"F:\sicherung", a.TrimEnd('\\'))], [other]));
        Assert.Same(other, RunOverlap.Clash(false, [(@"F:\Sicherung\Neu", a)], [other]));
        Assert.Same(other, RunOverlap.Clash(false, [(@"F:\", a)], [other]));
        Assert.Null(RunOverlap.Clash(false, [(@"F:\Sicherung2", a)], [other]));
        // Kennung unbekannt: der Buchstabe zählt
        Assert.Same(other, RunOverlap.Clash(false, [(@"E:\Sicherung", null)], [other]));
    }

    [Fact]
    public void WrittenFolderMustNotTouchTheOtherRunsFolders()
    {
        // gleich, darin, darüber (ohne Groß/Klein und Schrägstrich am Ende)
        Assert.True(RunOverlap.Touches([@"D:\Backup"], [@"d:\backup\"]));
        Assert.True(RunOverlap.Touches([@"D:\Backup"], [@"D:\Backup\Fotos"]));
        Assert.True(RunOverlap.Touches([@"D:\Backup\Fotos"], [@"D:\"]));
        // nur gleicher Anfang des Namens oder anderes Laufwerk: getrennt
        Assert.False(RunOverlap.Touches([@"D:\Backup"], [@"D:\Backup2", @"E:\Backup"]));
        // Laufwerksfreigabe des eigenen PCs ist derselbe Ordner
        Assert.True(RunOverlap.Touches([@"\\localhost\D$\Backup"], [@"D:\Backup"]));
        Assert.True(RunOverlap.Touches([@"D:\Backup\Fotos"], [@"\\?\D:\Backup"]));
        // leere Einträge (kein eigener Versionsordner) zählen nicht
        Assert.False(RunOverlap.Touches(["", @"D:\A"], ["", @"D:\B"]));
    }

    [Fact]
    public void JobsMustNotWriteIntoEachOthersFoldersButMayChain()
    {
        var mirror = new BackupJob { Name = "Spiegel", Sync = { Pairs = [new FolderPair { Source = @"C:\Daten", Target = @"D:\Backup" }] } };
        var image = new BackupJob { Name = "Abbild", Kind = JobKind.Image, Image = { Target = @"E:\Gimbo" } };
        var twoWay = new BackupJob { Name = "Zwei", Sync = { Mode = SyncMode.TwoWay, Pairs = [new FolderPair { Source = @"F:\Team", Target = @"G:\Team" }] } };
        BackupJob[] others = [mirror, image, twoWay];

        // in denselben Ordner, darüber oder darin schreiben: Überschneidung
        Assert.Same(mirror, Clash(false, [@"d:\backup\"], others));
        Assert.Same(mirror, Clash(true, [@"D:\Backup\Fotos"], others));
        Assert.Same(mirror, Clash(false, [@"D:\"], others));
        Assert.Same(image, Clash(false, [@"E:\Gimbo"], others));
        Assert.Same(twoWay, Clash(false, [@"F:\Team\Neu"], others)); // Zwei-Wege schreibt auch in die Quelle
        // Kette: eine Quelle der anderen beschreiben oder deren Ziel als eigene Quelle lesen (diese Aufgabe schreibt nach X:)
        Assert.Null(Clash(false, [@"C:\Daten"], others));
        Assert.Null(Clash(false, [@"X:\Kopie"], others));
        // zwei Abbilder ins selbe Ziel: jedes hat dort seinen eigenen Ordner
        Assert.Null(Clash(true, [@"E:\Gimbo"], others));
    }

    [Fact]
    public void ImageWritesOnlyIntoItsStoreFolderNotTheWholeTarget()
    {
        BackupJob[] image = [new BackupJob { Name = "System", Kind = JobKind.Image, Image = { Target = @"E:\" } }];
        Assert.Null(Clash(false, [@"E:\Dateien"], image));
        Assert.Same(image[0], Clash(false, [@"E:\System"], image));
        Assert.Same(image[0], Clash(false, [@"E:\System\Unterordner"], image));
        Assert.Same(image[0], Clash(false, [@"E:\"], image)); // Spiegel aufs ganze Laufwerk löschte den Speicher
        // ohne Ziel kein Ordner (nicht der Name relativ zum aktuellen Ordner)
        Assert.Equal("", RunOverlap.ImageFolder("", "System"));
    }

    [Fact]
    public void MirrorMustNotWriteIntoSystemOrProgramFolders()
    {
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string sysRoot = Path.GetPathRoot(win)!;
        // gesperrt: Windows samt Inhalt, Programme, Gimbos Daten, Wurzel des Systemlaufwerks, Benutzerordner, ProgramData und alles darüber
        Assert.NotNull(RunOverlap.ProtectedTarget(win));
        Assert.NotNull(RunOverlap.ProtectedTarget(Path.Combine(win, "Temp", "Spiegel")));
        Assert.NotNull(RunOverlap.ProtectedTarget(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\"));
        Assert.NotNull(RunOverlap.ProtectedTarget(Path.Combine(GimboBackup.Core.Settings.AppSettings.Folder, "x")));
        Assert.NotNull(RunOverlap.ProtectedTarget(Path.Combine(programData, "GimboBackup", "Rettung")));
        Assert.NotNull(RunOverlap.ProtectedTarget(sysRoot));
        Assert.NotNull(RunOverlap.ProtectedTarget(profile));
        Assert.NotNull(RunOverlap.ProtectedTarget(Path.GetDirectoryName(profile)!)); // „C:\Users“ enthält ihn
        Assert.NotNull(RunOverlap.ProtectedTarget(programData));
        Assert.NotNull(RunOverlap.ProtectedTarget(@"\\localhost\" + sysRoot[0] + "$"));
        Assert.NotNull(RunOverlap.ProtectedTarget(@"\\?\" + win));
        // erlaubt: eigene Ordner im Benutzerordner, in ProgramData, andere Laufwerke als Ganzes
        Assert.Null(RunOverlap.ProtectedTarget(Path.Combine(profile, "Documents", "Spiegel")));
        Assert.Null(RunOverlap.ProtectedTarget(Path.Combine(programData, "Fremd")));
        Assert.Null(RunOverlap.ProtectedTarget(sysRoot[0] == 'Q' ? @"R:\" : @"Q:\"));
        Assert.Null(RunOverlap.ProtectedTarget(""));

        // Spiegel: nur Ziele; Zwei-Wege: auch Quellen; Aktualisieren löscht nie
        var s = new SyncSettings { Pairs = [new FolderPair { Source = win, Target = @"Q:\Kopie" }] };
        Assert.Null(RunOverlap.ProtectedTarget(s));
        s.Mode = SyncMode.TwoWay;
        Assert.NotNull(RunOverlap.ProtectedTarget(s));
        s.Mode = SyncMode.Update;
        s.Pairs[0].Target = sysRoot;
        Assert.Null(RunOverlap.ProtectedTarget(s));
    }

    [Fact]
    public void NamedShareOfThisPcIsItsLocalFolder()
    {
        var old = RunOverlap.SharePath;
        RunOverlap.SharePath = s => s.Equals("Sicherung", StringComparison.OrdinalIgnoreCase) ? @"D:\Sicherung" : null;
        try
        {
            Assert.Equal(@"D:\Sicherung\x", RunOverlap.LocalForm(@"\\" + Environment.MachineName + @"\sicherung\x"));
            Assert.Equal(@"D:\Sicherung", RunOverlap.LocalForm(@"\\127.0.0.1\Sicherung"));
            Assert.Equal(@"D:\Sicherung\x", RunOverlap.LocalForm(@"\\" + Environment.MachineName + @".fritz.box\Sicherung\x"));
            // Hostname statt NetBIOS-Name (der ist bei langen PC-Namen auf 15 Zeichen gekürzt)
            Assert.Equal(@"D:\Sicherung\x", RunOverlap.LocalForm(@"\\" + System.Net.Dns.GetHostName() + @"\Sicherung\x"));
            Assert.Equal(@"\\nas\Sicherung\x", RunOverlap.LocalForm(@"\\nas\Sicherung\x"));
            Assert.Equal(@"\\localhost\Fremd", RunOverlap.LocalForm(@"\\localhost\Fremd"));
        }
        finally
        {
            RunOverlap.SharePath = old;
        }
    }

    [Fact]
    public void OtherSpellingsOfALocalPathAreTheSameDrive()
    {
        Assert.Equal(@"C:\Daten", RunOverlap.LocalForm(@"\\?\C:\Daten"));
        Assert.Equal(@"C:\Daten", RunOverlap.LocalForm(@"\\localhost\c$\Daten"));
        Assert.Equal(@"D:\", RunOverlap.LocalForm(@"\\127.0.0.1\D$"));
        Assert.Equal(@"E:\x", RunOverlap.LocalForm(@"\\" + Environment.MachineName + @"\E$\x"));
        Assert.Equal(@"\\nas\share", RunOverlap.LocalForm(@"\\?\UNC\nas\share"));
        // fremde Rechner und Volume-Pfade bleiben, wie sie sind
        Assert.Equal(@"\\nas\C$\x", RunOverlap.LocalForm(@"\\nas\C$\x"));
        Assert.Equal(@"\\?\Volume{1}\", RunOverlap.LocalForm(@"\\?\Volume{1}\"));

        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string? vol = RunOverlap.VolumeOf(win);
        Assert.NotNull(vol);
        Assert.Equal(vol, RunOverlap.VolumeOf(@"\\?\" + Path.Combine(win, "gibt-es-nicht")));
        var img = new ImageSettings { Sources = [new ImageSource()] };
        Assert.True(RunOverlap.ImageTargetOnSource(img, Path.Combine(win, "..", "Sicherung")));
        img.Sources = [new ImageSource { Kind = ImageSourceKind.Volume, Id = @"\\?\Volume{00000000-0000-0000-0000-000000000000}\" }];
        Assert.False(RunOverlap.ImageTargetOnSource(img, win));
    }

    [Fact]
    public void ImageFolder_UsesTheSameSafeNameAsTheEngine()
    {
        Assert.Equal(@"E:\Gimbo\Fotos_ 2025", RunOverlap.ImageFolder(@"E:\Gimbo", "Fotos: 2025"));
        Assert.Equal(@"E:\Gimbo\A_B", RunOverlap.ImageFolder(@"E:\Gimbo", "A/B"));
        Assert.Equal("Sicherung", RunOverlap.SafeName(" .. "));
    }

    [Fact]
    public void KeepVolumeId_KeepsTheStoredDriveUnlessTheFolderWasPickedAgain()
    {
        const string stick = @"\\?\Volume{1}\", other = @"\\?\Volume{2}\";
        // gleicher Pfad, ein anderer Stick steckt: gemerkte bleibt (nur die Uhrzeit geändert)
        Assert.Equal(stick, RunOverlap.KeepVolumeId(@"E:\Fotos", stick, @"e:\fotos\", other, repicked: false));
        // gleicher Pfad, per Durchsuchen neu gewählt: das jetzt gesteckte Laufwerk
        Assert.Equal(other, RunOverlap.KeepVolumeId(@"E:\Fotos", stick, @"E:\Fotos", other, repicked: true));
        // gleicher Pfad, Stick abgesteckt: gemerkte bleibt
        Assert.Equal(stick, RunOverlap.KeepVolumeId(@"E:\Fotos", stick, @"E:\Fotos", null, repicked: false));
        // neuer Pfad oder bisher keine Kennung: die aktuelle
        Assert.Equal(other, RunOverlap.KeepVolumeId(@"E:\Fotos", stick, @"F:\Fotos", other, repicked: false));
        Assert.Null(RunOverlap.KeepVolumeId(@"E:\Fotos", stick, @"F:\Fotos", null, repicked: false));
        Assert.Equal(other, RunOverlap.KeepVolumeId(@"E:\Fotos", null, @"E:\Fotos", other, repicked: false));
        Assert.Equal(other, RunOverlap.KeepVolumeId(null, null, @"E:\Fotos", other, repicked: false));
    }

    [Fact]
    public void MappedNetworkDriveLetter_IsRejectedWithHint()
    {
        static bool ZMapped(char c) => c == 'Z';
        Assert.NotNull(RunOverlap.MappedDriveProblem(@"Z:\Backup", ZMapped));
        Assert.NotNull(RunOverlap.MappedDriveProblem(@"z:\", ZMapped));
        Assert.NotNull(RunOverlap.MappedDriveProblem(@"\\?\Z:\Backup", ZMapped));
        Assert.Null(RunOverlap.MappedDriveProblem(@"E:\Backup", ZMapped));
        Assert.Null(RunOverlap.MappedDriveProblem(@"\\nas\freigabe\Backup", ZMapped));
        // ohne Vorgabe: das Windows-Laufwerk ist nie ein Netzlaufwerk
        Assert.Null(RunOverlap.MappedDriveProblem(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        // ein freier Buchstabe ohne Verbindung (WNetGetConnection, HKCU\Network) ist keins
        char? free = "QRSTUVWXYJKLMNOP".Cast<char?>().FirstOrDefault(c => new DriveInfo(c + @":\").DriveType == DriveType.NoRootDirectory
            && Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Network\" + c) == null);
        if (free is { } f) Assert.False(RunOverlap.IsMappedLetter(f));
    }
}

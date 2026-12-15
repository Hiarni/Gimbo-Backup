using GimboBackup.Core.Jobs;

namespace GimboBackup.Core.Tests.Jobs;

public class RunOverlapTests
{
    [Fact]
    public void WrittenFolderMustNotTouchTheOtherRunsFolders()
    {
        // gleich, darin, darüber (ohne Groß/Klein und Schrägstrich am Ende)
        Assert.True(RunOverlap.Touches([@"D:\Backup"], [@"d:\backup\"]));
        Assert.True(RunOverlap.Touches([@"D:\Backup"], [@"D:\Backup\Fotos"]));
        Assert.True(RunOverlap.Touches([@"D:\Backup\Fotos"], [@"D:\"]));
        // nur gleicher Anfang des Namens oder anderes Laufwerk: getrennt
        Assert.False(RunOverlap.Touches([@"D:\Backup"], [@"D:\Backup2", @"E:\Backup"]));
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
        Assert.Same(mirror, RunOverlap.Clash(false, [@"d:\backup\"], others));
        Assert.Same(mirror, RunOverlap.Clash(true, [@"D:\Backup\Fotos"], others));
        Assert.Same(mirror, RunOverlap.Clash(false, [@"D:\"], others));
        Assert.Same(image, RunOverlap.Clash(false, [@"E:\Gimbo"], others));
        Assert.Same(twoWay, RunOverlap.Clash(false, [@"F:\Team\Neu"], others)); // Zwei-Wege schreibt auch in die Quelle
        // Kette: eine Quelle der anderen beschreiben oder deren Ziel als eigene Quelle lesen (diese Aufgabe schreibt nach X:)
        Assert.Null(RunOverlap.Clash(false, [@"C:\Daten"], others));
        Assert.Null(RunOverlap.Clash(false, [@"X:\Kopie"], others));
        // zwei Abbilder ins selbe Ziel: jedes hat dort seinen eigenen Ordner
        Assert.Null(RunOverlap.Clash(true, [@"E:\Gimbo"], others));
    }

    [Fact]
    public void ImageWritesOnlyIntoItsStoreFolderNotTheWholeTarget()
    {
        BackupJob[] image = [new BackupJob { Name = "System", Kind = JobKind.Image, Image = { Target = @"E:\" } }];
        Assert.Null(RunOverlap.Clash(false, [@"E:\Dateien"], image));
        Assert.Same(image[0], RunOverlap.Clash(false, [@"E:\System"], image));
        Assert.Same(image[0], RunOverlap.Clash(false, [@"E:\System\Unterordner"], image));
        Assert.Same(image[0], RunOverlap.Clash(false, [@"E:\"], image)); // Spiegel aufs ganze Laufwerk löschte den Speicher
        // ohne Ziel kein Ordner (nicht der Name relativ zum aktuellen Ordner)
        Assert.Equal("", RunOverlap.ImageFolder("", "System"));
    }
}

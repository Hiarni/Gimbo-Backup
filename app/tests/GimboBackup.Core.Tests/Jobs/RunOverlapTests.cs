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
}

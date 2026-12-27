using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class DriveSpaceTests
{
    [Fact]
    public void Tightest_NimmtDenKleinstenFreienAnteil()
    {
        var space = new Dictionary<string, (long, long)?> { [@"E:\"] = (400, 1000), [@"F:\"] = (300, 4000), [@"G:\"] = null };
        var asked = new List<string>();

        var t = DriveSpace.Tightest([@"E:\Gimbo Backup", @"e:\Spiegel", @"F:\Abbild", @"G:\Weg", @"\\NAS\Sicherung", "", @"relativ\pfad"], r => { asked.Add(r); return space[r]; });

        Assert.Equal((@"F:\", 300L, 4000L), t);
        Assert.Equal([@"E:\", @"F:\", @"G:\"], asked); // jedes Laufwerk einmal, Netzpfade nie
    }

    [Fact]
    public void Tightest_OhneBereitesLaufwerk_Null()
    {
        Assert.Null(DriveSpace.Tightest([], _ => (1, 2)));
        Assert.Null(DriveSpace.Tightest([@"G:\Weg"], _ => null));
        Assert.Null(DriveSpace.Tightest([@"G:\Leer"], _ => (0, 0)));
    }
}

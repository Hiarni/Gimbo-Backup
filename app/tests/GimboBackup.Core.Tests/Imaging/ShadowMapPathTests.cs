using GimboBackup.Core.Disks.Vss;

namespace GimboBackup.Core.Tests.Imaging;

public class ShadowMapPathTests
{
    [Fact]
    public async Task PathOnVolumeWithoutShadowCopy_MapsToNull()
    {
        // leerer Satz: kein Volume hat eine Kopie, also auch nicht das des Pfads (ohne WMI, läuft auch unerhöht)
        using var set = await ShadowCopySet.CreateAsync([], Path.GetTempPath());
        Assert.Null(set.MapPath(Path.Combine(Path.GetTempPath(), "gesperrt.pst")));
        Assert.Null(set.MapPath(Environment.SystemDirectory));
    }

    [Fact]
    public void FolderIsSnapshottedAsTheVolumeItLiesOn()
    {
        // der Abgleich übergibt den Quellordner: er muss auf denselben GUID-Pfad führen wie das Volume selbst
        string guid = ShadowCopySet.NormalizeVolume(Environment.SystemDirectory);
        Assert.StartsWith(@"\\?\Volume{", guid, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ShadowCopySet.NormalizeVolume(Path.GetPathRoot(Environment.SystemDirectory)!), guid);
    }
}

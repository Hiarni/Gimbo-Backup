using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests.Imaging;

public class RestoreRegionTests
{
    private const long MiB = 1 << 20;

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    public void ClearStartsZeroesOnlyTheHeadOfEachPartition(int sector)
    {
        using var tmp = new TempDir();
        using var dev = FileBlockDevice.Create(tmp.File("disk.img"), 8 * MiB, sector);
        var junk = new byte[8 * MiB];
        Array.Fill(junk, (byte)0xAB);
        dev.Write(0, junk);

        // zweite Partition kürzer als 64 KiB und nicht auf Sektoren endend: nur ganze Sektoren
        long small = 3 * sector + 100;
        RestoreRegions.ClearStarts(dev, [(MiB, 2 * MiB), (4 * MiB, small)]);

        var all = new byte[8 * MiB];
        dev.Read(0, all);
        for (long i = 0; i < all.Length; i++)
        {
            bool zero = (i >= MiB && i < MiB + RestoreRegions.ClearBytes) || (i >= 4 * MiB && i < 4 * MiB + 3 * sector);
            if (all[i] != (zero ? 0 : 0xAB)) Assert.Fail($"Byte {i}: {all[i]:X2}, erwartet {(zero ? 0 : 0xAB):X2}");
        }
    }

    [Fact]
    public async Task VerifyReportsProgressRightAway()
    {
        // Die Prüfung muss sofort Fortschritt melden, auch wenn das Schreiben vorher länger dauerte als das Prüfen
        using var tmp = new TempDir();
        using var disk = new TestDisk(tmp.File("src.img"), 40 * MiB, 512, RoundTripTests.SystemLike(512, 4096, 512));
        var (r, store) = await RoundTripTests.Backup(disk);
        store.ReadDelay = TimeSpan.FromMilliseconds(40);
        using var target = FileBlockDevice.Create(tmp.File("dst.img"), 40 * MiB, 512);
        var reports = new List<RunProgress>();
        var rr = await new ImageRestoreEngine(store, new RestoreOptions { Verify = true, Workers = 1 })
            .RestoreDiskAsync(r.Manifest, r.Manifest.Disks[0], new FileDiskTarget(target), new SyncProgress(p => { lock (reports) reports.Add(p); }));
        Assert.Equal(RunOutcome.Success, rr.Outcome);
        Assert.Contains(reports, p => p.Phase == RunPhase.Verify);
    }
}

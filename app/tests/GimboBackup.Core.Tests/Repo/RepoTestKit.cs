using GimboBackup.Core.Repo;

namespace GimboBackup.Core.Tests.Repo;

/// <summary>Temporärer Ordner unter %TEMP%\gimbo-repo-tests-&lt;zufall&gt;, wird beim Dispose gelöscht.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gimbo-repo-tests-" + Guid.NewGuid().ToString("N")[..12]);

    public TempDir() => Directory.CreateDirectory(Path);

    public string Sub(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(Path)) Directory.Delete(Path, true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(100);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}

internal static class Kit
{
    public const string Password = "Korrekt Pferd Batterie Heftklammer";

    public static Repository Create(string folder, string? password = null, long packSize = 256 * 1024, int compression = 1)
    {
        var repo = Repository.Create(folder, new RepoCreateOptions
        {
            Password = password,
            PackSize = packSize,
            Compression = compression,
            KdfIterations = 1000,
        });
        repo.WriteBufferSize = 64 * 1024;
        return repo;
    }

    public static Repository Open(string folder, string? password = null)
    {
        var repo = Repository.Open(folder, password);
        repo.WriteBufferSize = 64 * 1024;
        return repo;
    }

    public static byte[] RandomBytes(int n, int seed)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }

    /// <summary>Gut komprimierbar, aber je Seed verschieden.</summary>
    public static byte[] TextBytes(int n, int seed)
    {
        var r = new Random(seed);
        var b = new byte[n];
        string[] words = ["Sicherung ", "Block ", "Partition ", "Gimbo ", "NTFS ", "Cluster ", "\r\n", "0x1F ", "Datei "];
        int pos = 0;
        while (pos < n)
        {
            var w = words[r.Next(words.Length)];
            for (int i = 0; i < w.Length && pos < n; i++) b[pos++] = (byte)w[i];
        }
        return b;
    }

    /// <summary>Gemischte Testblöcke: zufällig, Text, Nullen, kurz, leer.</summary>
    public static List<byte[]> MixedBlocks(int count, int seed, int size = 64 * 1024)
    {
        var list = new List<byte[]>();
        for (int i = 0; i < count; i++)
        {
            list.Add((i % 5) switch
            {
                0 => RandomBytes(size, seed * 1000 + i),
                1 => TextBytes(size, seed * 1000 + i),
                2 => new byte[size],
                3 => RandomBytes(1 + (seed + i) % 999, seed * 1000 + i),
                _ => TextBytes(size / 3, seed * 1000 + i),
            });
        }
        return list;
    }

    public static SnapshotManifest Manifest(IReadOnlyList<ChunkRef> blockList, long blockCount, long total, string job = "Test") => new()
    {
        JobId = "job-1",
        JobName = job,
        Machine = Environment.MachineName,
        OsVersion = "Windows 11 Pro",
        TotalBytes = total,
        Disks =
        [
            new DiskImage
            {
                Number = 0,
                Model = "Testplatte",
                Serial = "SN123",
                Size = 1L << 40,
                IsSystem = true,
                DiskId = Guid.NewGuid(),
                Partitions =
                [
                    new PartitionImage
                    {
                        Number = 3,
                        Offset = 1 << 20,
                        Length = 1L << 36,
                        Type = Guid.NewGuid(),
                        Id = Guid.NewGuid(),
                        Name = "Basic data partition",
                        Letter = "C",
                        FileSystem = "NTFS",
                        IsWindows = true,
                        ClusterSize = 4096,
                        BlockSize = 64 * 1024,
                        BlockCount = blockCount,
                        BlockList = blockList.ToList(),
                    },
                ],
            },
        ],
    };

    /// <summary>Sichert die Blöcke als eine Partition (Index = Position) und liefert die Id des Stands.</summary>
    public static async Task<string> BackupAsync(Repository repo, IReadOnlyList<byte[]> blocks, int parallel = 4, string job = "Test", DateTime? created = null, string? machine = null)
    {
        using var w = repo.BeginWrite();
        var refs = new BlockRef[blocks.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, blocks.Count), new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (i, ct) =>
        {
            var r = await w.PutAsync(blocks[i], ct);
            refs[i] = new BlockRef(i, r.Id, r.Length);
        });
        var list = await w.PutBlockListAsync(refs);
        var m = Manifest(list, blocks.Count, blocks.Sum(b => (long)b.Length), job);
        if (created != null) m.Created = created.Value;
        if (machine != null) m.Machine = machine;
        return w.Commit(m);
    }

    public static async Task<List<byte[]>> RestoreAsync(Repository repo, string id)
    {
        var m = repo.LoadSnapshot(id);
        using var reader = repo.OpenReader();
        var part = m.Disks[0].Partitions[0];
        var blocks = await reader.ReadBlockListAsync(part.BlockList);
        var result = new byte[blocks.Count][];
        await Parallel.ForEachAsync(Enumerable.Range(0, blocks.Count), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (i, ct) =>
        {
            var b = blocks[i];
            Assert.Equal(i, b.Index);
            var buf = new byte[b.Length];
            await reader.ReadAsync(new ChunkRef(b.Id, b.Length), buf, ct);
            result[i] = buf;
        });
        return result.ToList();
    }

    public static async Task AssertRestoresAsync(Repository repo, string id, IReadOnlyList<byte[]> expected)
    {
        var got = await RestoreAsync(repo, id);
        Assert.Equal(expected.Count, got.Count);
        for (int i = 0; i < expected.Count; i++)
            Assert.True(expected[i].AsSpan().SequenceEqual(got[i]), $"Block {i} von {id} weicht ab");
    }

    public static string[] PackFiles(string folder) =>
        Directory.GetFiles(System.IO.Path.Combine(folder, "packs"), "*.pack", SearchOption.AllDirectories);

    public static string[] IndexFiles(string folder) =>
        Directory.GetFiles(System.IO.Path.Combine(folder, "index"), "*.idx");

    /// <summary>Datei älter machen (für die Altersregel beim Aufräumen).</summary>
    public static void Age(string path, TimeSpan by) => File.SetLastWriteTimeUtc(path, DateTime.UtcNow - by);
}

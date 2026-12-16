using System.Text;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Sync;

namespace GimboBackup.Core.Tests.Sync;

/// <summary>Eigener Testordner unter %TEMP%\gimbo-sync-tests-&lt;zufall&gt;, wird am Ende vollständig entfernt.</summary>
public abstract class SyncTestBase : IDisposable
{
    protected static readonly DateTime T0 = new(2024, 5, 1, 10, 0, 0, DateTimeKind.Utc);

    protected SyncTestBase()
    {
        Base = Path.Combine(Path.GetTempPath(), "gimbo-sync-tests-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Base);
        Src = Path.Combine(Base, "quelle");
        Dst = Path.Combine(Base, "ziel");
        StateDir = Path.Combine(Base, "state");
        Directory.CreateDirectory(Src);
        Directory.CreateDirectory(Dst);
    }

    protected string Base { get; }
    protected string Src { get; }
    protected string Dst { get; }
    protected string StateDir { get; }
    protected MemoryRunLog Log { get; } = new();

    public virtual void Dispose()
    {
        ForceDelete(Base);
    }

    /// <summary>Löscht rekursiv, auch schreibgeschützte Dateien und lange Pfade.</summary>
    protected static void ForceDelete(string path)
    {
        string lp = SyncPaths.Long(path);
        if (!Directory.Exists(lp)) return;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                foreach (var f in Directory.EnumerateFileSystemEntries(lp, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                }
                Directory.Delete(lp, true);
                return;
            }
            catch
            {
                Thread.Sleep(100);
            }
        }
    }

    protected static string P(string root, string rel) => Path.Combine(root, rel);

    protected const string StoreA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", StoreB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    /// <summary>Inhalt einer gimbo-repo.json mit dieser Kennung (<paramref name="variant"/> macht den Inhalt verschieden).</summary>
    protected static string RepoJson(string id, int variant = 0) => $"{{\"RepoId\":\"{id}\",\"Compression\":{variant}}}";

    protected static void Write(string root, string rel, string content, DateTime? mtimeUtc = null)
    {
        string p = SyncPaths.Long(Path.Combine(root, rel));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        if (File.Exists(p)) File.SetAttributes(p, FileAttributes.Normal);
        File.WriteAllText(p, content, Encoding.UTF8);
        File.SetLastWriteTimeUtc(p, mtimeUtc ?? T0);
    }

    protected static void WriteBytes(string root, string rel, int size, int seed, DateTime? mtimeUtc = null)
    {
        string p = SyncPaths.Long(Path.Combine(root, rel));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        File.WriteAllBytes(p, data);
        File.SetLastWriteTimeUtc(p, mtimeUtc ?? T0);
    }

    /// <summary>Gehört die Verknüpfung selbst Administratoren oder SYSTEM? Ohne Adminrechte angelegt nicht, erhöht (CI) schon.</summary>
    protected static bool AdminMade(string link) => Core.Rescue.SecureFolder.IsTrustedOwner(Core.Util.RedirectionGuard.LinkOwner(link), null);

    protected static string Read(string root, string rel) => File.ReadAllText(SyncPaths.Long(Path.Combine(root, rel)), Encoding.UTF8);

    protected static bool Exists(string root, string rel) => File.Exists(SyncPaths.Long(Path.Combine(root, rel)));

    protected static bool DirExists(string root, string rel) => Directory.Exists(SyncPaths.Long(Path.Combine(root, rel)));

    protected static DateTime MTime(string root, string rel) => File.GetLastWriteTimeUtc(SyncPaths.Long(Path.Combine(root, rel)));

    /// <summary>Alle Dateien (relativ, sortiert), ohne Versionsordner.</summary>
    protected static List<string> Files(string root, bool includeVersions = false)
    {
        string lp = SyncPaths.Long(root);
        var list = Directory.EnumerateFiles(lp, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(f => Path.GetRelativePath(lp, f))
            .Where(f => includeVersions || !f.StartsWith(SyncPaths.VersionFolderName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    protected static List<string> VersionFiles(string root)
    {
        string v = SyncPaths.Long(Path.Combine(root, SyncPaths.VersionFolderName));
        if (!Directory.Exists(v)) return new();
        return Directory.EnumerateFiles(v, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(f => Path.GetRelativePath(v, f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    protected BackupJob Job(SyncMode mode, Action<SyncSettings>? configure = null)
    {
        var s = new SyncSettings
        {
            Mode = mode,
            Pairs = { new FolderPair { Source = Src, Target = Dst } },
            UseShadowCopy = false,
        };
        configure?.Invoke(s);
        return new BackupJob { Name = "Test", Kind = JobKind.Sync, Sync = s };
    }

    protected SyncEngine Engine(IRecycler? recycler = null, ISourceSnapshotProvider? snapshots = null) =>
        new(new SyncEngineOptions { StateFolder = StateDir, Recycler = recycler ?? new NoRecycler(), Snapshots = snapshots, MachineName = "PC1" });

    protected async Task<SyncResult> RunAsync(BackupJob job, SyncEngine? engine = null, bool confirm = false, CancellationToken ct = default)
    {
        engine ??= Engine();
        return await engine.RunAsync(job, null, new SyncRunOptions { Log = Log, ConfirmedDeletions = confirm }, ct);
    }

    /// <summary>Papierkorb-Ersatz: verschiebt in einen eigenen Ordner (der echte Papierkorb wird in Tests nie angefasst).</summary>
    protected sealed class FakeRecycler(string bin, bool canRecycle = true) : IRecycler
    {
        public List<string> Recycled { get; } = new();

        public bool CanRecycle(string fullPath) => canRecycle;

        public bool[] Recycle(IReadOnlyList<string> fullPaths)
        {
            Directory.CreateDirectory(bin);
            var r = new bool[fullPaths.Count];
            for (int i = 0; i < fullPaths.Count; i++)
            {
                string target = Path.Combine(bin, Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(fullPaths[i]));
                File.Move(SyncPaths.Long(fullPaths[i]), target);
                Recycled.Add(fullPaths[i]);
                r[i] = true;
            }
            return r;
        }
    }

    /// <summary>Kein Papierkorb vorhanden.</summary>
    protected sealed class NoRecycler : IRecycler
    {
        public bool CanRecycle(string fullPath) => false;

        public bool[] Recycle(IReadOnlyList<string> fullPaths) => new bool[fullPaths.Count];
    }
}

/// <summary>Leistungstests laufen allein, damit die Messung nicht von anderen Tests verfälscht wird.</summary>
[CollectionDefinition("SyncPerformance", DisableParallelization = true)]
public sealed class SyncPerformanceCollection;

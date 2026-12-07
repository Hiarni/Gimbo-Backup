using GimboBackup.Core.Disks.Vss;
using GimboBackup.Core.Runs;

namespace GimboBackup.App.Services;

/// <summary>Die Bausteine, mit denen die Oberfläche arbeitet: Beispieldaten oder die echten Engines.</summary>
public sealed record Engines(IJobExecutor Executor, IBackupCatalog Catalog, IMachine Machine, IRescueBuilder Rescue)
{
    /// <summary>Rückfragen der echten Engines (Sicherheitsbremse, Kennwort); die App setzt sie nach dem Start.</summary>
    public EngineUi Ui { get; init; } = new();

    /// <summary>Kennwörter dieser Sitzung (nur bei den echten Engines).</summary>
    internal PasswordCache? Passwords { get; init; }

    public static Engines Create(bool demo)
    {
        if (demo) return new Engines(new Demo.Executor(), new Demo.Catalog(), new Demo.Machine(), new DemoRescue());
        RealMachine.DiskSource = RealDisks.Read;
        // Schattenkopien eines abgestürzten Laufs aufräumen (die Merkdatei nennt sie)
        _ = Task.Run(() =>
        {
            try
            {
                if (Environment.IsPrivilegedProcess && Directory.Exists(JobPaths.WorkDir)) ShadowCopySet.CleanupStale(JobPaths.WorkDir);
            }
            catch
            {
                // beim nächsten Lauf erneut
            }
        });
        var ui = new EngineUi();
        var passwords = new PasswordCache();
        return new Engines(new RealExecutor(ui, passwords), new RealCatalog(ui, passwords), new RealMachine(), new RealRescue()) { Ui = ui, Passwords = passwords };
    }
}

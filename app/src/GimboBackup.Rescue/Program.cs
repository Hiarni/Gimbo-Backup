using System.Globalization;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Rescue;

/// <summary>Ohne Argumente die Vollbild-Oberfläche (so startet es in der Rettungsumgebung), für Tests und Fachleute Befehle (<see cref="Usage"/>).</summary>
internal static class Program
{
    public static RescueConfig? Config { get; private set; }

    private static int Main(string[] args)
    {
        // vor jedem Dateizugriff: auch im laufenden Windows mit vollen Rechten keiner Junction folgen, die ein normales Konto unterschoben hat
        RedirectionGuard.Enable();
        var a = new Args(args);
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
        Config = LoadConfig();
        L.Set(a.Value("--lang") switch
        {
            "de" => UiLanguage.German,
            "en" => UiLanguage.English,
            _ => Config?.Language switch { "de" => UiLanguage.German, "en" => UiLanguage.English, _ => UiLanguage.Auto },
        });
        try
        {
            if (a.Has("--help") || a.Has("-h") || a.Has("/?")) { Console.WriteLine(Usage); return 0; }
            if (a.Has("--self-test")) return SelfTest();
            if (a.Has("--list")) return List(a);
            if (a.Has("--restore")) return RestoreCli(a).GetAwaiter().GetResult();
            return new RescueApp(Config).Run();
        }
        catch (UsageException ex)
        {
            Console.Error.WriteLine(L.T("Aufruf: ", "Usage: ") + ex.Message);
            Console.Error.WriteLine(Usage);
            return 3;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(L.T("Fehler: ", "Error: ") + ex.Message);
            if (args.Length == 0)
            {
                // In der Rettungsumgebung würde ein Ende den PC sofort neu starten: Meldung stehen lassen
                Console.Error.WriteLine(ex.ToString());
                Console.WriteLine(L.T("Enter startet den PC neu.", "Press Enter to restart the PC."));
                Console.ReadLine();
            }
            return 1;
        }
    }

    private const string Usage = """
        Gimbo Backup Rettung / Rescue

          GimboRescue                         Oberflaeche / interactive
          GimboRescue --self-test             Umgebung pruefen / check environment
          GimboRescue --list --store <Ordner> [--password-file <Datei>]
          GimboRescue --restore --store <Ordner> --target-disk <n> --yes
                      [--snapshot <Id>|latest] [--source-disk <n>] [--partition <n> --target-offset <Bytes>]
                      [--keep-ids|--new-ids] [--password-file <Datei>] [--log <Datei>] [--lang de|en]

        Exit: 0 ok, 1 Fehler/error, 2 abgelehnt/refused, 3 Aufruf/usage
        """;

    private static RescueConfig? LoadConfig()
    {
        try
        {
            string p = Path.Combine(AppContext.BaseDirectory, RescueNames.ConfigFile);
            return File.Exists(p) ? RescueConfig.FromJson(File.ReadAllBytes(p)) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Prüft, ob alles Nötige in dieser Umgebung läuft (Sprache, Platten, Verschlüsselung, Kompression) und listet Speicher.</summary>
    private static int SelfTest()
    {
        int fails = 0;
        void Check(string what, Func<string> test)
        {
            try { Console.WriteLine($"OK    {what}: {test()}"); }
            catch (Exception ex) { fails++; Console.WriteLine($"FEHLER {what}: {ex.GetType().Name}: {ex.Message}"); }
        }
        Check("Umgebung", () => $"{(PeEnvironment.IsPe ? "Rettungsumgebung" : "Windows")} {Environment.OSVersion.Version}, Admin {Environment.IsPrivilegedProcess}, {Environment.ProcessorCount} Kerne");
        Check("Sprache", () => $"{L.Culture.Name} {DateTime.Now.ToString("g", L.Culture)} {Fmt.Bytes(123_456_789)}");
        Check("Konfiguration", () => Config == null ? "keine (nur Suche)" : $"{Config.Machine}, {Config.Stores.Count} Speicher, Version {Config.AppVersion}");
        Check("Verschlüsselung", () =>
        {
            using var aes = new System.Security.Cryptography.AesGcm(new byte[32], 16);
            var c = new byte[4];
            var t = new byte[16];
            aes.Encrypt(new byte[12], new byte[4], c, t);
            using var kdf = new System.Security.Cryptography.HMACSHA256(new byte[16]);
            return "AES-GCM, PBKDF2";
        });
        Check("Kompression", () =>
        {
            var data = new byte[1 << 16];
            Random.Shared.NextBytes(data.AsSpan(0, 1000));
            using var comp = new ZstdSharp.Compressor(3);
            using var dec = new ZstdSharp.Decompressor();
            var back = dec.Unwrap(comp.Wrap(data)).ToArray();
            if (!back.AsSpan().SequenceEqual(data)) throw new InvalidDataException("zstd");
            return "zstd";
        });
        Check("Platten", () =>
        {
            var c = DiskCatalog.Read();
            return string.Join("; ", c.Disks.Select(d => $"{d.Number}: {d.Display} {d.Style} {d.Partitions.Count}P")) + (c.Notes.Count > 0 ? " | " + string.Join(" ", c.Notes) : "");
        });
        Check("Sicherungen", () =>
        {
            var s = StoreFinder.Find(Config);
            return s.Count == 0 ? "keine gefunden" : string.Join("; ", s.Select(x => $"{x.Name} ({x.Folder}{(x.Machine != null ? ", PC " + x.Machine : "")}{(x.Encrypted ? ", verschlüsselt" : "")})"));
        });
        Console.WriteLine(fails == 0 ? "Alles bereit." : $"{fails} Prüfung(en) fehlgeschlagen.");
        return fails == 0 ? 0 : 1;
    }

    private static int List(Args a)
    {
        string store = a.Value("--store") ?? throw new UsageException(L.T("--store fehlt", "--store is missing"));
        var zone = RescueApp.ZoneFor(Config);
        string utc = zone == TimeZoneInfo.Utc ? " UTC" : "";
        using var repo = Repository.Open(store, Password(a, store));
        foreach (var s in repo.ListSnapshots())
        {
            var m = repo.LoadSnapshot(s.Id);
            Console.WriteLine($"{s.Id}  {TimeZoneInfo.ConvertTime(s.Created, zone):yyyy-MM-dd HH:mm}{utc}  {s.JobName}  {Fmt.Bytes(s.TotalBytes)}" + (string.IsNullOrWhiteSpace(s.Machine) ? "" : "  PC " + s.Machine));
            foreach (var d in m.Disks)
                Console.WriteLine($"    {L.T("Platte", "Disk")} {d.Number}: {d.Model} {Fmt.Bytes(d.Size)} {d.Style}{(d.Partial ? L.T(" (Teil)", " (partial)") : "")}: " +
                                  string.Join(", ", d.Partitions.Select(p => $"#{p.Number} {p.Role} {p.Letter} {Fmt.Bytes(p.Length)} @{p.Offset}")));
        }
        return 0;
    }

    private static async Task<int> RestoreCli(Args a)
    {
        string store = a.Value("--store") ?? throw new UsageException(L.T("--store fehlt", "--store is missing"));
        if (!a.Has("--yes")) { Console.Error.WriteLine(L.T("--yes fehlt: Zurückschreiben überschreibt die Zielplatte.", "--yes is missing: writing back overwrites the target disk.")); return 3; }
        int target = (int)Number(a, "--target-disk", required: true)!.Value;
        int? sourceDisk = (int?)Number(a, "--source-disk");
        int? partNo = (int?)Number(a, "--partition");
        long? targetOffset = Number(a, "--target-offset");
        using var log = new RescueLog(a.Value("--log")) { Echo = true };
        using var repo = Repository.Open(store, Password(a, store));
        var snaps = repo.ListSnapshots();
        if (snaps.Count == 0) throw new RepoException(L.T("Keine Sicherungsstände.", "No backups found."));
        string id = a.Value("--snapshot") is { } s && s != "latest" ? s : snaps[^1].Id;
        using var reader = repo.OpenReader(); // Lesemarke vor dem Laden: Aufräumen anderswo lässt die Packs dann stehen
        var m = repo.LoadSnapshot(id);
        if (m.Disks.Count == 0) throw new RepoException(L.T("Dieser Stand enthält keine Platte.", "This backup contains no disk."));
        var disk = sourceDisk is int sd
            ? m.Disks.FirstOrDefault(d => d.Number == sd) ?? throw new UsageException(L.T($"Platte {sd} ist nicht im Stand.", $"Disk {sd} is not in this backup."))
            : m.Disks.FirstOrDefault(d => d.IsSystem) ?? m.Disks[0];
        var catalog = DiskCatalog.Read();
        var t = catalog.Disk(target) ?? throw new UsageException(L.T($"Platte {target} nicht gefunden.", $"Disk {target} not found."));
        bool keep = a.Has("--keep-ids") || (!a.Has("--new-ids") && RestoreSafety.SuggestKeepIds(disk, catalog, target));
        var options = new RestoreOptions { NewIds = !keep };
        var progress = new LineProgress();
        log.Info(L.T($"Stand {id}, Platte {disk.Number} -> Platte {target}, IDs {(keep ? "behalten" : "neu")}", $"Backup {id}, disk {disk.Number} -> disk {target}, IDs {(keep ? "kept" : "new")}"));
        try
        {
            RestoreResult r;
            if (partNo is int pn)
            {
                var part = disk.Partitions.FirstOrDefault(p => p.Number == pn) ?? throw new UsageException(L.T($"Partition {pn} ist nicht im Stand.", $"Partition {pn} is not in this backup."));
                long offset = targetOffset ?? part.Offset;
                r = await WindowsRestore.RestorePartitionAsync(new SnapshotManifestRef(m, disk, part), reader, t.Identity, offset, options, [repo.Folder], progress, null, log);
            }
            else
            {
                r = await WindowsRestore.RestoreDiskAsync(new SnapshotManifestRef(m, disk), reader, t.Identity, options, [repo.Folder], progress, null, log);
            }
            Console.WriteLine();
            log.Info(r.Summary);
            // Warnung bei einer Partition: gelungen, mit Hinweis (BitLocker); bei der ganzen Platte: Windows-Start nicht eingerichtet
            return r.Outcome == RunOutcome.Success || (partNo != null && r.Outcome == RunOutcome.Warning) ? 0 : 1;
        }
        catch (RestoreRefusedException ex)
        {
            Console.WriteLine();
            foreach (var i in ex.Issues) log.Error(i.Text);
            return 2;
        }
    }

    private static string? Password(Args a, string store)
    {
        if (a.Value("--password-file") is { } f) return File.ReadAllText(f).TrimEnd('\r', '\n');
        if (!StoreFinder.IsEncrypted(store)) return null;
        if (Console.IsInputRedirected)
        {
            // Skript reicht das Kennwort durch: Zeile lesen (Tui.ReadKey wertete sie nur als Enter)
            Console.Write(L.T("Kennwort: ", "Password: "));
            return Console.ReadLine();
        }
        // verdeckt wie in der Oberfläche
        string? pw = Tui.Prompt(L.T("Kennwort:", "Password:"), secret: true);
        try { Console.CursorVisible = true; } catch { } // Prompt blendet den Cursor aus, die Konsole gehört danach wieder cmd
        return pw;
    }

    /// <summary>Zahl aus einem Argument; fehlt sie (wenn nötig) oder ist sie keine Zahl, ist es ein Aufruffehler (Exit 3).</summary>
    private static long? Number(Args a, string name, bool required = false)
    {
        string? v = a.Value(name);
        if (v == null)
        {
            if (required) throw new UsageException(name + L.T(" fehlt", " is missing"));
            return null;
        }
        return long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) && n >= 0 && (name == "--target-offset" || n <= int.MaxValue)
            ? n
            : throw new UsageException(L.T($"{name}: „{v}“ ist keine gültige Zahl", $"{name}: “{v}” is not a valid number"));
    }

    /// <summary>Falscher Aufruf (fehlendes oder ungültiges Argument): Exit 3.</summary>
    private sealed class UsageException(string message) : Exception(message);

    /// <summary>Fortschritt direkt in die Konsole: ohne SynchronizationContext kämen die Meldungen von Progress&lt;T&gt; durcheinander.</summary>
    private sealed class LineProgress : IProgress<RunProgress>
    {
        private readonly object _lock = new();
        private long _lastTick = Environment.TickCount64 - 1000;

        public void Report(RunProgress p)
        {
            if (p.Total <= 0) return;
            lock (_lock)
            {
                long now = Environment.TickCount64;
                if (now - _lastTick < 200 && p.Done < p.Total) return;
                _lastTick = now;
                Console.Write($"\r{p.Phase} {p.Fraction * 100:0.0} %   ");
            }
        }
    }

    private sealed class Args(string[] args)
    {
        public bool Has(string name) => args.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));

        public string? Value(string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }
    }
}

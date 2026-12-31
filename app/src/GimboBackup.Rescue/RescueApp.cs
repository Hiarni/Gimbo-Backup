using GimboBackup.Core.Disks;
using GimboBackup.Core.Imaging;
using GimboBackup.Core.Repo;
using GimboBackup.Core.Rescue;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Rescue;

/// <summary>Weg „Sicherung → Stand → Ziel → Zurückschreiben“, jeder Schritt mit Esc zurücknehmbar; geschrieben wird erst nach Sicherheitsprüfung und Eingabe der Plattennummer.</summary>
internal sealed class RescueApp(RescueConfig? config)
{
    private readonly List<FoundStore> _extra = new();
    private List<FoundStore>? _stores;
    private readonly TimeZoneInfo _zone = ZoneFor(config);

    public int Run()
    {
        Tui.Init();
        try { Console.TreatControlCAsInput = true; } catch { } // Strg+C soll nie mitten im Schreiben alles beenden
        Tui.Header();
        Tui.Line(L.T("Die Rettungsumgebung wird vorbereitet …", "Preparing the rescue environment …"));
        PeEnvironment.Prepare(config?.KeyboardLayout);

        while (true)
        {
            var actions = new List<(Tui.Item Item, Action Run)>
            {
                (new(L.T("Windows oder eine Platte zurückschreiben", "Restore Windows or a disk"),
                     L.T("Sicherung wählen, Stand wählen, zurückschreiben, auch auf eine neue Platte", "Choose backup and restore point, write it back, also to a new disk")), Restore),
                (new(L.T("Netzwerkordner verbinden", "Connect network folder"),
                     L.T("Wenn die Sicherung auf einem NAS oder einem anderen PC liegt", "If the backup is on a NAS or another PC")), Network),
                (new(L.T("BitLocker-Laufwerk entsperren", "Unlock BitLocker drive"),
                     L.T("Mit dem 48-stelligen Wiederherstellungsschlüssel", "With the 48-digit recovery key")), BitLocker),
            };
            if (PeEnvironment.HasRecoveryMenu)
                actions.Add((new(L.T("Windows-Wiederherstellungsoptionen", "Windows recovery options"),
                                 L.T("Starthilfe, Systemwiederherstellung, Updates deinstallieren", "Startup repair, System Restore, uninstall updates")), PeEnvironment.OpenRecoveryMenu));
            actions.Add((new(L.T("Eingabeaufforderung", "Command prompt"), L.T("Für Fachleute", "For experts")), PeEnvironment.CommandPrompt));
            actions.Add((new(L.T("Neu starten", "Restart")), PeEnvironment.Reboot));
            actions.Add((new(L.T("Ausschalten", "Shut down")), PeEnvironment.Shutdown));

            int i = Tui.Menu(() =>
            {
                Tui.Header();
                Tui.Title(L.T("Was möchtest du tun?", "What would you like to do?"));
                if (config != null)
                    Tui.Muted(L.T($"Rettung für {config.Machine}, erstellt am {Show(config.Created):d}.", $"Rescue for {config.Machine}, created on {Show(config.Created):d}."));
                Console.WriteLine();
            }, actions.Select(a => a.Item).ToList(), hint: L.T("↑ ↓ wählen · Enter bestätigen", "↑ ↓ select · Enter confirm") + (PeEnvironment.IsPe ? "" : L.T(" · Esc beenden", " · Esc quit")));
            if (i < 0)
            {
                if (!PeEnvironment.IsPe) return 0;
                continue;
            }
            try { actions[i].Run(); }
            catch (Exception ex)
            {
                Tui.Header();
                Tui.Error(ex.Message);
                Tui.Pause();
            }
        }
    }

    private sealed class Choice
    {
        public FoundStore? Store;
        public Repository? Repo;
        public SnapshotManifest? Snapshot;
        public ChunkReader? Reader; // Lesemarke ab dem Laden des Stands bis zum Ende (endet mit Repo.Dispose)
        public DiskImage? Disk;
        public PartitionImage? Partition; // null = ganze Platte
        public DiskInfo? Target;
        public PartitionInfo? TargetPartition;
        public DiskCatalogSnapshot? Catalog;
    }

    private void Restore()
    {
        var c = new Choice();
        int step = 0;
        try
        {
            // Schritte als kleine Zustandsmaschine: Esc führt jeweils einen Schritt zurück
            while (step >= 0)
            {
                step = step switch
                {
                    0 => PickStore(c) ? 1 : -1,
                    1 => OpenStore(c) ? 2 : 0,
                    2 => PickSnapshot(c) ? 3 : 0, // zurück aus der Standauswahl schließt den Speicher: neu öffnen bzw. wählen
                    3 => PickDiskImage(c, out _) ? 4 : 2,
                    4 => PickMode(c) ? 5 : (c.Snapshot!.Disks.Count > 1 ? 3 : 2),
                    5 => PickTarget(c) ? (c.Partition == null ? 7 : 6) : 4,
                    6 => PickTargetPartition(c) ? 7 : 5,
                    7 => ConfirmAndRun(c) is null ? (c.Partition == null ? 5 : 6) : -1,
                    _ => -1,
                };
            }
        }
        finally
        {
            c.Repo?.Dispose();
        }
    }

    private bool PickStore(Choice c)
    {
        while (true)
        {
            if (_stores == null)
            {
                Tui.Header(Step(1, L.T("Sicherung wählen", "Choose backup")));
                Tui.Line(L.T("Sicherungen werden auf allen Laufwerken gesucht …", "Searching all drives for backups …"));
                _stores = StoreFinder.Find(config);
            }
            var all = _stores.Concat(_extra.Where(e => !_stores.Any(s => s.Folder.Equals(e.Folder, StringComparison.OrdinalIgnoreCase)))).ToList();
            var items = all.Select(s => new Tui.Item(
                s.Name + (s.Machine != null ? "  ·  PC " + s.Machine : ""),
                s.Folder + (s.Latest is { } t ? L.T(" · neuester Stand ", " · latest ") + Show(t).ToString("g") : "")
                         + (s.Encrypted ? L.T(" · verschlüsselt", " · encrypted") : ""))).ToList();
            items.Add(new(L.T("Ordner selbst angeben …", "Enter folder …")));
            items.Add(new(L.T("Netzwerkordner verbinden …", "Connect network folder …")));
            items.Add(new(L.T("Erneut suchen", "Search again"), L.T("Nachdem eine Platte angesteckt oder ein Laufwerk entsperrt wurde", "After plugging in a disk or unlocking a drive")));
            int i = Tui.Menu(() =>
            {
                Tui.Header(Step(1, L.T("Sicherung wählen", "Choose backup")));
                if (all.Count == 0)
                {
                    Tui.Warn(L.T("Keine Sicherung gefunden.", "No backup found."));
                    Tui.Muted(L.T("Ist die Platte mit den Sicherungen angeschlossen? Liegt sie im Netzwerk, zuerst den Ordner verbinden. BitLocker-Laufwerke vorher im Hauptmenü entsperren.",
                                  "Is the disk with the backups connected? If it is on the network, connect the folder first. Unlock BitLocker drives in the main menu first."));
                }
                else Tui.Title(L.T("Welche Sicherung soll zurückgeschrieben werden?", "Which backup should be restored?"));
            }, items);
            if (i < 0) return false;
            if (i < all.Count)
            {
                c.Store = all[i];
                return true;
            }
            int extra = i - all.Count;
            if (extra == 0)
            {
                Tui.Header(Step(1, L.T("Sicherung wählen", "Choose backup")));
                string? path = Tui.Prompt(L.T("Ordner (z. B. D:\\Gimbo Backup\\Windows-System):", "Folder (e.g. D:\\Gimbo Backup\\Windows-System):"));
                if (string.IsNullOrWhiteSpace(path)) continue;
                AddFound(path.Trim().Trim('"'));
            }
            else if (extra == 1) Network();
            else _stores = null;
        }
    }

    private void AddFound(string path)
    {
        try
        {
            var found = Repository.Exists(path) ? [StoreFinder.Describe(Path.GetFullPath(path), Path.GetFileName(Path.TrimEndingDirectorySeparator(path)))] : StoreFinder.FindIn(path);
            if (found.Count == 0)
            {
                Tui.Warn(L.T("Dort liegt keine Sicherung von Gimbo Backup.", "There is no Gimbo Backup backup there."));
                Tui.Pause();
            }
            _extra.AddRange(found);
        }
        catch (Exception ex)
        {
            Tui.Error(ex.Message);
            Tui.Pause();
        }
    }

    private bool OpenStore(Choice c)
    {
        var s = c.Store!;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            Tui.Header(Step(2, L.T("Sicherung öffnen", "Open backup")));
            Tui.Line(s.Name);
            Tui.Muted(s.Folder);
            Console.WriteLine();
            string? pw = null;
            if (s.Encrypted)
            {
                pw = Tui.Prompt(L.T("Kennwort der Sicherung:", "Backup password:"), secret: true);
                if (pw == null) return false;
            }
            Tui.Line(L.T("Wird geöffnet …", "Opening …"));
            try
            {
                c.Repo = Repository.Open(s.Folder, pw);
                return true;
            }
            catch (WrongPasswordException)
            {
                Tui.Error(L.T("Das Kennwort passt nicht.", "The password does not match."));
                Tui.Muted(L.T("Tipp: Tastaturbelegung prüfen (z/y, Umlaute, Sonderzeichen wie @ und -).", "Tip: check the keyboard layout (z/y, umlauts, symbols like @ and -)."));
                Tui.Pause();
            }
            catch (Exception ex) when (ex is RepoException or IOException or UnauthorizedAccessException)
            {
                Tui.Error(L.T("Die Sicherung lässt sich nicht öffnen: ", "The backup cannot be opened: ") + ex.Message);
                Tui.Pause();
                return false;
            }
        }
        return false;
    }

    private bool PickSnapshot(Choice c)
    {
        var list = c.Repo!.ListSnapshots().Reverse().ToList();
        if (list.Count == 0)
        {
            Tui.Header(Step(2, L.T("Stand wählen", "Choose restore point")));
            Tui.Warn(L.T("Diese Sicherung enthält noch keinen Stand.", "This backup has no restore point yet."));
            Tui.Pause();
            c.Repo.Dispose();
            c.Repo = null;
            c.Reader = null;
            return false;
        }
        var items = list.Select((s, n) => new Tui.Item(
            $"{Show(s.Created):g}  ·  {s.JobName}" + (n == 0 ? L.T("  (neuester)", "  (latest)") : ""),
            Fmt.Bytes(s.TotalBytes) + (string.IsNullOrWhiteSpace(s.Machine) ? "" : " · PC " + s.Machine)
                + (s.Pinned ? L.T(" · angeheftet", " · pinned") : "") + (string.IsNullOrWhiteSpace(s.Note) ? "" : " · " + s.Note))).ToList();
        int i = Tui.Menu(() =>
        {
            Tui.Header(Step(2, L.T("Stand wählen", "Choose restore point")));
            Tui.Title(L.T($"Welcher Stand von „{c.Store!.Name}“?", $"Which restore point of “{c.Store!.Name}”?"));
            if (c.Repo.DamagedSnapshots.Count > 0)
                Tui.Warn(L.T($"{c.Repo.DamagedSnapshots.Count} Stand/Stände ließen sich nicht lesen und fehlen in der Liste.", $"{c.Repo.DamagedSnapshots.Count} restore point(s) could not be read and are missing from the list."));
        }, items);
        if (i < 0)
        {
            c.Repo.Dispose();
            c.Repo = null;
            c.Reader = null;
            return false;
        }
        Tui.Header(Step(2, L.T("Stand wählen", "Choose restore point")));
        Tui.Line(L.T("Stand wird geladen …", "Loading restore point …"));
        // Lesemarke vor dem Laden: während Zielwahl und Bestätigung löscht ein Aufräumen anderswo die Packs des Stands nicht
        c.Reader ??= c.Repo.OpenReader();
        c.Snapshot = c.Repo.LoadSnapshot(list[i].Id);
        if (c.Snapshot.Disks.Count == 0)
        {
            Tui.Warn(L.T("Dieser Stand enthält keine Platte (Ordner-Sicherung?).", "This restore point contains no disk (folder backup?)."));
            Tui.Pause();
            return PickSnapshot(c);
        }
        return true;
    }

    private bool PickDiskImage(Choice c, out bool auto)
    {
        var disks = c.Snapshot!.Disks;
        auto = disks.Count == 1;
        if (auto)
        {
            c.Disk = disks[0];
            return true;
        }
        var items = disks.Select(d => new Tui.Item(ImageDiskText(d), PartsText(d))).ToList();
        int i = Tui.Menu(() =>
        {
            Tui.Header(Step(2, L.T("Platte aus dem Stand wählen", "Choose disk from the restore point")));
            Tui.Title(L.T("Dieser Stand enthält mehrere Platten. Welche soll zurückgeschrieben werden?", "This restore point contains several disks. Which one should be restored?"));
        }, items, Math.Max(0, disks.FindIndex(d => d.IsSystem)));
        if (i < 0) return false;
        c.Disk = disks[i];
        return true;
    }

    private bool PickMode(Choice c)
    {
        var d = c.Disk!;
        bool whole = !d.Partial && !Extended(c);
        var items = new List<Tui.Item>
        {
            new(whole ? L.T("Ganze Platte zurückschreiben (empfohlen)", "Restore the whole disk (recommended)") : L.T("Ganze Platte zurückschreiben", "Restore the whole disk"),
                d.Partial ? L.T("Nicht möglich: gesichert wurden nur einzelne Partitionen", "Not possible: only some partitions were backed up")
                : !whole ? L.T("Nicht möglich: die Platte hatte eine erweiterte Partition", "Not possible: the disk had an extended partition")
                          : L.T("Partitionstabelle und alle Partitionen, Windows startet danach wie zum Zeitpunkt der Sicherung", "Partition table and all partitions, Windows then starts as it was at backup time"),
                Enabled: whole),
            new(L.T("Eine Partition zurückschreiben", "Restore one partition"),
                L.T("Etwa nur C:. Die anderen Partitionen der Zielplatte bleiben, wie sie sind", "For example only C:. The other partitions of the target disk stay as they are")),
        };
        int i = Tui.Menu(() =>
        {
            Tui.Header(Step(3, L.T("Was zurückschreiben?", "What to restore?")));
            Tui.Line(ImageDiskText(d));
            Tui.Muted(PartsText(d));
            Console.WriteLine();
        }, items, whole ? 0 : 1);
        if (i < 0) return false;
        // Eine vorher gewählte Zielpartition gilt nach dem Zurückgehen nicht mehr (sonst würde „ganze Platte“ in eine Partition schreiben)
        c.TargetPartition = null;
        if (i == 0)
        {
            c.Partition = null;
            return true;
        }
        var parts = d.Partitions.OrderBy(p => p.Offset).ToList();
        int j = Tui.Menu(() =>
        {
            Tui.Header(Step(3, L.T("Partition wählen", "Choose partition")));
            Tui.Title(L.T("Welche Partition aus dem Stand?", "Which partition from the restore point?"));
        }, parts.Select(p => new Tui.Item(PartText(p), L.T($"Belegt {Fmt.Bytes(p.UsedBytes)}", $"Used {Fmt.Bytes(p.UsedBytes)}"))).ToList(), Math.Max(0, parts.FindIndex(p => p.IsWindows)));
        if (j < 0) return PickMode(c);
        c.Partition = parts[j];
        return true;
    }

    private bool PickTarget(Choice c)
    {
        while (true)
        {
            Tui.Header(Step(4, L.T("Zielplatte wählen", "Choose target disk")));
            Tui.Line(L.T("Platten werden gelesen …", "Reading disks …"));
            var catalog = DiskCatalog.Read();
            c.Catalog = catalog;
            // Ganze Platte: die mit der Sicherung ist gesperrt. Einzelne Partition: nur die Partition mit der Sicherung (nächster Schritt)
            var repoDisks = c.Partition == null ? DiskCatalog.DisksForPath(c.Repo!.Folder, catalog) : [];
            // der Stick, von dem gerade gestartet wurde, ist nie ein Ziel (auch nicht für eine einzelne Partition)
            var stickDisks = RescueLogFile.StickRoots().SelectMany(r => DiskCatalog.DisksForPath(r, catalog)).ToHashSet();
            var disks = catalog.Disks.OrderBy(d => d.Number).ToList();
            var img = c.Disk!;
            int pre = disks.FindIndex(d => IsOriginal(img, d) && !repoDisks.Contains(d.Number) && !stickDisks.Contains(d.Number));
            var items = disks.Select(d =>
            {
                bool holdsBackup = repoDisks.Contains(d.Number), stick = stickDisks.Contains(d.Number);
                string mark = IsOriginal(img, d) ? L.T("  * Originalplatte", "  * original disk") : "";
                string detail = holdsBackup ? L.T("Hier liegt die Sicherung, darauf kann nicht zurückgeschrieben werden", "The backup is stored here, it cannot be the target")
                                : stick ? L.T("Rettungsstick, darauf kann nicht zurückgeschrieben werden", "Rescue stick, it cannot be the target")
                                : CurrentText(d);
                return new Tui.Item($"{L.T("Platte", "Disk")} {d.Number}: {d.Display}{mark}", detail, Enabled: !holdsBackup && !stick && d.Unsupported == null);
            }).ToList();
            items.Add(new(L.T("Liste aktualisieren", "Refresh list"), L.T("Nachdem eine Platte angeschlossen wurde", "After connecting a disk")));
            int i = Tui.Menu(() =>
            {
                Tui.Header(Step(4, L.T("Zielplatte wählen", "Choose target disk")));
                Tui.Title(L.T("Auf welche Platte?", "To which disk?"));
                Tui.Muted(L.T($"Aus der Sicherung: {ImageDiskText(img)}", $"From the backup: {ImageDiskText(img)}"));
                Console.WriteLine();
            }, items, pre >= 0 ? pre : 0, digits: false); // Platten zählen ab 0: Taste „1“ wählte sonst Platte 0
            if (i < 0) return false;
            if (i == disks.Count) continue;
            c.Target = disks[i];
            c.TargetPartition = null; // gehörte zur vorher gewählten Platte
            return true;
        }
    }

    private static bool Extended(Choice c) => c.Snapshot!.Meta.ContainsKey(ImageMeta.ExtendedKey(c.Disk!.Number));

    private bool PickTargetPartition(Choice c)
    {
        var src = c.Partition!;
        var parts = c.Target!.Partitions.Where(p => !PartitionTypes.IsContainer(p.MbrType)).OrderBy(p => p.Offset).ToList();
        var repo = c.Catalog != null ? DiskCatalog.ExtentsForPath(c.Repo!.Folder, c.Catalog) : [];
        bool HoldsBackup(PartitionInfo p) => repo.Any(e => e.Disk == c.Target!.Number && e.Offset < p.End && p.Offset < e.Offset + e.Length);
        var items = parts.Select(p => new Tui.Item(
            $"{p.Display} · {Fmt.Bytes(p.Length)}",
            HoldsBackup(p) ? L.T("Hier liegt die Sicherung, darauf kann nicht zurückgeschrieben werden", "The backup is stored here, it cannot be the target")
            : p.Length < src.Length ? L.T($"Zu klein (gebraucht {Fmt.Bytes(src.Length)})", $"Too small ({Fmt.Bytes(src.Length)} needed)") : PartitionTypes.RoleText(p.Role),
            Enabled: p.Length >= src.Length && !HoldsBackup(p))).ToList();
        if (items.Count == 0 || items.All(x => !x.Enabled))
        {
            Tui.Header(Step(4, L.T("Zielpartition wählen", "Choose target partition")));
            // „Ganze Platte“ geht mit diesem Stand nicht: nicht dorthin zurückschicken
            if (c.Disk!.Partial || Extended(c))
                Tui.Warn(L.T($"Auf dieser Platte gibt es keine Partition mit mindestens {Fmt.Bytes(src.Length)}. Bitte zuerst eine anlegen: im Hauptmenü „Eingabeaufforderung“ wählen, dort mit diskpart eine Partition mit {(src.Length + (1 << 20) - 1) >> 20} MB erstellen (create partition primary size=…), dann hier weitermachen.",
                             $"This disk has no partition of at least {Fmt.Bytes(src.Length)}. Please create one first: choose “Command prompt” in the main menu, create a partition of {(src.Length + (1 << 20) - 1) >> 20} MB with diskpart (create partition primary size=…), then continue here."));
            else
                Tui.Warn(L.T($"Auf dieser Platte gibt es keine Partition mit mindestens {Fmt.Bytes(src.Length)}. Für eine leere oder neue Platte „Ganze Platte zurückschreiben“ wählen.",
                         $"This disk has no partition of at least {Fmt.Bytes(src.Length)}. For an empty or new disk choose “Restore the whole disk”."));
            Tui.Pause();
            return false;
        }
        int pre = parts.FindIndex(p => p.Offset == src.Offset && p.Length >= src.Length);
        int i = Tui.Menu(() =>
        {
            Tui.Header(Step(4, L.T("Zielpartition wählen", "Choose target partition")));
            Tui.Title(L.T($"In welche Partition soll {PartText(src)}?", $"Into which partition should {PartText(src)} go?"));
        }, items, pre >= 0 ? pre : items.FindIndex(x => x.Enabled), digits: false);
        if (i < 0) return false;
        c.TargetPartition = parts[i];
        return true;
    }

    /// <summary>Zusammenfassung, Sicherheitsprüfung, Bestätigung mit der Plattennummer, dann Schreiben. null = zurück.</summary>
    private bool? ConfirmAndRun(Choice c)
    {
        var src = new SnapshotManifestRef(c.Snapshot!, c.Disk!, c.Partition);
        var catalog = DiskCatalog.Read();
        var target = catalog.Disk(c.Target!.Number);
        if (target == null || !c.Target.Identity.Describes(target)) // Nummer allein reicht nicht: gleich große Platten ohne Seriennummer können die Plätze tauschen
        {
            Tui.Header(Step(5, L.T("Prüfen", "Check")));
            Tui.Warn(L.T("Die Zielplatte hat sich geändert. Bitte neu wählen.", "The target disk has changed. Please choose again."));
            Tui.Pause();
            return null;
        }
        bool keepIds = c.Partition == null && RestoreSafety.SuggestKeepIds(c.Disk!, catalog, target.Number);
        if (c.Partition != null && c.TargetPartition == null) return null; // Zielpartition fehlt: zurück zur Auswahl
        long? offset = c.Partition != null ? c.TargetPartition!.Offset : null;
        var issues = WindowsRestore.Check(src, c.Target.Identity, offset, keepIds, [c.Repo!.Folder], catalog);
        bool allowed = RestoreSafety.IsAllowed(issues);

        Tui.Header(Step(5, L.T("Prüfen und bestätigen", "Check and confirm")));
        Tui.Title(L.T("Zusammenfassung", "Summary"));
        Row(L.T("Sicherung", "Backup"), $"{c.Store!.Name}  ({c.Store.Folder})");
        if (!string.IsNullOrWhiteSpace(c.Snapshot!.Machine)) Row("PC", c.Snapshot.Machine + (string.IsNullOrWhiteSpace(c.Snapshot.OsVersion) ? "" : " · " + c.Snapshot.OsVersion));
        Row(L.T("Stand", "Restore point"), $"{Show(c.Snapshot!.Created):g} · {Fmt.Bytes(c.Snapshot.TotalBytes)}" + (string.IsNullOrWhiteSpace(c.Snapshot.Note) ? "" : " · " + c.Snapshot.Note));
        Row(L.T("Von", "From"), c.Partition == null ? ImageDiskText(c.Disk!) : PartText(c.Partition));
        Row(L.T("Nach", "To"), $"{L.T("Platte", "Disk")} {target.Number}: {target.Display}" + (c.Partition != null && c.TargetPartition != null ? $" · {c.TargetPartition.Display}" : ""));
        if (c.Partition == null)
            Row(L.T("Kennungen", "IDs"), keepIds ? L.T("wie im Original (Windows startet ohne Anpassung)", "as in the original (Windows starts unchanged)")
                                                  : L.T("neu, Windows-Start wird danach eingerichtet", "new, Windows boot is set up afterwards"));
        Console.WriteLine();
        foreach (var it in issues.OrderByDescending(x => x.Severity))
        {
            switch (it.Severity)
            {
                case SafetySeverity.Blocker: Tui.Error("X " + it.Text); break;
                case SafetySeverity.Warning: Tui.Warn("! " + it.Text); break;
                default: Tui.Muted("· " + it.Text); break;
            }
        }
        Console.WriteLine();
        if (!allowed)
        {
            Tui.Error(L.T("So lässt sich nicht zurückschreiben. Bitte eine andere Zielplatte oder einen anderen Weg wählen.", "This cannot be restored like this. Please choose another target disk or option."));
            Tui.Pause();
            return null;
        }
        Tui.Line(c.Partition == null
            ? L.T($"Alles auf Platte {target.Number} wird überschrieben.", $"Everything on disk {target.Number} will be overwritten.")
            : L.T($"Die Partition {c.TargetPartition!.Display} wird überschrieben.", $"Partition {c.TargetPartition!.Display} will be overwritten."), ConsoleColor.Yellow);
        string? answer = Tui.Prompt(L.T($"Zur Bestätigung die Plattennummer {target.Number} eingeben (Esc = zurück):", $"To confirm, type the disk number {target.Number} (Esc = back):"));
        if (answer == null || answer.Trim() != target.Number.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            if (answer != null)
            {
                Tui.Warn(L.T("Die Nummer stimmt nicht, es wurde nichts geschrieben.", "The number does not match, nothing was written."));
                Tui.Pause();
            }
            return null;
        }

        return Execute(c, src, c.Target.Identity, keepIds, offset, issues.Any(x => x.Code == "original-connected"));
    }

    private bool Execute(Choice c, SnapshotManifestRef src, DiskIdentity target, bool keepIds, long? offset, bool originalConnected)
    {
        Tui.Header(Step(6, L.T("Zurückschreiben", "Restoring")));
        Tui.Line(L.T("Bitte den PC nicht ausschalten und keine Platte abziehen.", "Please do not switch off the PC or unplug any disk."), ConsoleColor.Yellow);
        Console.WriteLine();
        using var log = new RescueLog();
        var progress = new ConsoleProgress();
        RestoreResult? result = null;
        string? error = null;
        try
        {
            var repo = c.Repo!;
            var reader = c.Reader ??= repo.OpenReader(); // Lesemarke steht meist schon seit der Standwahl
            var options = new RestoreOptions { NewIds = !keepIds };
            result = offset is long o
                ? WindowsRestore.RestorePartitionAsync(src, reader, target, o, options, [repo.Folder], progress, null, log).GetAwaiter().GetResult()
                : WindowsRestore.RestoreDiskAsync(src, reader, target, options, [repo.Folder], progress, null, log).GetAwaiter().GetResult();
        }
        catch (RestoreRefusedException ex)
        {
            error = string.Join("\n", ex.Issues.Select(i => i.Text));
            log.Info(L.T("Abgelehnt: ", "Refused: ") + error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            log.Error(ex.ToString());
        }
        progress.Finish();
        Console.WriteLine();
        Console.WriteLine();
        // Warnung (z. B. Windows-Start nicht eingerichtet): geschrieben und geprüft, aber mit Hinweis statt „Fertig“
        bool ok = error == null && result?.Outcome is RunOutcome.Success or RunOutcome.Warning;
        if (ok) log.Info(result!.Summary);
        // Das Temp-Verzeichnis liegt in der Rettungsumgebung im Arbeitsspeicher: Protokoll zur Sicherung oder auf den Stick kopieren
        string? saved = log.Path != null ? RescueLogFile.CopyTo(log.Path, [c.Repo!.Folder, .. RescueLogFile.StickRoots()]) : null;
        if (ok)
        {
            if (result!.Outcome == RunOutcome.Warning) Tui.Warn("!  " + L.T("Fertig, mit Warnung. ", "Done, with a warning. ") + result.Summary);
            else Tui.Ok("OK  " + L.T("Fertig. ", "Done. ") + result.Summary);
            if (result.VerifyErrors == 0 && result.VerifiedBytes > 0)
                Tui.Ok("OK  " + L.T($"Geprüft: {Fmt.Bytes(result.VerifiedBytes)} stimmen mit der Sicherung überein.", $"Verified: {Fmt.Bytes(result.VerifiedBytes)} match the backup."));
        }
        else
        {
            Tui.Error("X  " + (error ?? result?.Summary ?? L.T("Zurückschreiben fehlgeschlagen.", "Restore failed.")));
        }
        foreach (var p in log.Problems.Distinct().Take(8)) Tui.Warn("! " + p);
        if (ok && originalConnected) Tui.Warn("! " + L.T("Vor dem Neustart auch die Originalplatte abziehen, sonst kann das neue Windows mit C: der alten Platte arbeiten.",
                                                        "Before restarting, also disconnect the original disk, otherwise the new Windows may use C: of the old disk."));
        if (log.Path != null) Tui.Muted(RescueLogFile.Note(saved, log.Path));
        Console.WriteLine();

        var items = new List<Tui.Item>
        {
            new(L.T("Neu starten", "Restart"), ok ? L.T("Vorher den Rettungsstick abziehen", "Unplug the rescue stick first") : null),
            new(L.T("Zurück zum Hauptmenü", "Back to main menu")),
            new(L.T("Ausschalten", "Shut down")),
        };
        var lines = Console.CursorTop;
        int i = Tui.Menu(() => { try { Console.SetCursorPosition(0, lines); } catch { } }, items, ok ? 0 : 1, L.T("↑ ↓ wählen · Enter bestätigen", "↑ ↓ select · Enter confirm"));
        if (i == 0) PeEnvironment.Reboot();
        if (i == 2) PeEnvironment.Shutdown();
        return ok;
    }

    private void Network()
    {
        Tui.Header(L.T("Netzwerkordner verbinden", "Connect network folder"));
        Tui.Muted(L.T("Die Netzwerkverbindung (Kabel oder WLAN, das Windows schon kannte) wird beim Verbinden gestartet. Mit Esc abbrechen.",
                      "The network connection (cable, or Wi-Fi Windows already knew) is started when connecting. Esc cancels."));
        Console.WriteLine();
        string? unc = Tui.Prompt(L.T("Ordner (z. B. \\\\nas\\sicherung):", "Folder (e.g. \\\\nas\\backup):"), initial: "\\\\");
        if (string.IsNullOrWhiteSpace(unc) || unc.Trim() == "\\\\") return;
        unc = unc.Trim();
        string? user = Tui.Prompt(L.T("Benutzername (leer = ohne):", "User name (empty = none):"));
        if (user == null) return;
        string? pw = user.Length > 0 ? Tui.Prompt(L.T("Kennwort:", "Password:"), secret: true) : "";
        if (pw == null) return;
        Tui.Line(L.T("Verbinde …", "Connecting …"));
        string? err = PeEnvironment.ConnectShare(unc, user, pw);
        if (err != null)
        {
            Tui.Error(L.T("Verbinden fehlgeschlagen: ", "Connecting failed: ") + err);
            Tui.Pause();
            return;
        }
        Tui.Line(L.T("Verbunden. Sicherungen werden gesucht …", "Connected. Searching for backups …"));
        var found = StoreFinder.FindIn(unc);
        _extra.AddRange(found.Where(f => !_extra.Any(e => e.Folder.Equals(f.Folder, StringComparison.OrdinalIgnoreCase))));
        if (found.Count == 0) Tui.Warn(L.T("Verbunden, aber dort wurde keine Sicherung gefunden. Unter „Ordner selbst angeben“ lässt sich ein tieferer Ordner eingeben.",
                                           "Connected, but no backup was found there. Use “Enter folder” for a deeper folder."));
        else Tui.Ok(L.T($"{found.Count} Sicherung(en) gefunden, sie stehen jetzt in der Liste.", $"{found.Count} backup(s) found, they are now in the list."));
        Tui.Pause();
    }

    private void BitLocker()
    {
        Tui.Header(L.T("BitLocker-Laufwerk entsperren", "Unlock BitLocker drive"));
        Tui.Line(L.T("Gesperrte Laufwerke werden gesucht …", "Searching for locked drives …"));
        var locked = PeEnvironment.LockedVolumes();
        if (locked.Count == 0)
        {
            Tui.Ok(L.T("Kein gesperrtes BitLocker-Laufwerk gefunden.", "No locked BitLocker drive found."));
            Tui.Pause();
            return;
        }
        int i = Tui.Menu(() =>
        {
            Tui.Header(L.T("BitLocker-Laufwerk entsperren", "Unlock BitLocker drive"));
            Tui.Title(L.T("Welches Laufwerk?", "Which drive?"));
        }, locked.Select(l => new Tui.Item(l)).ToList());
        if (i < 0) return;
        Tui.Header(L.T("BitLocker-Laufwerk entsperren", "Unlock BitLocker drive"));
        Tui.Muted(L.T("Den Wiederherstellungsschlüssel findest du im Microsoft-Konto (aka.ms/myrecoverykey) oder auf dem Ausdruck.",
                      "You find the recovery key in your Microsoft account (aka.ms/myrecoverykey) or on the printout."));
        Console.WriteLine();
        string? key = Tui.Prompt(L.T($"Wiederherstellungsschlüssel für {locked[i]}:", $"Recovery key for {locked[i]}:"));
        if (string.IsNullOrWhiteSpace(key)) return;
        string? err = PeEnvironment.UnlockBitLocker(locked[i], key);
        if (err == null)
        {
            Tui.Ok(L.T($"{locked[i]} ist entsperrt.", $"{locked[i]} is unlocked."));
            _stores = null; // neu suchen
        }
        else Tui.Error(L.T("Entsperren fehlgeschlagen: ", "Unlocking failed: ") + err);
        Tui.Pause();
    }

    private static string Step(int n, string text) => L.T($"Schritt {n} von 6  ·  {text}", $"Step {n} of 6  ·  {text}");

    private static void Row(string label, string value)
    {
        Tui.Write("  " + label.PadRight(12), ConsoleColor.DarkGray);
        Tui.Write(Tui.Fit(value, Tui.Width - 18), ConsoleColor.White);
        Console.WriteLine();
    }

    private static string ImageDiskText(DiskImage d) =>
        $"{L.T("Platte", "Disk")} {d.Number}: {(d.Model.Length > 0 ? d.Model : L.T("Platte", "Disk"))} · {Fmt.Bytes(d.Size)} · {d.Style}" +
        (d.IsSystem ? L.T(" · Windows", " · Windows") : "") + (d.Partial ? L.T(" · nur einzelne Partitionen", " · some partitions only") : "");

    private static string PartsText(DiskImage d) => string.Join(", ", d.Partitions.OrderBy(p => p.Offset).Select(PartText));

    private static string PartText(PartitionImage p)
    {
        string role = PartitionTypes.RoleText(PartitionTypes.FromManifestRole(p.Role));
        string name = p.Letter != null ? $"{p.Letter} {p.Label}".Trim() : (p.Label is { Length: > 0 } l ? l : role);
        return $"{name} ({Fmt.Bytes(p.Length)})";
    }

    private static string CurrentText(DiskInfo d)
    {
        if (d.Style == DiskStyle.Raw || d.Partitions.Count == 0) return L.T("leer", "empty");
        return L.T("Jetzt: ", "Now: ") + string.Join(", ", d.Partitions.Where(p => !PartitionTypes.IsContainer(p.MbrType)).Select(p => $"{p.Display} {Fmt.Bytes(p.Length)}"));
    }

    private static bool IsOriginal(DiskImage img, DiskInfo d) =>
        (img.Serial.Trim().Length > 0 && string.Equals(img.Serial.Trim(), d.Serial.Trim(), StringComparison.OrdinalIgnoreCase))
        || (img.DiskId != Guid.Empty && d.DiskId == img.DiskId)
        || (img.Signature != 0 && d.Signature == img.Signature);

    private DateTime Show(DateTime t)
    {
        if (t.Kind == DateTimeKind.Unspecified) return t;
        try { return TimeZoneInfo.ConvertTime(t, _zone); }
        catch { return t; }
    }

    /// <summary>Zeitzone des gesicherten PCs; ohne Angabe die dieses Windows, in der Rettungsumgebung (dort gilt immer die von Redmond) UTC.</summary>
    internal static TimeZoneInfo ZoneFor(RescueConfig? config) =>
        FindZone(config?.TimeZone) ?? (StoreFinder.IsRescueEnvironment() ? TimeZoneInfo.Utc : TimeZoneInfo.Local);

    private static TimeZoneInfo? FindZone(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch { return null; }
    }

    /// <summary>Fortschritt direkt in die Konsole (ohne SynchronizationContext), höchstens fünfmal je Sekunde.</summary>
    private sealed class ConsoleProgress : IProgress<RunProgress>
    {
        private readonly object _lock = new();
        private readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();
        private long _last = -1000;
        private RunProgress? _p;

        public void Report(RunProgress value)
        {
            lock (_lock)
            {
                _p = value;
                if (_sw.ElapsedMilliseconds - _last < 200) return;
                _last = _sw.ElapsedMilliseconds;
                Draw(value);
            }
        }

        public void Finish()
        {
            lock (_lock) if (_p != null) Draw(_p);
        }

        private static void Draw(RunProgress p)
        {
            string phase = p.Phase switch
            {
                RunPhase.Prepare => L.T("Vorbereiten", "Preparing"),
                RunPhase.Restore or RunPhase.Copy => L.T("Zurückschreiben", "Restoring"),
                RunPhase.Verify => L.T("Prüfen", "Verifying"),
                RunPhase.Done => L.T("Fertig", "Done"),
                _ => p.Phase,
            };
            string speed = p.Speed > 0 ? " · " + Fmt.Speed(p.Speed) : "";
            string eta = p.Speed > 0 && p.Total > p.Done ? " · " + L.T("noch ", "") + Fmt.Time((p.Total - p.Done) / p.Speed) + L.T("", " left") : "";
            string bytes = p.Total > 0 ? $" · {Fmt.Bytes(p.Done)} / {Fmt.Bytes(p.Total)}" : "";
            Tui.Progress(p.Fraction, phase + bytes + speed + eta);
        }
    }
}

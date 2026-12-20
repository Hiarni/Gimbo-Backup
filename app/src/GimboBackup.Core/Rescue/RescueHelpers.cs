using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using GimboBackup.Core.Runs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Rescue;

/// <summary>Fortschritt eines Teilschritts als Abschnitt (from bis to) des Gesamtbalkens, damit der Balken nie zurückspringt.</summary>
public static class RescueProgress
{
    public static RunProgress Part(string phase, long done, long total, double from, double to)
    {
        double f = total > 0 ? Math.Clamp((double)done / total, 0, 1) : 0;
        return new RunProgress(phase, (long)Math.Round((from + (to - from) * f) * 1000), 1000);
    }
}

/// <summary>
/// Ordner, in die nur Administratoren und SYSTEM schreiben dürfen (Starteintrag auf C:, Arbeitsordner unter ProgramData). Sonst
/// könnte ein normales Konto das Rettungs-Abbild austauschen, das später mit vollen Rechten startet.
/// </summary>
public static partial class SecureFolder
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier TrustedInstaller = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    /// <summary>
    /// Sichert jeden Ordner unterhalb von <paramref name="trustedBase"/> bis einschließlich <paramref name="dir"/> mit
    /// <see cref="AdminOnly"/> ab, von oben nach unten. Sonst könnte ein normales Konto einen Elternordner (etwa
    /// ProgramData\GimboBackup) vorher anlegen und darin den abgesicherten Ordner umbenennen oder austauschen.
    /// Liegt <paramref name="dir"/> nicht unter <paramref name="trustedBase"/>, wird nur er selbst abgesichert.
    /// </summary>
    public static void AdminOnlyBelow(string trustedBase, string dir)
    {
        foreach (var d in Chain(trustedBase, dir)) AdminOnly(d);
    }

    /// <summary>Die Ordner von unterhalb <paramref name="trustedBase"/> bis <paramref name="dir"/>, oberster zuerst.</summary>
    internal static List<string> Chain(string trustedBase, string dir)
    {
        string b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trustedBase));
        string d = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        if (!d.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return [d];
        var list = new List<string>();
        for (string? p = d; p != null && p.Length > b.Length; p = Path.GetDirectoryName(p)) list.Add(p);
        list.Reverse();
        return list;
    }

    /// <summary>
    /// Legt den Ordner an (falls nötig) und setzt Besitzer und Zugriffsliste: nur Administratoren und SYSTEM, nichts geerbt.
    /// Einträge darin, die einem anderen Konto (oder, war der Ordner noch nicht abgesichert, dem eigenen) gehören oder
    /// Verknüpfungen sind, werden gelöscht. Ist der Ordner selbst eine
    /// Verknüpfung (Junction, symbolischer Link), wird abgelehnt: Rechte setzen und Löschen würden sonst dem Ziel folgen.
    /// </summary>
    public static void AdminOnly(string dir)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        var di = new DirectoryInfo(full);
        RejectLink(full);
        // Dateien, die dem eigenen Konto gehören, hat nur dann sicher dieses erhöhte Programm geschrieben, wenn der Ordner schon
        // vorher abgesichert war: in einen offenen Ordner legt sie jeder nicht erhöhte Prozess desselben Kontos (erhöht gehört Neues
        // meist den Administratoren)
        SecurityIdentifier? me = null;
        try
        {
            if (di.Exists && IsAdminOnly(di.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)))
                using (var id = WindowsIdentity.GetCurrent()) me = id.User;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Rechte nicht lesbar: nicht abgesichert
        }
        // Hat ein fremdes Konto den Ordner angelegt, kann darin schon etwas untergeschoben sein: verwerfen und neu anlegen
        if (di.Exists && !IsTrustedOwner(OwnerOf(di), me))
        {
            RescueImageBuilder.TryDeleteDir(full);
            di.Refresh();
            if (di.Exists) throw NotSecure(full);
        }
        if (!di.Exists)
        {
            // Gleich mit den richtigen Rechten anlegen: so gibt es keinen Augenblick, in dem ein anderes Konto hineinschreiben kann
            var created = Build();
            created.SetOwner(Admins);
            di.Create(created);
            di.Refresh();
        }
        // Wettlauf: zwischen Prüfen und Anlegen kann ein anderes Konto den Ordner (oder eine Verknüpfung) angelegt haben
        RejectLink(full);
        var sec = di.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        if (!IsTrustedOwner(sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier, me)) throw NotSecure(full);
        // Schon abgesichert: nicht neu setzen (das würde die Rechte jedes Mal über den ganzen Inhalt neu verteilen)
        if (!IsAdminOnly(sec))
        {
            var set = Build();
            set.SetOwner(Admins);
            di.SetAccessControl(set);
            RejectLink(full);
        }
        PurgeForeign(full, me);
    }

    /// <summary>
    /// Datenordner der App (%APPDATA%\GimboBackup, Einstellungen, Verlauf, Protokolle): dort schreiben nur Administratoren und
    /// SYSTEM, das Konto selbst darf nur noch lesen. Kein Schutz für Ausführbares: das Konto kann den Ordner umbenennen und neu
    /// anlegen, darum liegen Aufgaben und Aufträge unter ProgramData. Anders als <see cref="AdminOnly"/> wird nichts gelöscht.
    /// </summary>
    public static void AdminWriteUserRead(string dir)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        RejectLink(full);
        var di = Directory.CreateDirectory(full);
        using var me = WindowsIdentity.GetCurrent();
        var want = Build();
        want.AddAccessRule(new FileSystemAccessRule(me.User!, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                                                    PropagationFlags.None, AccessControlType.Allow));
        want.SetOwner(Admins);
        // nur bei Abweichung setzen: Setzen verteilt die Rechte jedes Mal über den ganzen Inhalt (Protokolle, Verlauf)
        var sec = di.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        if (!(sec.AreAccessRulesProtected && sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier == Admins && Rules(sec) == Rules(want)))
        {
            RejectLink(full);
            di.SetAccessControl(want);
        }
    }

    private static string Rules(DirectorySecurity s) => string.Join(";", s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
        .Select(r => $"{r.IdentityReference.Value} {r.AccessControlType} {r.FileSystemRights} {r.InheritanceFlags} {r.IsInherited}").Order(StringComparer.Ordinal));

    /// <summary>Leert einen abgesicherten Ordner ganz. Bleibt etwas zurück (in Benutzung), wird abgelehnt.</summary>
    public static void Clear(string dir)
    {
        foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos()) Remove(e);
        if (Directory.EnumerateFileSystemEntries(dir).Any()) throw NotSecure(dir);
    }

    /// <summary>Löscht Einträge, die einem fremden Konto gehören oder Verknüpfungen sind (darin abgelegt, bevor der Ordner abgesichert war).</summary>
    private static void PurgeForeign(string dir, SecurityIdentifier? me)
    {
        foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            if ((e.Attributes & FileAttributes.ReparsePoint) == 0 && IsTrustedOwner(OwnerOf(e), me)) continue;
            Remove(e);
            e.Refresh();
            if (e.Exists) throw NotSecure(e.FullName);
        }
    }

    /// <summary>Löscht eine Datei oder einen Ordner; bei einer Verknüpfung nur die Verknüpfung, nie ihr Ziel.</summary>
    private static void Remove(FileSystemInfo e)
    {
        try
        {
            if (e is DirectoryInfo d)
            {
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) d.Delete(false);
                else RescueImageBuilder.TryDeleteDir(d.FullName);
            }
            else
            {
                // Bei einer Verknüpfung würde das Ändern der Attribute dem Ziel folgen
                if ((e.Attributes & FileAttributes.ReparsePoint) == 0) e.Attributes = FileAttributes.Normal;
                e.Delete();
            }
        }
        catch
        {
            // Der Aufrufer prüft, ob der Eintrag noch da ist
        }
    }

    private static void RejectLink(string path)
    {
        try
        {
            if (!Directory.Exists(path) && !File.Exists(path)) return;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) return;
        }
        catch (FileNotFoundException)
        {
            return;
        }
        catch (DirectoryNotFoundException)
        {
            return;
        }
        throw new IOException(L.T($"{path} ist eine Verknüpfung auf einen anderen Ort und wird aus Sicherheitsgründen nicht verwendet. Bitte die Verknüpfung löschen und es noch einmal versuchen.",
                                  $"{path} is a link to another location and is not used for security reasons. Please delete the link and try again."));
    }

    private static IOException NotSecure(string path) =>
        new(L.T($"{path} konnte nicht abgesichert werden: dort liegt etwas, das einem anderen Konto gehört oder gerade benutzt wird. Bitte den PC neu starten und es noch einmal versuchen.",
                $"{path} could not be secured: something there belongs to another account or is in use. Please restart the PC and try again."));

    /// <summary>Gehört Administratoren, erbt nichts und lässt nur Administratoren und SYSTEM zu.</summary>
    internal static bool IsAdminOnly(DirectorySecurity sec)
    {
        if (!sec.AreAccessRulesProtected || sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier != Admins) return false;
        var rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        return rules.Count > 0 && rules.All(r => r.AccessControlType == AccessControlType.Allow
                                                 && (r.IdentityReference as SecurityIdentifier == Admins || r.IdentityReference as SecurityIdentifier == SystemSid));
    }

    /// <summary>Ist der Ordner (keine Verknüpfung) mit <see cref="AdminOnly"/> abgesichert, kann also nur ein Administrator darin schreiben?</summary>
    public static bool IsAdminOnly(string dir)
    {
        try
        {
            var di = new DirectoryInfo(dir);
            return di.Exists && (di.Attributes & FileAttributes.ReparsePoint) == 0
                && IsAdminOnly(di.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Zugriffsliste ohne Vererbung von oben: Administratoren und SYSTEM Vollzugriff, gilt auch für alles darin.</summary>
    internal static DirectorySecurity Build()
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        sec.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(SystemSid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        return sec;
    }

    /// <summary>
    /// Besitzer, den ein normales Konto nicht setzen kann: Administratoren, SYSTEM, TrustedInstaller (Dateien von DISM), dazu
    /// <paramref name="me"/> (das eigene Konto, nur in einem schon vorher abgesicherten Ordner). null = unbekannt, gilt als fremd.
    /// </summary>
    internal static bool IsTrustedOwner(SecurityIdentifier? owner, SecurityIdentifier? me) =>
        owner != null && (owner == Admins || owner == SystemSid || owner == TrustedInstaller || owner == me);

    /// <summary>
    /// Gehört der Ordner bzw. die Datei Administratoren oder SYSTEM? Ein normales Konto kann diesen Besitzer nicht setzen. Fehlt
    /// der Pfad oder ist er eine Verknüpfung (der Besitzer wäre der des Ziels): false.
    /// </summary>
    public static bool OwnedByAdmins(string path)
    {
        FileSystemInfo e = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (!e.Exists || (e.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        var owner = OwnerOf(e);
        return owner == Admins || owner == SystemSid;
    }

    /// <summary>
    /// Kann ein Konto ohne Administratorrechte die EXE austauschen (oder eine DLL daneben legen)? Ja, wenn EXE oder Ordner nicht
    /// Administratoren, SYSTEM oder TrustedInstaller gehören oder ein anderes Konto dort schreiben darf, oder wenn es einen
    /// Ordner darüber umbenennen kann. Für Einträge der Aufgabenplanung, die mit höchsten Rechten starten.
    /// </summary>
    public static bool UserWritable(string exe)
    {
        var file = new FileInfo(Path.GetFullPath(exe));
        // Als eingebautes Administrator-Konto oder ohne UAC installiert, gehören die Dateien dem Konto selbst (nicht den Administratoren)
        var self = UnsplitAdmin();
        if (Writable(file.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access), Change, self)) return true;
        for (var d = file.Directory; d != null; d = d.Parent)
            if (Writable(d.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access),
                    d.FullName == file.DirectoryName ? Change : d.Parent == null ? RootRename : Rename, self))
                return true;
        return false;
    }

    /// <summary>
    /// Das eigene Konto, wenn es keinen Prozess ohne Administratorrechte haben kann: dieser Prozess läuft erhöht und ohne gefilterten
    /// Zwilling (TokenElevationTypeDefault, also eingebautes Administrator-Konto oder UAC aus). Sonst (geteiltes Token, normales Konto) null.
    /// </summary>
    internal static SecurityIdentifier? UnsplitAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            const int TokenElevationType = 18, TokenElevation = 20, TokenElevationTypeDefault = 1;
            var token = id.AccessToken;
            if (!GetTokenInformation(token, TokenElevationType, out int type, sizeof(int), out _) || type != TokenElevationTypeDefault) return null;
            if (!GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _) || elevated == 0) return null;
            return id.User;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token, int infoClass, out int info, int length, out int returned);

    // GENERIC_ALL / GENERIC_WRITE stehen nur als Zahl in der Zugriffsliste (meist in vererbbaren Einträgen)
    private const FileSystemRights GenericAll = (FileSystemRights)0x10000000, GenericWrite = (FileSystemRights)0x40000000;

    /// <summary>Anlegen, Ändern, Löschen, Rechte oder Besitz ändern.</summary>
    internal const FileSystemRights Change = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes
        | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | GenericAll | GenericWrite;

    /// <summary>Für Ordner darüber: was ein Umbenennen oder Ersetzen darin erlaubt (Ordner anlegen wie in C:\ reicht dafür nicht).</summary>
    internal const FileSystemRights Rename = FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | GenericAll;

    /// <summary>Für die Laufwerkswurzel: sie selbst lässt sich nicht umbenennen oder löschen („Ändern“ auf C:\ zählt nicht).</summary>
    internal const FileSystemRights RootRename = Rename & ~FileSystemRights.Delete;

    /// <param name="trusted">Zusätzlich vertrauenswürdiges Konto als Besitzer und in der Zugriffsliste (<see cref="UnsplitAdmin"/>), sonst null.</param>
    internal static bool Writable(FileSystemSecurity sec, FileSystemRights rights, SecurityIdentifier? trusted = null)
    {
        bool Trusted(SecurityIdentifier? sid) => sid != null && (sid == Admins || sid == SystemSid || sid == TrustedInstaller || sid == trusted);
        if (!Trusted(sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier)) return true;
        return sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r =>
            r.AccessControlType == AccessControlType.Allow && (r.PropagationFlags & PropagationFlags.InheritOnly) == 0
            && (r.FileSystemRights & rights) != 0
            && r.IdentityReference is SecurityIdentifier sid && !Trusted(sid));
    }

    private static SecurityIdentifier? OwnerOf(FileSystemInfo e)
    {
        try
        {
            return e switch
            {
                DirectoryInfo d => d.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier,
                FileInfo f => f.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Kann dieser PC eine Rettung bauen? Startmanager und Rettungswerkzeug gibt es nur für x64.</summary>
public static partial class RescuePlatform
{
    private const ushort MachineArm64 = 0xAA64, MachineX64 = 0x8664, MachineX86 = 0x014C;

    /// <summary>null = ja, sonst der Grund (für die Rettungsseite und als Fehlermeldung).</summary>
    public static string? Unsupported() => Refusal(OsArchitecture());

    internal static string? Refusal(Architecture os) => os == Architecture.Arm64
        ? L.T("Auf PCs mit ARM-Prozessor kann Gimbo Backup noch keine Rettung erstellen: Startmanager und Rettungswerkzeug gibt es bisher nur für x64-PCs. Sichern und Zurückspielen aus Windows gehen trotzdem.",
              "Gimbo Backup cannot create a rescue on PCs with an ARM processor yet: boot manager and rescue tool only exist for x64 PCs so far. Backing up and restoring from Windows still work.")
        : null;

    /// <summary>
    /// Architektur von Windows selbst. Die App läuft auf ARM64-PCs als x64 in Emulation; IsWow64Process2 nennt dann trotzdem
    /// die echte Maschine.
    /// </summary>
    private static Architecture OsArchitecture()
    {
        try
        {
            if (IsWow64Process2(GetCurrentProcess(), out _, out ushort native))
            {
                switch (native)
                {
                    case MachineArm64: return Architecture.Arm64;
                    case MachineX64: return Architecture.X64;
                    case MachineX86: return Architecture.X86;
                }
            }
        }
        catch
        {
            // ältere Windows-Version ohne IsWow64Process2
        }
        return RuntimeInformation.OSArchitecture;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWow64Process2(nint process, out ushort processMachine, out ushort nativeMachine);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();
}

/// <summary>Protokoll der Rettung dauerhaft ablegen: das Temp-Verzeichnis der Rettungsumgebung ist nach dem Neustart weg.</summary>
public static class RescueLogFile
{
    /// <summary>Kopiert das Protokoll in den ersten beschreibbaren Ordner. Liefert den neuen Pfad, null = nirgends möglich.</summary>
    public static string? CopyTo(string source, IEnumerable<string?> folders)
    {
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            try
            {
                if (!Directory.Exists(folder)) continue;
                string dest = Path.Combine(folder, Path.GetFileName(source));
                if (string.Equals(Path.GetFullPath(dest), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase)) return dest;
                // Das Protokoll ist noch zum Schreiben offen: mit geteiltem Zugriff lesen
                using (var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    src.CopyTo(dst);
                    dst.Flush(true);
                }
                return dest;
            }
            catch
            {
                // schreibgeschützt, Netzwerk weg, voll: nächsten Ort versuchen
            }
        }
        return null;
    }

    /// <summary>Wurzeln aller Rettungssticks (Bezeichnung <see cref="RescueNames.StickLabel"/>).</summary>
    public static IEnumerable<string> StickRoots()
    {
        var list = new List<string>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.IsReady && string.Equals(d.VolumeLabel, RescueNames.StickLabel, StringComparison.OrdinalIgnoreCase)) list.Add(d.RootDirectory.FullName);
                }
                catch
                {
                    // Laufwerk nicht bereit: auslassen
                }
            }
        }
        catch
        {
            // keine Laufwerksliste: dann eben keine
        }
        return list;
    }

    /// <summary>Kurzer Hinweis, wo das Protokoll liegt.</summary>
    public static string Note(string? saved, string? temp) =>
        saved != null ? L.T($"Protokoll: {saved}", $"Log: {saved}")
        : temp != null ? L.T($"Protokoll: {temp} (nur bis zum Neustart, kein beschreibbarer Ort gefunden)", $"Log: {temp} (only until restart, no writable place found)")
        : "";
}

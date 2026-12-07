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
public static class SecureFolder
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);

    /// <summary>Legt den Ordner an (falls nötig) und setzt Besitzer und Zugriffsliste: nur Administratoren und SYSTEM, nichts geerbt.</summary>
    public static void AdminOnly(string dir)
    {
        var di = new DirectoryInfo(dir);
        // Hat ein fremdes Konto den Ordner angelegt, kann darin schon etwas untergeschoben sein: verwerfen und neu anlegen
        if (di.Exists && !TrustedOwner(di))
        {
            RescueImageBuilder.TryDeleteDir(dir);
            di.Refresh();
        }
        if (!di.Exists) di.Create();
        // Schon abgesichert: nicht neu setzen (das würde die Rechte jedes Mal über den ganzen Inhalt neu verteilen)
        if (IsAdminOnly(di.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner))) return;
        var sec = Build();
        sec.SetOwner(Admins);
        di.SetAccessControl(sec);
    }

    /// <summary>Gehört Administratoren, erbt nichts und lässt nur Administratoren und SYSTEM zu.</summary>
    internal static bool IsAdminOnly(DirectorySecurity sec)
    {
        if (!sec.AreAccessRulesProtected || sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier != Admins) return false;
        var rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        return rules.Count > 0 && rules.All(r => r.AccessControlType == AccessControlType.Allow
                                                 && (r.IdentityReference as SecurityIdentifier == Admins || r.IdentityReference as SecurityIdentifier == SystemSid));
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

    private static bool TrustedOwner(DirectoryInfo di)
    {
        try
        {
            var owner = di.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (owner == null) return false;
            if (owner == Admins || owner == SystemSid) return true;
            using var me = WindowsIdentity.GetCurrent();
            return owner == me.User;
        }
        catch
        {
            return false;
        }
    }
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

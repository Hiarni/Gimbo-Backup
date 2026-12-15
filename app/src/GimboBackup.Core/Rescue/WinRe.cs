using System.Globalization;
using System.Xml.Linq;
using GimboBackup.Core.Disks;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Rescue;

/// <summary>Wo die Windows-Wiederherstellungsumgebung (winre.wim) dieses PCs liegt.</summary>
public sealed record WinReInfo(bool Found, bool Enabled, string? WimPath, long Size, string Note);

/// <summary>
/// Sucht die Windows-Wiederherstellungsumgebung. Sie bringt alles mit, was die Rettung braucht (Treiber dieses PCs, bcdboot,
/// Netzwerk) und wird von Windows Update aktuell gehalten. Gimbo baut auf einer Kopie auf und ändert das Original nie.
/// </summary>
public static class WinRe
{
    public static WinReInfo Locate(DiskCatalogSnapshot? catalog = null)
    {
        string recovery = Path.Combine(SystemTools.System32, "Recovery");
        string xml = Path.Combine(recovery, "ReAgent.xml");
        // Ausgeschaltet liegt winre.wim in System32\Recovery
        string local = Path.Combine(recovery, "Winre.wim");
        try
        {
            if (!File.Exists(xml))
                return File.Exists(local)
                    ? new WinReInfo(true, false, local, new FileInfo(local).Length, Note(false))
                    : new WinReInfo(false, false, null, 0, L.T("Auf diesem PC ist keine Windows-Wiederherstellungsumgebung vorhanden.", "This PC has no Windows recovery environment."));
            var doc = XDocument.Load(xml);
            bool enabled = doc.Descendants("InstallState").FirstOrDefault()?.Attribute("state")?.Value == "1";
            string? found = Prefer(enabled, () => FromReAgent(doc, catalog), File.Exists(local) ? local : null);
            if (found != null) return new WinReInfo(true, enabled, found, new FileInfo(found).Length, Note(enabled));
            return new WinReInfo(false, enabled, null, 0, enabled
                ? L.T("Die Windows-Wiederherstellungsumgebung ist eingerichtet, ihre Datei ließ sich aber nicht finden. „reagentc /disable“ und danach „reagentc /enable“ in einer Admin-Konsole bringt sie meist wieder in Ordnung.",
                      "The Windows recovery environment is set up, but its file could not be found. “reagentc /disable” followed by “reagentc /enable” in an admin console usually fixes it.")
                : L.T("Die Windows-Wiederherstellungsumgebung ist ausgeschaltet und ihre Datei fehlt.", "The Windows recovery environment is turned off and its file is missing."));
        }
        catch (Exception ex)
        {
            return new WinReInfo(false, false, null, 0, ex.Message);
        }
    }

    /// <summary>
    /// Eingeschaltet gilt der Ort aus ReAgent.xml: eine liegengebliebene Winre.wim in System32\Recovery kann nach einem
    /// Funktionsupdate veraltet sein. Ausgeschaltet liegt die gültige in System32\Recovery.
    /// <paramref name="fromReAgent"/> liest die Plattenliste und wird nur gefragt, wenn es auf diesen Ort ankommt.
    /// </summary>
    internal static string? Prefer(bool enabled, Func<string?> fromReAgent, string? local) =>
        enabled ? fromReAgent() ?? local : local ?? fromReAgent();

    /// <summary>Winre.wim am Ort aus ReAgent.xml (Platte und Partition), sonst auf einer Wiederherstellungspartition; null = nicht gefunden.</summary>
    private static string? FromReAgent(XDocument doc, DiskCatalogSnapshot? catalog)
    {
        var loc = doc.Descendants("WinreLocation").FirstOrDefault();
        string rel = (loc?.Attribute("path")?.Value ?? "").Trim('\\');
        if (rel.Length == 0) return null;
        // guid: GUID der Platte (GPT), id: Signatur der Platte (MBR), offset: Beginn der Partition in Bytes
        Guid.TryParse(loc?.Attribute("guid")?.Value, out var diskGuid);
        uint.TryParse(loc?.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint signature);
        long.TryParse(loc?.Attribute("offset")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long offset);
        catalog ??= DiskCatalog.Read();
        foreach (var d in catalog.Disks)
        {
            foreach (var p in d.Partitions)
            {
                bool sameDisk = diskGuid != Guid.Empty ? d.DiskId == diskGuid : signature != 0 && d.Signature == signature;
                bool match = sameDisk && p.Offset == offset;
                if (!match || p.Volume == null) continue;
                string wim = Path.Combine(p.Volume.GuidPath, rel, "Winre.wim");
                if (File.Exists(wim)) return wim;
            }
        }
        // Rückfall: auf jeder Wiederherstellungspartition am gewohnten Ort nachsehen
        foreach (var p in catalog.Disks.SelectMany(d => d.Partitions).Where(p => p.Role == PartitionRole.Recovery && p.Volume != null))
        {
            string wim = Path.Combine(p.Volume!.GuidPath, rel, "Winre.wim");
            if (File.Exists(wim)) return wim;
        }
        return null;
    }

    private static string Note(bool enabled) => enabled
        ? L.T("Windows-Wiederherstellungsumgebung gefunden.", "Windows recovery environment found.")
        : L.T("Windows-Wiederherstellungsumgebung gefunden (in Windows ausgeschaltet, für Gimbo reicht das).", "Windows recovery environment found (turned off in Windows, which is fine for Gimbo).");
}

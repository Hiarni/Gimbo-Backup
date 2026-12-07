using System.Net;
using System.Text.Json;

namespace GimboBackup.Core.Util;

/// <summary>Ergebnis von „winget upgrade“, vom Hilfsskript beim Neustart als Exit-Code übergeben.</summary>
public enum WingetUpgradeResult
{
    Updated,
    NotYetAvailable,
    WingetMissing,
    Failed,
}

/// <summary>Gimbo Backup als winget-Paket („portable“ aus der Release-ZIP). Installiert winget die App, liegt die EXE in einem
/// eigenen Paketordner, den winget per Prüfsumme verwaltet: Das eigene Update darf die EXE dort nicht austauschen, sonst zeigt
/// „winget list“ eine falsche Version und „winget uninstall“ lässt die geänderte Datei liegen. Aktualisiert wird dann über winget.</summary>
public static class WingetPackage
{
    public const string Id = "Hiarni.GimboBackup";

    /// <summary>Ordner des Pakets im öffentlichen winget-Verzeichnis; je Version ein Unterordner.</summary>
    public static readonly Uri ManifestsUrl = new("https://api.github.com/repos/microsoft/winget-pkgs/contents/manifests/h/Hiarni/GimboBackup");

    // winget-Fehlercodes (APPINSTALLER_CLI_ERROR_*): keine passende neuere Version bzw. Paket im Verzeichnis nicht gefunden.
    public const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    public const int NoPackageFound = unchecked((int)0x8A150014);
    public const int NoApplicableInstaller = unchecked((int)0x8A150010);
    /// <summary>cmd: Befehl nicht gefunden.</summary>
    public const int CommandNotFound = 9009;

    /// <summary>Liegt die EXE im winget-Paketordner dieses Pakets? Benutzer- (%LOCALAPPDATA%\Microsoft\WinGet\Packages) und
    /// Rechnerinstallation (%ProgramFiles%\WinGet\Packages); der Ordnername ist „Hiarni.GimboBackup_&lt;Quelle&gt;“.</summary>
    public static bool IsWingetInstall(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        var parts = exePath.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 2 < parts.Length; i++)
        {
            if (!parts[i].Equals("WinGet", StringComparison.OrdinalIgnoreCase) || !parts[i + 1].Equals("Packages", StringComparison.OrdinalIgnoreCase)) continue;
            var pkg = parts[i + 2];
            if (pkg.Length > Id.Length && pkg.StartsWith(Id, StringComparison.OrdinalIgnoreCase) && pkg[Id.Length] == '_') return true;
        }
        return false;
    }

    /// <summary>Der echte Pfad der EXE. winget legt für den Befehl „gimbo-defragger“ eine symbolische Verknüpfung an
    /// (…\WinGet\Links); wer darüber startet, bekäme sonst den Pfad der Verknüpfung.</summary>
    public static string RealPath(string exePath)
    {
        try
        {
            var target = new FileInfo(exePath).ResolveLinkTarget(returnFinalTarget: true);
            return target is { Exists: true } ? target.FullName : exePath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return exePath;
        }
    }

    /// <summary>Höchste Version im winget-Verzeichnis (Antwort der GitHub-Contents-API: je Version ein Ordner, auch „0.9.0-alpha“).</summary>
    public static Version? NewestFromContents(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        Version? best = null;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (!e.TryGetProperty("type", out var t) || t.GetString() != "dir") continue;
            var name = e.TryGetProperty("name", out var n) ? n.GetString() : null;
            // Nur Versionsnamen (0.9.0, 0.9.0-alpha); alles andere (z. B. „.validation“) überspringen.
            if (string.IsNullOrEmpty(name) || !char.IsAsciiDigit(name[0])) continue;
            var core = name.Split('-', 2)[0];
            if (!core.All(c => char.IsAsciiDigit(c) || c == '.') || !Version.TryParse(core, out var v)) continue;
            v = AppUpdate.Norm(v);
            if (best is null || v > best) best = v;
        }
        return best;
    }

    /// <summary>Neueste Version, die winget kennt; null, wenn das Paket dort (noch) nicht steht.</summary>
    public static async Task<Version?> CheckAsync(HttpClient http, CancellationToken ct = default)
    {
        using var resp = await http.GetAsync(ManifestsUrl, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return NewestFromContents(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    public static WingetUpgradeResult Interpret(int exitCode) => exitCode switch
    {
        0 => WingetUpgradeResult.Updated,
        UpdateNotApplicable or NoPackageFound or NoApplicableInstaller => WingetUpgradeResult.NotYetAvailable,
        CommandNotFound => WingetUpgradeResult.WingetMissing,
        _ => WingetUpgradeResult.Failed,
    };

    /// <summary>Hinweis nach dem Neustart, je nach Exit-Code von „winget upgrade“.</summary>
    public static string ResultText(int exitCode, string currentVersion) => Interpret(exitCode) switch
    {
        WingetUpgradeResult.Updated => L.T($"Gimbo Backup wurde mit winget aktualisiert (Version {currentVersion}).",
                                           $"Gimbo Backup was updated with winget (version {currentVersion})."),
        WingetUpgradeResult.NotYetAvailable => L.T("winget bietet noch keine neuere Version an. Microsoft prüft neue Versionen vor der Freigabe, das dauert meist ein bis drei Tage. Bitte später erneut aktualisieren.",
                                                   "winget does not offer a newer version yet. Microsoft reviews new versions before release, which usually takes one to three days. Please update again later."),
        WingetUpgradeResult.WingetMissing => L.T("winget wurde nicht gefunden. Bitte den „App-Installer“ aus dem Microsoft Store installieren oder aktualisieren.",
                                                 "winget was not found. Please install or update “App Installer” from the Microsoft Store."),
        _ => L.T($"Das Update mit winget ist gescheitert (Code 0x{exitCode:X8}). Es wurde nichts geändert. Von Hand: „winget upgrade {Id}“ in einer Konsole.",
                 $"The update with winget failed (code 0x{exitCode:X8}). Nothing was changed. By hand: “winget upgrade {Id}” in a console."),
    };

    /// <summary>Hilfsskript (cmd): wartet, bis Gimbo beendet ist, aktualisiert mit winget und startet Gimbo neu, mit dem
    /// Exit-Code von winget als Argument. Pfad und Prozessnummer kommen über Umgebungsvariablen (GIMBO_EXE, GIMBO_PID),
    /// so stören Sonderzeichen im Pfad nicht. Nach höchstens zwei Minuten Warten wird trotzdem versucht.</summary>
    public static string UpgradeScript() => string.Join("\r\n",
        "@echo off",
        "title Gimbo Backup - winget",
        "echo Gimbo Backup: waiting for the program to close ...",
        "set /a n=0",
        ":wait",
        "tasklist /FI \"PID eq %GIMBO_PID%\" /NH 2>nul | find /I \"Gimbo\" >nul || goto run",
        "set /a n+=1",
        "if %n% GEQ 120 goto run",
        "ping -n 2 127.0.0.1 >nul",
        "goto wait",
        ":run",
        "echo.",
        "echo winget upgrade " + Id,
        "winget upgrade --id " + Id + " --exact --source winget --accept-source-agreements --accept-package-agreements --disable-interactivity",
        "set code=%ERRORLEVEL%",
        "start \"\" \"%GIMBO_EXE%\" --restart --nach-winget-update %code%",
        "(goto) 2>nul & del \"%~f0\"",
        "");
}

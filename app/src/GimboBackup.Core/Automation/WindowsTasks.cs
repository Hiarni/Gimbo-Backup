using System.Globalization;
using System.Security;
using System.Text;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Util;

namespace GimboBackup.Core.Automation;

/// <summary>Autostart und Zeitpläne über die Aufgabenplanung „mit höchsten Rechten“, damit keine UAC-Abfrage kommt; die Signatur in der Beschreibung verrät veraltete Einträge.</summary>
public static class WindowsTasks
{
    public const string Folder = @"\Gimbo Backup\";
    private const string JobPrefix = Folder + "Aufgabe ";

    private const string LegacyAutostartName = Folder + "Autostart";

    /// <summary>Je Windows-Benutzer, wie Aufgaben und Einstellungen.</summary>
    public static string AutostartName => Folder + "Autostart " + SafeName(Environment.UserName);

    public static string JobTaskName(Guid id) => JobPrefix + id.ToString("N")[..12];

    public static string? SetAutostart(bool enabled, bool minimized, string exePath)
    {
        // alten gemeinsamen Eintrag ablösen, aber nur, wenn er diesem Benutzer gehört
        if (Exists(LegacyAutostartName) && OwnedByMe(LegacyAutostartName)) Delete(LegacyAutostartName);
        if (!enabled) return Delete(AutostartName);
        if (UnsafeExe(exePath) is { } refused) return Delete(AutostartName) ?? refused;
        return Create(AutostartName, LogonXml(exePath, minimized ? "--tray" : "", "Startet Gimbo Backup mit Windows / Starts Gimbo Backup with Windows", 20));
    }

    /// <summary>Ohne feste Termine oder ausgeschaltet: entfernen. Rückgabe: Fehlertext oder null.</summary>
    public static string? SetJob(BackupJob job, string exePath, bool force = false)
    {
        string name = OwnTaskName(job.Id);
        string? xml = DesiredXml(job, exePath);
        if (xml == null) return Delete(name);
        // auch bei unveränderter Signatur: ein schon bestehender Eintrag würde sonst weiter die austauschbare EXE starten
        if (UnsafeExe(exePath) is { } refused) return Delete(name) ?? refused;
        if (!force && ReadSignature(name) == Signature(job, exePath)) return null;
        return Create(name, xml);
    }

    /// <summary>Einträge laufen mit höchsten Rechten: liegt die EXE, wo ein Konto ohne Adminrechte sie austauschen kann (Downloads, eigener Ordner unter C:\), keinen anlegen.</summary>
    private static string? UnsafeExe(string exe)
    {
        bool writable;
        try { writable = Rescue.SecureFolder.UserWritable(exe); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or InvalidOperationException) { writable = true; }
        return writable
            ? L.T($"Gimbo Backup liegt in {Path.GetDirectoryName(exe)}, wo auch Konten ohne Administratorrechte Dateien ändern können. Die Aufgabenplanung würde es von dort mit vollen Rechten starten, darum wurden feste Termine und Autostart entfernt: sie laufen nicht mehr. Abhilfe: Gimbo Backup installieren oder in einen geschützten Ordner unter „Programme“ verschieben und von dort starten – dann werden sie wieder eingerichtet.",
                  $"Gimbo Backup is located in {Path.GetDirectoryName(exe)}, where accounts without administrator rights can change files. Task Scheduler would start it from there with full rights, so fixed schedules and autostart were removed: they no longer run. To fix this, install Gimbo Backup or move it to a protected folder under “Program Files” and start it from there – they are then set up again.")
            : null;
    }

    public static string? RemoveJob(Guid id) => Delete(OwnTaskName(id));

    /// <summary>Aufgaben aus der Sicherung eines anderen Kontos haben dieselbe Kennung: gehört der übliche Eintrag ihm, einen eigenen Namen nehmen statt seinen zu löschen oder zu ersetzen.</summary>
    private static string OwnTaskName(Guid id)
    {
        string name = JobTaskName(id);
        var (code, xml) = ConsoleTool.Run("schtasks.exe", $"/Query /TN \"{name}\" /XML", 15000);
        return code == 0 && OfOtherUser(xml) ? name + " " + SafeName(Environment.UserName) : name;
    }

    internal static bool OfOtherUser(string xml) => PrincipalUser(xml) is { Length: > 0 } user && !IsCurrentUser(user);

    internal static string SafeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name) sb.Append(c < 32 || "\\/:*?\"<>|".Contains(c) ? '_' : c);
        string s = sb.ToString().Trim().TrimEnd('.');
        return s.Length == 0 ? "_" : s;
    }

    /// <summary>Nur eigene: der Ordner gilt für den ganzen PC, Aufgaben anderer Benutzer stehen nicht in unserer Liste.</summary>
    public static void RemoveOrphans(IEnumerable<Guid> existing)
    {
        var keep = existing.Select(OwnTaskName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (tn, _) in Stored(Store))
            if (tn.StartsWith(JobPrefix, StringComparison.OrdinalIgnoreCase) && !keep.Contains(tn) && OwnedByMe(tn)) Delete(tn);
    }

    /// <summary>Beim Deinstallieren: Einträge aller Benutzer, die diese EXE starten, danach den leeren Ordner; die einer tragbaren Kopie bleiben.</summary>
    public static void RemoveAllFor(string exePath)
    {
        foreach (var (tn, xml) in Stored(Store))
            if (string.Equals(ActionCommand(xml), exePath, StringComparison.OrdinalIgnoreCase)) Delete(tn);
        if (Stored(Store).Count > 0) return;
        // leeren Ordner in der Aufgabenplanung wegräumen (schtasks kann keine Ordner löschen); scheitert das, bleibt er leer stehen
        ConsoleTool.Run(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -NonInteractive -Command \"$s = New-Object -ComObject Schedule.Service; $s.Connect(); $s.GetFolder('\\').DeleteFolder('{Folder.Trim('\\')}', 0)\"", 20000);
    }

    /// <summary>Nach dem Umzug durch das Setup: Einträge aller Benutzer, die die alte EXE starten, auf die neue umstellen. Die eigenen schreibt jedes Konto beim nächsten Start ohnehin neu, bis dahin liefen sie sonst ins Leere.
    /// Was sich nicht umstellen lässt, wird entfernt: am alten Ort könnte jedes Konto wieder eine EXE ablegen, und der Eintrag startete sie mit vollen Rechten.</summary>
    public static void MoveAll(string oldExe, string newExe)
    {
        bool safe = UnsafeExe(newExe) == null;
        foreach (var (tn, xml) in Stored(Store))
        {
            if (!string.Equals(ActionCommand(xml), oldExe, StringComparison.OrdinalIgnoreCase)) continue;
            bool done = false;
            try { done = safe && Moved(xml, newExe) is { } moved && Create(tn, moved) == null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (!done) Delete(tn);
        }
    }

    /// <summary>Dieselbe Aufgabe mit der neuen EXE; null, wenn die XML unerwartet aussieht.</summary>
    internal static string? Moved(string xml, string newExe)
    {
        string? With(string x, string tag, string value)
        {
            int a = x.IndexOf($"<{tag}>", StringComparison.Ordinal), b = x.IndexOf($"</{tag}>", StringComparison.Ordinal);
            return a < 0 || b < a ? null : x[..(a + tag.Length + 2)] + SecurityElement.Escape(value) + x[b..];
        }
        if (With(xml, "Command", $"\"{newExe}\"") is not { } command) return null;
        string moved = With(command, "WorkingDirectory", Path.GetDirectoryName(newExe) ?? "") ?? command;
        // schtasks schreibt oft Leerzeilen davor, die Deklaration muss aber ganz vorn stehen
        return moved.TrimStart('\uFEFF', '\r', '\n', ' ');
    }

    private static string Store => Path.Combine(Environment.SystemDirectory, "Tasks", Folder.Trim('\\'));

    /// <summary>Alle Einträge in „\Gimbo Backup\“ (aller Benutzer) mit ihrer XML, direkt aus dem Ablageordner von Windows: die Ausgabe von schtasks verliert Zeichen, die nicht in die OEM-Codepage passen (aus „Autostart Miloš“ wird „Milos“).</summary>
    internal static List<(string Name, string Xml)> Stored(string folder)
    {
        var list = new List<(string, string)>();
        string[] files;
        try { files = Directory.GetFiles(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return list; }
        foreach (var f in files)
        {
            string xml = "";
            try { xml = File.ReadAllText(f); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            list.Add((Folder + Path.GetFileName(f), xml));
        }
        return list;
    }

    /// <summary>Programm, das der Eintrag startet (aus &lt;Command&gt;, ohne Anführungszeichen), sonst null.</summary>
    internal static string? ActionCommand(string xml)
    {
        int a = xml.IndexOf("<Command>", StringComparison.Ordinal);
        if (a < 0) return null;
        a += "<Command>".Length;
        int b = xml.IndexOf("</Command>", a, StringComparison.Ordinal);
        return b < 0 ? null : System.Net.WebUtility.HtmlDecode(xml[a..b]).Trim().Trim('"');
    }

    /// <summary>Im Zweifel (nicht lesbar) nein, dann bleibt er stehen.</summary>
    private static bool OwnedByMe(string name)
    {
        var (code, xml) = ConsoleTool.Run("schtasks.exe", $"/Query /TN \"{name}\" /XML", 15000);
        return code == 0 && IsCurrentUser(PrincipalUser(xml));
    }

    /// <summary>Benutzer aus dem &lt;Principal&gt;-Abschnitt der Aufgaben-XML (SID oder DOMÄNE\Name), sonst null.</summary>
    internal static string? PrincipalUser(string xml)
    {
        int p = xml.IndexOf("<Principal ", StringComparison.Ordinal);
        if (p < 0) p = xml.IndexOf("<Principal>", StringComparison.Ordinal);
        if (p < 0) return null;
        int end = xml.IndexOf("</Principal>", p, StringComparison.Ordinal);
        int a = xml.IndexOf("<UserId>", p, StringComparison.Ordinal);
        if (a < 0 || (end >= 0 && a > end)) return null;
        a += "<UserId>".Length;
        int b = xml.IndexOf("</UserId>", a, StringComparison.Ordinal);
        return b < 0 ? null : System.Net.WebUtility.HtmlDecode(xml[a..b]).Trim();
    }

    private static bool IsCurrentUser(string? user)
    {
        if (string.IsNullOrEmpty(user)) return false;
        try
        {
            if (string.Equals(user, System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value, StringComparison.OrdinalIgnoreCase)) return true;
        }
        catch
        {
            // ohne SID über den Namen
        }
        return string.Equals(user, Environment.UserDomainName + "\\" + Environment.UserName, StringComparison.OrdinalIgnoreCase)
               || string.Equals(user, Environment.UserName, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Exists(string name) => Run($"/Query /TN \"{name}\"", out _) == 0;

    /// <summary>null, wenn die Aufgabe keinen Eintrag braucht.</summary>
    internal static string? DesiredXml(BackupJob job, string exe)
    {
        if (!job.Enabled) return null;
        var s = job.Schedule;
        string args = $"--run {job.Id:N} --trigger schedule";
        string desc = $"Gimbo Backup: {job.Name} · gimbo-sig:{Signature(job, exe)}";
        if (s.Kind == TriggerKind.Logon) return LogonXml(exe, $"--run {job.Id:N} --trigger logon", desc, 60);
        if (!ScheduleMath.IsTimed(s)) return null;
        return CalendarXml(job, exe, args, desc);
    }

    /// <summary>Zahl am Ende erhöhen, wenn sich der Aufbau des Eintrags ändert: dann werden alle neu geschrieben.</summary>
    internal static string Signature(BackupJob job, string exe)
    {
        var s = job.Schedule;
        string raw = string.Join("|", job.Enabled, s.Kind, s.Time, string.Join(",", s.Days.Distinct().Order()), s.MonthDay, s.IntervalHours,
            s.WakeToRun, s.CatchUp, exe.ToLowerInvariant(), job.Name, 3);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16].ToLowerInvariant();
    }

    private static string? ReadSignature(string name)
    {
        var (code, xml) = ConsoleTool.Run("schtasks.exe", $"/Query /TN \"{name}\" /XML", 15000);
        if (code != 0) return null;
        int i = xml.IndexOf("gimbo-sig:", StringComparison.Ordinal);
        return i < 0 || i + 26 > xml.Length ? null : xml.Substring(i + 10, 16);
    }

    private static string? Delete(string name)
    {
        if (!Exists(name)) return null;
        return Run($"/Delete /TN \"{name}\" /F", out var o) == 0 ? null : o.Trim();
    }

    private static string? Create(string name, string xml)
    {
        // nicht in %TEMP%: dort könnte ein anderes Programm die XML vor dem Einlesen austauschen (der Eintrag läuft mit höchsten Rechten)
        string file = AdminTemp.NewFile("gimbo-backup-task", ".xml");
        try
        {
            File.WriteAllText(file, xml, new UnicodeEncoding(false, true));
            return Run($"/Create /TN \"{name}\" /XML \"{file}\" /F", out var o) == 0 ? null : o.Trim();
        }
        finally
        {
            try { File.Delete(file); } catch { }
        }
    }

    private static int Run(string args, out string output)
    {
        (int code, output) = ConsoleTool.Run("schtasks.exe", args, 15000);
        return code;
    }

    private static string User => SecurityElement.Escape(Environment.UserDomainName + "\\" + Environment.UserName);

    private static string Header(string description) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Author>Gimbo Backup</Author>
            <Description>{SecurityElement.Escape(description)}</Description>
          </RegistrationInfo>
        """;

    private static string Principal => $"""
          <Principals>
            <Principal id="Author">
              <UserId>{User}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>HighestAvailable</RunLevel>
            </Principal>
          </Principals>
        """;

    private static string Action(string exe, string args) => $"""
          <Actions Context="Author">
            <Exec>
              <Command>"{SecurityElement.Escape(exe)}"</Command>
              <Arguments>{SecurityElement.Escape(args)}</Arguments>
              <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe) ?? "")}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;

    private static string B(bool v) => v ? "true" : "false";

    internal static string CalendarXml(BackupJob job, string exe, string args, string desc)
    {
        var s = job.Schedule;
        var time = ScheduleMath.TimeOf(s);
        // Intervall: Raster ab dem letzten Tagesbeginn wie ScheduleMath (heute 10:00, „alle 4 h ab 20:00“ → ab gestern 20:00), sonst begänne Windows erst um 20:00
        var start = (s.Kind == TriggerKind.Interval ? ScheduleMath.IntervalDay(DateTime.Now, time.ToTimeSpan()) : DateTime.Today.Add(time.ToTimeSpan()))
            .ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        string trigger = s.Kind switch
        {
            TriggerKind.Daily => "<ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>",
            TriggerKind.Monthly => $"<ScheduleByMonth><DaysOfMonth><Day>{Math.Clamp(s.MonthDay, 1, 28)}</Day></DaysOfMonth><Months>{string.Concat(Months.Select(m => $"<{m} />"))}</Months></ScheduleByMonth>",
            TriggerKind.Interval => "<ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>",
            _ => $"<ScheduleByWeek><DaysOfWeek>{string.Concat((s.Days.Count > 0 ? s.Days : [1]).Distinct().Order().Select(d => $"<{Days[Math.Clamp(d, 0, 6)]} />"))}</DaysOfWeek><WeeksInterval>1</WeeksInterval></ScheduleByWeek>",
        };
        // Intervall: täglich ab der Uhrzeit, innerhalb des Tages alle n Stunden wiederholen
        string repetition = s.Kind == TriggerKind.Interval
            ? $"<Repetition><Interval>PT{Math.Clamp(s.IntervalHours, ScheduleMath.MinIntervalHours, ScheduleMath.MaxIntervalHours)}H</Interval><Duration>P1D</Duration><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>"
            : "";
        return Header(desc) + $"""
              <Triggers>
                <CalendarTrigger>
                  {repetition}
                  <StartBoundary>{start}</StartBoundary>
                  <Enabled>true</Enabled>
                  {trigger}
                </CalendarTrigger>
              </Triggers>
            """ + Principal + $"""
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>{B(s.CatchUp)}</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>{B(s.WakeToRun)}</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
            """ + Action(exe, args);
    }

    internal static string LogonXml(string exe, string args, string desc, int delaySeconds) =>
        Header(desc) + $"""
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{User}</UserId>
                  <Delay>PT{delaySeconds}S</Delay>
                </LogonTrigger>
              </Triggers>
            """ + Principal + """
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
            """ + Action(exe, args);

    private static readonly string[] Days = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    private static readonly string[] Months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
}

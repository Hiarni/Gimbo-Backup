using System.Globalization;
using System.Xml.Linq;
using GimboBackup.Core.Automation;
using GimboBackup.Core.Jobs;
using GimboBackup.Core.Tests.Imaging;

namespace GimboBackup.Core.Tests.Jobs;

public class WindowsTasksTests
{
    [Fact]
    public void StoredReadsNamesOutsideTheConsoleCodePage()
    {
        using var tmp = new TempDir();
        const string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task><Actions><Exec><Command>\"D:\\Apps\\Miloš\\GimboBackup.exe\"</Command></Exec></Actions></Task>";
        File.WriteAllText(Path.Combine(tmp.Path, "Autostart Miloš"), xml, System.Text.Encoding.Unicode);
        var (name, text) = Assert.Single(WindowsTasks.Stored(tmp.Path));
        Assert.EndsWith("Autostart Miloš", name);
        Assert.Equal(@"D:\Apps\Miloš\GimboBackup.exe", WindowsTasks.ActionCommand(text));
        Assert.Empty(WindowsTasks.Stored(Path.Combine(tmp.Path, "fehlt")));
    }

    [Fact]
    public void PrincipalUserIsReadFromThePrincipalNotTheTrigger()
    {
        // der Anmelde-Auslöser hat auch eine UserId: maßgeblich ist der Benutzer, unter dem der Eintrag läuft
        const string xml = """
            <Task>
              <Triggers><LogonTrigger><UserId>PC\Anna</UserId></LogonTrigger></Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>S-1-5-21-1-2-3-1001</UserId>
                  <LogonType>InteractiveToken</LogonType>
                </Principal>
              </Principals>
            </Task>
            """;
        Assert.Equal("S-1-5-21-1-2-3-1001", WindowsTasks.PrincipalUser(xml));
        Assert.Null(WindowsTasks.PrincipalUser("<Task><Principals><Principal id=\"Author\"><GroupId>S-1-5-32-544</GroupId></Principal></Principals></Task>"));
        Assert.Null(WindowsTasks.PrincipalUser("kein XML"));
    }

    [Fact]
    public void EntryOfAnotherAccountIsRecognized()
    {
        static string Xml(string user) => $"<Task><Principals><Principal id=\"Author\"><UserId>{user}</UserId></Principal></Principals></Task>";
        Assert.True(WindowsTasks.OfOtherUser(Xml("S-1-5-21-1-2-3-1001")));
        Assert.False(WindowsTasks.OfOtherUser(Xml(System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value)));
        Assert.False(WindowsTasks.OfOtherUser(Xml(Environment.UserDomainName + "\\" + Environment.UserName)));
        // nicht lesbar: wie bisher der übliche Name, sonst entstünde ein zweiter Eintrag
        Assert.False(WindowsTasks.OfOtherUser("kein XML"));
    }

    [Fact]
    public void AutostartNameIsPerUserAndValid()
    {
        Assert.StartsWith(WindowsTasks.Folder + "Autostart ", WindowsTasks.AutostartName);
        Assert.Equal("a_b_c", WindowsTasks.SafeName("a:b*c"));
        Assert.Equal("Max Muster", WindowsTasks.SafeName(" Max Muster. "));
        Assert.Equal("_", WindowsTasks.SafeName(""));
    }

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    [Fact]
    public void CalendarXmlIsValidStartsOnBatteryAndUsesTheIntervalGrid()
    {
        var job = new BackupJob { Name = "A&B <\"x\">", Schedule = new JobSchedule { Kind = TriggerKind.Interval, Time = "20:00", IntervalHours = 4, NotOnBattery = true } };
        var doc = XDocument.Parse(WindowsTasks.CalendarXml(job, @"C:\Gimbo & Co\Gimbo Backup.exe", "--run x --trigger schedule", "Gimbo Backup: " + job.Name));
        // Akku: Windows holte einen ausgelassenen Start nie nach, die App entscheidet selbst
        Assert.Equal("false", doc.Descendants(Ns + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Equal("Gimbo Backup: A&B <\"x\">", doc.Descendants(Ns + "Description").Single().Value);
        Assert.Equal("PT4H", doc.Descendants(Ns + "Repetition").Single().Element(Ns + "Interval")!.Value);
        // Raster wie ScheduleMath: letzter Tagesbeginn um 20:00 (vor 10:00 angelegt hieße sonst erst heute 20:00)
        var start = DateTime.ParseExact(doc.Descendants(Ns + "StartBoundary").Single().Value, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        Assert.Equal(new TimeSpan(20, 0, 0), start.TimeOfDay);
        Assert.InRange(DateTime.Now - start, TimeSpan.Zero, TimeSpan.FromDays(1));

        job.Schedule = new JobSchedule { Kind = TriggerKind.Monthly, MonthDay = 31 };
        doc = XDocument.Parse(WindowsTasks.CalendarXml(job, @"C:\Gimbo\Gimbo Backup.exe", "--run x", "d"));
        Assert.Equal("28", doc.Descendants(Ns + "Day").Single().Value);
        Assert.Empty(doc.Descendants(Ns + "Repetition"));
    }

    [Fact]
    public void IntervalGridStartsYesterdayBeforeTheTime()
    {
        Assert.Equal(new DateTime(2026, 12, 14, 20, 0, 0), ScheduleMath.IntervalDay(new DateTime(2026, 12, 15, 10, 0, 0), TimeSpan.FromHours(20)));
        Assert.Equal(new DateTime(2026, 12, 15, 20, 0, 0), ScheduleMath.IntervalDay(new DateTime(2026, 12, 15, 21, 0, 0), TimeSpan.FromHours(20)));
    }
}

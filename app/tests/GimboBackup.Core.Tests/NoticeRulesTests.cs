using GimboBackup.Core.Util;

namespace GimboBackup.Core.Tests;

public class NoticeRulesTests
{
    private sealed record Card(string Name, bool Important = false, string Key = "");

    private static string Gone(string newKey, params Card[] open) => GoneFor(newKey, false, open);

    private static string GoneFor(string newKey, bool newImportant, params Card[] open) =>
        string.Join(",", NoticeRules.Displaced(open, c => c.Key, c => c.Important, newKey, newImportant).Select(c => c.Name));

    [Fact]
    public void SuccessesNeverPushOutAnError()
    {
        Assert.Equal("a", Gone("", new("fehler", true), new("a"), new("b")));
        Assert.Equal("b", Gone("", new("a", true), new("fehler", true), new("b")));
        // nur Probleme offen: ein Erfolg kommt dazu, der nächste ersetzt ihn, erst ein weiteres Problem verdrängt das älteste
        Card a = new("a", true), b = new("b", true), c = new("c", true);
        Assert.Equal("", Gone("", a, b, c));
        Assert.Equal("ok", Gone("", a, b, c, new("ok")));
        Assert.Equal("a", GoneFor("", true, a, b, c));
        Assert.Equal("ok,a", GoneFor("", true, a, b, c, new("ok")));
    }

    [Fact]
    public void OldestGoesFirst_SameKeyIsReplaced()
    {
        Assert.Equal("", Gone("", new("a"), new Card("b")));
        Assert.Equal("a", Gone("", new("a"), new("b"), new("c")));
        Assert.Equal("b", Gone("update", new("a"), new("b", false, "update"), new("c")));
    }

    [Fact]
    public void OpenNoticesHoldTheExit_ButOnlyBrieflyWithALimit()
    {
        var now = new DateTime(2026, 12, 28, 3, 0, 0);
        Assert.False(NoticeRules.Holds([], now, null));
        Assert.True(NoticeRules.Holds([now.AddHours(-5)], now, null));
        Assert.True(NoticeRules.Holds([now.AddHours(-5), now.AddSeconds(-3)], now, TimeSpan.FromSeconds(15)));
        Assert.False(NoticeRules.Holds([now.AddHours(-5), now.AddSeconds(-15)], now, TimeSpan.FromSeconds(15)));
    }
}

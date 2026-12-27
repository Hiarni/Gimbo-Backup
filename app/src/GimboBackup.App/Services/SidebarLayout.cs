namespace GimboBackup.App.Services;

/// <summary>Maße der Seitenleiste je Fensterhöhe: Einträge so hoch wie möglich, damit alle ohne Rollen zu sehen sind.</summary>
public static class SidebarLayout
{
    /// <summary>Sechs Seiten, Einstellungen und Beenden.</summary>
    public const int Items = 8;

    // Umschaltknopf samt Abstand und Rand unten
    private const double Extra = 44;

    public static (double Item, double Logo, bool Tight) For(double height, bool labels)
    {
        var (min, max) = labels ? (44d, 62d) : (34d, 48d);
        var logo = height < 760 ? 52d : 76d;
        var item = Math.Clamp(Math.Floor((height - logo - Extra) / Items), min, max);
        return (item, logo, labels && item < 54);
    }
}

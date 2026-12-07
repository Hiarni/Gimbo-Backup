using System.Windows.Markup;
using GimboBackup.Core.Util;

namespace GimboBackup.App;

/// <summary>Zweisprachiger Text in XAML: <c>{l:T 'Deutsch', 'English'}</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class T : MarkupExtension
{
    public T()
    {
    }

    public T(string de, string en)
    {
        De = de;
        En = en;
    }

    [ConstructorArgument("de")]
    public string De { get; set; } = "";

    [ConstructorArgument("en")]
    public string En { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(De, En);
}

using GimboBackup.Core.Runs;

namespace GimboBackup.Core.Tests;

public class ProblemsTests
{
    [Theory]
    [InlineData(59, true)]   // Netzwerkfehler
    [InlineData(64, true)]   // Netzwerkname nicht mehr verfügbar
    [InlineData(121, true)]  // Zeitüberschreitung
    [InlineData(1167, true)] // Gerät nicht angeschlossen
    [InlineData(32, false)]  // gesperrt
    [InlineData(5, false)]
    [InlineData(112, false)] // voll
    public void OnlyLostDevicesAndNetworksAskWhetherTheSideIsGone(int code, bool expected) => Assert.Equal(expected, Problems.DeviceMayBeGone(code));

    [Fact]
    public void Win32CodeComesFromHResultOfPlainIOException()
    {
        // 448 (Junction eines normalen Kontos) kennt .NET nicht und wirft nur IOException mit HRESULT 0x800701C0
        var ex = new IOException("x", unchecked((int)0x800701C0));
        Assert.Equal(448, Problems.CodeOf(ex));
        Assert.Equal("x" + Problems.UntrustedMountHint, Problems.Explain(ex));

        Assert.Equal(0, Problems.CodeOf(new IOException("x")));
        Assert.Equal("x", Problems.Explain(new IOException("x")));
    }
}

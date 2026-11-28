using PcCleaner.Core.Hosting;
using Xunit;

namespace PcCleaner.Core.Tests.Hosting;

public class ColorRefTests
{
    [Theory]
    [InlineData("#0c0d10", 0x00100D0Cu)]
    [InlineData("#9aa0ab", 0x00ABA09Au)]
    public void FromHex_ReturnsBgrOrder(string hex, uint expected) =>
        Assert.Equal(expected, ColorRef.FromHex(hex));

    [Theory]
    [InlineData("0c0d10")]
    [InlineData("#12345")]
    [InlineData("#gggggg")]
    public void FromHex_RejectsBadInput(string hex) =>
        Assert.Throws<ArgumentException>(() => ColorRef.FromHex(hex));
}

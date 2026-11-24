using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class HostingPolicyTests
{
    [Theory]
    [InlineData("http://localhost:5173", "http://localhost:5173")]
    [InlineData("http://localhost:5173/", "http://localhost:5173")]
    [InlineData("http://127.0.0.1:8080", "http://127.0.0.1:8080")]
    [InlineData("HTTP://LOCALHOST:5173", "http://localhost:5173")]
    public void DevUiUrl_AcceptsLoopbackHttpOriginWithPort(string value, string origin)
    {
        Assert.True(DevUiUrl.TryParse(value, out var uri));
        Assert.Equal(origin, uri!.GetLeftPart(UriPartial.Authority));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://localhost")]               // no explicit port
    [InlineData("https://localhost:5173")]         // https dev server not supported
    [InlineData("http://evil.example:5173")]
    [InlineData("http://localhost.evil.example:5173")]
    [InlineData("http://127.0.0.2:5173")]
    [InlineData("http://[::1]:5173")]
    [InlineData("http://user@localhost:5173")]
    [InlineData("http://localhost:5173/index.html")]
    [InlineData("http://localhost:5173/?x=1")]
    [InlineData("file:///C:/ui/index.html")]
    [InlineData("localhost:5173")]
    [InlineData("http://localhost:0")]
    public void DevUiUrl_RejectsEverythingElse(string? value) => Assert.False(DevUiUrl.TryParse(value, out _));

    [Fact]
    public void WebViewDataFolder_IsSeparateWhenElevated()
    {
        Assert.Equal(Path.Combine(@"C:\d", "WebView2"), WebViewDataFolder.Get(@"C:\d", elevated: false));
        Assert.Equal(Path.Combine(@"C:\d", "WebView2-admin"), WebViewDataFolder.Get(@"C:\d", elevated: true));
    }
}

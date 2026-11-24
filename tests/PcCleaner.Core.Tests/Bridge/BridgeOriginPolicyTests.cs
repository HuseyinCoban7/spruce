using PcCleaner.Core.Bridge;

namespace PcCleaner.Core.Tests.Bridge;

public class BridgeOriginPolicyTests
{
    [Theory]
    [InlineData("https://app.pccleaner.local/index.html", true)]
    [InlineData("HTTPS://APP.PCCLEANER.LOCAL/x", true)]
    [InlineData("https://evil.example/", false)]
    [InlineData("https://app.pccleaner.local.evil.example/", false)]
    [InlineData("https://app.pccleaner.local:8443/", false)]
    [InlineData("http://app.pccleaner.local/", false)]
    [InlineData("not a uri", false)]
    [InlineData("", false)]
    public void Origin(string src, bool ok) => Assert.Equal(ok, BridgeOriginPolicy.IsAllowed(src, "https://app.pccleaner.local"));

    [Fact] public void MalformedExpectedOrigin_IsRejected() => Assert.False(BridgeOriginPolicy.IsAllowed("https://a.local/", "garbage"));
}

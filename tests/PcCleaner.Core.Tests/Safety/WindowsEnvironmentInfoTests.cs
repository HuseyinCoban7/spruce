using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Tests.Safety;

public class WindowsEnvironmentInfoTests
{
    [Fact]
    public void Smoke_ConstructsAndReportsBasics()
    {
        var env = new WindowsEnvironmentInfo();
        Assert.EndsWith("Windows", env.WindowsDir, StringComparison.OrdinalIgnoreCase);
        Assert.True(env.KnownFolders.ContainsKey(KnownFolder.Documents));
    }
}

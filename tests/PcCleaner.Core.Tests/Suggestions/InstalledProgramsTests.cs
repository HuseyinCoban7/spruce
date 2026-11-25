using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Suggestions;

public class InstalledProgramsTests
{
    [Fact]
    public void RegistryInstalledPrograms_ListsSomething_AndNeverThrows()
    {
        var l = new RegistryInstalledPrograms().List();
        Assert.NotEmpty(l);
        Assert.All(l, p => Assert.False(string.IsNullOrWhiteSpace(p.DisplayName)));
        Assert.All(l, p => Assert.False(p.InstallLocation?.StartsWith('"') ?? false));
    }
}

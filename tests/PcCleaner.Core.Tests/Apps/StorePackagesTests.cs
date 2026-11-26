using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public class StorePackagesTests
{
    [Fact]
    public void List_ExcludesFrameworks()
    {
        var list = new WinRtStorePackages().List();

        Assert.All(list, p =>
        {
            Assert.False(p.FamilyName.StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase));
            Assert.False(p.FamilyName.StartsWith("Microsoft.NET.Native", StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrWhiteSpace(p.DisplayName));
        });
    }
}

using PcCleaner.Core.Bridge;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

public class DiskMapServiceTests
{
    private static DiskMapService Loaded()
    {
        var m = new DiskMapService();
        m.SetResult(new ScanResult(FakeScanner.BuildTree(), [], TimeSpan.Zero, "fake"));
        return m;
    }

    [Fact] public void Find_BeforeScan_IsNull() => Assert.Null(new DiskMapService().Find(@"C:\"));
    [Fact] public void Find_IsCaseInsensitive() => Assert.NotNull(Loaded().Find(@"c:\users\U\documents\"));
    [Fact] public void Find_File_IsNull_ButFindSizeWorks() { var m = Loaded(); Assert.Null(m.Find(@"C:\big.iso")); Assert.Equal(800, m.FindSize(@"C:\big.iso")); }
    [Fact] public void Find_PartialNameDoesNotMatch() => Assert.Null(Loaded().Find(@"C:\Win"));

    [Fact]
    public void ListChildren_CarriesCopiesOfTheFolderBreakdown()
    {
        var m = Loaded();
        var l = m.ListChildren(@"C:\Users")!;
        var node = m.Find(@"C:\Users")!;
        Assert.Equal(node.CategoryBytes, l.CategoryBytes);
        Assert.Equal(node.AgeBytes, l.AgeBytes);
        Assert.NotSame(node.CategoryBytes, l.CategoryBytes);
        Assert.NotSame(node.AgeBytes, l.AgeBytes);
    }
}

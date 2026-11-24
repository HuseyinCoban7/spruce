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
    public void RemoveAndPropagate_Directory_SubtractsFromAllAncestors()
    {
        var m = Loaded();
        Assert.True(m.RemoveAndPropagate(@"C:\Users\u", 300));
        Assert.Equal(1300, m.Last!.Root.SizeBytes);
        Assert.Equal(0, m.Find(@"C:\Users")!.SizeBytes);
        Assert.Equal(3, m.Last.Root.FileCount);
        Assert.Null(m.Find(@"C:\Users\u"));
    }

    [Fact]
    public void RemoveAndPropagate_LargeFile_RemovesEntryAndCountsOne()
    {
        var m = Loaded();
        Assert.True(m.RemoveAndPropagate(@"C:\big.iso", 800));
        Assert.Equal(800, m.Last!.Root.SizeBytes);
        Assert.Equal(3, m.Last.Root.FileCount);
        Assert.Empty(m.Last.Root.LargeFiles);
    }

    [Fact] public void RemoveAndPropagate_Unknown_ReturnsFalse() => Assert.False(Loaded().RemoveAndPropagate(@"C:\nope", 1));
    [Fact] public void RemoveAndPropagate_Root_ReturnsFalse() => Assert.False(Loaded().RemoveAndPropagate(@"C:\", 1));
}

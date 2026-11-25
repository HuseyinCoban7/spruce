using System.Runtime.InteropServices;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Suggestions;

public class RecycleBinInfoTests
{
    [Fact] public void Fits_NullCapacity_False() => Assert.False(RecycleCapacity.Fits(10, null));
    [Fact] public void Fits_ZeroCapacity_False() => Assert.False(RecycleCapacity.Fits(0, 0));
    [Fact] public void Fits_NegativeCapacity_False() => Assert.False(RecycleCapacity.Fits(1, -5));
    [Fact] public void Fits_EqualSize_True() => Assert.True(RecycleCapacity.Fits(100, 100));
    [Fact] public void Fits_OneOver_False() => Assert.False(RecycleCapacity.Fits(101, 100));
    [Fact] public void Fits_NegativeSize_False() => Assert.False(RecycleCapacity.Fits(-1, 100));
    [Fact] public void Fits_Smaller_True() => Assert.True(RecycleCapacity.Fits(99, 100));

    [Fact]
    public void QueryInfoStruct_IsNaturallyAligned24OnX64_VerifiedAgainstShell() =>
        Assert.Equal(24, Marshal.SizeOf<ShellRecycleBinInfo.SHQUERYRBINFO>());

    [Fact]
    public void Query_SystemDrive_NeverThrows_NonNegative()
    {
        var (bytes, count) = new ShellRecycleBinInfo().Query("C:\\");
        Assert.True(bytes >= 0);
        Assert.True(count >= 0);
    }

    [Fact]
    public void TryQuery_TellsAFailedQueryFromAnEmptyBin()
    {
        var failed = new ShellRecycleBinInfo(_ => (false, 5, 6), _ => 0);
        Assert.False(failed.TryQuery("C:\\", out var b1, out var c1));
        Assert.Equal((0L, 0L), (b1, c1));
        Assert.Equal((0L, 0L), failed.Query("C:\\"));

        var ok = new ShellRecycleBinInfo(_ => (true, 5, 6), _ => 0);
        Assert.True(ok.TryQuery("C:\\", out var b2, out var c2));
        Assert.Equal((5L, 6L), (b2, c2));
    }

    [Fact]
    public void Empty_QueryOkAndZeroItems_SucceedsWithoutCallingApi()
    {
        var called = false;
        var b = new ShellRecycleBinInfo(_ => (true, 0, 0), _ => { called = true; return 1; });
        Assert.True(b.Empty("C:\\", out var err));
        Assert.Null(err);
        Assert.False(called);
    }

    [Fact]
    public void Empty_QueryFailed_StillCallsApi()
    {
        var called = false;
        var b = new ShellRecycleBinInfo(_ => (false, 0, 0), _ => { called = true; return 0; });
        Assert.True(b.Empty("C:\\", out _));
        Assert.True(called);
    }

    [Fact]
    public void Empty_ItemsPresent_ApiFailure_ReportsHresult()
    {
        var b = new ShellRecycleBinInfo(_ => (true, 10, 2), _ => unchecked((int)0x80070057));
        Assert.False(b.Empty("C:\\", out var err));
        Assert.Equal("SHEmptyRecycleBin 0x80070057", err);
    }

    [Fact]
    public void Query_Failure_ReturnsZeros() =>
        Assert.Equal((0L, 0L), new ShellRecycleBinInfo(_ => (false, 5, 5), _ => 0).Query("C:\\"));
}

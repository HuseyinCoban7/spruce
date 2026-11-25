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
    [Fact] public void Fits_Smaller_True() => Assert.True(RecycleCapacity.Fits(99, 100));

    [Fact]
    public void QueryInfoStruct_SizeIs24OnX64() =>
        Assert.Equal(24, Marshal.SizeOf<ShellRecycleBinInfo.SHQUERYRBINFO>());

    [Fact]
    public void Query_SystemDrive_NeverThrows_NonNegative()
    {
        var (bytes, count) = new ShellRecycleBinInfo().Query("C:\\");
        Assert.True(bytes >= 0);
        Assert.True(count >= 0);
    }
}

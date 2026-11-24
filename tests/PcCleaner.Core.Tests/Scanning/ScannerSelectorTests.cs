using PcCleaner.Core.Scanning;
using PcCleaner.Core.Scanning.Mft;

namespace PcCleaner.Core.Tests.Scanning;

public class ScannerSelectorTests
{
    [Fact] public void Selector_UsesFolderWalk_WhenNotElevated() => Assert.IsType<FolderWalkScanner>(ScannerSelector.Select(false, @"C:\"));

    [Fact] public void Selector_UsesMft_WhenElevatedOnNtfs()
    {
        var s = Assert.IsType<FallbackScanner>(ScannerSelector.Select(true, @"C:\"));
        Assert.IsType<MftScanner>(s.Primary);
    }

    [Fact] public void Selector_UsesMft_ForSubfolderOfC()
    {
        var s = Assert.IsType<FallbackScanner>(ScannerSelector.Select(true, @"c:\Users\x", _ => "NTFS"));
        Assert.IsType<MftScanner>(s.Primary);
    }

    [Theory]
    [InlineData(@"D:\")]
    [InlineData(@"D:\data\x")]
    [InlineData(@"E:\")]
    public void Selector_UsesFolderWalk_ForRootsNotUnderC_EvenOnNtfs(string root)
        => Assert.IsType<FolderWalkScanner>(ScannerSelector.Select(true, root, _ => "NTFS"));

    [Theory]
    [InlineData("FAT32")]
    [InlineData("exFAT")]
    [InlineData("ReFS")]
    [InlineData(null)] // drive not ready / not found
    public void Selector_UsesFolderWalk_WhenDriveIsNotNtfs(string? format)
        => Assert.IsType<FolderWalkScanner>(ScannerSelector.Select(true, @"C:\", _ => format));

    [Fact] public void Selector_UsesFolderWalk_ForUncPaths()
        => Assert.IsType<FolderWalkScanner>(ScannerSelector.Select(true, @"\\server\share\dir", _ => "NTFS"));

    [Fact] public void Selector_PassesDriveRootToFormatProbe()
    {
        string? probed = null;
        ScannerSelector.Select(true, @"c:\Windows\System32", r => { probed = r; return "NTFS"; });
        Assert.Equal(@"c:\", probed);
    }
}

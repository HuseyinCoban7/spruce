using PcCleaner.Core.Scanning;
using PcCleaner.Core.Scanning.Mft;

namespace PcCleaner.Core.Tests.Scanning;

public class ScannerSelectorTests
{
    [Fact] public void Selector_UsesFolderWalk_WhenNotElevated() => Assert.IsType<FolderWalkScanner>(ScannerSelector.Select(false, @"C:\"));
    [Fact] public void Selector_UsesMft_WhenElevatedOnNtfs() => Assert.IsType<MftScanner>(ScannerSelector.Select(true, @"C:\"));

    [Fact] public void Selector_UsesMft_ForSubfolderOfNtfsDrive()
        => Assert.IsType<MftScanner>(ScannerSelector.Select(true, @"D:\data\x", _ => "NTFS"));

    [Theory]
    [InlineData("FAT32")]
    [InlineData("exFAT")]
    [InlineData("ReFS")]
    [InlineData(null)] // drive not ready / not found
    public void Selector_UsesFolderWalk_WhenDriveIsNotNtfs(string? format)
        => Assert.IsType<FolderWalkScanner>(ScannerSelector.Select(true, @"E:\", _ => format));

    [Fact] public void Selector_UsesFolderWalk_ForUncPaths()
        => Assert.IsType<FolderWalkScanner>(ScannerSelector.Select(true, @"\\server\share\dir", _ => "NTFS"));

    [Fact] public void Selector_PassesDriveRootToFormatProbe()
    {
        string? probed = null;
        ScannerSelector.Select(true, @"c:\Windows\System32", r => { probed = r; return "NTFS"; });
        Assert.Equal(@"c:\", probed);
    }
}

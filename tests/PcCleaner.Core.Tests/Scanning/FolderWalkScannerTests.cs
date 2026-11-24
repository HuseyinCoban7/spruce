using PcCleaner.Core.Scanning;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Scanning;

public class FolderWalkScannerTests
{
    [Fact] public async Task Scan_SumsFileSizesUpTheTree() {
        using var t = new TempTree(); t.File("a/1.bin", 3000); t.File("a/b/2.bin", 5000); t.File("3.bin", 1000);
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.Equal(9000, r.Root.SizeBytes); Assert.Equal(3, r.Root.FileCount);
        var a = r.Root.Children.Single(c => c.Name == "a");
        Assert.Equal(8000, a.SizeBytes); Assert.Equal(5000, a.Children.Single().SizeBytes);
        Assert.Same(r.Root, a.Parent);
    }
    [Fact] public async Task Scan_KeepsLargeFilesIndividually_AggregatesSmallOnes() {
        using var t = new TempTree(); t.File("big.bin", 2 * 1_048_576);
        for (int i = 0; i < 10; i++) t.File($"s{i}.txt", 100);
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.Single(r.Root.LargeFiles); Assert.Equal(10, r.Root.SmallFilesCount); Assert.Equal(1000, r.Root.SmallFilesBytes);
    }
    [Fact] public async Task Scan_DoesNotFollowOrListJunctions() {
        using var t = new TempTree(); t.File("a/1.bin", 8000); t.Junction("link", "a"); // cmd /c mklink /J
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.Equal(8000, r.Root.SizeBytes); Assert.DoesNotContain(r.Root.Children, c => c.Name == "link");
    }
    [Fact] public async Task Scan_SkipsInaccessibleDirectories_AndContinues() {
        using var t = new TempTree(); t.File("ok/1.bin", 100); t.File("locked/2.bin", 100); t.DenyList("locked");
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.Contains(r.SkippedPaths, p => p.EndsWith("locked")); Assert.Equal(100, r.Root.Children.Single(c => c.Name == "ok").SizeBytes);
    }
    [Fact] public async Task Scan_CountsCloudOnlyFilesAsZero() {
        using var t = new TempTree(); var p = t.File("cloud.bin", 5000); File.SetAttributes(p, FileAttributes.Offline);
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.Equal(0, r.Root.SizeBytes);
    }
    [Fact] public async Task Scan_ThrowsWhenCancelled() {
        using var t = new TempTree(); t.File("1.bin", 1);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FolderWalkScanner().ScanAsync(t.Root, null, new CancellationToken(true)));
    }
}

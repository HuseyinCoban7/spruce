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
    [Fact] public async Task Scan_FillsCategoryAndAgeTotals_UpTheTree() {
        using var t = new TempTree(); var now = DateTime.UtcNow;
        t.File("v/a.mp4", 5000, now.AddDays(-400), now.AddDays(-400)); t.File("d/b.pdf", 300, now.AddDays(-2), now.AddDays(-2));
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.Equal(5000, r.Root.CategoryBytes[(int)FileCategory.Video]); Assert.Equal(300, r.Root.CategoryBytes[(int)FileCategory.Document]);
        Assert.Equal(5000, r.Root.AgeBytes[4]); Assert.Equal(300, r.Root.AgeBytes[0]);
        Assert.Equal(r.Root.SizeBytes, r.Root.CategoryBytes.Sum()); Assert.Equal(r.Root.SizeBytes, r.Root.AgeBytes.Sum());
        AssertInvariant(r.Root);
    }
    private static void AssertInvariant(DirNode n) {
        Assert.Equal(n.SizeBytes, n.CategoryBytes.Sum()); Assert.Equal(n.SizeBytes, n.AgeBytes.Sum());
        foreach (var c in n.Children) AssertInvariant(c);
    }
    [Fact] public async Task Scan_NewestWriteUtc_IsSubtreeMax() {
        using var t = new TempTree(); var now = DateTime.UtcNow;
        t.File("a/b/old.txt", 10, now.AddDays(-100), now.AddDays(-100)); t.File("a/new.txt", 10, now.AddDays(-10), now.AddDays(-10));
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        var a = r.Root.Children.Single(c => c.Name == "a"); var b = a.Children.Single();
        Assert.True((a.NewestWriteUtc - now.AddDays(-10)).Duration() < TimeSpan.FromSeconds(1));
        Assert.True((r.Root.NewestWriteUtc - now.AddDays(-10)).Duration() < TimeSpan.FromSeconds(1));
        Assert.True((b.NewestWriteUtc - now.AddDays(-100)).Duration() < TimeSpan.FromSeconds(1));
    }
    [Fact] public async Task Scan_ProjectMarker_OnlyOnDirectParent() { using var t = new TempTree(); t.File("proj/package.json", 10); t.File("proj/src/x.js", 10);
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default); var proj = r.Root.Children.Single(c => c.Name == "proj");
        Assert.True(proj.HasProjectMarker); Assert.False(proj.Children.Single().HasProjectMarker); Assert.False(r.Root.HasProjectMarker); }
    [Fact] public async Task Scan_GitDirectory_IsMarker() {
        using var t = new TempTree(); t.File("proj/.git/HEAD", 10); t.File("other/x.txt", 10);
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.True(r.Root.Children.Single(c => c.Name == "proj").HasProjectMarker);
        Assert.False(r.Root.Children.Single(c => c.Name == "other").HasProjectMarker);
    }
    [Fact] public async Task Scan_CloudFile_ContributesNothing() {
        using var t = new TempTree(); var p = t.File("cloud.mp4", 5000); File.SetAttributes(p, FileAttributes.Offline);
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.Equal(1, r.Root.FileCount); Assert.Equal(0, r.Root.CategoryBytes.Sum()); Assert.Equal(0, r.Root.AgeBytes.Sum());
    }
    [Fact] public async Task Scan_LargeFile_HasLastUsedUtc() {
        using var t = new TempTree(); var now = DateTime.UtcNow;
        t.File("big.bin", 2 * 1_048_576, now.AddDays(-30), now.AddDays(-3));
        var r = await new FolderWalkScanner().ScanAsync(t.Root, null, default);
        Assert.True((r.Root.LargeFiles[0].LastUsedUtc - now.AddDays(-3)).Duration() < TimeSpan.FromSeconds(1));
    }
    [Fact] public async Task Scan_ThrowsWhenCancelled() {
        using var t = new TempTree(); t.File("1.bin", 1);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FolderWalkScanner().ScanAsync(t.Root, null, new CancellationToken(true)));
    }
}

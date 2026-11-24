using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Tests.Scanning;

public class FallbackScannerTests
{
    private sealed class StubScanner(string name, Exception? fail = null) : IDiskScanner
    {
        public int Calls;
        public string Name => name;

        public Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            Calls++;
            if (fail is not null) return Task.FromException<ScanResult>(fail);
            var root = new DirNode { Name = rootPath, FullPath = rootPath, SizeBytes = name.Length };
            return Task.FromResult(new ScanResult(root, [], TimeSpan.Zero, name));
        }
    }

    [Fact] public async Task Fallback_ReturnsPrimaryResult_WhenPrimarySucceeds()
    {
        var primary = new StubScanner("MFT");
        var fallback = new StubScanner("FolderWalk");
        var r = await new FallbackScanner(primary, fallback, "FolderWalk (MFT unavailable)").ScanAsync(@"C:\", null, default);
        Assert.Equal("MFT", r.ScannerName);
        Assert.Equal(0, fallback.Calls);
    }

    [Fact] public async Task Fallback_RunsFallback_WithFallbackName_WhenPrimaryThrows()
    {
        var primary = new StubScanner("MFT", new IOException("volume busy"));
        var fallback = new StubScanner("FolderWalk");
        var r = await new FallbackScanner(primary, fallback, "FolderWalk (MFT unavailable)").ScanAsync(@"C:\", null, default);
        Assert.Equal("FolderWalk (MFT unavailable)", r.ScannerName);
        Assert.Equal(@"C:\", r.Root.FullPath);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact] public async Task Fallback_RethrowsCancellation_WithoutRunningFallback()
    {
        var primary = new StubScanner("MFT", new OperationCanceledException());
        var fallback = new StubScanner("FolderWalk");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new FallbackScanner(primary, fallback, "x").ScanAsync(@"C:\", null, default));
        Assert.Equal(0, fallback.Calls);
    }

    [Fact] public void Fallback_ExposesPrimary_AndItsName()
    {
        var primary = new StubScanner("MFT");
        var s = new FallbackScanner(primary, new StubScanner("FolderWalk"), "x");
        Assert.Same(primary, s.Primary);
        Assert.Equal("MFT", s.Name);
    }
}

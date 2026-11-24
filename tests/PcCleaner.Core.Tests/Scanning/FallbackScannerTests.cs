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

public class FallbackScannerReasonTests
{
    private sealed class Stub(string name, Exception? fail = null) : IDiskScanner
    {
        public string Name => name;
        public Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct) =>
            fail is not null ? Task.FromException<ScanResult>(fail)
                : Task.FromResult(new ScanResult(new DirNode { Name = rootPath, FullPath = rootPath }, [], TimeSpan.Zero, name));
    }

    [Fact] public async Task Fallback_SetsFallbackReason_AndRaisesFallbackStarted_BeforeFallbackRuns()
    {
        var s = new FallbackScanner(new Stub("MFT", new IOException("volume busy")), new Stub("FolderWalk"), "FolderWalk (MFT unavailable)");
        string? raised = null;
        s.FallbackStarted += reason => raised = reason;
        var r = await s.ScanAsync(@"C:\", null, default);
        Assert.Equal("volume busy", raised);
        Assert.Equal("volume busy", r.FallbackReason);
        Assert.Equal("FolderWalk (MFT unavailable)", r.ScannerName);
    }

    [Fact] public async Task Primary_Success_HasNoFallbackReason_AndRaisesNothing()
    {
        var s = new FallbackScanner(new Stub("MFT"), new Stub("FolderWalk"), "x");
        var raised = false;
        s.FallbackStarted += _ => raised = true;
        var r = await s.ScanAsync(@"C:\", null, default);
        Assert.Null(r.FallbackReason);
        Assert.False(raised);
    }

    [Fact] public async Task FallbackReason_IsShortened()
    {
        var s = new FallbackScanner(new Stub("MFT", new IOException(new string('x', 1000))), new Stub("FolderWalk"), "x");
        var r = await s.ScanAsync(@"C:\", null, default);
        Assert.True(r.FallbackReason!.Length <= 200);
    }
}

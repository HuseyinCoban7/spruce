using PcCleaner.Core.Scanning;
using PcCleaner.Core.Scanning.Mft;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Scanning;

/// <summary>Reads the real C: volume. Elevated tests are skipped in a normal terminal.</summary>
public class MftScannerIntegrationTests
{
    // Not System32: it is mostly WinSxS hard links, which the MFT scanner counts once (elsewhere) by design.
    [ElevatedFact] public async Task Mft_MatchesFolderWalk_OnProgramFiles_Within1Percent()
    {
        var path = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var mft = await new MftScanner().ScanAsync(path, null, default);
        var walk = await new FolderWalkScanner().ScanAsync(path, null, default);
        Assert.Equal("MFT", mft.ScannerName);
        Assert.InRange(mft.Root.SizeBytes, walk.Root.SizeBytes * 0.99, walk.Root.SizeBytes * 1.01);
        Assert.InRange(mft.Root.FileCount, walk.Root.FileCount * 0.99, walk.Root.FileCount * 1.01);
    }

    [ElevatedFact] public async Task Mft_ScansWholeC_Under30Seconds()
    {
        var r = await new MftScanner().ScanAsync(@"C:\", null, default);
        Assert.True(r.Elapsed < TimeSpan.FromSeconds(30), $"took {r.Elapsed}");
        Assert.True(r.Root.FileCount > 10_000);
    }

    [ElevatedFact] public async Task Mft_MatchesFolderWalk_ExactlyOnTempTree()
    {
        using var t = new TempTree();
        t.File("a/1.bin", 3000); t.File("a/b/2.bin", 2 * 1_048_576); t.File("3.txt", 10);
        File.SetAttributes(t.File("cloud.bin", 5000), FileAttributes.Offline);
        t.Junction("link", "a");
        var walk = await new FolderWalkScanner().ScanAsync(t.Root, null, default);

        // Raw volume reads can lag the cache by a few seconds: until NTFS flushes, the new directory may be
        // missing (DirectoryNotFoundException) or incomplete. Retry a bounded number of times.
        const int attempts = 10;
        ScanResult? mft = null;
        DirectoryNotFoundException? notFound = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                mft = await new MftScanner().ScanAsync(t.Root, null, default);
                notFound = null;
                if (mft.Root.FileCount == walk.Root.FileCount && mft.Root.SizeBytes == walk.Root.SizeBytes) break;
            }
            catch (DirectoryNotFoundException e)
            {
                notFound = e;
            }
            await Task.Delay(1000);
        }
        Assert.True(mft is not null && notFound is null,
            $"Temp tree {t.Root} never appeared in the MFT after {attempts} attempts: {notFound?.Message}");
        Assert.Equal(walk.Root.SizeBytes, mft.Root.SizeBytes);
        Assert.Equal(walk.Root.FileCount, mft.Root.FileCount);
        Assert.Equal(walk.Root.Children.Select(c => c.Name).Order(), mft.Root.Children.Select(c => c.Name).Order());
    }

    [NotElevatedFact] public async Task Mft_ThrowsClearError_WhenVolumeCannotBeOpened()
    {
        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new MftScanner().ScanAsync(@"C:\", null, default));
        Assert.Contains(@"\\.\C:", ex.Message);
        Assert.Contains("administrator", ex.Message);
    }

    [Fact] public async Task Mft_ThrowsWhenCancelled()
        => await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new MftScanner().ScanAsync(@"C:\", null, new CancellationToken(true)));
}

using PcCleaner.Core.Apps;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public sealed class PackageSizesTests : IDisposable
{
    private const string Paint = "Microsoft.Paint_11.2601.401.0_x64__8wekyb3d8bbwe";
    private const string PaintFolder = @"C:\Program Files\WindowsApps\" + Paint;

    private readonly TempTree _t = new();
    private string Cache => Path.Combine(_t.Root, "paket-boyutlari.json");

    public void Dispose() => _t.Dispose();

    /// <summary>Asks once, waits for the background measurement, then asks again.</summary>
    private static async Task<long?> GetMeasured(PackageSizes sizes, string fullName, string folder)
    {
        var first = sizes.Get(fullName, folder);
        await sizes.Idle.WaitAsync(TimeSpan.FromSeconds(10));
        return first ?? sizes.Get(fullName, folder);
    }

    [Fact]
    public async Task PackageSizes_NoCacheFile_MeasuresForTheSessionOnly()
    {
        // R35: the elevated copy found paket-boyutlari.json to be a link: sizes are measured but never read or written there.
        var sizes = new PackageSizes(null, _ => 7L);
        Assert.Equal(7L, await GetMeasured(sizes, Paint, PaintFolder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_t.Root));
    }

    [Fact]
    public async Task PackageSizes_CachesByFullName()
    {
        var calls = new List<string>();
        var sizes = new PackageSizes(Cache, p => { lock (calls) calls.Add(p); return 420 * 1024 * 1024L; });

        Assert.Null(sizes.Get(Paint, PaintFolder)); // not measured yet: the list never waits for it
        await sizes.Idle.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(420 * 1024 * 1024L, sizes.Get(Paint, PaintFolder));
        Assert.Equal(420 * 1024 * 1024L, sizes.Get(Paint, PaintFolder));
        Assert.Equal([PaintFolder], calls);

        // A new session reads the cache file; nothing is measured again.
        var again = new PackageSizes(Cache, _ => throw new InvalidOperationException("must not measure"));
        Assert.Equal(420 * 1024 * 1024L, again.Get(Paint, PaintFolder));

        // An updated package has a new full name: measured anew.
        const string updated = "Microsoft.Paint_11.2602.1.0_x64__8wekyb3d8bbwe";
        Assert.Equal(1L, await GetMeasured(new PackageSizes(Cache, _ => 1L), updated, @"C:\Program Files\WindowsApps\" + updated));
    }

    [Fact]
    public async Task PackageSizes_FailedMeasure_IsNullAndNotRetriedInSession()
    {
        var calls = 0;
        var sizes = new PackageSizes(Cache, _ => { Interlocked.Increment(ref calls); return null; });

        Assert.Null(await GetMeasured(sizes, Paint, PaintFolder));
        Assert.Null(await GetMeasured(sizes, Paint, PaintFolder));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task PackageSizes_ThrowingMeasure_IsNull()
    {
        var sizes = new PackageSizes(Cache, _ => throw new UnauthorizedAccessException());

        Assert.Null(await GetMeasured(sizes, Paint, PaintFolder));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"" + Paint + "\": -5}")]
    [InlineData("[1,2]")]
    public async Task PackageSizes_BadCacheFile_IsIgnored(string text)
    {
        File.WriteAllText(Cache, text);
        var sizes = new PackageSizes(Cache, _ => 7L);

        Assert.Equal(7L, await GetMeasured(sizes, Paint, PaintFolder));
    }

    [Fact]
    public async Task PackageSizes_OversizedCacheFile_IsIgnored()
    {
        // Valid JSON, but past the 4 MB cap: read as an empty cache.
        File.WriteAllText(Cache, "{\"" + Paint + "\": 5}" + new string(' ', 4 * 1024 * 1024));
        var sizes = new PackageSizes(Cache, _ => 7L);

        Assert.Equal(7L, await GetMeasured(sizes, Paint, PaintFolder));
    }

    [Fact]
    public async Task PackageSizes_Save_LeavesOnlyTheCacheFile()
    {
        File.WriteAllText(Cache + ".tmp", "a stale temp file of an older build");
        var sizes = new PackageSizes(Cache, _ => 7L);

        await GetMeasured(sizes, Paint, PaintFolder);

        Assert.Equal([Cache, Cache + ".tmp"], Directory.GetFiles(_t.Root).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(7L, new PackageSizes(Cache, _ => null).Get(Paint, PaintFolder));
    }

    [Fact]
    public async Task PackageSizes_NoFolder_NothingMeasured()
    {
        var sizes = new PackageSizes(Cache, _ => throw new InvalidOperationException("must not measure"));

        Assert.Null(await GetMeasured(sizes, Paint, ""));
        Assert.Null(await GetMeasured(sizes, "", PaintFolder));
    }

    [Fact]
    public void MeasureFolder_NonFixedDrive_IsNull()
    {
        _t.File(@"pkg\a.dat", 1000);

        foreach (var type in new[] { DriveType.Removable, DriveType.Network, DriveType.CDRom, DriveType.Unknown })
            Assert.Null(PackageSizes.MeasureFolder(Path.Combine(_t.Root, "pkg"), _ => type));
        Assert.Null(PackageSizes.MeasureFolder(Path.Combine(_t.Root, "pkg"), _ => null));
    }

    [Fact]
    public void MeasureFolder_SumsFilesWithoutFollowingLinks()
    {
        _t.File(@"pkg\a.dat", 1000);
        _t.File(@"pkg\sub\b.dat", 24);
        _t.File(@"outside\big.dat", 1_000_000);
        _t.Junction(@"pkg\link", "outside");

        Assert.Equal(1024L, PackageSizes.MeasureFolder(Path.Combine(_t.Root, "pkg"), _ => DriveType.Fixed));
    }

    [Theory]
    [InlineData(@"\\server\share\pkg")]
    [InlineData(@"relative\pkg")]
    [InlineData("")]
    public void MeasureFolder_NotALocalPath_IsNull(string path) =>
        Assert.Null(PackageSizes.MeasureFolder(path, _ => DriveType.Fixed));

    [Fact]
    public void MeasureFolder_MissingOrLinkedFolder_IsNull()
    {
        _t.File(@"real\sub\a.dat", 10);
        var link = _t.Junction("link", "real");

        Assert.Null(PackageSizes.MeasureFolder(Path.Combine(_t.Root, "missing"), _ => DriveType.Fixed));
        Assert.Null(PackageSizes.MeasureFolder(link, _ => DriveType.Fixed));
        Assert.Null(PackageSizes.MeasureFolder(Path.Combine(link, "sub"), _ => DriveType.Fixed));
    }

    [Fact]
    public void MeasureFolder_UnreadableSubfolder_IsNull()
    {
        _t.File(@"pkg\a.dat", 10);
        _t.File(@"pkg\locked\b.dat", 10);
        _t.DenyList(@"pkg\locked");

        Assert.Null(PackageSizes.MeasureFolder(Path.Combine(_t.Root, "pkg"), _ => DriveType.Fixed));
    }
}

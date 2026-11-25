using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class PendingFileRenamesTests
{
    [Fact]
    public void ToPaths_StripsNtPrefixAndReplaceFlag_SkipsEmptyTargets()
    {
        using var t = new TempTree();
        var a = Path.Combine(t.Root, "win", "Temp", "a.tmp");
        var b = Path.Combine(t.Root, "win", "Temp", "Sub", "b.tmp");

        var paths = PendingFileRenames.ToPaths([@"\??\" + a, "", @"!\??\" + b, null, "  ", @"\\?\" + a]);

        Assert.NotNull(paths);
        Assert.Equal([a, b, a], paths!, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ToPaths_NormalizesTrailingSeparators()
    {
        using var t = new TempTree();
        var dir = Path.Combine(t.Root, "x");
        Assert.Equal([dir], PendingFileRenames.ToPaths([@"\??\" + dir + @"\"])!, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"\??\Volume{01234567-89ab-cdef-0123-456789abcdef}\Windows\Temp\a.tmp")]
    [InlineData(@"\??\GLOBALROOT\Device\HarddiskVolume3\Windows\Temp\a.tmp")]
    [InlineData(@"relative\a.tmp")]
    [InlineData(@"\??\UNC\server\share\a.tmp")]
    public void ToPaths_PathItCannotPlaceOnADrive_FailsClosed(string raw)
    {
        // A pending operation the filter cannot compare could name a Windows Temp entry: offer nothing.
        Assert.Null(PendingFileRenames.ToPaths([raw]));
    }

    [ShortNamesFact]
    public void ToPaths_ShortNamesOfExistingFolders_AreExpanded()
    {
        using var t = new TempTree();
        var file = t.File(@"Long Folder Name\inner file.tmp", 1);
        var shortFile = ShortNames.Of(file);
        Assert.Contains('~', shortFile);
        var missing = Path.Combine(ShortNames.Of(Path.GetDirectoryName(file)!), "not-yet.tmp"); // a rename target

        var paths = PendingFileRenames.ToPaths([@"\??\" + shortFile, @"\??\" + missing])!;

        Assert.Equal(file, paths[0], ignoreCase: true);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(file)!, "not-yet.tmp"), paths[1], ignoreCase: true);
    }
}

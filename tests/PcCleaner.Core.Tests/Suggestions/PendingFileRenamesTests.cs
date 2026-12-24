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

    [Fact]
    public void ToPaths_JunctionsInTheExistingPart_AreResolved()
    {
        // A pending operation may name a Windows Temp file through a junction: compare by where it really lands.
        using var t = new TempTree();
        var real = Path.Combine(t.Root, "win", "Temp", "setup");
        Directory.CreateDirectory(real);
        t.File(@"win\Temp\setup\present.dll", 1);
        t.Junction("link", @"win\Temp\setup");

        var paths = PendingFileRenames.ToPaths([
            @"\??\" + Path.Combine(t.Root, "link", "payload.dll"),     // target that does not exist yet
            @"\??\" + Path.Combine(t.Root, "link", "present.dll"),     // existing file behind the junction
            @"\??\" + Path.Combine(t.Root, "link"),                    // the junction itself
        ])!;

        Assert.Equal(Path.Combine(real, "payload.dll"), paths[0], ignoreCase: true);
        Assert.Equal(Path.Combine(real, "present.dll"), paths[1], ignoreCase: true);
        Assert.Equal(real, paths[2], ignoreCase: true);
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

    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData(@"\??\UNC\server\share")]
    [InlineData(@"\\?\UNC\server\share")]
    [InlineData(@"\Device\Mup\server\share")]
    public void ToPaths_LinkToAnotherComputer_IsNotFollowed_FailsClosed(string target)
    {
        // Opening it as administrator would sign in to a server of the link author's choosing.
        using var t = new TempTree();
        var link = Path.Combine(t.Root, "link");
        Directory.CreateDirectory(link);
        Assert.Null(PendingFileRenames.ToPaths([Path.Combine(link, "a.tmp")], p => PathEquals(p, link) ? target : null));
    }

    [Fact]
    public void ToPaths_RelativeAndChainedLinks_AreFollowed_ALoopFailsClosed()
    {
        using var t = new TempTree();
        string Dir(string name) { var d = Path.Combine(t.Root, name); Directory.CreateDirectory(d); return d; }
        string a = Dir("a"), b = Dir("b"), real = Dir("real"), x = Dir("x"), y = Dir("y");
        string? Target(string p) =>
            PathEquals(p, a) ? @"..\" + Path.GetFileName(t.Root) + @"\b" : PathEquals(p, b) ? real : PathEquals(p, x) ? y : PathEquals(p, y) ? x : null;

        Assert.Equal([Path.Combine(real, "f.tmp")], PendingFileRenames.ToPaths([Path.Combine(a, "f.tmp")], Target)!, StringComparer.OrdinalIgnoreCase);
        Assert.Null(PendingFileRenames.ToPaths([Path.Combine(x, "f.tmp")], Target));
    }

    private static bool PathEquals(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}

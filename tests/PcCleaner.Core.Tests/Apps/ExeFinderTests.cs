using PcCleaner.Core.Apps;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class ExeFinderTests
{
    [Fact]
    public void Depth_ThreeIsFound_FourIsNot()
    {
        using var t = new TempTree();
        var ok = t.File(@"a\b\c\ok.exe", 1);
        t.File(@"a\b\c\d\deep.exe", 1);
        t.File("top.exe", 1);
        t.File("readme.txt", 1);
        var found = ExeFinder.Find(t.Root);
        Assert.Equal(2, found.Count);
        Assert.Contains(ok, found);
        Assert.Contains(Path.Combine(t.Root, "top.exe"), found);
    }

    [Fact]
    public void Count_IsCapped()
    {
        using var t = new TempTree();
        for (var i = 0; i < 600; i++) t.File($"sub{i % 5}\\x{i}.exe", 1);
        Assert.Equal(500, ExeFinder.Find(t.Root).Count);
        Assert.Equal(7, ExeFinder.Find(t.Root, maxCount: 7).Count);
    }

    [Fact]
    public void Junctions_AreNotFollowed()
    {
        using var t = new TempTree();
        t.File(@"real\inside.exe", 1);
        Directory.CreateDirectory(Path.Combine(t.Root, "scan"));
        t.Junction(@"scan\link", "real");
        t.File(@"scan\own.exe", 1);
        var found = ExeFinder.Find(Path.Combine(t.Root, "scan"));
        Assert.Equal([Path.Combine(t.Root, @"scan\own.exe")], found);
    }

    [Fact]
    public void MissingOrBlankFolder_IsEmpty()
    {
        Assert.Empty(ExeFinder.Find(null));
        Assert.Empty(ExeFinder.Find(""));
        Assert.Empty(ExeFinder.Find(@"C:\definitely\not\here\" + Guid.NewGuid()));
    }
}

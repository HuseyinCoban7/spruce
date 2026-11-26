using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class LiveMarkersTests
{
    private static LiveMarkers Markers(TempTree t) => new(t.Root, new BroadMarkerRoots(new FakeEnvironmentInfo()));

    [Fact]
    public void AnyInSubtree_FindsDeepMarker()
    {
        using var t = new TempTree();
        t.File(@"a\b\c\package.json", 1);
        Assert.True(Markers(t).AnyInSubtree(t.Root));
    }

    [Fact]
    public void AnyInSubtree_EmptyTree_IsFalse()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "a", "b"));
        t.File(@"a\b\x.txt", 1);
        Assert.False(Markers(t).AnyInSubtree(t.Root));
    }

    [Fact]
    public void AnyInSubtree_OverTheEntryLimit_IsTrue()
    {
        using var t = new TempTree();
        for (var i = 0; i < 10; i++) t.File($"f{i}.txt", 1);
        Assert.True(Markers(t).AnyInSubtree(t.Root, maxEntries: 3));
        Assert.False(Markers(t).AnyInSubtree(t.Root, maxEntries: 10));
    }

    [Fact]
    public void AnyInSubtree_DoesNotFollowJunctions()
    {
        using var t = new TempTree();
        t.File(@"real\package.json", 1);
        Directory.CreateDirectory(Path.Combine(t.Root, "scan"));
        t.Junction(@"scan\link", "real");
        Assert.False(Markers(t).AnyInSubtree(Path.Combine(t.Root, "scan")));
    }

    [Fact]
    public void AnyInSubtree_UnreadableOrMissing_IsTrue()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "a", "locked"));
        t.DenyList(@"a\locked");
        Assert.True(Markers(t).AnyInSubtree(t.Root));
        Assert.True(Markers(t).AnyInSubtree(Path.Combine(t.Root, "nope")));
    }

    [Fact]
    public void InSelf_SeesDirectMarkerOnly_AndUnreadableIsTrue()
    {
        using var t = new TempTree();
        t.File(@"p\.git\HEAD", 1);
        t.File(@"q\sub\package.json", 1);
        var m = Markers(t);
        Assert.True(m.InSelf(Path.Combine(t.Root, "p")));
        Assert.False(m.InSelf(Path.Combine(t.Root, "q")));
        Assert.True(m.InSelf(Path.Combine(t.Root, "missing")));
    }
}

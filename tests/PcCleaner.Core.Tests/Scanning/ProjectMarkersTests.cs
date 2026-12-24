using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Tests.Scanning;

public class ProjectMarkersTests
{
    [Theory]
    [InlineData(".git", true, true)] [InlineData(".git", false, true)] [InlineData("App.sln", false, true)]
    [InlineData("x.csproj", false, true)] [InlineData(".idea", true, true)] [InlineData(".idea", false, false)]
    [InlineData("package-lock.json", false, false)] [InlineData("BUILD.GRADLE.KTS", false, true)]
    [InlineData("package.json", false, true)] [InlineData("Cargo.toml", false, true)] [InlineData("notes.txt", false, false)]
    [InlineData("pubspec.yaml", false, true)] [InlineData("composer.json", false, true)] [InlineData("CMakeLists.txt", false, true)]
    [InlineData("App.slnx", false, true)] [InlineData("x.vcxproj", false, true)] [InlineData("pubspec.yaml", true, false)]
    // Python environment markers (R18): a conda env folder holds conda-meta\, a venv holds pyvenv.cfg.
    [InlineData("conda-meta", true, true)] [InlineData("conda-meta", false, false)] [InlineData("pyvenv.cfg", false, true)]
    [InlineData("PYVENV.CFG", false, true)] [InlineData("pyvenv.cfg", true, false)]
    public void Markers(string n, bool dir, bool expected) => Assert.Equal(expected, ProjectMarkers.IsMarker(n, dir));
}

public class NodeStatsTests
{
    private static readonly DateTime Now = new(2026, 11, 25, 0, 0, 0, DateTimeKind.Utc);
    private static DirNode Dir(string n) => new() { Name = n, FullPath = "C:\\" + n };

    [Fact]
    public void NodeStats_AddFileAndMerge()
    {
        var child = Dir("child");
        var w1 = Now.AddDays(-10);
        var w2 = Now.AddDays(-400);
        NodeStats.AddFile(child, "a.mp4", 100, w1, DateTime.MinValue, Now);   // video, bucket 0
        NodeStats.AddFile(child, "b.zip", 50, w2, w2, Now);                   // archive, bucket 4
        var parent = Dir("parent");
        var w3 = Now.AddDays(-100);
        NodeStats.AddFile(parent, "c.mp4", 7, w3, w3, Now);                   // video, bucket 2
        // geçersiz yazma zamanı NewestWriteUtc'yi değiştirmez
        NodeStats.AddFile(parent, "d.txt", 3, new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc), DateTime.MinValue, Now);

        Assert.Equal(w1, child.NewestWriteUtc);
        Assert.Equal(w3, parent.NewestWriteUtc);
        Assert.Equal(100, child.CategoryBytes[(int)FileCategory.Video]);
        Assert.Equal(0, child.SizeBytes); // AddFile boyut/sayıya dokunmaz

        parent.HasProjectMarker = false;
        child.HasProjectMarker = true;
        NodeStats.MergeChild(parent, child);

        Assert.Equal(107, parent.CategoryBytes[(int)FileCategory.Video]);
        Assert.Equal(50, parent.CategoryBytes[(int)FileCategory.Archive]);
        Assert.Equal(3, parent.CategoryBytes[(int)FileCategory.Document]);
        Assert.Equal(160, parent.CategoryBytes.Sum());
        Assert.Equal(103, parent.AgeBytes[0]); // a.mp4 (100) + d.txt (3, geçersiz zaman → bucket 0)
        Assert.Equal(7, parent.AgeBytes[2]);
        Assert.Equal(160, parent.AgeBytes.Sum());
        Assert.Equal(50, parent.AgeBytes[4]);
        Assert.Equal(w1, parent.NewestWriteUtc);
        Assert.False(parent.HasProjectMarker);
    }
}

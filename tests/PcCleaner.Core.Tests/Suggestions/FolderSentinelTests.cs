using System.ComponentModel;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

/// <summary>R18: NTFS refuses a reparse point on a folder that is not empty; a held sentinel keeps a pinned folder non-empty.</summary>
public class FolderSentinelTests : IDisposable
{
    private readonly TempTree _t = new();

    public void Dispose() => _t.Dispose();

    private string Dir(string rel)
    {
        var d = Path.Combine(_t.Root, rel);
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Planted_FolderCannotBecomeJunction_UntilReleased()
    {
        var dir = Dir("run");
        var target = Dir("privileged");
        using (var pinned = NoFollowFs.OpenPinnedDirectory(dir, out _))
        using (var sentinel = FolderSentinel.Plant(pinned, dir))
        {
            Assert.NotNull(sentinel);
            Assert.Throws<Win32Exception>(() => MountPoint.Set(dir, target));
        }
        // Released and empty again: the in-place conversion works, so the failure above was the sentinel's doing.
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
        MountPoint.Set(dir, target);
        Assert.True(new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint));
        Directory.Delete(dir, recursive: false); // the link only
    }

    [Fact]
    public void Planted_IsHiddenAndUniquelyNamed()
    {
        var dir = Dir("run");
        using var pinned = NoFollowFs.OpenPinnedDirectory(dir, out _);
        using var a = FolderSentinel.Plant(pinned, dir);
        using var b = FolderSentinel.Plant(pinned, dir);
        var files = Directory.GetFiles(dir);
        Assert.Equal(2, files.Length);
        Assert.All(files, f => Assert.True(File.GetAttributes(f).HasFlag(FileAttributes.Hidden)));
        Assert.All(files, f => Assert.Throws<IOException>(() => File.Move(f, f + ".moved")));
    }

    [Fact]
    public void CannotCreate_ReturnsNull()
    {
        var dir = Dir("locked");
        _t.DenyCreate("locked");
        using var pinned = NoFollowFs.OpenPinnedDirectory(dir, out _);
        Assert.Null(FolderSentinel.Plant(pinned, dir));
    }

    [Fact]
    public void FolderAlreadyALink_ReturnsNull_NothingLeftInTheTarget()
    {
        var target = Dir("privileged");
        var link = _t.Junction("run", "privileged");
        using var pinned = NoFollowFs.OpenPinnedDirectory(link, out _);
        Assert.Null(FolderSentinel.Plant(pinned, link));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }
}

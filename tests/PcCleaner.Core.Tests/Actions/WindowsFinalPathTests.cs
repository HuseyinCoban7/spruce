using PcCleaner.Core.Actions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Actions;

/// <summary>The handle / final-path wrapper on scratch temp files only; nothing here goes near the Recycle Bin.</summary>
public class WindowsFinalPathTests : IDisposable
{
    private readonly TempTree _t = new();

    public void Dispose() => _t.Dispose();

    private static string Plain(string? final) => RecycleGuard.Plain(final) ?? "";

    [Fact]
    public void Pin_PlainFile_ReportsItsOwnPath()
    {
        var file = _t.File(@"dir\a.bin", 10);
        using var pin = WindowsFinalPath.Pin(file);
        Assert.False(pin.AnyReparseAbove);
        Assert.Equal(file, Plain(pin.FinalPath), ignoreCase: true);
        Assert.Equal(file, pin.ExpectedPath, ignoreCase: true);
    }

    [Fact]
    public void Pin_Folder_ReportsItsOwnPath()
    {
        _t.File(@"dir\sub\a.bin", 10);
        var dir = Path.Combine(_t.Root, "dir", "sub");
        using var pin = WindowsFinalPath.Pin(dir);
        Assert.False(pin.AnyReparseAbove);
        Assert.Equal(dir, Plain(pin.FinalPath), ignoreCase: true);
    }

    [Fact]
    public void Pin_Missing_HasNoFinalPath()
    {
        using var pin = WindowsFinalPath.Pin(Path.Combine(_t.Root, "missing.bin"));
        Assert.Null(pin.FinalPath);
    }

    [Fact]
    public void Pin_JunctionAbove_IsReported_AndLandsElsewhere()
    {
        // userdir\old was swapped for a junction into "guarded", which holds a file of the same name.
        var guarded = _t.File(@"guarded\victim.dat", 10);
        Directory.CreateDirectory(Path.Combine(_t.Root, "userdir"));
        _t.Junction(@"userdir\old", "guarded");
        var expected = Path.Combine(_t.Root, "userdir", "old", "victim.dat");

        using var pin = WindowsFinalPath.Pin(expected);

        Assert.True(pin.AnyReparseAbove);
        Assert.Equal(guarded, Plain(pin.FinalPath), ignoreCase: true);
        Assert.Equal(GuardResult.Skip("changed"),
            RecycleGuard.Decide(pin.ExpectedPath, pin.FinalPath, pin.AnyReparseAbove, _ => false, _ => false, true));
        Assert.True(File.Exists(guarded));
    }

    [Fact]
    public void Pin_HeldOpen_FoldersAboveCannotBeSwapped()
    {
        var file = _t.File(@"a\b\victim.dat", 10);
        var parent = Path.Combine(_t.Root, "a", "b");
        var grandParent = Path.Combine(_t.Root, "a");
        using (WindowsFinalPath.Pin(file))
        {
            Assert.ThrowsAny<IOException>(() => Directory.Move(parent, parent + "-moved"));
            Assert.ThrowsAny<IOException>(() => Directory.Move(grandParent, grandParent + "-moved"));
            Assert.ThrowsAny<IOException>(() => Directory.Delete(parent, recursive: true));
        }
        // Released when disposed.
        Directory.Move(parent, parent + "-moved");
    }

    // The shell moves the item itself into the bin: the pin must never stop that.
    [Fact]
    public void Pin_HeldOpen_TheItemItselfCanStillBeMoved()
    {
        var file = _t.File(@"a\victim.dat", 10);
        _t.File(@"a\dir\x.bin", 10);
        var dir = Path.Combine(_t.Root, "a", "dir");
        var bin = Path.Combine(_t.Root, "bin");
        Directory.CreateDirectory(bin);

        using (WindowsFinalPath.Pin(file)) File.Move(file, Path.Combine(bin, "victim.dat"));
        using (WindowsFinalPath.Pin(dir)) Directory.Move(dir, Path.Combine(bin, "dir"));

        Assert.True(File.Exists(Path.Combine(bin, "victim.dat")));
        Assert.True(File.Exists(Path.Combine(bin, "dir", "x.bin")));
    }

    // R18 (elevated): the item can still be moved out of its user-owned parent, but the emptied parent cannot be turned
    // into a junction in place while the result is held.
    [Fact]
    public void Pin_Sealed_EmptiedParentCannotBecomeJunction()
    {
        var file = _t.File(@"user\old\victim.dat", 10);
        var parent = Path.GetDirectoryName(file)!;
        var target = Path.Combine(_t.Root, "privileged");
        Directory.CreateDirectory(target);
        using (var pin = WindowsFinalPath.Pin(file, sealParent: true))
        {
            Assert.NotNull(pin.FinalPath);
            File.Move(file, Path.Combine(_t.Root, "moved.dat"));
            Assert.Throws<System.ComponentModel.Win32Exception>(() => MountPoint.Set(parent, target));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(parent));
    }

    // The normal copy (same user, nothing to gain) keeps the plain pin: no file is planted next to the item.
    [Fact]
    public void Pin_NotSealed_PlantsNothing()
    {
        var file = _t.File(@"user\old\victim.dat", 10);
        using var pin = WindowsFinalPath.Pin(file);
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    // A link above already decides "changed": nothing is planted, least of all in the folder the link leads to.
    [Fact]
    public void Pin_Sealed_LinkAbove_PlantsNothingBehindIt()
    {
        var guarded = _t.File(@"guarded\old\victim.dat", 10);
        _t.Junction("userlink", "guarded");
        var expected = Path.Combine(_t.Root, "userlink", "old", "victim.dat");

        using var pin = WindowsFinalPath.Pin(expected, sealParent: true);

        Assert.True(pin.AnyReparseAbove);
        Assert.Equal([guarded], Directory.GetFiles(Path.GetDirectoryName(guarded)!));
        Assert.Equal(GuardResult.Skip("changed"),
            RecycleGuard.Decide(pin.ExpectedPath, pin.FinalPath, pin.AnyReparseAbove, _ => false, _ => false, true));
    }

    [Fact]
    public void Pin_Sealed_SentinelFails_HasNoFinalPath()
    {
        var file = _t.File(@"user\old\victim.dat", 10);
        _t.DenyCreate(@"user\old");
        using var pin = WindowsFinalPath.Pin(file, sealParent: true);
        Assert.Null(pin.FinalPath);
        Assert.Equal(GuardResult.Skip("changed"),
            RecycleGuard.Decide(pin.ExpectedPath, pin.FinalPath, pin.AnyReparseAbove, _ => false, _ => false, true));
    }

    [ShortNamesFact]
    public void Pin_ShortNameSpelling_ExpectedIsTheLongForm()
    {
        var file = _t.File(@"a long folder name\victim.dat", 10);
        var alias = ShortNames.Of(Path.GetDirectoryName(file)!);
        using var pin = WindowsFinalPath.Pin(Path.Combine(alias, "victim.dat"));
        Assert.Equal(file, pin.ExpectedPath, ignoreCase: true);
        Assert.Equal(GuardResult.Go,
            RecycleGuard.Decide(pin.ExpectedPath, pin.FinalPath, pin.AnyReparseAbove, _ => false, _ => false, true));
    }
}

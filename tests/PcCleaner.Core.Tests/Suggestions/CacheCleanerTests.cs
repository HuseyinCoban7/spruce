using System.Security.AccessControl;
using System.Security.Principal;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class CacheCleanerTests
{
    private static readonly DateTime Old = DateTime.UtcNow.AddDays(-30);

    private static CacheRoot TempRoot(CacheSandbox s) => s.Locations().Roots().Single(r => r.Reason == ReasonCode.TempOld);

    private static CacheEntry Entry(string path, long size = 0) => new(path, size, Old);

    private static CleanResult Clean(CacheSandbox s, CacheRoot root, params CacheEntry[] entries) =>
        new CacheCleaner(s.Locations(), s.Protection()).Clean(root, entries, CancellationToken.None);

    [Fact]
    public void Cleaner_NeverDeletesRootOrOutsideRoot()
    {
        using var s = new CacheSandbox();
        var inRoot = s.File(@"temp\keep-root-content.tmp", 10, Old);
        var outside = s.File(@"outside\x.bin", 10, Old);
        var sibling = s.File(@"temp-sibling\y.bin", 10, Old); // shares the "temp" prefix but is not under it
        var root = TempRoot(s);

        var result = Clean(s, root,
            Entry(root.Path),
            Entry(root.Path + @"\"),
            Entry(outside),
            Entry(Path.Combine(root.Path, @"..\outside\x.bin")),
            Entry(sibling),
            Entry(@"relative\path"));

        Assert.Equal(0, result.Cleaned);
        Assert.Equal(0, result.FreedBytes);
        Assert.Equal(6, result.Skipped.Count);
        Assert.All(result.Skipped, k => Assert.Equal("failed", k.Reason));
        Assert.True(File.Exists(inRoot));
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(sibling));
        Assert.True(Directory.Exists(root.Path));
    }

    [Fact]
    public void Cleaner_RootNotAllowListed_DeletesNothing()
    {
        using var s = new CacheSandbox();
        var f = s.File(@"other\a.bin", 10, Old);
        var fake = new CacheRoot(ReasonCode.TempOld, Path.Combine(s.Tree.Root, "other"), RequiresAdmin: false);

        var result = Clean(s, fake, Entry(f, 10));

        Assert.Equal("failed", Assert.Single(result.Skipped).Reason);
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Cleaner_DoesNotFollowJunction()
    {
        using var s = new CacheSandbox();
        var outsideFile = s.File(@"outside\precious.bin", 1000, Old);
        s.File(@"temp\entry\a.bin", 10, Old);
        var link = s.Tree.Junction(@"temp\entry\link", "outside");
        var root = TempRoot(s);

        var result = Clean(s, root, Entry(Path.Combine(root.Path, "entry"), 10));

        Assert.True(File.Exists(outsideFile));
        Assert.False(Directory.Exists(link));
        Assert.False(Directory.Exists(Path.Combine(root.Path, "entry")));
        Assert.Equal(1, result.Cleaned);
        Assert.Equal(10, result.FreedBytes);
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public void Cleaner_EntryThatIsItselfAJunction_RemovesOnlyTheLink()
    {
        using var s = new CacheSandbox();
        var outsideFile = s.File(@"outside\precious.bin", 1000, Old);
        s.Dir("temp");
        var link = s.Tree.Junction(@"temp\link", "outside");
        var root = TempRoot(s);

        var result = Clean(s, root, Entry(link));

        Assert.True(File.Exists(outsideFile));
        Assert.False(Directory.Exists(link));
        Assert.Equal(1, result.Cleaned);
        Assert.Equal(0, result.FreedBytes);
    }

    [Fact]
    public void Cleaner_SkipsLockedFile_AndContinues()
    {
        using var s = new CacheSandbox();
        var a = s.File(@"temp\a.bin", 100, Old);
        var locked = s.File(@"temp\locked.bin", 200, Old);
        var c = s.File(@"temp\c.bin", 300, Old);
        var root = TempRoot(s);

        CleanResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            result = Clean(s, root, Entry(a, 100), Entry(locked, 200), Entry(c, 300));

        var skip = Assert.Single(result.Skipped);
        Assert.Equal("in_use", skip.Reason);
        Assert.Equal(locked, skip.Name, ignoreCase: true);
        Assert.Equal(2, result.Cleaned);
        Assert.Equal(400, result.FreedBytes);
        Assert.False(File.Exists(a));
        Assert.False(File.Exists(c));
        Assert.True(File.Exists(locked));
    }

    [Fact]
    public void Cleaner_PartiallyLockedDirectory_IsInUse_FreedBytesCountDeletedPart()
    {
        using var s = new CacheSandbox();
        var free = s.File(@"temp\dir\free.bin", 100, Old);
        var locked = s.File(@"temp\dir\sub\locked.bin", 200, Old);
        var root = TempRoot(s);

        CleanResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            result = Clean(s, root, Entry(Path.Combine(root.Path, "dir"), 300));

        Assert.Equal("in_use", Assert.Single(result.Skipped).Reason);
        Assert.Equal(0, result.Cleaned);
        Assert.Equal(100, result.FreedBytes);
        Assert.False(File.Exists(free));
        Assert.True(File.Exists(locked));
    }

    [Fact]
    public void Cleaner_ReadOnlyFile_IsDeleted()
    {
        using var s = new CacheSandbox();
        var ro = s.File(@"temp\ro.bin", 100, Old);
        var nested = s.File(@"temp\dir\ro2.bin", 50, Old);
        File.SetAttributes(ro, FileAttributes.ReadOnly);
        File.SetAttributes(nested, FileAttributes.ReadOnly | FileAttributes.Hidden);
        var root = TempRoot(s);

        var result = Clean(s, root, Entry(ro, 100), Entry(Path.Combine(root.Path, "dir"), 50));

        Assert.Empty(result.Skipped);
        Assert.Equal(2, result.Cleaned);
        Assert.Equal(150, result.FreedBytes);
        Assert.False(File.Exists(ro));
        Assert.False(Directory.Exists(Path.Combine(root.Path, "dir")));
    }

    [Fact]
    public void Cleaner_SkipsProtectedEntry()
    {
        using var s = new CacheSandbox();
        var keep = s.File(@"temp\keep.tmp", 10, Old);
        var inner = s.File(@"temp\holder\inner\x.bin", 10, Old);
        var free = s.File(@"temp\free.tmp", 10, Old);
        var root = TempRoot(s);
        var protection = s.Protection(keep, Path.GetDirectoryName(inner)!);

        var result = new CacheCleaner(s.Locations(), protection).Clean(root,
            [Entry(keep, 10), Entry(Path.Combine(root.Path, "holder"), 10), Entry(free, 10)], CancellationToken.None);

        Assert.Equal(2, result.Skipped.Count);
        Assert.All(result.Skipped, k => Assert.Equal("protected", k.Reason));
        Assert.Equal(1, result.Cleaned);
        Assert.True(File.Exists(keep));
        Assert.True(File.Exists(inner));
        Assert.False(File.Exists(free));
    }

    [Fact]
    public void Cleaner_FreedBytes_IsActuallyDeleted()
    {
        using var s = new CacheSandbox();
        s.File(@"temp\one.tmp", 100, Old);
        s.File(@"temp\dir\a.bin", 200, Old);
        s.File(@"temp\dir\sub\b.bin", 300, Old);
        s.File(@"temp\claims-more.tmp", 50, Old);
        var root = TempRoot(s);

        var result = Clean(s, root,
            Entry(Path.Combine(root.Path, "one.tmp"), 100),
            Entry(Path.Combine(root.Path, "dir"), 500),
            Entry(Path.Combine(root.Path, "claims-more.tmp"), 9999),
            Entry(Path.Combine(root.Path, "already-gone.tmp"), 777));

        Assert.Equal(650, result.FreedBytes);
        Assert.Equal(4, result.Cleaned);
        Assert.Empty(result.Skipped);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root.Path));
    }

    [Fact]
    public void Cleaner_EntrySwappedForJunctionAfterDetection_OnlyLinkRemoved()
    {
        // TOCTOU: the entry folder is replaced by a junction to an outside folder between Entries() and Clean().
        using var s = new CacheSandbox();
        var old = DateTime.UtcNow.AddDays(-10);
        var outsideFile = s.File(@"outside\precious.bin", 1000, old);
        s.File(@"temp\entry\a.bin", 10, old);
        s.Age(@"temp\entry", old);
        var locations = s.Locations();
        var protection = s.Protection();
        var root = TempRoot(s);
        var entries = new CacheDetector(locations, protection).Entries(root, DateTime.UtcNow);
        Assert.Single(entries);

        Directory.Delete(Path.Combine(root.Path, "entry"), recursive: true);
        var link = s.Tree.Junction(@"temp\entry", "outside");

        var result = new CacheCleaner(locations, protection).Clean(root, entries, CancellationToken.None);

        Assert.True(File.Exists(outsideFile));
        Assert.False(Directory.Exists(link));
        Assert.Equal(0, result.FreedBytes);
    }

    [Fact]
    public void Cleaner_InnerFolderSwappedForJunction_TargetSurvives()
    {
        using var s = new CacheSandbox();
        var outsideFile = s.File(@"outside\precious.bin", 1000, Old);
        s.File(@"temp\entry\keep\a.bin", 10, Old);
        var root = TempRoot(s);
        var entry = Path.Combine(root.Path, "entry");
        Directory.Delete(Path.Combine(entry, "keep"), recursive: true);
        s.Tree.Junction(@"temp\entry\keep", "outside");

        var result = Clean(s, root, Entry(entry, 10));

        Assert.True(File.Exists(outsideFile));
        Assert.False(Directory.Exists(entry));
        Assert.Equal(1, result.Cleaned);
    }

    [Fact]
    public void Cleaner_RootBelowAJunction_DeletesNothing()
    {
        using var s = new CacheSandbox();
        var target = s.File(@"elsewhere\cache\a.tmp", 10, Old);
        s.Tree.Junction("via", "elsewhere");
        var viaRoot = Path.Combine(s.Tree.Root, @"via\cache");
        var locations = new CacheLocations(s.Env, _ => null, viaRoot, isElevated: false);
        var root = new CacheRoot(ReasonCode.TempOld, viaRoot, RequiresAdmin: false);

        var result = new CacheCleaner(locations, s.Protection())
            .Clean(root, [Entry(Path.Combine(viaRoot, "a.tmp"), 10)], CancellationToken.None);

        Assert.Equal("failed", Assert.Single(result.Skipped).Reason);
        Assert.Equal(0, result.Cleaned);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public void RootGuard_AllowListPassed_ButFinalPathDiffers_DeletesNothing()
    {
        // Isolates the pinned-root guard: the allow-list check is forced to pass (as if a junction appeared above the
        // root after it was checked), so only "root final path == requested path" stands between us and the target.
        using var s = new CacheSandbox();
        var target = s.File(@"elsewhere\cache\a.tmp", 10, Old);
        var targetDir = s.File(@"elsewhere\cache\sub\b.tmp", 10, Old);
        s.Tree.Junction("via", "elsewhere");
        var viaRoot = Path.Combine(s.Tree.Root, @"via\cache");
        var root = new CacheRoot(ReasonCode.TempOld, viaRoot, RequiresAdmin: false);
        var cleaner = new CacheCleaner(s.Locations(), s.Protection(), isAllowListed: _ => true);

        var result = cleaner.Clean(root,
            [Entry(Path.Combine(viaRoot, "a.tmp"), 10), Entry(Path.Combine(viaRoot, "sub"), 10)], CancellationToken.None);

        Assert.Equal(["failed", "failed"], result.Skipped.Select(x => x.Reason).ToArray());
        Assert.Equal(0, result.Cleaned);
        Assert.Equal(0, result.FreedBytes);
        Assert.True(File.Exists(target));
        Assert.True(File.Exists(targetDir));
    }

    [Fact]
    public void RootGuard_AllowListPassed_RootItselfAJunction_DeletesNothing()
    {
        using var s = new CacheSandbox();
        var target = s.File(@"elsewhere\a.tmp", 10, Old);
        var linkRoot = s.Tree.Junction("linkroot", "elsewhere");
        var root = new CacheRoot(ReasonCode.TempOld, linkRoot, RequiresAdmin: false);
        var cleaner = new CacheCleaner(s.Locations(), s.Protection(), isAllowListed: _ => true);

        var result = cleaner.Clean(root, [Entry(Path.Combine(linkRoot, "a.tmp"), 10)], CancellationToken.None);

        Assert.Equal("failed", Assert.Single(result.Skipped).Reason);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public void RootGuard_AllowListPassed_GenuineRoot_StillCleans()
    {
        // Control: with the same forced allow-list, a real (non-linked) root is cleaned, so the two tests above fail
        // because of the final-path / reparse guard and not because of the seam.
        using var s = new CacheSandbox();
        var file = s.File(@"temp\a.tmp", 10, Old);
        var root = new CacheRoot(ReasonCode.TempOld, s.TempDir, RequiresAdmin: false);
        var cleaner = new CacheCleaner(s.Locations(), s.Protection(), isAllowListed: _ => true);

        var result = cleaner.Clean(root, [Entry(file, 10)], CancellationToken.None);

        Assert.Equal(1, result.Cleaned);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Cleaner_PathsLongerThanMaxPath_AreReallyDeleted()
    {
        using var s = new CacheSandbox();
        var deepRel = @"temp\long";
        while (deepRel.Length < 300) deepRel += @"\" + new string('d', 40);
        var deepFile = s.File(deepRel + @"\leaf.bin", 7, Old);
        var longEntryRel = @"temp\other";
        while (longEntryRel.Length < 300) longEntryRel += @"\" + new string('e', 40);
        var longEntryFile = s.File(longEntryRel + @"\entry.bin", 5, Old);
        Assert.True(deepFile.Length > 260 && longEntryFile.Length > 260);
        var root = TempRoot(s);

        var result = Clean(s, root, Entry(Path.Combine(root.Path, "long"), 7), Entry(longEntryFile, 5));

        Assert.Empty(result.Skipped);
        Assert.Equal(2, result.Cleaned);
        Assert.Equal(12, result.FreedBytes);
        Assert.False(Directory.Exists(Path.Combine(root.Path, "long")));
        Assert.False(File.Exists(longEntryFile));
    }

    [Theory]
    [InlineData(@"C:\a\b", @"\\?\C:\a\b")]
    [InlineData(@"\\server\share\x", @"\\?\UNC\server\share\x")]
    [InlineData(@"\\?\C:\a", @"\\?\C:\a")]
    public void NoFollowFs_ToExtended_PrefixesForLongPaths(string input, string expected) =>
        Assert.Equal(expected, NoFollowFs.ToExtended(input));

    [Fact]
    public void NoFollowFs_IsExactDirectory_RejectsLinkAboveAndAtPath()
    {
        using var s = new CacheSandbox();
        var real = s.Dir(@"elsewhere\cache");
        s.Tree.Junction("via", "elsewhere");

        Assert.True(NoFollowFs.IsExactDirectory(real));
        Assert.False(NoFollowFs.IsExactDirectory(Path.Combine(s.Tree.Root, @"via\cache")));
        Assert.False(NoFollowFs.IsExactDirectory(Path.Combine(s.Tree.Root, "via")));
        Assert.False(NoFollowFs.IsExactDirectory(Path.Combine(s.Tree.Root, "missing")));
    }

    [Fact]
    public void NoFollowFs_ClassicDispositionFallback_DeletesReadOnlyFile()
    {
        using var s = new CacheSandbox();
        var f = s.File(@"temp\ro.bin", 10, Old);
        File.SetAttributes(f, FileAttributes.ReadOnly);

        using (var h = NoFollowFs.OpenForDelete(f, out var err))
        {
            Assert.False(h.IsInvalid, "open failed: " + err);
            Assert.Equal(0, NoFollowFs.DeleteByHandle(h, forceClassic: true));
        }

        Assert.False(File.Exists(f));
    }

    [Fact]
    public void Cleaner_DeepTree_IsDeleted()
    {
        using var s = new CacheSandbox();
        var rel = @"temp\deep";
        for (var i = 0; i < 40; i++) rel += @"\d" + i;
        s.File(rel + @"\leaf.bin", 7, Old);
        s.File(@"temp\deep\top.bin", 3, Old);
        var root = TempRoot(s);

        var result = Clean(s, root, Entry(Path.Combine(root.Path, "deep"), 10));

        Assert.Equal(1, result.Cleaned);
        Assert.Equal(10, result.FreedBytes);
        Assert.False(Directory.Exists(Path.Combine(root.Path, "deep")));
    }

    [Fact]
    public void Cleaner_NullInputs_DoNotThrow()
    {
        using var s = new CacheSandbox();
        var f = s.File(@"temp\a.tmp", 10, Old);
        var root = TempRoot(s);
        var cleaner = new CacheCleaner(s.Locations(), s.Protection());

        var none = cleaner.Clean(root, null!, CancellationToken.None);
        Assert.Equal(0, none.Cleaned);
        Assert.Empty(none.Skipped);

        var result = cleaner.Clean(root, [null!, new CacheEntry(null!, 1, Old), Entry(f, 10)], CancellationToken.None);
        Assert.Equal(2, result.Skipped.Count);
        Assert.All(result.Skipped, k => Assert.Equal("failed", k.Reason));
        Assert.Equal(1, result.Cleaned);

        var nullRoot = cleaner.Clean(null!, [Entry(f, 10)], CancellationToken.None);
        Assert.Equal("failed", Assert.Single(nullRoot.Skipped).Reason);
    }

    [Fact]
    public void Cleaner_Cancelled_StopsBetweenEntries_WithoutThrowing()
    {
        using var s = new CacheSandbox();
        var a = s.File(@"temp\a.tmp", 10, Old);
        var root = TempRoot(s);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = new CacheCleaner(s.Locations(), s.Protection()).Clean(root, [Entry(a, 10)], cts.Token);

        Assert.Equal(0, result.Cleaned);
        Assert.Equal(0, result.FreedBytes);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void Cleaner_DetectorEntries_RoundTrip()
    {
        using var s = new CacheSandbox();
        var old = DateTime.UtcNow.AddDays(-10);
        s.File(@"temp\old.tmp", 100, old);
        var fresh = s.File(@"temp\fresh.tmp", 100, DateTime.UtcNow);
        var locations = s.Locations();
        var protection = s.Protection();
        var root = TempRoot(s);
        var entries = new CacheDetector(locations, protection).Entries(root, DateTime.UtcNow);

        var result = new CacheCleaner(locations, protection).Clean(root, entries, CancellationToken.None);

        Assert.Equal(1, result.Cleaned);
        Assert.Equal(100, result.FreedBytes);
        Assert.True(File.Exists(fresh));
    }

    // ---- Windows\Temp (R23) ----

    /// <summary>Rules of the sandbox machine itself: its Windows directory is protected like the real one.</summary>
    private static ProtectionService SandboxRules(CacheSandbox s, params string[] userPaths)
    {
        var p = new ProtectionService(s.Env, new SettingsStore(Path.Combine(s.Tree.Root, "settings-" + Guid.NewGuid().ToString("N") + ".json")));
        foreach (var u in userPaths) p.AddUserPath(u);
        return p;
    }

    private static CacheRoot WinTempRoot(CacheSandbox s) =>
        s.Locations(isElevated: true).Roots().Single(r => r.Reason == ReasonCode.WindowsTemp);

    [Fact]
    public void WindowsTemp_Elevated_DeletesEntries_ThroughTheCarveOut_UserRulesStillHold()
    {
        using var s = new CacheSandbox();
        var a = s.File(@"win\Temp\a.log", 100, Old);
        var b = s.File(@"win\Temp\dir\b.log", 50, Old);
        var keep = s.File(@"win\Temp\keep.log", 10, Old);
        var root = WinTempRoot(s);
        var rules = SandboxRules(s, keep);

        var result = new CacheCleaner(s.Locations(isElevated: true), rules)
            .Clean(root, [Entry(a), Entry(Path.GetDirectoryName(b)!), Entry(keep)], CancellationToken.None);

        Assert.Equal(2, result.Cleaned);
        Assert.Equal(150, result.FreedBytes);
        Assert.False(File.Exists(a));
        Assert.False(Directory.Exists(Path.GetDirectoryName(b)));
        Assert.True(File.Exists(keep));
        Assert.Equal([new CleanSkip(keep, "protected")], result.Skipped);
    }

    [Fact]
    public void WindowsTemp_NotElevated_DeletesNothing()
    {
        using var s = new CacheSandbox();
        var a = s.File(@"win\Temp\a.log", 100, Old);
        var root = WinTempRoot(s);

        var plain = new CacheCleaner(s.Locations(), SandboxRules(s)).Clean(root, [Entry(a)], CancellationToken.None);
        // Even with the allow-list check replaced, the cleaner itself refuses Windows Temp without elevation.
        var seam = new CacheCleaner(s.Locations(), SandboxRules(s), isAllowListed: _ => true).Clean(root, [Entry(a)], CancellationToken.None);

        Assert.Equal("failed", Assert.Single(plain.Skipped).Reason);
        Assert.Equal("failed", Assert.Single(seam.Skipped).Reason);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void WindowsTemp_RootPathNotExactlyWindowsTemp_DeletesNothing()
    {
        using var s = new CacheSandbox();
        var inTemp = s.File(@"temp\a.tmp", 10, Old);
        var inSub = s.File(@"win\Temp\sub\b.tmp", 10, Old);
        var inWin = s.File(@"win\c.tmp", 10, Old);
        var cleaner = new CacheCleaner(s.Locations(isElevated: true), s.Protection(), isAllowListed: _ => true);

        foreach (var (rootPath, file) in new[] { (s.TempDir, inTemp), (Path.Combine(s.WinDir, @"Temp\sub"), inSub), (s.WinDir, inWin) })
        {
            var r = cleaner.Clean(new CacheRoot(ReasonCode.WindowsTemp, rootPath, true), [Entry(file)], CancellationToken.None);
            Assert.Equal("failed", Assert.Single(r.Skipped).Reason);
            Assert.True(File.Exists(file));
        }
    }

    [Fact]
    public void WindowsTemp_CarveOutOnlyForTheWindowsTempReason()
    {
        // The same folder handed in under another reason keeps the full rules: the Windows directory is protected.
        using var s = new CacheSandbox();
        var a = s.File(@"win\Temp\a.log", 100, Old);
        var cleaner = new CacheCleaner(s.Locations(isElevated: true), SandboxRules(s), isAllowListed: _ => true);

        var r = cleaner.Clean(new CacheRoot(ReasonCode.TempOld, Path.Combine(s.WinDir, "Temp"), false), [Entry(a)], CancellationToken.None);

        Assert.Equal("protected", Assert.Single(r.Skipped).Reason);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void WindowsTemp_UndeletableFile_IsSkipped_RestOfRunContinues()
    {
        // Files the administrator cannot delete (e.g. TrustedInstaller-owned) fail alone; the run goes on.
        using var s = new CacheSandbox();
        var locked = s.File(@"win\Temp\owned\x.bin", 10, Old);
        var free = s.File(@"win\Temp\free.log", 20, Old);
        var dir = Path.GetDirectoryName(locked)!;
        var user = WindowsIdentity.GetCurrent().User!;
        var fileRule = new FileSystemAccessRule(user, FileSystemRights.Delete, AccessControlType.Deny);
        var dirRule = new FileSystemAccessRule(user, FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete, AccessControlType.Deny);
        var fi = new FileInfo(locked);
        var di = new DirectoryInfo(dir);
        var fsec = fi.GetAccessControl(); fsec.AddAccessRule(fileRule); fi.SetAccessControl(fsec);
        var dsec = di.GetAccessControl(); dsec.AddAccessRule(dirRule); di.SetAccessControl(dsec);
        try
        {
            var r = new CacheCleaner(s.Locations(isElevated: true), SandboxRules(s))
                .Clean(WinTempRoot(s), [Entry(dir), Entry(free)], CancellationToken.None);

            Assert.Equal(1, r.Cleaned);
            Assert.Equal(20, r.FreedBytes);
            Assert.Equal([new CleanSkip(dir, "failed")], r.Skipped);
            Assert.True(File.Exists(locked));
            Assert.False(File.Exists(free));
        }
        finally
        {
            dsec = di.GetAccessControl(); dsec.RemoveAccessRule(dirRule); di.SetAccessControl(dsec);
            fsec = fi.GetAccessControl(); fsec.RemoveAccessRule(fileRule); fi.SetAccessControl(fsec);
        }
    }

    [Fact]
    public void WindowsTemp_DetectorEntries_RoundTrip_PendingRenameKept()
    {
        using var s = new CacheSandbox();
        var old = DateTime.UtcNow.AddDays(-10);
        var gone = s.File(@"win\Temp\old.log", 100, old);
        var pending = s.File(@"win\Temp\pending.tmp", 100, old);
        var locations = s.Locations(isElevated: true);
        var rules = SandboxRules(s);
        var root = WinTempRoot(s);
        var entries = new CacheDetector(locations, rules, () => [@"\??\" + pending, ""]).Entries(root, DateTime.UtcNow);

        var result = new CacheCleaner(locations, rules).Clean(root, entries, CancellationToken.None);

        Assert.Equal(1, result.Cleaned);
        Assert.False(File.Exists(gone));
        Assert.True(File.Exists(pending));
    }

    // ---- R25: a pinned, just-emptied folder turned into a mount point in place ----

    /// <summary>
    /// Attacker scenario: after the cleaner pinned <c>D\x</c> and listed <c>[a, sub]</c>, the attacker deletes
    /// <c>x\sub</c> and turns the (empty, pinned) <c>x</c> into a mount point to a sibling inside the same root. Opening
    /// <c>x\sub</c> by path then lands in <c>victim\sub</c>, which is still "under the root".
    /// </summary>
    private static void SwapPinnedFolderForMountPoint(CacheSandbox s, string rootRel, Func<CacheSandbox, CacheLocations> locations,
        ProtectionService rules, CacheRoot root)
    {
        var old = DateTime.UtcNow.AddDays(-10);
        s.File(rootRel + @"\D\x\a.tmp", 10, old);
        s.File(rootRel + @"\D\x\sub\f.tmp", 10, old);
        var important = s.File(rootRel + @"\victim\sub\important.txt", 10, old);
        var x = Path.Combine(s.Tree.Root, rootRel, "D", "x");
        var victim = Path.Combine(s.Tree.Root, rootRel, "victim");
        var swapped = false;
        var cleaner = new CacheCleaner(locations(s), rules)
        {
            BeforeVisit = path =>
            {
                if (swapped || !path.EndsWith(@"\x\sub", StringComparison.OrdinalIgnoreCase)) return;
                swapped = true;
                Directory.Delete(Path.Combine(x, "sub"), recursive: true);
                MountPoint.Set(x, victim);
            },
        };

        try
        {
            var result = cleaner.Clean(root, [Entry(Path.Combine(s.Tree.Root, rootRel, "D"))], CancellationToken.None);

            Assert.True(swapped);
            Assert.True(File.Exists(important));
            Assert.Equal("failed", Assert.Single(result.Skipped).Reason);
            Assert.Equal(0, result.Cleaned);
        }
        finally
        {
            if (Directory.Exists(x) && new DirectoryInfo(x).Attributes.HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(x);
        }
    }

    [Fact]
    public void Cleaner_PinnedFolderTurnedIntoMountPoint_SiblingSurvives_UserTemp()
    {
        using var s = new CacheSandbox();
        s.Dir("temp");
        SwapPinnedFolderForMountPoint(s, "temp", x => x.Locations(), s.Protection(), TempRoot(s));
    }

    [Fact]
    public void Cleaner_PinnedFolderTurnedIntoMountPoint_SiblingSurvives_WindowsTemp()
    {
        using var s = new CacheSandbox();
        s.Dir(@"win\Temp");
        SwapPinnedFolderForMountPoint(s, @"win\Temp", x => x.Locations(isElevated: true), SandboxRules(s), WinTempRoot(s));
    }
}

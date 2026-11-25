using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class CacheLocationsTests
{
    private static CacheRoot? Root(IReadOnlyList<CacheRoot> roots, ReasonCode reason) => roots.SingleOrDefault(r => r.Reason == reason);

    [Fact]
    public void Locations_UsesToolOutput_ElseFallback_SkipsMissing()
    {
        using var s = new CacheSandbox();
        var npmFromTool = s.Dir(@"elsewhere\npm-cache");
        var pipFallback = s.Dir(@"local\pip\Cache");
        s.Dir("temp");
        s.Dir(@"win\Temp");
        s.Dir(@"profile\.m2\repository");
        // .gradle dists / modules-2 and npm's fallback do not exist.
        var calls = new List<string>();

        var roots = s.Locations(cmd =>
        {
            calls.Add(cmd);
            return cmd == "npm config get cache" ? npmFromTool + Environment.NewLine : null;
        }).Roots();

        Assert.Equal(["npm config get cache", "pip cache dir"], calls.Order().ToArray());
        Assert.Equal(
            [ReasonCode.TempOld, ReasonCode.WindowsTemp, ReasonCode.NpmCache, ReasonCode.PipCache, ReasonCode.MavenUnused],
            roots.Select(r => r.Reason).ToArray());
        Assert.Equal(s.TempDir, Root(roots, ReasonCode.TempOld)!.Path, ignoreCase: true);
        Assert.Equal(Path.Combine(s.WinDir, "Temp"), Root(roots, ReasonCode.WindowsTemp)!.Path, ignoreCase: true);
        Assert.Equal(npmFromTool, Root(roots, ReasonCode.NpmCache)!.Path, ignoreCase: true);
        Assert.Equal(pipFallback, Root(roots, ReasonCode.PipCache)!.Path, ignoreCase: true);
        Assert.Equal(Path.Combine(s.Profile, ".m2", "repository"), Root(roots, ReasonCode.MavenUnused)!.Path, ignoreCase: true);
        Assert.True(Root(roots, ReasonCode.WindowsTemp)!.RequiresAdmin);
        Assert.All(roots.Where(r => r.Reason != ReasonCode.WindowsTemp), r => Assert.False(r.RequiresAdmin));
    }

    [Fact]
    public void Locations_AllRootsPresent_GradleToo()
    {
        using var s = new CacheSandbox();
        s.Dir("temp");
        s.Dir(@"local\npm-cache");
        var dists = s.Dir(@"profile\.gradle\wrapper\dists");
        var modules = s.Dir(@"profile\.gradle\caches\modules-2");

        var roots = s.Locations().Roots();

        Assert.Equal(
            [ReasonCode.TempOld, ReasonCode.NpmCache, ReasonCode.GradleDistUnused, ReasonCode.GradleCacheUnused],
            roots.Select(r => r.Reason).ToArray());
        Assert.Equal(Path.Combine(s.Local, "npm-cache"), Root(roots, ReasonCode.NpmCache)!.Path, ignoreCase: true);
        Assert.Equal(dists, Root(roots, ReasonCode.GradleDistUnused)!.Path, ignoreCase: true);
        Assert.Equal(modules, Root(roots, ReasonCode.GradleCacheUnused)!.Path, ignoreCase: true);
    }

    [Fact]
    public void Locations_ToolOutputMissingOrRelative_FallsBack()
    {
        using var s = new CacheSandbox();
        var npmFallback = s.Dir(@"local\npm-cache");
        var pipFallback = s.Dir(@"local\pip\Cache");

        var roots = s.Locations(cmd => cmd.StartsWith("npm") ? Path.Combine(s.Tree.Root, "missing-cache") : @"pip\cache").Roots();

        Assert.Equal(npmFallback, Root(roots, ReasonCode.NpmCache)!.Path, ignoreCase: true);
        Assert.Equal(pipFallback, Root(roots, ReasonCode.PipCache)!.Path, ignoreCase: true);
    }

    [Fact]
    public void Locations_ToolRootInsideProject_FallsBackToDefault()
    {
        // A tool-reported cache root lies outside our known folders, so it must not sit inside a project: its
        // children are deleted permanently.
        using var s = new CacheSandbox();
        var npmDefault = s.Dir(@"local\npm-cache");
        var pipDefault = s.Dir(@"local\pip\Cache");
        s.Dir(@"work\app\.git");
        var npmInProject = s.Dir(@"work\app\tools\npm-cache");
        s.File(@"venvs\py\pyvenv.cfg", 1, DateTime.UtcNow);
        var pipInEnv = s.Dir(@"venvs\py\pip-cache");

        var roots = s.Locations(cmd => cmd.StartsWith("npm") ? npmInProject : pipInEnv).Roots();

        Assert.Equal(npmDefault, Root(roots, ReasonCode.NpmCache)!.Path, ignoreCase: true);
        Assert.Equal(pipDefault, Root(roots, ReasonCode.PipCache)!.Path, ignoreCase: true);
    }

    [Fact]
    public void Locations_ToolRootHoldingMarkerItself_FallsBackToDefault()
    {
        using var s = new CacheSandbox();
        var npmDefault = s.Dir(@"local\npm-cache");
        var marked = s.Dir(@"elsewhere\npm-cache");
        s.File(@"elsewhere\npm-cache\package.json", 1, DateTime.UtcNow);

        var roots = s.Locations(cmd => cmd.StartsWith("npm") ? marked : null).Roots();

        Assert.Equal(npmDefault, Root(roots, ReasonCode.NpmCache)!.Path, ignoreCase: true);
    }

    [Fact]
    public void Locations_UncToolRoot_FallsBackToDefault_WithoutTouchingTheNetwork()
    {
        using var s = new CacheSandbox();
        var npmDefault = s.Dir(@"local\npm-cache");
        var pipDefault = s.Dir(@"local\pip\Cache");

        var roots = s.Locations(cmd => cmd.StartsWith("npm")
            ? @"\\pcc-test-no-such-host.invalid\share\npm-cache"
            : @"\\?\UNC\pcc-test-no-such-host.invalid\share\pip-cache").Roots();

        Assert.Equal(npmDefault, Root(roots, ReasonCode.NpmCache)!.Path, ignoreCase: true);
        Assert.Equal(pipDefault, Root(roots, ReasonCode.PipCache)!.Path, ignoreCase: true);
    }

    [Fact]
    public void Locations_DangerousToolOutput_IsRejected()
    {
        // A misconfigured tool must never turn a drive, the profile or a folder without "cache" in its name into a
        // root whose children are all permanently deleted.
        using var s = new CacheSandbox();
        s.Dir(@"profile\Projects");
        foreach (var output in new[] { @"C:\", s.Profile, Path.Combine(s.Profile, "Projects"), s.Tree.Root })
        {
            var roots = s.Locations(_ => output).Roots();
            Assert.DoesNotContain(roots, r => r.Reason is ReasonCode.NpmCache or ReasonCode.PipCache);
        }
    }

    [Fact]
    public void Locations_TempPathAtDriveRootOrProfile_IsRejected()
    {
        using var s = new CacheSandbox();
        s.Dir(@"profile\Downloads");
        foreach (var temp in new[] { @"C:\", s.Profile, s.Tree.Root })
        {
            var roots = new CacheLocations(s.Env, _ => null, temp).Roots();
            Assert.DoesNotContain(roots, r => r.Reason == ReasonCode.TempOld);
        }
    }

    [Fact]
    public void Locations_RootThatIsAJunction_IsSkipped()
    {
        using var s = new CacheSandbox();
        s.Dir("real-temp");
        s.Tree.Junction("temp", "real-temp");

        Assert.DoesNotContain(s.Locations().Roots(), r => r.Reason == ReasonCode.TempOld);
    }

    [Fact]
    public void Locations_RootBelowAJunction_IsSkipped()
    {
        // OPEN_REPARSE_POINT only stops at the last component: a junction above the root must be caught by the
        // final-path equality check.
        using var s = new CacheSandbox();
        s.Dir(@"elsewhere\cache");
        s.Tree.Junction("via", "elsewhere");

        var roots = new CacheLocations(s.Env, _ => null, Path.Combine(s.Tree.Root, @"via\cache"), isElevated: false).Roots();

        Assert.DoesNotContain(roots, r => r.Reason == ReasonCode.TempOld);
    }

    [Fact]
    public void Locations_CallsEachToolOnce()
    {
        using var s = new CacheSandbox();
        var count = 0;
        var loc = s.Locations(_ => { count++; return null; });

        loc.Roots();
        loc.Roots();

        Assert.Equal(2, count);
    }

    [Fact]
    public void Locations_Elevated_NeverRunsTools_UsesDefaults()
    {
        using var s = new CacheSandbox();
        var npmFromTool = s.Dir(@"elsewhere\npm-cache");
        var npmDefault = s.Dir(@"local\npm-cache");
        var calls = 0;

        var roots = s.Locations(_ => { calls++; return npmFromTool; }, isElevated: true).Roots();

        Assert.Equal(0, calls);
        Assert.Equal(npmDefault, Root(roots, ReasonCode.NpmCache)!.Path, ignoreCase: true);
    }

    [ShortNamesFact]
    public void Locations_ShortNameRoot_IsExpandedToLongForm()
    {
        using var s = new CacheSandbox();
        s.Dir("temp");
        var shortTemp = ShortNames.Of(s.TempDir);
        Assert.Contains('~', shortTemp);

        var root = Root(new CacheLocations(s.Env, _ => null, shortTemp, isElevated: false).Roots(), ReasonCode.TempOld);

        Assert.Equal(s.TempDir, root!.Path, ignoreCase: true);
    }

    [ShortNamesFact]
    public void Locations_ShortNameOfProfile_IsRejected()
    {
        // The short form of the profile must not slip past the "never the profile itself" guard.
        using var s = new CacheSandbox();
        s.Dir("profile");
        var shortProfile = ShortNames.Of(s.Profile);
        Assert.Contains('~', shortProfile);

        var roots = new CacheLocations(s.Env, _ => null, shortProfile, isElevated: false).Roots();

        Assert.DoesNotContain(roots, r => r.Reason == ReasonCode.TempOld);
    }

    [Fact]
    public void Locations_UnresolvableTildePath_IsRejected()
    {
        using var s = new CacheSandbox();
        var roots = new CacheLocations(s.Env, _ => null, Path.Combine(s.Tree.Root, "NOSUCH~1"), isElevated: false).Roots();

        Assert.DoesNotContain(roots, r => r.Reason == ReasonCode.TempOld);
    }

    [Fact]
    public void Locations_WindowsTemp_AllowListedOnlyWhenElevated()
    {
        // R23: the row is shown without elevation (Roots), but only an elevated process may clean it.
        using var s = new CacheSandbox();
        s.Dir(@"win\Temp");
        s.Dir("temp");

        var plain = s.Locations();
        var winTemp = Root(plain.Roots(), ReasonCode.WindowsTemp)!;
        Assert.False(plain.IsAllowListed(winTemp));
        Assert.True(plain.IsAllowListed(Root(plain.Roots(), ReasonCode.TempOld)!));

        var elevated = s.Locations(isElevated: true);
        Assert.True(elevated.IsAllowListed(Root(elevated.Roots(), ReasonCode.WindowsTemp)!));
    }

    [Fact]
    public void Locations_IsWindowsTempRoot_OnlyTheExactWindowsTempPath()
    {
        using var s = new CacheSandbox();
        s.Dir(@"win\Temp\sub");
        var loc = s.Locations(isElevated: true);
        var exact = Path.Combine(s.WinDir, "Temp");

        Assert.Equal(exact, loc.WindowsTempPath, ignoreCase: true);
        Assert.True(loc.IsWindowsTempRoot(new CacheRoot(ReasonCode.WindowsTemp, exact.ToUpperInvariant() + @"\", true)));
        Assert.False(loc.IsWindowsTempRoot(new CacheRoot(ReasonCode.WindowsTemp, Path.Combine(exact, "sub"), true)));
        Assert.False(loc.IsWindowsTempRoot(new CacheRoot(ReasonCode.WindowsTemp, s.WinDir, true)));
        Assert.False(loc.IsWindowsTempRoot(new CacheRoot(ReasonCode.TempOld, exact, true)));
        Assert.False(loc.IsWindowsTempRoot(new CacheRoot(ReasonCode.WindowsTemp, "relative", true)));
    }

    [Fact]
    public void RunTool_UnknownCommand_ReturnsNull()
    {
        Assert.Null(CacheLocations.RunTool("cmd /c del x"));
        Assert.Null(CacheLocations.RunTool(""));
        Assert.Null(CacheLocations.RunTool("npm install"));
    }

    [Fact]
    public void RunTool_ResolvesToolOnPath_ReturnsExistingAbsoluteDirectory()
    {
        using var s = new CacheSandbox();
        var bin = s.Dir("bin");
        var cache = s.Dir(@"elsewhere\npm-cache");
        System.IO.File.WriteAllText(Path.Combine(bin, "npm.cmd"), "@echo off\r\necho.\r\necho " + cache + "\r\n");

        Assert.Equal(cache, CacheLocations.RunTool("npm config get cache", bin, TimeSpan.FromSeconds(5)), ignoreCase: true);
    }

    [Fact]
    public void RunTool_NonDirectoryOutput_ReturnsNull()
    {
        using var s = new CacheSandbox();
        var bin = s.Dir("bin");
        System.IO.File.WriteAllText(Path.Combine(bin, "npm.cmd"), "@echo off\r\necho not a path\r\n");

        Assert.Null(CacheLocations.RunTool("npm config get cache", bin, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void RunTool_ToolMissingFromPath_ReturnsNull()
    {
        using var s = new CacheSandbox();
        var bin = s.Dir("bin");

        Assert.Null(CacheLocations.RunTool("pip cache dir", bin, TimeSpan.FromSeconds(5)));
        Assert.Null(CacheLocations.RunTool("pip cache dir", "relative-dir;;", TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void RunTool_Timeout_KillsAndReturnsNull()
    {
        using var s = new CacheSandbox();
        var bin = s.Dir("bin");
        var cache = s.Dir(@"elsewhere\npm-cache");
        System.IO.File.WriteAllText(Path.Combine(bin, "npm.cmd"),
            "@echo off\r\nping -n 30 127.0.0.1 >nul\r\necho " + cache + "\r\n");

        var started = DateTime.UtcNow;
        Assert.Null(CacheLocations.RunTool("npm config get cache", bin, TimeSpan.FromMilliseconds(500)));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }
}

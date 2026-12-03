using PcCleaner.Core.Apps;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class BroadLocationsTests : IDisposable
{
    private readonly TempTree _t = new();
    private readonly FakeEnvironmentInfo _env;
    private readonly BroadLocations _broad;

    public BroadLocationsTests()
    {
        string P(string rel) => Path.Combine(_t.Root, rel);
        _env = new FakeEnvironmentInfo
        {
            SystemDrive = _t.Root + @"\",
            UserProfile = P(@"Users\u"),
            LocalAppData = P(@"Users\u\AppData\Local"),
            RoamingAppData = P(@"Users\u\AppData\Roaming"),
            WindowsDir = P("Windows"),
            ProgramData = P("ProgramData"),
            ProgramFiles = P("Program Files"),
            ProgramFilesX86 = P("Program Files (x86)"),
        };
        foreach (var d in new[] { @"Users\u\AppData\Local\Programs", @"Users\u\AppData\Roaming", "Windows\\System32\\x",
                     "ProgramData", @"Program Files\Discord", "Program Files (x86)" })
            Directory.CreateDirectory(P(d));
        _broad = new BroadLocations(_env, new LiveMarkers(_t.Root, new BroadMarkerRoots(_env)));
    }

    public void Dispose() => _t.Dispose();

    private string P(string rel) => Path.Combine(_t.Root, rel);

    [Fact]
    public void Broad_LocationsAreBroad()
    {
        Assert.True(_broad.IsBroad(@"C:\"));
        Assert.True(_broad.IsBroad(_env.ProgramFiles));
        Assert.True(_broad.IsBroad(_env.ProgramFilesX86!));
        Assert.True(_broad.IsBroad(_env.ProgramData));
        Assert.True(_broad.IsBroad(_env.RoamingAppData));
        Assert.True(_broad.IsBroad(_env.LocalAppData));
        Assert.True(_broad.IsBroad(Path.Combine(_env.LocalAppData, "Programs")));
        Assert.True(_broad.IsBroad(_env.UserProfile));
        Assert.True(_broad.IsBroad(P("Users")));
        Assert.True(_broad.IsBroad(Path.Combine(_env.WindowsDir, "System32", "x")));
        Assert.True(_broad.IsBroad(_env.ProgramFiles + @"\"));
    }

    [Fact]
    public void Broad_CommonFilesAreBroad()
    {
        // Shared by many programs' components: never "the install folder of one app".
        var common = Directory.CreateDirectory(Path.Combine(_env.ProgramFiles, "Common Files")).FullName;
        var common86 = Directory.CreateDirectory(Path.Combine(_env.ProgramFilesX86!, "Common Files")).FullName;

        Assert.True(_broad.IsBroad(common));
        Assert.True(_broad.IsBroad(common86));
        Assert.True(_broad.IsBroad(common86 + @"\"));
        Assert.False(_broad.IsBroad(Directory.CreateDirectory(Path.Combine(common, "Discord")).FullName));
    }

    [Fact]
    public void Broad_NullPath_FailsClosed() => Assert.True(_broad.IsBroad(null!));

    [Fact]
    public void Broad_NotAbsoluteOrMissing_FailsClosed()
    {
        Assert.True(_broad.IsBroad(@"relative\dir"));
        Assert.True(_broad.IsBroad(""));
        Assert.True(_broad.IsBroad(P(@"Program Files\Nope")));
    }

    [Fact]
    public void Broad_AppFolderIsNot() => Assert.False(_broad.IsBroad(P(@"Program Files\Discord")));

    [Fact]
    public void Broad_ProjectMarkerInSelfOrAncestor()
    {
        Directory.CreateDirectory(P(@"Program Files\Proj\.git"));
        Directory.CreateDirectory(P(@"Program Files\Proj\sub\deep"));
        Assert.True(_broad.IsBroad(P(@"Program Files\Proj")));
        Assert.True(_broad.IsBroad(P(@"Program Files\Proj\sub\deep")));
    }
    [Fact]
    public void BroadItself_IgnoresAncestors_IsBroadStillWalksThem()
    {
        // R13: a parent that cannot be listed (stub: "may hold a marker") makes IsBroad true, never IsBroadItself.
        var parent = P("WindowsApps");
        var package = Directory.CreateDirectory(P("WindowsApps/Paint_11_x64__8we")).FullName;
        var broad = new BroadLocations(_env, new LiveMarkers(_t.Root, new BroadMarkerRoots(_env),
            d => d.Equals(parent, StringComparison.OrdinalIgnoreCase)));

        Assert.True(broad.IsBroad(package));
        Assert.False(broad.IsBroadItself(package));
    }

    [Fact]
    public void BroadItself_RootsListsMarkersAndMissing()
    {
        Directory.CreateDirectory(P("Program Files/Proj/.git"));
        Directory.CreateDirectory(P("Program Files/Proj/sub"));

        Assert.True(_broad.IsBroadItself("C:/"));
        Assert.True(_broad.IsBroadItself(_env.ProgramFiles));
        Assert.True(_broad.IsBroadItself(_env.LocalAppData));
        Assert.True(_broad.IsBroadItself(P("Windows/System32/x")));
        Assert.True(_broad.IsBroadItself(P("Program Files/Proj")));     // marker in the folder itself
        Assert.False(_broad.IsBroadItself(P("Program Files/Proj/sub"))); // a marker above does not count here
        Assert.True(_broad.IsBroadItself(P("Program Files/Nope")));     // missing: cannot be judged
        Assert.True(_broad.IsBroadItself("relative/dir"));
        Assert.False(_broad.IsBroadItself(P("Program Files/Discord")));
    }
}

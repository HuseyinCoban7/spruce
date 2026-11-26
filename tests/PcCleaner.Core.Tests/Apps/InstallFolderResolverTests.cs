using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class InstallFolderResolverTests : IDisposable
{
    private readonly TempTree _t = new();
    private readonly InstallFolderResolver _resolver;
    private readonly string _pf;

    public InstallFolderResolverTests()
    {
        string P(string rel) => Path.Combine(_t.Root, rel);
        _pf = P("Program Files");
        var env = new FakeEnvironmentInfo
        {
            SystemDrive = _t.Root + @"\",
            UserProfile = P(@"Users\u"),
            LocalAppData = P(@"Users\u\AppData\Local"),
            RoamingAppData = P(@"Users\u\AppData\Roaming"),
            WindowsDir = P("Windows"),
            ProgramData = P("ProgramData"),
            ProgramFiles = _pf,
            ProgramFilesX86 = P("Program Files (x86)"),
        };
        foreach (var d in new[] { @"Program Files\Discord", @"Program Files\Foo Bar\bin", @"Program Files\Common Files\Setup",
                     @"Program Files\Other\bin", @"Windows\Installer" })
            Directory.CreateDirectory(P(d));
        _resolver = new InstallFolderResolver(new BroadLocations(env, new LiveMarkers(_t.Root, new BroadMarkerRoots(env))), File.Exists);
    }

    public void Dispose() => _t.Dispose();

    private static UninstallEntry Entry(string name, string? location = null, string? icon = null, string? uninstall = null) =>
        new(name, null, null, location, null, null, uninstall, false, null, icon, false, InstallScope.Machine,
            new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Default, @"SOFTWARE\x"));

    private string Touch(string rel)
    {
        var full = Path.Combine(_t.Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, []);
        return full;
    }

    [Fact]
    public void InstallLocation_NotBroad_IsReturned() =>
        Assert.Equal(Path.Combine(_pf, "Discord"), _resolver.Resolve(Entry("Discord", location: Path.Combine(_pf, "Discord") + @"\")));

    [Fact]
    public void InstallLocation_Broad_AndIconDoesNotMatch_IsNull()
    {
        var icon = Touch(@"Program Files\Other\bin\o.exe");
        Assert.Null(_resolver.Resolve(Entry("Discord", location: _pf, icon: icon + ",0")));
    }

    [Fact]
    public void NoLocation_IconAncestorWithExactName_IsReturned()
    {
        var icon = Touch(@"Program Files\Foo Bar\bin\foobar.exe");
        Assert.Equal(Path.Combine(_pf, "Foo Bar"), _resolver.Resolve(Entry("Foo Bar 2.1 (x64)", icon: icon + ",0")));
    }

    [Fact]
    public void NoLocation_UninstallerAncestorWithExactName_IsReturned()
    {
        var u = Touch(@"Program Files\Foo Bar\bin\unins000.exe");
        Assert.Equal(Path.Combine(_pf, "Foo Bar"), _resolver.Resolve(Entry("Foo Bar", uninstall: $"\"{u}\" /S")));
    }

    [Fact]
    public void NoLocation_CommonFilesUninstaller_IsNull()
    {
        var u = Touch(@"Program Files\Common Files\Setup\uninst.exe");
        Assert.Null(_resolver.Resolve(Entry("Setup", uninstall: u)));
    }

    [Fact]
    public void NoLocation_WindowsInstallerUninstaller_IsNull()
    {
        var u = Touch(@"Windows\Installer\x.exe");
        Assert.Null(_resolver.Resolve(Entry("Installer", uninstall: u)));
    }

    [Fact]
    public void NothingToGoOn_IsNull() => Assert.Null(_resolver.Resolve(Entry("Foo Bar")));
}

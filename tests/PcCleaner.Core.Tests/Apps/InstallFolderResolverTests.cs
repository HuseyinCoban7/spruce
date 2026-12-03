using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Safety;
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
            KnownFolders = new Dictionary<KnownFolder, string>
            {
                [KnownFolder.Downloads] = P(@"Users\u\Downloads"),
                [KnownFolder.Desktop] = P(@"Users\u\Desktop"),
            },
        };
        foreach (var d in new[] { @"Program Files\Discord", @"Program Files\Foo Bar\bin", @"Program Files\Common Files\Setup",
                     @"Program Files\Other\bin", @"Windows\Installer" })
            Directory.CreateDirectory(P(d));
        _resolver = new InstallFolderResolver(new BroadLocations(env, new LiveMarkers(_t.Root, new BroadMarkerRoots(env))), File.Exists,
            new PersonalDataClassifier(env));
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

    private static UninstallEntry SteamEntry(string? icon, string? uninstall) =>
        new("Tom Clancy's Rainbow Six Siege", null, null, null, null, null, uninstall, false, null, icon, false, InstallScope.Machine,
            new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 359550"));

    [Fact]
    public void ExeFolder_IconFolderWithOtherName_IsReturned()
    {
        var icon = Touch(@"Program Files\LGHUB\lghub.exe");
        var u = Touch(@"Program Files\Other\bin\uninstall.exe");
        Assert.Equal(Path.Combine(_pf, "LGHUB"), _resolver.ExeFolder(Entry("Logitech G HUB", icon: icon + ",0", uninstall: $"\"{u}\" /S")));
    }

    [Fact]
    public void ExeFolder_UninstallerFolder_WhenIconIsNoExe()
    {
        var u = Touch(@"Program Files\LGHUB\lghub_updater.exe");
        Assert.Equal(Path.Combine(_pf, "LGHUB"), _resolver.ExeFolder(Entry("Logitech G HUB", icon: @"C:\x\icon.ico", uninstall: $"\"{u}\" --uninstall")));
    }

    [Fact]
    public void ExeFolder_SkipsBroadAndSharedFolders()
    {
        var atRoot = Touch(@"Program Files\setup.exe");
        var common = Touch(@"Program Files\Common Files\Setup\uninst.exe");
        var cache = Touch(@"ProgramData\Package Cache\{0D3E9E15-DE7A-300B-96F1-B4AF12B96488}\vcredist.exe");
        var windows = Touch(@"Windows\Installer\x.exe");

        foreach (var exe in new[] { atRoot, common, cache, windows })
            Assert.Null(_resolver.ExeFolder(Entry("VC++ 2012 x86", icon: exe, uninstall: $"\"{exe}\" /uninstall")));
    }

    [Fact]
    public void ExeFolder_OnlyWithoutInstallLocation()
    {
        var icon = Touch(@"Program Files\Other\bin\o.exe");
        Assert.Null(_resolver.ExeFolder(Entry("Discord", location: _pf, icon: icon)));
        Assert.Null(_resolver.ExeFolder(Entry("Discord", location: Path.Combine(_pf, "Discord"), icon: icon)));
    }

    [Fact]
    public void ExeFolder_SteamKey_NeverUsesLauncher()
    {
        var steam = Touch(@"Program Files\Steam\steam.exe");
        Assert.Null(_resolver.ExeFolder(SteamEntry(steam + ",0", $"\"{steam}\" steam://uninstall/359550")));
    }

    [Fact]
    public void ExeFolder_PersonalFolders_AreNotGuessed()
    {
        // A portable tool run from Downloads or the Desktop: those folders hold the user's own files.
        var downloads = Touch(@"Users\u\Downloads\tool.exe");
        var nested = Touch(@"Users\u\Downloads\Tool 1.2\tool.exe");
        var desktop = Touch(@"Users\u\Desktop\Game\game.exe");

        foreach (var exe in new[] { downloads, nested, desktop })
            Assert.Null(_resolver.ExeFolder(Entry("Tool", icon: exe, uninstall: $"\"{exe}\" /uninstall")));
    }

    [Fact]
    public void ExeFolder_NothingToGoOn_IsNull() => Assert.Null(_resolver.ExeFolder(Entry("Foo Bar")));
}

using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.History;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.History;

public class SnapshotFactoryTests
{
    private const long Mb = 1024 * 1024;
    private static readonly DateTime Now = new(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc);

    private static AppRecord App(string name, UninstallEntry? entry, StorePackageInfo? package, DateTime? lastUsed = null) =>
        new("id-" + name, entry is null ? AppKind.Store : AppKind.Classic, name, null, null, InstallScope.Machine,
            null, SizeSource.Unknown, null, lastUsed, null, [], null, false, null, entry, package, []);

    [Fact]
    public void Create_KeepsFoldersAtOrAboveFiftyMb_SkipsRoot()
    {
        var t = new TreeBuilder();
        t.Dir(@"C:\Users", 60 * Mb);
        t.Dir(@"C:\Users\a", 55 * Mb);
        t.Dir(@"C:\Users\a\tiny", 10 * Mb);
        t.Dir(@"C:\Windows", 49 * Mb);
        t.Root.SizeBytes = 200 * Mb;

        var snap = SnapshotFactory.Create(t.Scan(), 0, 1000, SnapshotKind.Manual, false, null, Now);

        Assert.Equal([@"C:\Users", @"C:\Users\a"], snap.Folders.Select(f => f.Path));
    }

    [Fact]
    public void Create_WithOtherProfiles_KeepsOnlyTheirRoots()
    {
        var t = new TreeBuilder();
        t.Dir(@"C:\Users", 300 * Mb);
        t.Dir(@"C:\Users\u", 100 * Mb);
        t.Dir(@"C:\Users\u\Videos", 60 * Mb);
        t.Dir(@"C:\Users\other", 200 * Mb);
        t.Dir(@"C:\Users\other\SecretProject", 150 * Mb);
        t.Root.SizeBytes = 300 * Mb;

        var snap = SnapshotFactory.Create(t.Scan(@"C:\Users\other\Locked", @"C:\Windows\x"), 0, 1000, SnapshotKind.Manual, true, null, Now,
            new PcCleaner.Core.Safety.OtherProfiles(@"C:\Users\u", @"C:\Users\Public"));

        Assert.Equal([@"C:\Users", @"C:\Users\u", @"C:\Users\u\Videos", @"C:\Users\other"], snap.Folders.Select(f => f.Path));
        Assert.Equal([@"C:\Windows\x"], snap.SkippedPaths);
    }

    [Fact]
    public void Create_ComputesUsedFromVolume_NotTree()
    {
        var t = new TreeBuilder();
        t.Root.SizeBytes = 123;

        var snap = SnapshotFactory.Create(t.Scan(), 300, 1000, SnapshotKind.Scheduled, true, null, Now);

        Assert.Equal(700, snap.UsedBytes);
        Assert.Equal(1000, snap.TotalBytes);
        Assert.Equal(123, snap.ScannedBytes);
        Assert.Equal(@"C:\", snap.Volume);
        Assert.True(snap.Elevated);
        Assert.Equal(SnapshotKind.Scheduled, snap.Kind);
    }

    [Fact]
    public void Create_ProgramsKeyedStably()
    {
        var key = new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Foo");
        var entry = new UninstallEntry("Foo", null, null, null, null, null, null, false, null, null, false,
            InstallScope.Machine, key);
        var pkg = new StorePackageInfo("Foo_1.0_x64__8wekyb3d8bbwe", "Foo_8wekyb3d8bbwe", "Foo", null, null, null, null);
        var used = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var apps = new[] { App("Classic", entry, null, used), App("Store", null, pkg), App("Nothing", null, null) };

        var snap = SnapshotFactory.Create(new TreeBuilder().Scan(), 0, 1, SnapshotKind.Manual, false, apps, Now);

        Assert.Equal(
            [@"localmachine|registry64|software\microsoft\windows\currentversion\uninstall\foo", "store|foo_8wekyb3d8bbwe"],
            snap.Programs!.Select(p => p.Key));
        Assert.Equal(used, snap.Programs![0].LastUsedUtc);
    }

    [Fact]
    public void Create_SkipsSelf_NeverReportedAsProgram()
    {
        var key = new UninstallKeyRef(RegistryHive.CurrentUser, RegistryView.Registry64,
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + SelfIdentity.InnoUninstallKeyName);
        var entry = new UninstallEntry("PC Cleaner", null, null, null, null, null, null, false, null, null, false,
            InstallScope.User, key);
        var self = App("PC Cleaner", entry, null) with { Blocked = BlockedReason.Self };
        var pkg = new StorePackageInfo("Foo_1.0_x64__8wekyb3d8bbwe", "Foo_8wekyb3d8bbwe", "Foo", null, null, null, null);
        var apps = new[] { self, App("Store", null, pkg) };

        var snap = SnapshotFactory.Create(new TreeBuilder().Scan(), 0, 1, SnapshotKind.Manual, false, apps, Now);

        Assert.Equal(["store|foo_8wekyb3d8bbwe"], snap.Programs!.Select(p => p.Key));
    }

    [Fact]
    public void Create_NullApps_ProgramsUnknown()
    {
        var snap = SnapshotFactory.Create(new TreeBuilder().Scan(), 0, 1, SnapshotKind.Manual, false, null, Now);
        Assert.Null(snap.Programs);
    }

    [Theory]
    [InlineData("MFT", ScannerFamily.Mft)]
    [InlineData("FolderWalk", ScannerFamily.FolderWalk)]
    [InlineData("FolderWalk (MFT unavailable)", ScannerFamily.FolderWalk)]
    public void ScannerFamilies_Of(string name, ScannerFamily expected) =>
        Assert.Equal(expected, ScannerFamilies.Of(name));
}

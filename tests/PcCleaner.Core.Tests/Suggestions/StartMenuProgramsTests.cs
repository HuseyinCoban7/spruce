using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class StartMenuProgramsTests
{
    private const long MB = 1_048_576;
    private const string Roaming = @"C:\Users\u\AppData\Roaming";
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Old = Now.AddDays(-400);

    private sealed class ThrowingPrograms : IInstalledPrograms
    {
        public IReadOnlyList<InstalledProgram> List() => throw new InvalidOperationException("boom");
    }

    [Fact]
    public void StartMenuPrograms_ListsShortcutsAndFolders_SkipsNoise()
    {
        using var t = new TempTree();
        t.File(@"Programs\PostgreSQL 17\pgAdmin 4.lnk", 0);
        t.File(@"Programs\PostgreSQL 17\Uninstall PostgreSQL.lnk", 0);
        t.File(@"Programs\Startup\x.lnk", 0);
        t.File(@"Programs\Foo.url", 0);

        var names = new StartMenuPrograms(Path.Combine(t.Root, "Programs"), Path.Combine(t.Root, "Missing"))
            .List().Select(p => p.DisplayName).ToList();

        Assert.Contains("pgAdmin 4", names);
        Assert.Contains("PostgreSQL 17", names);
        Assert.Contains("Foo", names);
        Assert.DoesNotContain("Uninstall PostgreSQL", names);
        Assert.DoesNotContain("x", names);
        Assert.DoesNotContain("Startup", names);
    }

    [Fact]
    public void StartMenuPrograms_NoiseIsMatchedOnWordBoundary()
    {
        using var t = new TempTree();
        t.File(@"Programs\Help.lnk", 0);
        t.File(@"Programs\Vendor\Help Center.lnk", 0);
        t.File(@"Programs\Vendor\Readme.url", 0);
        t.File(@"Programs\Vendor\Release Notes - Vendor.lnk", 0);
        t.File(@"Programs\HelpNDoc\HelpNDoc.lnk", 0);
        t.File(@"Programs\Uninstaller Pro.lnk", 0);
        t.File(@"Programs\Website-Vendor.url", 0);

        var names = new StartMenuPrograms(Path.Combine(t.Root, "Programs")).List().Select(p => p.DisplayName).ToList();

        Assert.Contains("HelpNDoc", names);
        Assert.Contains("Uninstaller Pro", names);
        Assert.Contains("Vendor", names);
        Assert.DoesNotContain("Help", names);
        Assert.DoesNotContain("Help Center", names);
        Assert.DoesNotContain("Readme", names);
        Assert.DoesNotContain("Release Notes - Vendor", names);
        Assert.DoesNotContain("Website-Vendor", names);
    }

    [Fact]
    public void StartMenuPrograms_SkipsReparseSubfolders()
    {
        using var t = new TempTree();
        t.File(@"elsewhere\Hidden Tool.lnk", 0);
        t.File(@"Programs\Real Tool.lnk", 0);
        t.Junction(@"Programs\Linked Folder", "elsewhere");

        var names = new StartMenuPrograms(Path.Combine(t.Root, "Programs")).List().Select(p => p.DisplayName).ToList();

        Assert.Equal(["Real Tool"], names);
    }

    [Fact]
    public void StartMenuPrograms_OnlyTopLevelStartupIsSkipped()
    {
        // The top-level Startup folder holds autostart entries; a vendor folder that happens to be named Startup is
        // an ordinary program folder (counting it only widens the inventory: the safe direction).
        using var t = new TempTree();
        t.File(@"Programs\Startup\autostart.lnk", 0);
        t.File(@"Programs\Vendor\Startup\Vendor Agent.lnk", 0);

        var names = new StartMenuPrograms(Path.Combine(t.Root, "Programs")).List().Select(p => p.DisplayName).ToList();

        Assert.DoesNotContain("autostart", names);
        Assert.Contains("Vendor Agent", names);
        Assert.Contains("Vendor", names);
    }

    [Fact]
    public void Leftover_ComponentWithStartMenuShortcut_IsNotSuggested()
    {
        using var t = new TempTree();
        t.File(@"Programs\PostgreSQL 17\pgAdmin 4.lnk", 0);
        var inv = new CompositeInstalledPrograms(
            new FakeInstalledPrograms(new InstalledProgram("PostgreSQL 17", null, null)),
            new StartMenuPrograms(Path.Combine(t.Root, "Programs"), Path.Combine(t.Root, "Missing")));

        var env = new FakeEnvironmentInfo();
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "pcc-test-" + Guid.NewGuid().ToString("N") + ".json"));
        var detector = new LeftoverDetector(env, new ProtectionService(env, store), inv);

        var b = new TreeBuilder();
        b.Dir(Roaming + @"\pgadmin4", 50 * MB, Old);
        b.Dir(Roaming + @"\pgAdmin", 50 * MB, Old);
        b.Dir(Roaming + @"\Postman", 50 * MB, Old);

        var c = Assert.Single(detector.Find(b.Scan(), Now));
        Assert.Equal("Postman", c.Name);
    }

    [Fact]
    public void Composite_ExtraSourceThrows_OthersStillCount()
    {
        var composite = new CompositeInstalledPrograms(
            new FakeInstalledPrograms(new InstalledProgram("Foo", null, null)),
            new ThrowingPrograms(),
            new FakeInstalledPrograms(new InstalledProgram("Bar", null, null)));

        Assert.Equal(["Foo", "Bar"], composite.List().Select(p => p.DisplayName).ToArray());
    }

    [Fact]
    public void Composite_RequiredSourceThrows_IsEmpty_WhateverTheExtrasSay()
    {
        var composite = new CompositeInstalledPrograms(
            new ThrowingPrograms(),
            new FakeInstalledPrograms(new InstalledProgram("Foo", null, null)));

        Assert.Empty(composite.List());
    }

    [Fact]
    public void Composite_RequiredSourceEmpty_IsEmpty_WhateverTheExtrasSay()
    {
        var composite = new CompositeInstalledPrograms(
            new FakeInstalledPrograms(),
            new FakeInstalledPrograms(new InstalledProgram("Foo", null, null)));

        Assert.Empty(composite.List());
    }

    [Fact]
    public void Leftover_EmptyRegistry_WithStartMenuShortcuts_SuggestsNothing()
    {
        // R17: the Start menu only widens the registry inventory; it never stands in for a failed / empty one.
        using var t = new TempTree();
        t.File(@"Programs\Some Tool\Some Tool.lnk", 0);
        var inv = new CompositeInstalledPrograms(
            new FakeInstalledPrograms(),
            new StartMenuPrograms(Path.Combine(t.Root, "Programs")));
        Assert.NotEmpty(new StartMenuPrograms(Path.Combine(t.Root, "Programs")).List());

        Assert.Empty(Detector(inv).Find(PostmanTree(), Now));
    }

    [Fact]
    public void Leftover_RegistryHiveThrows_SuggestsNothing()
    {
        using var t = new TempTree();
        t.File(@"Programs\Some Tool\Some Tool.lnk", 0);
        var inv = new CompositeInstalledPrograms(
            new RegistryInstalledPrograms([() => null, () => throw new UnauthorizedAccessException("hive")]),
            new StartMenuPrograms(Path.Combine(t.Root, "Programs")));

        Assert.Empty(Detector(inv).Find(PostmanTree(), Now));
    }

    [Fact]
    public void Leftover_InventoryThrowsDirectly_SuggestsNothing()
    {
        Assert.Empty(Detector(new ThrowingPrograms()).Find(PostmanTree(), Now));
    }

    [Fact]
    public void Leftover_RequiredInventoryOk_StillSuggests()
    {
        var inv = new CompositeInstalledPrograms(new FakeInstalledPrograms(new InstalledProgram("Qwxyz", null, null)));

        Assert.Equal("Postman", Assert.Single(Detector(inv).Find(PostmanTree(), Now)).Name);
    }

    private static LeftoverDetector Detector(IInstalledPrograms inv)
    {
        var env = new FakeEnvironmentInfo();
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "pcc-test-" + Guid.NewGuid().ToString("N") + ".json"));
        return new LeftoverDetector(env, new ProtectionService(env, store), inv);
    }

    private static PcCleaner.Core.Scanning.ScanResult PostmanTree()
    {
        var b = new TreeBuilder();
        b.Dir(Roaming + @"\Postman", 50 * MB, Old);
        return b.Scan();
    }
}

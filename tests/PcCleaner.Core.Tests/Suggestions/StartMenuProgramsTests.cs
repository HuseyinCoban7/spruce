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
    public void Composite_OneSourceThrows_OthersStillCount()
    {
        var composite = new CompositeInstalledPrograms(
            new ThrowingPrograms(),
            new FakeInstalledPrograms(new InstalledProgram("Foo", null, null)));

        var p = Assert.Single(composite.List());
        Assert.Equal("Foo", p.DisplayName);
    }
}

using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class SnapshotBuilderTests : IDisposable
{
    private readonly TempTree _tree = new();
    private readonly TestRegistryKey _reg = new();
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        _reg.Dispose();
        _tree.Dispose();
    }

    private sealed class FakeShortcuts(Dictionary<string, string?> map) : IShortcutReader
    {
        public string? TargetOf(string lnkPath) => map.TryGetValue(lnkPath, out var t) ? t : null;
        public string? AppIdOf(string lnkPath) => null;
    }

    private sealed class NameShortcuts(string target) : IShortcutReader
    {
        public string? TargetOf(string lnkPath) => target;
        public string? AppIdOf(string lnkPath) => null;
    }

    private sealed class FakeStartup(params StartupValueRef[] items) : IStartupEntries
    {
        public IReadOnlyList<StartupValueRef> List() => items;
    }

    private sealed class FakeServices(params ServiceRef[] items) : IServiceStore
    {
        public IReadOnlyList<ServiceRef> ListWin32() => items;
        public bool Exists(string name) => items.Any(i => i.Name == name);
        public bool IsStopped(string name) => true;
        public void Delete(string name) { }
    }

    private sealed class FakeTasks(params TaskRef[] items) : ITaskStore
    {
        public IReadOnlyList<TaskRef> List() => items;
        public bool Exists(string taskPath) => items.Any(i => i.Path == taskPath);
        public string ExportXml(string taskPath) => "<Task/>";
        public void Delete(string taskPath) { }
    }

    private sealed class ThrowingStartup : IStartupEntries
    {
        public IReadOnlyList<StartupValueRef> List() => throw new InvalidOperationException();
    }

    private FakeEnvironmentInfo Env() => new()
    {
        RoamingAppData = Path.Combine(_tree.Root, "Roaming"),
        ProgramData = Path.Combine(_tree.Root, "ProgramData"),
        PublicDir = Path.Combine(_tree.Root, "Public"),
        KnownFolders = new Dictionary<KnownFolder, string> { [KnownFolder.Desktop] = Path.Combine(_tree.Root, "Desktop") },
    };

    private static AppRecord App(string? folder, IReadOnlyList<string>? exes = null, AppKind kind = AppKind.Classic,
        UninstallEntry? entry = null, StorePackageInfo? package = null, IReadOnlyList<SiblingInfo>? siblings = null) =>
        new("id", kind, "Foo 2.0", "Foo Inc.", "2.0", InstallScope.Machine, null, SizeSource.Unknown, null, null,
            folder, exes ?? [], null, false, null, entry, package, siblings ?? []);

    private SnapshotBuilder Builder(IShortcutReader? sc = null, IStartupEntries? st = null, IServiceStore? sv = null,
        ITaskStore? tk = null) =>
        new(sc ?? new FakeShortcuts([]), st ?? new FakeStartup(), sv ?? new FakeServices(), tk ?? new FakeTasks(), Env(), () => Now);

    [Fact]
    public void Build_CollectsItemsUnderInstallFolder()
    {
        var foo = Path.Combine(_tree.Root, "Apps", "Foo");
        var other = Path.Combine(_tree.Root, "Apps", "Other");
        var fooExe = _tree.File(@"Apps\Foo\foo.exe", 10);
        var inLnk = _tree.File(@"Roaming\Microsoft\Windows\Start Menu\Programs\Foo\Foo.lnk", 1);
        var outLnk = _tree.File(@"Desktop\Other.lnk", 1);
        var shortcuts = new FakeShortcuts(new() { [inLnk] = fooExe, [outLnk] = Path.Combine(other, "o.exe") });
        var startup = new FakeStartup(
            new StartupValueRef(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Run", "Foo", "x", fooExe),
            new StartupValueRef(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Run", "Other", "x", Path.Combine(other, "o.exe")));
        var services = new FakeServices(
            new ServiceRef("FooSvc", "x", Path.Combine(foo, "svc.exe")), new ServiceRef("OtherSvc", "x", Path.Combine(other, "s.exe")));
        var tasks = new FakeTasks(
            new TaskRef(@"\FooTask", Path.Combine(foo, "t.exe")), new TaskRef(@"\OtherTask", Path.Combine(other, "t.exe")));
        var exes = ExeFinder.Find(foo, 3, 500);

        var s = Builder(shortcuts, startup, services, tasks).Build(App(foo, exes));

        Assert.Equal([new ShortcutRef(inLnk, fooExe)], s.Shortcuts);
        Assert.Equal(["Foo"], s.StartupValues.Select(v => v.ValueName));
        Assert.Equal(["FooSvc"], s.Services.Select(v => v.Name));
        Assert.Equal([@"\FooTask"], s.Tasks.Select(v => v.Path));
        Assert.Equal([fooExe], s.ExePaths);
        Assert.Equal("Foo 2.0", s.DisplayName);
        Assert.Equal(Now, s.TakenUtc);
    }

    [Fact]
    public void Build_CarriesGuessedFolder()
    {
        const string folder = @"C:\Apps\Foo";
        Assert.True(Builder().Build(App(folder) with { InstallFolderGuessed = true }).InstallFolderGuessed);
        Assert.False(Builder().Build(App(folder)).InstallFolderGuessed);
    }

    [Fact]
    public void Build_NoInstallFolder_ListsEmpty()
    {
        var lnk = _tree.File(@"Desktop\Foo.lnk", 1);
        var shortcuts = new FakeShortcuts(new() { [lnk] = @"C:\Apps\Foo\foo.exe" });
        var startup = new FakeStartup(new StartupValueRef(RegistryHive.CurrentUser, RegistryView.Registry64, "k", "Foo", "x", @"C:\Apps\Foo\foo.exe"));
        var s = Builder(shortcuts, startup, new FakeServices(new ServiceRef("S", "x", @"C:\Apps\Foo\s.exe")),
            new FakeTasks(new TaskRef(@"\T", @"C:\Apps\Foo\t.exe"))).Build(App(null));

        Assert.Empty(s.Shortcuts);
        Assert.Empty(s.StartupValues);
        Assert.Empty(s.Services);
        Assert.Empty(s.Tasks);
        Assert.Empty(s.ExePaths);
    }

    [Fact]
    public void Build_KeepsMergedSiblings()
    {
        var sibling = new SiblingInfo("Foo (EA)", AppKind.Classic,
            new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{F}"), null);

        var s = Builder().Build(App(null, siblings: [sibling]));

        Assert.Equal([sibling], s.Siblings);
    }

    [Fact]
    public void Build_StoreApp()
    {
        var pkg = new StorePackageInfo("Foo_1.0_x64__abc", "Foo_abc", "Foo", "CN=Foo", "1.0", null, null);
        var s = Builder().Build(App(null, kind: AppKind.Store, package: pkg));

        Assert.Equal("Foo_1.0_x64__abc", s.PackageFullName);
        Assert.Equal("Foo_abc", s.PackageFamilyName);
        Assert.Null(s.Key);
        Assert.Null(s.UninstallString);
        Assert.Equal(AppKind.Store, s.Kind);
    }

    [Fact]
    public void Build_ClassicCopiesEntryFields()
    {
        var key = new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Foo");
        var entry = new UninstallEntry("Foo 2.0", "Foo Inc.", "2.0", null, null, null, "\"C:\\x\\u.exe\"", false, null, null, false, InstallScope.Machine, key);
        var s = Builder().Build(App(null, entry: entry));

        Assert.Equal(key, s.Key);
        Assert.Equal("\"C:\\x\\u.exe\"", s.UninstallString);
        Assert.Null(s.PackageFullName);
    }

    [Fact]
    public void Build_FailingSource_BecomesEmptyList()
    {
        var foo = Path.Combine(_tree.Root, "Foo");
        Directory.CreateDirectory(foo);
        var s = new SnapshotBuilder(new FakeShortcuts([]), new ThrowingStartup(), new FakeServices(), new FakeTasks(), Env(), () => Now)
            .Build(App(foo));
        Assert.Empty(s.StartupValues);
    }

    [Fact]
    public void Build_DoesNotFollowReparsePointsInShortcutRoots()
    {
        var foo = Path.Combine(_tree.Root, "Foo");
        var fooExe = _tree.File(@"Foo\foo.exe", 1);
        _tree.File(@"Elsewhere\Foo.lnk", 1);
        Directory.CreateDirectory(Path.Combine(_tree.Root, "Desktop"));
        _tree.Junction(@"Desktop\Linked", "Elsewhere");
        Assert.True(File.Exists(Path.Combine(_tree.Root, "Desktop", "Linked", "Foo.lnk")));

        // Resolves by file name, so a shortcut reached through the junction would be a hit.
        var s = Builder(new NameShortcuts(fooExe)).Build(App(foo));

        Assert.Empty(s.Shortcuts);
    }

    [Fact]
    public void Startup_ParsesExePath()
    {
        var exe = _tree.File(@"x\a.exe", 1);
        using (var run = _reg.Key.CreateSubKey("Run"))
        {
            run.SetValue("Foo", $"\"{exe}\" --min");
            run.SetValue("Junk", "not a command");
        }
        var entries = new RegistryStartupEntries(new WindowsRegistryAccess(),
            [(RegistryHive.CurrentUser, RegistryView.Default, _reg.Path + @"\Run")]);

        var list = entries.List();

        var foo = Assert.Single(list, v => v.ValueName == "Foo");
        Assert.Equal(exe, foo.ExePath);
        Assert.Equal($"\"{exe}\" --min", foo.Command);
        Assert.Equal(_reg.Path + @"\Run", foo.KeyPath);
        Assert.Null(Assert.Single(list, v => v.ValueName == "Junk").ExePath);
    }

    [Fact]
    public void Startup_CurrentUserKeysAreReadOnce()
    {
        // HKCU\Software is one key for both registry views (only HKLM's is split): reading both listed every value twice.
        var user = RegistryStartupEntries.DefaultSources.Where(s => s.Hive == RegistryHive.CurrentUser).ToList();
        Assert.Equal(user.Select(s => s.KeyPath).Distinct().Count(), user.Count);
        Assert.Equal(4, RegistryStartupEntries.DefaultSources.Count(s => s.Hive == RegistryHive.LocalMachine));
    }

    [Fact]
    public void Startup_MissingKey_IsEmpty()
    {
        var entries = new RegistryStartupEntries(new WindowsRegistryAccess(),
            [(RegistryHive.CurrentUser, RegistryView.Default, _reg.Path + @"\Nope")]);
        Assert.Empty(entries.List());
    }
}

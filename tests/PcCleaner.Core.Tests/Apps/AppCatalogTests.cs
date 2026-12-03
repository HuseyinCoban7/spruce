using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class AppCatalogTests : IDisposable
{
    private const long Mb = 1024 * 1024;
    private const string Packages = @"C:\Users\u\AppData\Local\Packages";

    private readonly TempTree _t = new();
    private readonly string _settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");

    public void Dispose()
    {
        _t.Dispose();
        File.Delete(_settings);
    }

    private sealed class FakeInventory(params UninstallEntry[] entries) : IUninstallInventory
    {
        public bool Throws { get; init; }
        public IReadOnlyList<UninstallEntry> Read() => Throws ? throw new IOException("boom") : entries;
        public bool Exists(UninstallKeyRef key) => true;
    }

    private sealed class FakeStore(params StorePackageInfo[] packages) : IStorePackages
    {
        public IReadOnlyList<StorePackageInfo> List() => packages;
        public bool IsInstalled(string fullName) => true;
        public bool IsFamilyInstalled(string familyName) => true;
        public Task<(bool Ok, string? Error)> RemoveAsync(string fullName, CancellationToken ct) => Task.FromResult((true, (string?)null));
    }

    private sealed class NoUsage : IUsageSource
    {
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() => new Dictionary<string, DateTime>();
    }

    private sealed class ThrowingUsage : IUsageSource
    {
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() => throw new IOException("boom");
    }

    private string Dir(string rel)
    {
        var p = Path.Combine(_t.Root, rel);
        Directory.CreateDirectory(p);
        return p;
    }

    private UninstallEntry Entry(string name, string? location = null, long? estimated = null, string? uninstall = "\"C:\\x\\unins.exe\"",
        InstallScope scope = InstallScope.User, bool noRemove = false, string? keyPath = null) =>
        new(name, "Pub", "1.0", location, new DateTime(2025, 1, 2), estimated, uninstall, false, null, null, noRemove, scope,
            new UninstallKeyRef(RegistryHive.CurrentUser, RegistryView.Default, keyPath ?? @"SOFTWARE\x\" + name));

    private AppCatalog Make(IUninstallInventory inventory, IStorePackages? store = null, ScanResult? scan = null,
        bool elevated = false, bool other = false, IReadOnlyDictionary<string, string>? vars = null, string? programFiles = null,
        Action<ProtectionService>? configure = null, Func<LastUsedResolver>? lastUsed = null, string? selfFolder = null)
    {
        var env = new FakeEnvironmentInfo
        {
            EnvironmentVariables = vars ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ProgramFiles = programFiles ?? @"C:\Program Files",
        };
        var folders = new InstallFolderResolver(new BroadLocations(env, new LiveMarkers(_t.Root, new BroadMarkerRoots(env))), File.Exists);
        var service = new ProtectionService(env, new SettingsStore(_settings));
        configure?.Invoke(service);
        return new AppCatalog(inventory, store ?? new FakeStore(), folders, lastUsed ?? (() => new LastUsedResolver(new NoUsage(), null)),
            service, () => env, () => scan, () => elevated, () => other, selfFolder);
    }

    private static AppRecord Single(AppCatalog c) => Assert.Single(c.Refresh().Apps);

    [Fact]
    public void Refresh_SizeMeasuredFromTree()
    {
        var foo = Dir(@"Program Files\Foo");
        var tree = new TreeBuilder();
        tree.Dir(foo, 5 * Mb);

        var app = Single(Make(new FakeInventory(Entry("Foo", foo, estimated: Mb)), scan: tree.Scan()));

        Assert.Equal(5 * Mb, app.SizeBytes);
        Assert.Equal(SizeSource.Measured, app.SizeSource);
        Assert.Equal(foo, app.InstallFolder);
    }

    [Fact]
    public void Refresh_SizeEstimatedWhenNoTree()
    {
        var foo = Dir(@"Program Files\Foo");

        var app = Single(Make(new FakeInventory(Entry("Foo", foo, estimated: Mb))));

        Assert.Equal(Mb, app.SizeBytes);
        Assert.Equal(SizeSource.Estimated, app.SizeSource);
    }

    [Fact]
    public void Refresh_SizeEstimatedWhenFolderNotInTree()
    {
        var foo = Dir(@"Program Files\Foo");

        var app = Single(Make(new FakeInventory(Entry("Foo", foo, estimated: Mb)), scan: new TreeBuilder().Scan()));

        Assert.Equal(SizeSource.Estimated, app.SizeSource);
    }

    [Fact]
    public void Refresh_SizeUnknownWithoutTreeOrEstimate()
    {
        var app = Single(Make(new FakeInventory(Entry("Foo", Dir(@"Program Files\Foo")))));

        Assert.Null(app.SizeBytes);
        Assert.Equal(SizeSource.Unknown, app.SizeSource);
    }

    [Fact]
    public void Refresh_StoreSizeAddsPackagesFolder()
    {
        var install = Dir(@"WindowsApps\Fam.App_1.0");
        var tree = new TreeBuilder();
        tree.Dir(install, 3 * Mb);
        tree.Dir(Packages + @"\Fam_abc", 2 * Mb);
        tree.Dir(Packages + @"\Other_abc", 9 * Mb);
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam_abc", "Fam App", "Pub", "1.0.0.0", install, new DateTime(2025, 3, 4));

        var app = Single(Make(new FakeInventory(), new FakeStore(pkg), tree.Scan()));

        Assert.Equal(AppKind.Store, app.Kind);
        Assert.Equal(5 * Mb, app.SizeBytes);
        Assert.Equal(SizeSource.Measured, app.SizeSource);
        Assert.Equal(new DateTime(2025, 3, 4), app.InstalledOn);
        Assert.Equal(InstallScope.User, app.Scope);
    }

    [Fact]
    public void Refresh_StoreSizeMatchesFamilyPrefixFolder()
    {
        var tree = new TreeBuilder();
        tree.Dir(Packages + @"\Fam_abc", 2 * Mb);
        var pkg = new StorePackageInfo("Fam_1.0_x64__abc", "Fam", "Fam App", null, null, null, null);

        Assert.Equal(2 * Mb, Single(Make(new FakeInventory(), new FakeStore(pkg), tree.Scan())).SizeBytes);
    }

    [Fact]
    public void Refresh_StoreSizeUnknownWhenNeitherFolderInTree()
    {
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam_abc", "Fam App", null, null, null, null);

        var app = Single(Make(new FakeInventory(), new FakeStore(pkg), new TreeBuilder().Scan()));

        Assert.Null(app.SizeBytes);
        Assert.Equal(SizeSource.Unknown, app.SizeSource);
    }

    [Fact]
    public void Refresh_Blocked()
    {
        BlockedReason? Of(UninstallEntry e, bool elevated = false, bool other = false) => Single(Make(new FakeInventory(e), elevated: elevated, other: other)).Blocked;

        Assert.Equal(BlockedReason.NoUninstaller, Of(Entry("A", uninstall: null)));
        Assert.Equal(BlockedReason.NoUninstaller, Of(Entry("A", noRemove: true)));
        Assert.Equal(BlockedReason.NoUninstaller, Of(Entry("A", uninstall: null, scope: InstallScope.Machine), elevated: true, other: true));
        Assert.Equal(BlockedReason.NeedsAdmin, Of(Entry("A", scope: InstallScope.Machine)));
        Assert.Equal(BlockedReason.OtherAccount, Of(Entry("A"), elevated: true, other: true));
        Assert.Equal(BlockedReason.OtherAccount, Of(Entry("A", scope: InstallScope.Machine), elevated: true, other: true));
        Assert.Null(Of(Entry("A")));
        Assert.Null(Of(Entry("A", scope: InstallScope.Machine), elevated: true));
    }

    private const string SelfKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + SelfIdentity.InnoUninstallKeyName;

    [Fact]
    public void Refresh_InnoSelfKey_BlockedSelfEvenFromOtherFolder()
    {
        var e = Entry("PC Cleaner", location: @"C:\Users\x\AppData\Local\Programs\PC Cleaner", keyPath: SelfKeyPath.ToLowerInvariant());
        Assert.Equal(BlockedReason.Self, Single(Make(new FakeInventory(e), selfFolder: Dir("other"))).Blocked);
    }

    [Fact]
    public void Refresh_InstallFolderIsSelfFolder_BlockedSelf()
    {
        var self = Dir("self");
        Assert.Equal(BlockedReason.Self, Single(Make(new FakeInventory(Entry("Anything", location: self)), selfFolder: self)).Blocked);
        Assert.Equal(BlockedReason.Self, Single(Make(new FakeInventory(Entry("Anything", location: Dir(@"self\sub"))), selfFolder: self)).Blocked);
    }

    [Fact]
    public void Refresh_SelfWinsOverNeedsAdmin()
    {
        var machine = Entry("PC Cleaner", scope: InstallScope.Machine, keyPath: SelfKeyPath);
        Assert.Equal(BlockedReason.Self, Single(Make(new FakeInventory(machine))).Blocked);
        var noUninstaller = Entry("PC Cleaner", uninstall: null, keyPath: SelfKeyPath);
        Assert.Equal(BlockedReason.Self, Single(Make(new FakeInventory(noUninstaller))).Blocked);
    }

    [Fact]
    public void Refresh_OtherApp_NotSelf()
    {
        var self = Dir("self");
        Assert.Null(Single(Make(new FakeInventory(Entry("Other", location: Dir("elsewhere"))), selfFolder: self)).Blocked);
        Assert.Equal(BlockedReason.NeedsAdmin, Single(Make(new FakeInventory(Entry("Z", scope: InstallScope.Machine)), selfFolder: self)).Blocked);
        // A sibling folder sharing a name prefix is not "under" the self folder.
        Assert.Null(Single(Make(new FakeInventory(Entry("Y", location: Dir("selfish"))), selfFolder: self)).Blocked);
    }

    [Fact]
    public void Refresh_ProtectedDevToolWithDependents()
    {
        var jdk = Dir(@"Tools\jdk-11");
        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["JAVA_HOME"] = jdk,
            ["PATH"] = @"C:\Other;" + jdk + @"\bin;" + jdk + @"\jre\bin",
            ["TEMP"] = @"C:\Temp",
        };

        var app = Single(Make(new FakeInventory(Entry("Eclipse Temurin JDK 11", jdk)), vars: vars));

        Assert.NotNull(app.Protection);
        Assert.Equal(["JAVA_HOME", "PATH"], app.Protection.Dependents);
    }

    [Fact]
    public void Refresh_DevToolWithoutRule_GetsDevToolRule()
    {
        var node = Dir(@"Tools\node");

        var app = Single(Make(new FakeInventory(Entry("Node.js 20", node))));

        Assert.Equal(ProtectionReason.DevTool, app.Protection!.Reason);
        Assert.Equal("Dev tool", app.Protection.Rule);
        Assert.Empty(app.Protection.Dependents);
    }

    [Fact]
    public void Refresh_PlainApp_NotProtected() =>
        Assert.Null(Single(Make(new FakeInventory(Entry("Foo", Dir(@"Program Files\Foo"))))).Protection);

    [Fact]
    public void Refresh_OlderVersionTagged()
    {
        var c = Make(new FakeInventory(Entry("Node.js 18", Dir("n18")), Entry("Node.js 20", Dir("n20"))));

        var apps = c.Refresh().Apps;

        Assert.True(apps[0].OlderVersion);
        Assert.False(apps[1].OlderVersion);
    }

    [Fact]
    public void Refresh_ExePathsAndFolder()
    {
        var foo = Dir(@"Program Files\Foo");
        File.WriteAllText(Path.Combine(foo, "foo.exe"), "x");

        var app = Single(Make(new FakeInventory(Entry("Foo", foo))));

        Assert.Equal([Path.Combine(foo, "foo.exe")], app.ExePaths);
        Assert.Equal(new DateTime(2025, 1, 2), app.InstalledOn);
    }

    [Fact]
    public void Refresh_NoFolder_NoExes()
    {
        var app = Single(Make(new FakeInventory(Entry("Foo"))));

        Assert.Null(app.InstallFolder);
        Assert.Empty(app.ExePaths);
    }

    [Fact]
    public void Refresh_InventoryFailure_KeepsStoreApps()
    {
        var pkg = new StorePackageInfo("F_1_x64__a", "F_a", "F", null, null, null, null);

        var app = Single(Make(new FakeInventory { Throws = true }, new FakeStore(pkg)));

        Assert.Equal(AppKind.Store, app.Kind);
    }

    [Fact]
    public void Refresh_NewGenerationEachCall()
    {
        var c = Make(new FakeInventory(Entry("A"), Entry("B")));

        var first = c.Refresh();
        var second = c.Refresh();

        Assert.Equal(first.Generation + 1, second.Generation);
        Assert.Equal([$"a{first.Generation}-1", $"a{first.Generation}-2"], first.Apps.Select(a => a.Id));
        Assert.Equal([$"a{second.Generation}-1", $"a{second.Generation}-2"], second.Apps.Select(a => a.Id));
        Assert.Same(second, c.Current);
    }

    [Fact]
    public void Refresh_MergesDuplicatesBeforeIds()
    {
        var game = Dir(@"Games\Steam\steamapps\common\Game");
        var ea = Entry("Game EA", game, uninstall: null, keyPath: @"SOFTWARE\Wow\{B736}");
        var steam = Entry("Game", game, uninstall: "\"C:\\Steam\\steam.exe\" steam://uninstall/42", keyPath: @"SOFTWARE\x\Steam App 42");
        var classic = Entry("Notepad++ (64-bit x64)", Dir(@"Program Files\Notepad++"));
        var pkg = new StorePackageInfo("NotepadPlusPlus_1.0.0.0_neutral__abc", "NotepadPlusPlus_abc", "Notepad++", "Pub", "1.0.0.0",
            null, null, IsDeveloperSigned: true);
        var c = Make(new FakeInventory(ea, Entry("Other"), steam, classic), new FakeStore(pkg));

        var list = c.Refresh();

        Assert.Equal([$"a{list.Generation}-1", $"a{list.Generation}-2", $"a{list.Generation}-3"], list.Apps.Select(a => a.Id));
        Assert.Equal(["Game", "Other", "Notepad++ (64-bit x64)"], list.Apps.Select(a => a.Name));
        Assert.Equal(["Game EA"], list.Apps[0].AlsoRegisteredAs.Select(s => s.Name));
        Assert.Equal(["Notepad++"], list.Apps[2].AlsoRegisteredAs.Select(s => s.Name));
        Assert.Same(steam, list.Apps[0].Entry);
        Assert.Same(list.Apps[0], c.Resolve(list.Apps[0].Id));
    }

    [Fact]
    public void Refresh_UnmergedApps_NoSiblings() =>
        Assert.Empty(Single(Make(new FakeInventory(Entry("Foo")))).AlsoRegisteredAs);

    [Fact]
    public void Resolve_CurrentId_ReturnsApp()
    {
        var c = Make(new FakeInventory(Entry("A")));
        var app = c.Refresh().Apps[0];

        Assert.Same(app, c.Resolve(app.Id));
    }

    [Fact]
    public void Resolve_OldId_Throws()
    {
        var c = Make(new FakeInventory(Entry("A")));
        var old = c.Refresh().Apps[0].Id;
        c.Refresh();

        Assert.Throws<StaleAppException>(() => c.Resolve(old));
    }

    [Fact]
    public void Resolve_BeforeRefresh_Throws() =>
        Assert.Throws<StaleAppException>(() => Make(new FakeInventory()).Resolve("a1-1"));

    [Fact]
    public void Refresh_StoreApp_IgnoresProtectionRules()
    {
        var pf = Path.Combine(_t.Root, "Program Files");
        var install = Dir(@"Program Files\WindowsApps\Fam.App_1.0_x64__abc");
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam.App_abc", "Fam App", null, null, install, null);
        var c = Make(new FakeInventory(), new FakeStore(pkg), programFiles: pf);

        Assert.Null(Single(c).Protection);
    }

    [Fact]
    public void Refresh_EnvironmentVariableDependent_TagsUnprotectedApp()
    {
        var foo = Dir(@"Program Files\Foo");
        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["JAVA_HOME"] = Path.Combine(foo, "jre") };

        var p = Single(Make(new FakeInventory(Entry("Foo", foo)), vars: vars)).Protection;

        Assert.Equal(ProtectionReason.EnvironmentVariable, p!.Reason);
        Assert.Equal("%JAVA_HOME%", p.Rule);
        Assert.Equal(["JAVA_HOME"], p.Dependents);
    }

    [Fact]
    public void Refresh_ProtectionRule_PassedThrough()
    {
        var foo = Dir(@"Program Files\Foo");
        ProtectionInfo? expected = null;
        var c = Make(new FakeInventory(Entry("Foo", foo)), configure: s => { s.AddUserPath(foo); expected = s.Check(foo); });

        var p = Single(c).Protection;

        Assert.Equal(ProtectionReason.User, p!.Reason);
        Assert.Equal(expected!.MatchedRule, p.Rule);
    }

    [Fact]
    public void Refresh_ThrowingFactories_DegradeAndBumpGenerationOnce()
    {
        var foo = Dir(@"Program Files\Foo");
        var env = new FakeEnvironmentInfo();
        var folders = new InstallFolderResolver(new BroadLocations(env, new LiveMarkers(_t.Root, new BroadMarkerRoots(env))), File.Exists);
        var c = new AppCatalog(new FakeInventory(Entry("Foo", foo, estimated: Mb, scope: InstallScope.Machine)), new FakeStore(), folders,
            () => throw new InvalidOperationException(), new ProtectionService(env, new SettingsStore(_settings)),
            () => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            () => throw new InvalidOperationException(), () => throw new InvalidOperationException());

        var first = c.Refresh();
        var second = c.Refresh();

        var app = Assert.Single(first.Apps);
        Assert.Equal(SizeSource.Estimated, app.SizeSource);
        Assert.Null(app.LastUsedUtc);
        Assert.Equal(BlockedReason.NeedsAdmin, app.Blocked);
        Assert.Equal(first.Generation + 1, second.Generation);
    }

    [Fact]
    public void Refresh_UsageSourceThrows_OnlyLastUsedUnknown()
    {
        // A usage source failing while resolving one app costs that app its date, never its row.
        var withExe = Dir(@"Program Files\WithExe");
        File.WriteAllText(Path.Combine(withExe, "app.exe"), "x");
        var good = Dir(@"Program Files\Good");

        var apps = Make(new FakeInventory(Entry("WithExe", withExe), Entry("Good", good)),
            lastUsed: () => new LastUsedResolver(new ThrowingUsage(), null)).Refresh().Apps;

        Assert.Equal(["WithExe", "Good"], apps.Select(a => a.Name));
        Assert.All(apps, a => Assert.Null(a.LastUsedUtc));
        Assert.Equal(withExe, apps[0].InstallFolder);
    }

    [Fact]
    public void Refresh_LastUsedFactoryCalledOncePerRefresh()
    {
        var calls = 0;
        var c = Make(new FakeInventory(Entry("A"), Entry("B"), Entry("C")), lastUsed: () => { calls++; return new LastUsedResolver(new NoUsage(), null); });

        c.Refresh();
        Assert.Equal(1, calls);
        c.Refresh();
        Assert.Equal(2, calls);
    }
}

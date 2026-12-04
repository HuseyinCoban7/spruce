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
        public IReadOnlyDictionary<string, DateTime> LastByAumid() => new Dictionary<string, DateTime>();
    }

    private sealed class FakeUsage(Dictionary<string, DateTime> byPath, Dictionary<string, DateTime>? byAumid = null) : IUsageSource
    {
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() => byPath;
        public IReadOnlyDictionary<string, DateTime> LastByAumid() => byAumid ?? new Dictionary<string, DateTime>();
    }

    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    private static DateTime Utc(int y, int m, int d) => new(y, m, d, 0, 0, 0, DateTimeKind.Utc);

    private static Func<LastUsedResolver> Usage(Dictionary<string, DateTime> byPath, Dictionary<string, DateTime>? byAumid = null) =>
        () => new LastUsedResolver(new FakeUsage(new(byPath, StringComparer.OrdinalIgnoreCase),
            byAumid is null ? null : new(byAumid, StringComparer.OrdinalIgnoreCase)), null, utcNow: () => Now);

    private sealed class ThrowingUsage : IUsageSource
    {
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() => throw new IOException("boom");
        public IReadOnlyDictionary<string, DateTime> LastByAumid() => throw new IOException("boom");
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
        Action<ProtectionService>? configure = null, Func<LastUsedResolver>? lastUsed = null, string? selfFolder = null,
        Func<SteamLibrary>? steam = null, PackageSizes? sizes = null, Func<string, bool>? holdsMarker = null)
    {
        var env = new FakeEnvironmentInfo
        {
            EnvironmentVariables = vars ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ProgramFiles = programFiles ?? @"C:\Program Files",
        };
        var folders = new InstallFolderResolver(new BroadLocations(env, new LiveMarkers(_t.Root, new BroadMarkerRoots(env), holdsMarker)),
            File.Exists, new PersonalDataClassifier(env));
        var service = new ProtectionService(env, new SettingsStore(_settings));
        configure?.Invoke(service);
        return new AppCatalog(inventory, store ?? new FakeStore(), folders, lastUsed ?? (() => new LastUsedResolver(new NoUsage(), null)),
            service, () => env, () => scan, () => elevated, () => other, selfFolder, steam, sizes);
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
    public void Refresh_StoreSizeIsInstalledFolderOnly()
    {
        // The installed size (spec §2.3): the app's data under Packages\<family> is not added.
        var install = Dir(@"WindowsApps\Fam.App_1.0");
        var tree = new TreeBuilder();
        tree.Dir(install, 3 * Mb);
        tree.Dir(Packages + @"\Fam_abc", 2 * Mb);
        tree.Dir(Packages + @"\Other_abc", 9 * Mb);
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam_abc", "Fam App", "Pub", "1.0.0.0", install, new DateTime(2025, 3, 4));

        var app = Single(Make(new FakeInventory(), new FakeStore(pkg), tree.Scan()));

        Assert.Equal(AppKind.Store, app.Kind);
        Assert.Equal(3 * Mb, app.SizeBytes);
        Assert.Equal(SizeSource.Measured, app.SizeSource);
        Assert.Equal(new DateTime(2025, 3, 4), app.InstalledOn);
        Assert.Equal(InstallScope.User, app.Scope);
    }

    [Fact]
    public void Refresh_StoreDataFolderAlone_IsNotASize()
    {
        var tree = new TreeBuilder();
        tree.Dir(Packages + @"\Fam_abc", 2 * Mb);
        var pkg = new StorePackageInfo("Fam_1.0_x64__abc", "Fam", "Fam App", null, null, null, null);

        var app = Single(Make(new FakeInventory(), new FakeStore(pkg), tree.Scan()));

        Assert.Null(app.SizeBytes);
        Assert.Equal(SizeSource.Unknown, app.SizeSource);
    }

    [Fact]
    public void Refresh_StoreSizeUnknownWhenNeitherFolderInTree()
    {
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam_abc", "Fam App", null, null, null, null);

        var app = Single(Make(new FakeInventory(), new FakeStore(pkg), new TreeBuilder().Scan()));

        Assert.Null(app.SizeBytes);
        Assert.Equal(SizeSource.Unknown, app.SizeSource);
    }

    // ---------------- sizes (Plan 7 §2.3) ----------------

    private const long Gb = 1024 * Mb;
    private const string R6Id = "359550";
    private const string R6Dir = "Tom Clancy's Rainbow Six Siege";

    private string Touch(string rel)
    {
        var full = Path.Combine(_t.Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "x");
        return full;
    }

    private static UninstallEntry SteamEntry(string id, string name, string? location, string steamExe) =>
        new(name, "Ubisoft", null, location, null, null, $"\"{steamExe}\" steam://uninstall/{id}", false, null,
            Path.Combine(Path.GetDirectoryName(steamExe)!, @"steam\games\x.ico"), false, InstallScope.Machine,
            new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + id));

    /// <summary>A Steam install at <c>&lt;temp&gt;\Steam</c> with one library (itself) holding the given games.</summary>
    private Func<SteamLibrary> Steam(params (string Id, string Dir, string Size)[] games) =>
        SteamPlayed(games.Select(g => (g.Id, g.Dir, g.Size, (string?)null)).ToArray());

    /// <summary>As <see cref="Steam"/>, each manifest with its <c>LastPlayed</c> (Unix seconds) when given.</summary>
    private Func<SteamLibrary> SteamPlayed(params (string Id, string Dir, string Size, string? LastPlayed)[] games)
    {
        var root = Path.Combine(_t.Root, "Steam");
        var esc = root.Replace(@"\", @"\\");
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine(root, "steamapps", "libraryfolders.vdf")] =
                $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{esc}\" \"apps\" {{ {string.Join(" ", games.Select(g => $"\"{g.Id}\" \"1\""))} }} }} }}",
        };
        foreach (var (id, dir, size, played) in games)
            files[Path.Combine(root, "steamapps", $"appmanifest_{id}.acf")] =
                $"\"AppState\" {{ \"appid\" \"{id}\" \"installdir\" \"{dir}\" \"SizeOnDisk\" \"{size}\"" +
                (played is null ? "" : $" \"LastPlayed\" \"{played}\"") + " }";
        return () => new SteamLibrary(() => root, p => files.GetValueOrDefault(p), _ => DriveType.Fixed, _ => true);
    }

    [Fact]
    public void Catalog_SteamAppWithoutInstallLocation_UsesManifest()
    {
        // R6 Siege: Steam wrote no InstallLocation; its icon and uninstaller are Steam's own.
        var steamExe = Touch(@"Steam\steam.exe");
        var game = Dir(@"Steam\steamapps\common\" + R6Dir);
        var entry = SteamEntry(R6Id, "Tom Clancy's Rainbow Six Siege", null, steamExe);
        var steam = Steam((R6Id, R6Dir, (53 * Gb).ToString()));

        var app = Single(Make(new FakeInventory(entry), steam: steam));
        Assert.Equal(game, app.InstallFolder);
        Assert.Equal(53 * Gb, app.SizeBytes);
        Assert.Equal(SizeSource.Estimated, app.SizeSource);

        // Once the folder is in the scan tree, its measured size wins.
        var tree = new TreeBuilder();
        tree.Dir(game, 50 * Gb);
        var measured = Single(Make(new FakeInventory(entry), scan: tree.Scan(), steam: steam));
        Assert.Equal(50 * Gb, measured.SizeBytes);
        Assert.Equal(SizeSource.Measured, measured.SizeSource);
    }

    [Fact]
    public void Catalog_SteamAppWithInstallLocation_SizeFromManifestWhenNotInTree()
    {
        var steamExe = Touch(@"Steam\steam.exe");
        var game = Dir(@"Steam\steamapps\common\Counter-Strike Global Offensive");
        var entry = SteamEntry("730", "Counter-Strike 2", game, steamExe);

        var app = Single(Make(new FakeInventory(entry), steam: Steam(("730", "Counter-Strike Global Offensive", "79350000000"))));

        Assert.Equal(game, app.InstallFolder);
        Assert.Equal(79350000000L, app.SizeBytes);
        Assert.Equal(SizeSource.Estimated, app.SizeSource);
    }

    [Theory]
    [InlineData(false, "5")] // not in any library's manifest (R3): unknown
    [InlineData(true, "0")]  // a size of 0 is no size
    public void Catalog_SteamAppWithoutData_IsUnknownAndNeverSteamsFolder(bool inLibrary, string size)
    {
        var steamExe = Touch(@"Steam\steam.exe");
        Dir(@"Steam\steamapps\common\" + R6Dir);
        var entry = SteamEntry(R6Id, "Tom Clancy's Rainbow Six Siege", null, steamExe);
        var steam = inLibrary ? Steam((R6Id, R6Dir, size)) : Steam(("1", "Other", "5"));

        var app = Single(Make(new FakeInventory(entry), steam: steam));

        if (inLibrary) Assert.Equal(Path.Combine(_t.Root, @"Steam\steamapps\common", R6Dir), app.InstallFolder);
        else Assert.Null(app.InstallFolder);
        Assert.Null(app.SizeBytes);
        Assert.Equal(SizeSource.Unknown, app.SizeSource);
    }

    [Fact]
    public void Catalog_SteamGame_UsesLastPlayed()
    {
        // CS2: Steam starts cs2.exe itself, so UserAssist last saw it in 2024; the manifest knows the last session.
        var steamExe = Touch(@"Steam\steam.exe");
        var game = Dir(@"Steam\steamapps\common\Counter-Strike Global Offensive");
        var cs2 = Touch(@"Steam\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe");
        var entry = SteamEntry("730", "Counter-Strike 2", game, steamExe);
        var usage = Usage(new() { [cs2] = Utc(2024, 7, 28) });

        var app = Single(Make(new FakeInventory(entry), lastUsed: usage,
            steam: SteamPlayed(("730", "Counter-Strike Global Offensive", "79350000000", "1796196825"))));
        Assert.Equal(new DateTime(2026, 12, 2, 7, 33, 45, DateTimeKind.Utc), app.LastUsedUtc);

        // Without a LastPlayed the exe's own date stays.
        var unplayed = Single(Make(new FakeInventory(entry), lastUsed: usage,
            steam: Steam(("730", "Counter-Strike Global Offensive", "79350000000"))));
        Assert.Equal(Utc(2024, 7, 28), unplayed.LastUsedUtc);
    }

    [Fact]
    public void Catalog_SteamGameWithoutFolder_StillUsesLastPlayed()
    {
        // The game's folder is gone: no exes, but the manifest still knows the last session.
        var steamExe = Touch(@"Steam\steam.exe");
        var entry = SteamEntry(R6Id, "Tom Clancy's Rainbow Six Siege", null, steamExe);

        var app = Single(Make(new FakeInventory(entry), lastUsed: Usage([]),
            steam: SteamPlayed((R6Id, R6Dir, "5", "1796196825"))));

        Assert.Equal(new DateTime(2026, 12, 2, 7, 33, 45, DateTimeKind.Utc), app.LastUsedUtc);
    }

    [Fact]
    public void Catalog_StoreApp_UsesPackageFamilyAppId()
    {
        var calc = new StorePackageInfo("Microsoft.WindowsCalculator_11.0.0.0_x64__8wekyb3d8bbwe", "Microsoft.WindowsCalculator_8wekyb3d8bbwe",
            "Calculator", "Microsoft Corporation", "11.0.0.0", null, null);
        var usage = Usage([], new()
        {
            ["Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"] = Utc(2026, 12, 1),
            ["Microsoft.WindowsCalculatorBeta_8wekyb3d8bbwe!App"] = Utc(2026, 12, 2),
        });

        var app = Single(Make(new FakeInventory(), new FakeStore(calc), lastUsed: usage));

        Assert.Equal(Utc(2026, 12, 1), app.LastUsedUtc);
    }

    [Theory]
    [InlineData(2026, 11, 20, 2026, 1, 1)]  // the package's app id is newer
    [InlineData(2026, 1, 1, 2026, 11, 25)]  // the program's exe is newer
    public void Catalog_MergedRow_TakesNewestOfProgramAndItsPackage(int py, int pm, int pd, int ey, int em, int ed)
    {
        var folder = Dir(@"Program Files\Notepad++");
        var exe = Touch(@"Program Files\Notepad++\notepad++.exe");
        var classic = Entry("Notepad++ (64-bit x64)", folder);
        var pkg = new StorePackageInfo("NotepadPlusPlus_1.0.0.0_neutral__abc", "NotepadPlusPlus_abc", "Notepad++", "Pub", "1.0.0.0",
            null, null, IsDeveloperSigned: true);
        var usage = Usage(new() { [exe] = Utc(ey, em, ed) }, new() { ["NotepadPlusPlus_abc!NotepadPlusPlus"] = Utc(py, pm, pd) });

        var app = Single(Make(new FakeInventory(classic), new FakeStore(pkg), lastUsed: usage));

        Assert.Equal(["Notepad++"], app.AlsoRegisteredAs.Select(s => s.Name));
        var newest = Utc(py, pm, pd) > Utc(ey, em, ed) ? Utc(py, pm, pd) : Utc(ey, em, ed);
        Assert.Equal(newest, app.LastUsedUtc);
    }

    [Fact]
    public void Catalog_SteamLibraryThrows_RowStays()
    {
        var steamExe = Touch(@"Steam\steam.exe");
        var entry = SteamEntry(R6Id, "Tom Clancy's Rainbow Six Siege", null, steamExe);

        var app = Single(Make(new FakeInventory(entry), steam: () => throw new IOException("boom")));

        Assert.Null(app.InstallFolder);
        Assert.Equal(SizeSource.Unknown, app.SizeSource);
    }

    [Fact]
    public void Catalog_ClassicWithoutFolder_UsesDisplayIconFolder()
    {
        // Logitech G HUB: no InstallLocation, and the folder is not named after the product.
        var icon = Touch(@"Program Files\LGHUB\lghub.exe");
        var entry = Entry("Logitech G HUB", uninstall: "\"C:\\x\\unins.exe\"") with { DisplayIcon = icon + ",0" };
        var folder = Path.Combine(_t.Root, @"Program Files\LGHUB");
        var tree = new TreeBuilder();
        tree.Dir(folder, 600 * Mb);

        var app = Single(Make(new FakeInventory(entry), scan: tree.Scan()));

        Assert.Equal(folder, app.InstallFolder);
        Assert.True(app.InstallFolderGuessed);
        Assert.Equal(600 * Mb, app.SizeBytes);
        Assert.Equal(SizeSource.Measured, app.SizeSource);
    }

    [Fact]
    public void Catalog_OwnAndManifestFolders_AreNotGuessed()
    {
        var steamExe = Touch(@"Steam\steam.exe");
        Dir(@"Steam\steamapps\common\" + R6Dir);
        var apps = Make(new FakeInventory(Entry("Foo", Dir(@"Program Files\Foo")), SteamEntry(R6Id, "R6", null, steamExe)),
            steam: Steam((R6Id, R6Dir, "5"))).Refresh().Apps;

        Assert.All(apps, a => Assert.NotNull(a.InstallFolder));
        Assert.All(apps, a => Assert.False(a.InstallFolderGuessed));
    }

    [Fact]
    public void Catalog_ExeFolderInsideStorePackage_IsNotTaken()
    {
        // The classic entry's icon is a packaged exe: that folder is the Store package's.
        var install = Dir(@"WindowsApps\Fam.App_1.0_x64__abc");
        var icon = Touch(@"WindowsApps\Fam.App_1.0_x64__abc\app\fam.exe");
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam.App_abc", "Fam App", null, null, install, null);
        var entry = Entry("Fam Helper", uninstall: "\"C:\\x\\unins.exe\"") with { DisplayIcon = icon };

        var row = Assert.Single(Make(new FakeInventory(entry), new FakeStore(pkg)).Refresh().Apps, a => a.Kind == AppKind.Classic);

        Assert.Null(row.InstallFolder);
        Assert.False(row.InstallFolderGuessed);
    }

    [Fact]
    public async Task Catalog_PackageFolderUnderUnlistableParent_IsMeasured()
    {
        // R13: a standard user cannot list WindowsApps. Only the package folder itself is judged, never its parents.
        var windowsApps = Dir("WindowsApps");
        var install = Dir(@"WindowsApps\Microsoft.Paint_11.0_x64__8wekyb3d8bbwe");
        var pkg = new StorePackageInfo("Microsoft.Paint_11.0_x64__8wekyb3d8bbwe", "Microsoft.Paint_8wekyb3d8bbwe", "Paint", "Microsoft",
            "11.0.0.0", install, null);
        var sizes = new PackageSizes(Path.Combine(_t.Root, "paket-boyutlari.json"), _ => 420 * Mb);
        // Stub listing: the parent cannot be listed (counts as "may hold a marker"); the package folder holds none.
        var c = Make(new FakeInventory(), new FakeStore(pkg), sizes: sizes,
            holdsMarker: d => d.Equals(windowsApps, StringComparison.OrdinalIgnoreCase));

        c.Refresh();
        await sizes.Idle.WaitAsync(TimeSpan.FromSeconds(10));
        var paint = Single(c);

        Assert.Equal(420 * Mb, paint.SizeBytes);
        Assert.Equal(SizeSource.Measured, paint.SizeSource);
    }

    [Fact]
    public async Task Catalog_BroadPackageFolder_NotMeasured()
    {
        // A package registered from a project folder (a marker inside) or a folder that is gone cannot be judged.
        var project = Dir(@"src\MyApp\AppX");
        File.WriteAllText(Path.Combine(project, ".git"), "");
        var gone = Path.Combine(_t.Root, @"WindowsApps\Gone_1.0_x64__abc");
        var measured = new List<string>();
        var sizes = new PackageSizes(Path.Combine(_t.Root, "paket-boyutlari.json"), p => { lock (measured) measured.Add(p); return 5 * Mb; });
        var store = new FakeStore(new StorePackageInfo("MyApp_1.0_x64__abc", "MyApp_abc", "MyApp", null, null, project, null),
            new StorePackageInfo("Gone_1.0_x64__abc", "Gone_abc", "Gone", null, null, gone, null));
        var c = Make(new FakeInventory(), store, sizes: sizes);

        c.Refresh();
        await sizes.Idle.WaitAsync(TimeSpan.FromSeconds(10));
        var apps = c.Refresh().Apps;

        Assert.Empty(measured);
        Assert.All(apps, a => Assert.Null(a.SizeBytes));
        Assert.All(apps, a => Assert.Equal(SizeSource.Unknown, a.SizeSource));
    }

    [Fact]
    public void Catalog_ExeFolderOfAnotherProgram_IsNotTaken()
    {
        // A Chrome web app's uninstaller is chrome.exe: Chrome's folder is not the web app's.
        var chrome = Dir(@"Program Files\Google\Chrome\Application");
        var chromeExe = Touch(@"Program Files\Google\Chrome\Application\chrome.exe");
        var pwa = Entry("YouTube Music", uninstall: $"\"{chromeExe}\" --uninstall-app-id=abc");
        var tree = new TreeBuilder();
        tree.Dir(chrome, 900 * Mb);

        var apps = Make(new FakeInventory(Entry("Google Chrome", chrome), pwa), scan: tree.Scan()).Refresh().Apps;

        var row = Assert.Single(apps, a => a.Name == "YouTube Music");
        Assert.Null(row.InstallFolder);
        Assert.Equal(SizeSource.Unknown, row.SizeSource);
        Assert.Equal(2, apps.Count);
    }

    [Fact]
    public void Catalog_ExeFolderSharedByFolderlessPrograms_IsNotTaken()
    {
        var u = Touch(@"Program Files\Vendor\Uninstall\uninstall.exe");

        var apps = Make(new FakeInventory(Entry("Vendor Tool A", uninstall: $"\"{u}\" /a"), Entry("Vendor Tool B", uninstall: $"\"{u}\" /b")))
            .Refresh().Apps;

        Assert.Equal(2, apps.Count);
        Assert.All(apps, a => Assert.Null(a.InstallFolder));
    }

    [Fact]
    public async Task Catalog_UnmeasuredRow_IsUnknownNotZero()
    {
        var install = Dir(@"WindowsApps\Microsoft.Paint_11.0_x64__8wekyb3d8bbwe");
        var pkg = new StorePackageInfo("Microsoft.Paint_11.0_x64__8wekyb3d8bbwe", "Microsoft.Paint_8wekyb3d8bbwe", "Paint", "Microsoft",
            "11.0.0.0", install, null);
        var gate = new ManualResetEventSlim();
        var sizes = new PackageSizes(Path.Combine(_t.Root, "paket-boyutlari.json"), _ => { gate.Wait(TimeSpan.FromSeconds(10)); return 420 * Mb; });
        var c = Make(new FakeInventory(Entry("Folderless")), new FakeStore(pkg), sizes: sizes);

        // The first list does not wait for the measurement: both rows are unknown, never 0 B.
        var first = c.Refresh().Apps;
        Assert.All(first, a => Assert.Null(a.SizeBytes));
        Assert.All(first, a => Assert.Equal(SizeSource.Unknown, a.SizeSource));

        gate.Set();
        await sizes.Idle.WaitAsync(TimeSpan.FromSeconds(10));
        var paint = Assert.Single(c.Refresh().Apps, a => a.Kind == AppKind.Store);
        Assert.Equal(420 * Mb, paint.SizeBytes);
        Assert.Equal(SizeSource.Measured, paint.SizeSource);
    }

    [Fact]
    public void Catalog_StoreFolderInTree_NotMeasuredAgain()
    {
        var install = Dir(@"WindowsApps\Fam.App_1.0");
        var tree = new TreeBuilder();
        tree.Dir(install, 3 * Mb);
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam_abc", "Fam App", null, null, install, null);
        var sizes = new PackageSizes(Path.Combine(_t.Root, "paket-boyutlari.json"), _ => throw new InvalidOperationException("must not measure"));

        var app = Single(Make(new FakeInventory(), new FakeStore(pkg), tree.Scan(), sizes: sizes));

        Assert.Equal(3 * Mb, app.SizeBytes);
        Assert.True(sizes.Idle.IsCompleted);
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

    [Fact]
    public void Catalog_ElevatedUserScope_Blocked()
    {
        // F4: the elevated copy would run a per-user (HKCU, user-writable) uninstall command as administrator.
        BlockedReason? Of(UninstallEntry e, bool elevated, bool other = false) => Single(Make(new FakeInventory(e), elevated: elevated, other: other)).Blocked;

        Assert.Equal(BlockedReason.UserScopeElevated, Of(Entry("A"), elevated: true));
        Assert.Null(Of(Entry("A"), elevated: false));
        Assert.Null(Of(Entry("A", scope: InstallScope.Machine), elevated: true));
        // Stronger reasons first.
        Assert.Equal(BlockedReason.NoUninstaller, Of(Entry("A", uninstall: null), elevated: true));
        Assert.Equal(BlockedReason.OtherAccount, Of(Entry("A"), elevated: true, other: true));

        // A Store package runs no command from the registry: removing it stays allowed in the elevated copy.
        var pkg = new StorePackageInfo("Fam.App_1.0_x64__abc", "Fam_abc", "Fam App", null, null, null, null);
        Assert.Null(Single(Make(new FakeInventory(), new FakeStore(pkg), elevated: true)).Blocked);
    }

    private const string SelfKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + SelfIdentity.InnoUninstallKeyName;

    [Fact]
    public void Refresh_InnoSelfKey_BlockedSelfEvenFromOtherFolder()
    {
        var e = Entry("PC Cleaner", location: @"C:\Users\x\AppData\Local\Programs\PC Cleaner", keyPath: SelfKeyPath.ToLowerInvariant());
        Assert.Equal(BlockedReason.Self, Single(Make(new FakeInventory(e), selfFolder: Dir("other"))).Blocked);
    }

    // Task 8: the Program Files install writes the same key name under HKLM (64-bit view).
    [Fact]
    public void Refresh_InnoSelfKeyUnderHklm_BlockedSelf()
    {
        var e = Entry("PC Cleaner", location: @"C:\Program Files\PC Cleaner", scope: InstallScope.Machine) with
        {
            Key = new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64, SelfKeyPath),
        };
        Assert.Equal(BlockedReason.Self, Single(Make(new FakeInventory(e), elevated: true, selfFolder: Dir("other"))).Blocked);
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
        var folders = new InstallFolderResolver(new BroadLocations(env, new LiveMarkers(_t.Root, new BroadMarkerRoots(env))), File.Exists,
            new PersonalDataClassifier(env));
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
    public void Refresh_OtherAccount_NoLastUsedDates()
    {
        // R35: elevated as another administrator, the usage sources (UserAssist, shortcuts, Steam) are that account's.
        var steamExe = Touch(@"Steam\steam.exe");
        var calc = new StorePackageInfo("Microsoft.WindowsCalculator_11.0.0.0_x64__8wekyb3d8bbwe", "Microsoft.WindowsCalculator_8wekyb3d8bbwe",
            "Calculator", "Microsoft Corporation", "11.0.0.0", null, null);
        var calls = 0;
        var usage = Usage([], new() { ["Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"] = Utc(2026, 12, 1) });
        Func<LastUsedResolver> counted = () => { calls++; return usage(); };
        var entries = new FakeInventory(SteamEntry(R6Id, "Tom Clancy's Rainbow Six Siege", null, steamExe));
        var steam = SteamPlayed((R6Id, R6Dir, "5", "1796196825"));

        var mine = Make(entries, new FakeStore(calc), elevated: true, lastUsed: counted, steam: steam).Refresh().Apps;
        Assert.All(mine, a => Assert.NotNull(a.LastUsedUtc));
        Assert.Equal(1, calls);

        var other = Make(entries, new FakeStore(calc), elevated: true, other: true, lastUsed: counted, steam: steam).Refresh().Apps;
        Assert.Equal(2, other.Count);
        Assert.All(other, a => Assert.Null(a.LastUsedUtc));
        Assert.Equal(1, calls);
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

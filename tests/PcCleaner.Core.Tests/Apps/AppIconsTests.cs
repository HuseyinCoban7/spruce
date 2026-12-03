using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

internal static class IconTestApps
{
    public static AppRecord Classic(string id, string name, string? displayIcon, params string[] exes) => new(
        id, AppKind.Classic, name, null, null, InstallScope.User, null, SizeSource.Unknown, null, null, null, exes, null, false, null,
        new UninstallEntry(name, null, null, null, null, null, "x", false, null, displayIcon, false, InstallScope.User,
            new UninstallKeyRef(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\x\" + name)),
        null, []);

    public static AppRecord Store(string id, string name, string? location) => new(
        id, AppKind.Store, name, null, null, InstallScope.User, null, SizeSource.Unknown, null, null, location, [], null, false, null,
        null, new StorePackageInfo(name + "_1.0_x64__abc", name + "_abc", name, null, "1.0", location, null), []);
}

public class IconSourcesTests
{
    private static string Expand(string s) => s.Replace("%ProgramFiles%", @"C:\Program Files", StringComparison.OrdinalIgnoreCase);

    public static TheoryData<string?, string?, int> DisplayIcons => new()
    {
        { "\"C:\\P\\a.exe\",0", @"C:\P\a.exe", 0 },
        { "%ProgramFiles%\\a\\a.ico", @"C:\Program Files\a\a.ico", 0 },
        { "C:\\a.exe,-101", @"C:\a.exe", -101 },
        { "\"C:\\P\\b.dll,3\"", @"C:\P\b.dll", 3 },
        { "C:\\Windows\\System32\\MsiExec.exe", null, 0 },
        { "C:\\Windows\\System32\\msiexec.exe,0", null, 0 },
        { "a.exe", null, 0 },
        { "C:\\a.txt", null, 0 },
        { "", null, 0 },
        { "   ", null, 0 },
        { null, null, 0 },
    };

    [Theory]
    [MemberData(nameof(DisplayIcons))]
    public void ParseDisplayIcon_ParsesPathAndIndex(string? raw, string? path, int index)
    {
        var s = IconSources.ParseDisplayIcon(raw, Expand);
        if (path is null) { Assert.Null(s); return; }
        Assert.Equal(new IconSource(path, index, false), s);
    }

    [Fact]
    public void PickExe_SkipsUninstallersAndUpdaters()
    {
        Assert.Null(IconSources.PickExe("Acme Tool", [@"C:\A\unins000.exe", @"C:\A\Update.exe"]));
        Assert.Equal(@"C:\A\acmetool.exe", IconSources.PickExe("Acme Tool", [@"C:\A\crashpad.exe", @"C:\A\acmetool.exe"]));
        Assert.Null(IconSources.PickExe("Acme Tool", [@"C:\A\uninstall-acme.exe", @"C:\A\updater-acme.exe", @"C:\A\helper_tool.exe", @"C:\A\setup-acme.exe", @"C:\A\crash_acme.exe"]));
        Assert.Null(IconSources.PickExe("Acme Tool", [@"C:\A\other.exe"]));
        // Words shorter than three letters never match ("Go" would hit almost anything).
        Assert.Null(IconSources.PickExe("Go X", [@"C:\A\gopher.exe"]));
        Assert.Equal(@"C:\A\TOOL64.EXE", IconSources.PickExe("acme tool", [@"C:\A\TOOL64.EXE"]));
        Assert.Null(IconSources.PickExe("Acme Tool", []));
    }

    private const string Loc = @"C:\Program Files\WindowsApps\Acme_1.0_x64__abc";

    private static string Manifest(string? squareLogo, string? packageLogo) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                 xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
          <Properties><DisplayName>Acme</DisplayName>{(packageLogo is null ? "" : $"<Logo>{packageLogo}</Logo>")}</Properties>
          <Applications>
            <Application Id="App">
              {(squareLogo is null ? "" : $"""<uap:VisualElements DisplayName="Acme" Square150x150Logo="Assets\Med.png" Square44x44Logo="{squareLogo}" />""")}
            </Application>
            <Application Id="Second"><uap:VisualElements DisplayName="B" Square44x44Logo="Assets\Second.png" /></Application>
          </Applications>
        </Package>
        """;

    private static string? Pick(string? manifest, params string[] assetNames)
    {
        var files = assetNames.Select(n => Path.Combine(Loc, "Assets", n)).ToList();
        return IconSources.PickStoreLogo(Loc,
            p => p.Equals(Path.Combine(Loc, "AppxManifest.xml"), StringComparison.OrdinalIgnoreCase) ? manifest : null,
            d => d.Equals(Path.Combine(Loc, "Assets"), StringComparison.OrdinalIgnoreCase) ? files : []);
    }

    [Fact]
    public void PickStoreLogo_PrefersUnplatedTargetSize48()
    {
        var m = Manifest(@"Assets\Square44x44Logo.png", @"Assets\StoreLogo.png");
        Assert.Equal(Path.Combine(Loc, "Assets", "Square44x44Logo.targetsize-48_altform-unplated.png"), Pick(m,
            "Square44x44Logo.scale-200.png", "Square44x44Logo.targetsize-48.png", "Square44x44Logo.targetsize-48_altform-unplated.png",
            "Square44x44Logo.targetsize-32_altform-unplated.png", "Square44x44Logo.targetsize-48_contrast-black.png",
            "Square44x44Logo.png", "StoreLogo.scale-200.png", "Second.targetsize-48.png"));
        Assert.Equal(Path.Combine(Loc, "Assets", "Square44x44Logo.targetsize-48.png"), Pick(m,
            "Square44x44Logo.scale-200.png", "Square44x44Logo.targetsize-48.png", "Square44x44Logo.targetsize-32_altform-unplated.png"));
    }

    [Fact]
    public void PickStoreLogo_ClosestTargetSizeInRange()
    {
        var m = Manifest(@"Assets\Square44x44Logo.png", null);
        Assert.Equal(Path.Combine(Loc, "Assets", "Square44x44Logo.targetsize-32.png"), Pick(m,
            "Square44x44Logo.targetsize-32.png", "Square44x44Logo.targetsize-256.png"));
        Assert.Equal(Path.Combine(Loc, "Assets", "Square44x44Logo.targetsize-40_altform-unplated.png"), Pick(m,
            "Square44x44Logo.targetsize-40.png", "Square44x44Logo.targetsize-40_altform-unplated.png", "Square44x44Logo.targetsize-64.png",
            "Square44x44Logo.scale-400.png"));
        // No target size in range: the largest scale, then the plain file.
        Assert.Equal(Path.Combine(Loc, "Assets", "Square44x44Logo.scale-200.png"), Pick(m,
            "Square44x44Logo.targetsize-16.png", "Square44x44Logo.scale-100.png", "Square44x44Logo.scale-200.png", "Square44x44Logo.png"));
        Assert.Equal(Path.Combine(Loc, "Assets", "Square44x44Logo.png"), Pick(m, "Square44x44Logo.png", "Other.png"));
    }

    [Fact]
    public void PickStoreLogo_NoSquareLogo_UsesPackageLogoLargestScale()
    {
        var files = new[] { "StoreLogo.scale-100.png", "StoreLogo.scale-200.png", "StoreLogo.png" };
        var expected = Path.Combine(Loc, "Assets", "StoreLogo.scale-200.png");
        Assert.Equal(expected, Pick(Manifest(null, @"Assets\StoreLogo.png"), files));
        // A Square44x44Logo with no file on disk falls back to the package logo too.
        Assert.Equal(expected, Pick(Manifest(@"Assets\Missing.png", @"Assets\StoreLogo.png"), files));
    }

    [Fact]
    public void PickStoreLogo_NothingFound_ReturnsNull()
    {
        Assert.Null(Pick(null, "StoreLogo.png"));                                          // manifest unreadable
        Assert.Null(Pick("<not xml", "StoreLogo.png"));
        Assert.Null(Pick(Manifest(null, null), "StoreLogo.png"));
        Assert.Null(Pick(Manifest(@"Assets\Square44x44Logo.png", @"Assets\StoreLogo.png"), "Other.png"));
        Assert.Null(Pick(Manifest(@"..\..\evil.png", null), "evil.png"));                  // never outside the package
        Assert.Null(IconSources.PickStoreLogo(Loc, _ => throw new UnauthorizedAccessException(), _ => []));
    }

    [Fact]
    public void For_ClassicUsesDisplayIconThenExe_StoreUsesLogo()
    {
        static IEnumerable<string> NoFiles(string _) => [];
        Assert.Equal(new IconSource(@"C:\A\acme.exe", 2, false),
            IconSources.For(IconTestApps.Classic("a1-1", "Acme Tool", @"C:\A\acme.exe,2", @"C:\A\acmetool.exe"), Expand, _ => null, NoFiles));
        Assert.Equal(new IconSource(@"C:\A\acmetool.exe", 0, false),
            IconSources.For(IconTestApps.Classic("a1-1", "Acme Tool", @"C:\Windows\msiexec.exe", @"C:\A\acmetool.exe"), Expand, _ => null, NoFiles));
        Assert.Null(IconSources.For(IconTestApps.Classic("a1-1", "Acme Tool", null, @"C:\A\unins000.exe"), Expand, _ => null, NoFiles));

        var m = Manifest(@"Assets\Square44x44Logo.png", null);
        var logo = Path.Combine(Loc, "Assets", "Square44x44Logo.png");
        Assert.Equal(new IconSource(logo, 0, true), IconSources.For(IconTestApps.Store("a1-2", "Acme", Loc), Expand,
            p => p.EndsWith("AppxManifest.xml", StringComparison.OrdinalIgnoreCase) ? m : null, _ => [logo]));
        Assert.Null(IconSources.For(IconTestApps.Store("a1-2", "Acme", null), Expand, _ => m, _ => [logo]));
    }

    [Fact]
    public void IsReadableLocal_RejectsNonFixedAndUnc()
    {
        DriveType? Drive(string root) => root.ToUpperInvariant() switch
        {
            @"C:\" => DriveType.Fixed,
            @"Z:\" => DriveType.Network,
            @"E:\" => DriveType.Removable,
            _ => null,
        };
        Assert.False(IconSources.IsReadableLocal(@"\\srv\x\a.exe", Drive));
        Assert.False(IconSources.IsReadableLocal(@"\\?\C:\a.exe", Drive));
        Assert.False(IconSources.IsReadableLocal(@"Z:\a.exe", Drive));
        Assert.False(IconSources.IsReadableLocal(@"E:\a.exe", Drive));
        Assert.False(IconSources.IsReadableLocal(@"Q:\a.exe", Drive));
        Assert.False(IconSources.IsReadableLocal(@"C:a.exe", Drive));
        Assert.False(IconSources.IsReadableLocal(@"C:\a.exe", _ => throw new IOException("boom")));
        Assert.True(IconSources.IsReadableLocal(@"C:\a.exe", Drive));
        Assert.True(IconSources.IsReadableLocal(@"c:\P\a.exe", Drive));
    }
}

public class AppIconServiceTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Written = new(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    private readonly TempTree _tree = new();
    private readonly FakeExtractor _extractor = new();
    private readonly Dictionary<string, (long Length, DateTime LastWriteUtc)> _files = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _now = T0;
    private bool _elevated;
    private Func<string, string?> _readText = _ => null;
    private Func<string, IEnumerable<string>> _listFiles = _ => [];
    private readonly List<string> _touched = [];

    public void Dispose() => _tree.Dispose();

    private string CacheDir => Path.Combine(_tree.Root, "IkonOnbellegi");

    private AppIconService Service() => ServiceAt(CacheDir);

    private AppIconService ServiceAt(string? cacheDir) => new(cacheDir, _extractor, () => _elevated, () => _now,
        root => root.Equals(@"C:\", StringComparison.OrdinalIgnoreCase) ? DriveType.Fixed : DriveType.Removable,
        s => s, p => { _touched.Add(p); return _readText(p); }, d => { _touched.Add(d); return _listFiles(d); },
        p => _files.TryGetValue(p, out var i) ? i : null);

    private AppRecord App(string id = "a1-1", string exe = @"C:\P\acme.exe", long length = 1000)
    {
        _files[exe] = (length, Written);
        return IconTestApps.Classic(id, "Acme", exe + ",0");
    }

    private static string Key(string path, int index, DateTime lastWriteUtc) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant() + "|" + index + "|" + lastWriteUtc.Ticks))).ToLowerInvariant();

    private static string DataUri(byte[] png) => "data:image/png;base64," + Convert.ToBase64String(png);

    [Fact]
    public void Cache_HitDoesNotCallExtractor()
    {
        _extractor.Result = Png;
        var app = App();
        var first = Service().GetDataUris([app]);
        Assert.Equal(DataUri(Png), first["a1-1"]);
        Assert.Equal([(@"C:\P\acme.exe", 0, false, 64)], _extractor.Calls);
        Assert.True(File.Exists(Path.Combine(CacheDir, Key(@"C:\P\acme.exe", 0, Written) + ".png")));

        // Same instance and a fresh one (the other copy of the app) both read the cached file.
        Assert.Equal(DataUri(Png), Service().GetDataUris([app])["a1-1"]);
        var svc = Service();
        Assert.Equal(DataUri(Png), svc.GetDataUris([app])["a1-1"]);
        Assert.Equal(DataUri(Png), svc.GetDataUris([app with { Id = "a2-1" }])["a2-1"]);
        Assert.Single(_extractor.Calls);
    }

    [Fact]
    public void MissingDisplayIconFile_FallsBackToMatchingExe()
    {
        _extractor.Result = Png;
        _files[@"C:\P\acmetool.exe"] = (1000, Written);
        var app = IconTestApps.Classic("a1-1", "Acme Tool", @"C:\Old\gone.exe,0", @"C:\P\acmetool.exe");
        Assert.Equal(DataUri(Png), Service().GetDataUris([app])["a1-1"]);
        Assert.Equal([(@"C:\P\acmetool.exe", 0, false, 64)], _extractor.Calls);
    }

    [Fact]
    public void MissingDisplayIconFile_NoMatchingExe_NoIcon()
    {
        _extractor.Result = Png;
        var app = IconTestApps.Classic("a1-1", "Acme Tool", @"C:\Old\gone.exe,0", @"C:\P\unins000.exe");
        Assert.Empty(Service().GetDataUris([app]));
        Assert.Empty(_extractor.Calls);
    }

    [Fact]
    public void Unreadable_WritesNoneMarker_SkipsFor7Days_RetriesAfter()
    {
        _extractor.Result = null;
        var app = App();
        var svc = Service();
        Assert.Empty(svc.GetDataUris([app]));
        Assert.True(File.Exists(Path.Combine(CacheDir, Key(@"C:\P\acme.exe", 0, Written) + ".none")));
        Assert.Single(_extractor.Calls);

        _now = T0.AddDays(6);
        Assert.Empty(svc.GetDataUris([app]));
        Assert.Single(_extractor.Calls);

        _now = T0.AddDays(8);
        _extractor.Result = Png;
        Assert.Equal(DataUri(Png), svc.GetDataUris([app])["a1-1"]);
        Assert.Equal(2, _extractor.Calls.Count);
        Assert.False(File.Exists(Path.Combine(CacheDir, Key(@"C:\P\acme.exe", 0, Written) + ".none")));
    }

    [Fact]
    public void Elevated_IgnoresNoneMarker()
    {
        _extractor.Result = null;
        var app = App();
        Assert.Empty(Service().GetDataUris([app]));
        _elevated = true;
        _extractor.Result = Png;
        Assert.Equal(DataUri(Png), Service().GetDataUris([app])["a1-1"]);
        Assert.Equal(2, _extractor.Calls.Count);
    }

    [Fact]
    public void OldFiles_PrunedAfter90Days()
    {
        Directory.CreateDirectory(CacheDir);
        string Old(string name, int days)
        {
            var p = Path.Combine(CacheDir, name);
            File.WriteAllBytes(p, [1]);
            File.SetLastWriteTimeUtc(p, T0.AddDays(-days));
            return p;
        }
        var oldPng = Old("old.png", 91);
        var oldNone = Old("old.none", 120);
        var freshPng = Old("fresh.png", 89);
        var freshNone = Old("fresh.none", 3);
        var other = Old("notes.txt", 400);

        Service().GetDataUris([]);

        Assert.False(File.Exists(oldPng));
        Assert.False(File.Exists(oldNone));
        Assert.True(File.Exists(freshPng));
        Assert.True(File.Exists(freshNone));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void LargeImage_Skipped()
    {
        // Images are decoded whole into memory: over 64 MB they are never read.
        _extractor.Result = Png;
        var big = App("a1-1", @"C:\P\big.ico", 64L * 1024 * 1024 + 1);
        var limit = App("a1-2", @"C:\P\limit.ico", 64L * 1024 * 1024);
        var huge = App("a1-3", @"C:\P\huge.ico", 65L * 1024 * 1024);
        var result = Service().GetDataUris([big, limit, huge]);
        Assert.Equal(["a1-2"], result.Keys);
        Assert.Equal([(@"C:\P\limit.ico", 0, false, 64)], _extractor.Calls);
    }

    [Fact]
    public void LargePackageImage_Skipped()
    {
        const string manifest = """
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Applications><Application Id="App"><VisualElements Square44x44Logo="Assets\Logo.png" /></Application></Applications>
            </Package>
            """;
        _readText = p => p.EndsWith("AppxManifest.xml", StringComparison.OrdinalIgnoreCase) ? manifest : null;
        _listFiles = d => [Path.Combine(d, "Logo.targetsize-48.png")];
        var local = @"C:\Program Files\WindowsApps\Acme_1.0_x64__abc";
        _files[Path.Combine(local, "Assets", "Logo.targetsize-48.png")] = (65L * 1024 * 1024, Written);
        _extractor.Result = Png;

        Assert.Empty(Service().GetDataUris([IconTestApps.Store("a1-1", "Acme", local)]));
        Assert.Empty(_extractor.Calls);
    }

    [Fact]
    public void LargeExecutable_ReadWithoutSizeCap()
    {
        // Executables are mapped as data modules and only their icon resources are touched: no size cap.
        _extractor.Result = Png;
        var exe = App("a1-1", @"C:\P\electron.exe", 200L * 1024 * 1024);
        var dll = App("a1-2", @"C:\P\icons.DLL", 200L * 1024 * 1024);
        var result = Service().GetDataUris([exe, dll]);
        Assert.Equal(["a1-1", "a1-2"], result.Keys.Order());
        Assert.Equal([(@"C:\P\electron.exe", 0, false, 64), (@"C:\P\icons.DLL", 0, false, 64)], _extractor.Calls);
    }

    [Fact]
    public void MissingOrNonFixedSource_Skipped()
    {
        _extractor.Result = Png;
        var removable = App("a1-1", @"E:\P\acme.exe");
        var missing = IconTestApps.Classic("a1-2", "Acme", @"C:\P\gone.exe,0");
        var noIcon = IconTestApps.Classic("a1-3", "Acme", null);
        Assert.Empty(Service().GetDataUris([removable, missing, noIcon]));
        Assert.Empty(_extractor.Calls);
    }

    [Fact]
    public void ExtractorReturnsNull_NoException()
    {
        var bad = App("a1-1", @"C:\P\bad.exe");
        var throws = App("a1-2", @"C:\P\throws.exe");
        var good = App("a1-3", @"C:\P\good.exe");
        _extractor.ResultFor = p => p.Contains("bad") ? null : p.Contains("throws") ? throw new InvalidOperationException("boom") : Png;
        var result = Service().GetDataUris([bad, throws, good]);
        Assert.Equal(["a1-3"], result.Keys);
        Assert.Equal(DataUri(Png), result["a1-3"]);
    }

    [Fact]
    public void SourceChanged_NewKey()
    {
        _extractor.Result = Png;
        var app = App();
        var svc = Service();
        svc.GetDataUris([app]);
        var later = Written.AddDays(1);
        _files[@"C:\P\acme.exe"] = (1000, later);
        _extractor.Result = [9, 9, 9];
        Assert.Equal(DataUri([9, 9, 9]), svc.GetDataUris([app])["a1-1"]);
        Assert.Equal(2, _extractor.Calls.Count);
        Assert.True(File.Exists(Path.Combine(CacheDir, Key(@"C:\P\acme.exe", 0, Written) + ".png")));
        Assert.True(File.Exists(Path.Combine(CacheDir, Key(@"C:\P\acme.exe", 0, later) + ".png")));
    }

    [Fact]
    public void StoreApps_OnlyFixedLocalPackagesAreRead()
    {
        const string manifest = """
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Applications><Application Id="App"><VisualElements Square44x44Logo="Assets\Logo.png" /></Application></Applications>
            </Package>
            """;
        _readText = p => p.EndsWith("AppxManifest.xml", StringComparison.OrdinalIgnoreCase) ? manifest : null;
        _listFiles = d => [Path.Combine(d, "Logo.targetsize-48.png")];
        var local = @"C:\Program Files\WindowsApps\Acme_1.0_x64__abc";
        var logo = Path.Combine(local, "Assets", "Logo.targetsize-48.png");
        _files[logo] = (500, Written);
        _extractor.Result = Png;

        var result = Service().GetDataUris([
            IconTestApps.Store("a1-1", "Removable", @"E:\WindowsApps\Acme_1.0_x64__abc"),
            IconTestApps.Store("a1-2", "Unc", @"\\srv\pkg"),
            IconTestApps.Store("a1-3", "Device", @"\\?\C:\Program Files\WindowsApps\Acme_1.0_x64__abc"),
            IconTestApps.Store("a1-4", "Acme", local),
        ]);

        Assert.Equal(["a1-4"], result.Keys);
        Assert.All(_touched, p => Assert.StartsWith(local, p, StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(_touched);
        Assert.Equal([(logo, 0, true, 64)], _extractor.Calls);
    }

    [Fact]
    public void CacheHit_RefreshesLastWrite_SoInUseIconsAreKept()
    {
        _extractor.Result = Png;
        var app = App();
        var png = Path.Combine(CacheDir, Key(@"C:\P\acme.exe", 0, Written) + ".png");
        Service().GetDataUris([app]);
        Assert.Equal(T0, File.GetLastWriteTimeUtc(png));

        _now = T0.AddDays(80);
        Assert.Equal(DataUri(Png), Service().GetDataUris([app])["a1-1"]);
        Assert.Equal(_now, File.GetLastWriteTimeUtc(png));

        _now = T0.AddDays(100);
        Assert.Equal(DataUri(Png), Service().GetDataUris([app])["a1-1"]);
        Assert.True(File.Exists(png));
        Assert.Single(_extractor.Calls);
    }

    [Fact]
    public void LeftoverTempFiles_PrunedAfterOneDay()
    {
        Directory.CreateDirectory(CacheDir);
        string Temp(string name, TimeSpan age)
        {
            var p = Path.Combine(CacheDir, name);
            File.WriteAllBytes(p, [1]);
            File.SetLastWriteTimeUtc(p, T0 - age);
            return p;
        }
        var old = Temp("abc.png.0123.tmp", TimeSpan.FromDays(2));
        var fresh = Temp("def.png.4567.tmp", TimeSpan.FromHours(1));

        Service().GetDataUris([]);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }

    // F3 (PoC): the cache folder swapped for a junction into a privileged folder; nothing there may be deleted.
    [Fact]
    public void Prune_CacheFolderIsJunction_DeletesNothing()
    {
        var logo = _tree.File(@"privileged\logo.png", 1, T0.AddDays(-400));
        var setup = _tree.File(@"privileged\setup.tmp", 1, T0.AddDays(-400));
        _tree.Junction("IkonOnbellegi", "privileged");

        Service().GetDataUris([]);

        Assert.True(File.Exists(logo));
        Assert.True(File.Exists(setup));
    }

    [Fact]
    public void Prune_SkipsJunctionEntries()
    {
        var outside = _tree.File(@"elsewhere\old.png", 1, T0.AddDays(-400));
        var own = _tree.File(@"IkonOnbellegi\own.png", 1, T0.AddDays(-400));
        _tree.Junction(@"IkonOnbellegi\link.png", "elsewhere");

        Service().GetDataUris([]);

        Assert.False(File.Exists(own));
        Assert.True(File.Exists(outside));
        Assert.True(Directory.Exists(Path.Combine(CacheDir, "link.png")));
    }

    // The elevated copy does not trust the cache folder (spec §2.5 F3): icons are still read, nothing is kept or pruned.
    [Fact]
    public void NoCacheFolder_IconsStillShown_NothingWritten()
    {
        _extractor.Result = Png;
        var app = App();
        var svc = ServiceAt(null);

        Assert.Equal(DataUri(Png), svc.GetDataUris([app])["a1-1"]);
        _extractor.Result = null;
        Assert.Empty(svc.GetDataUris([app]));

        Assert.Equal(2, _extractor.Calls.Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_tree.Root));
    }

    private sealed class FakeExtractor : IIconExtractor
    {
        public byte[]? Result { get; set; }
        public Func<string, byte[]?>? ResultFor { get; set; }
        public List<(string Path, int Index, bool IsPackageImage, int Size)> Calls { get; } = [];

        public byte[]? ExtractPng(IconSource source, int size)
        {
            Calls.Add((source.Path, source.Index, source.IsPackageImage, size));
            return ResultFor is null ? Result : ResultFor(source.Path);
        }
    }
}

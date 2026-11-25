using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class StorePackageProgramsTests
{
    private const long MB = 1_048_576;
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Old = Now.AddDays(-400);

    [Fact]
    public void StorePackages_YieldFamilyNameAndItsUsefulParts()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "Packages", "Microsoft.WindowsTerminal_8wekyb3d8bbwe"));
        Directory.CreateDirectory(Path.Combine(t.Root, "Packages", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0"));
        Directory.CreateDirectory(Path.Combine(t.Root, "Packages", "Microsoft.Windows.Photos_8wekyb3d8bbwe"));
        Directory.CreateDirectory(Path.Combine(t.Root, "Packages", "A.Bc_x"));
        t.File(@"Packages\stray-file.txt", 1);

        var names = new StorePackagePrograms(Path.Combine(t.Root, "Packages")).List().Select(p => p.DisplayName).ToList();

        Assert.Contains("Microsoft.WindowsTerminal", names);
        Assert.Contains("WindowsTerminal", names);
        Assert.Contains("SpotifyAB.SpotifyMusic", names);
        Assert.Contains("SpotifyAB", names);
        Assert.Contains("SpotifyMusic", names);
        Assert.Contains("Microsoft.Windows.Photos", names);
        Assert.Contains("Photos", names);
        Assert.Contains("A.Bc", names);                       // the family name itself is always kept
        Assert.DoesNotContain("Microsoft", names);            // generic as a standalone name
        Assert.DoesNotContain("Windows", names);
        Assert.DoesNotContain("Bc", names);                   // shorter than 4 characters
        Assert.DoesNotContain("stray-file.txt", names);       // folders only
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(new StorePackagePrograms(Path.Combine(t.Root, "Packages")).List(), p =>
        {
            Assert.Null(p.Publisher);
            Assert.Null(p.InstallLocation);
        });
    }

    [Fact]
    public void StorePackages_MissingOrBadFolder_IsEmptyAndNeverThrows()
    {
        using var t = new TempTree();
        Assert.Empty(new StorePackagePrograms(Path.Combine(t.Root, "Missing")).List());
        Assert.Empty(new StorePackagePrograms(@"relative\Packages").List());
        Assert.Empty(new StorePackagePrograms("").List());
    }

    [Fact]
    public void StorePackages_DoNotEnterReparsePoints()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "target", "Inner.Package_abc"));
        Directory.CreateDirectory(Path.Combine(t.Root, "Packages"));
        t.Junction(@"Packages\Linked.Package_xyz", "target");

        var names = new StorePackagePrograms(Path.Combine(t.Root, "Packages")).List().Select(p => p.DisplayName).ToList();

        Assert.Contains("Linked.Package", names);              // its own name still counts (safe direction)
        Assert.DoesNotContain("Inner.Package", names);         // never entered
    }

    [Fact]
    public void Leftover_StoreAppDataFolder_IsNotSuggested()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "Packages", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0"));
        var inv = new CompositeInstalledPrograms(
            new FakeInstalledPrograms(new InstalledProgram("Qwxyz", null, null)),
            new StorePackagePrograms(Path.Combine(t.Root, "Packages")));
        var env = new FakeEnvironmentInfo();
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "pcc-test-" + Guid.NewGuid().ToString("N") + ".json"));
        var detector = new LeftoverDetector(env, new ProtectionService(env, store), inv);

        var b = new TreeBuilder();
        b.Dir(@"C:\Users\u\AppData\Roaming\Spotify", 50 * MB, Old);
        b.Dir(@"C:\Users\u\AppData\Roaming\Postman", 50 * MB, Old);

        Assert.Equal("Postman", Assert.Single(detector.Find(b.Scan(), Now)).Name);
    }
}

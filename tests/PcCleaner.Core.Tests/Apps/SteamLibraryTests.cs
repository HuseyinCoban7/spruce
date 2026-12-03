using Microsoft.Win32;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public sealed class SteamLibraryTests
{
    private const string Root = @"C:\Steam";

    private const string LibraryFolders = """
        "libraryfolders"
        {
        	"0"
        	{
        		"path"		"C:\\Steam"
        		"label"		""
        		"apps"
        		{
        			"730"		"79350000000"
        		}
        	}
        	"1"
        	{
        		"path"		"D:\\SteamLibrary"
        		"apps"
        		{
        			"578080"		"1"
        		}
        	}
        }
        """;

    private static string Manifest(string id, string dir, string size, string lastPlayed) => $$"""
        "AppState"
        {
        	"appid"		"{{id}}"
        	"name"		"Some Game"
        	"installdir"		"{{dir}}"
        	"LastPlayed"		"{{lastPlayed}}"
        	"SizeOnDisk"		"{{size}}"
        	"InstalledDepots"
        	{
        		"732"
        		{
        			"size"		"8"
        		}
        	}
        }
        """;

    private static SteamLibrary Make(Dictionary<string, string> files,
        Func<string, DriveType?>? drive = null, string? root = Root) =>
        new(() => root, p => files.GetValueOrDefault(p), drive ?? (_ => DriveType.Fixed), _ => true);

    private static Dictionary<string, string> Files() => new()
    {
        [@"C:\Steam\steamapps\libraryfolders.vdf"] = LibraryFolders,
        [@"C:\Steam\steamapps\appmanifest_730.acf"] = Manifest("730", "Counter-Strike Global Offensive", "79350000000", "1796196825"),
        [@"D:\SteamLibrary\steamapps\appmanifest_578080.acf"] = Manifest("578080", "PUBG", "5", "0"),
    };

    [Fact]
    public void Parse_LibraryFolders_ReadsAllPaths()
    {
        var root = Vdf.Parse(LibraryFolders);
        var libs = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object>>(root["LIBRARYFOLDERS"]);
        var paths = libs.Values.Cast<IReadOnlyDictionary<string, object>>().Select(l => (string)l["path"]).ToList();
        Assert.Equal([@"C:\Steam", @"D:\SteamLibrary"], paths);
    }

    [Fact]
    public void Parse_AppManifest_ReadsInstallDirSizeLastPlayed()
    {
        var app = Make(Files()).Apps()["730"];
        Assert.Equal(@"C:\Steam\steamapps\common\Counter-Strike Global Offensive", app.InstallFolder);
        Assert.Equal(79350000000L, app.SizeOnDisk);
        Assert.Equal(new DateTime(2026, 12, 2, 7, 33, 45, DateTimeKind.Utc), app.LastPlayedUtc);
    }

    [Theory]
    [InlineData("\"a\"\n{\n\"b\" \"c\"")]
    [InlineData("\"a\" \"b")]
    [InlineData("garbage")]
    [InlineData("}")]
    [InlineData("\"a\"")]
    public void Parse_CorruptVdf_ReturnsEmpty(string text) => Assert.Empty(Vdf.Parse(text));

    [Fact]
    public void Libraries_NonFixedDrive_Skipped()
    {
        var apps = Make(Files(), p => p.StartsWith('D') ? DriveType.Removable : DriveType.Fixed).Apps();
        Assert.Equal(["730"], apps.Keys);
    }

    [Fact]
    public void LastPlayedZero_IsNull() => Assert.Null(Make(Files()).Apps()["578080"].LastPlayedUtc);

    [Fact]
    public void SteamAppIdOf_ParsesKeyName()
    {
        static UninstallKeyRef Key(string n) => new(RegistryHive.LocalMachine, RegistryView.Registry32,
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + n);
        Assert.Equal("730", SteamLibrary.SteamAppIdOf(Key("Steam App 730")));
        Assert.Null(SteamLibrary.SteamAppIdOf(Key("{8A69D345-D564-463C-AFF1-A69D9E530F96}")));
        Assert.Null(SteamLibrary.SteamAppIdOf(Key("Steam App x")));
    }

    [Fact]
    public void Apps_MissingRootOrFiles_Empty()
    {
        Assert.Empty(Make(Files(), root: null).Apps());
        Assert.Empty(Make([]).Apps());
    }

    [Fact]
    public void Apps_InstallDirTraversal_Rejected()
    {
        var f = Files();
        f[@"C:\Steam\steamapps\appmanifest_730.acf"] = Manifest("730", @"..\\..\\Windows", "1", "1");
        Assert.DoesNotContain("730", Make(f).Apps().Keys);
    }

    [Fact]
    public void Apps_IsComputedOnce()
    {
        var reads = 0;
        var f = Files();
        var lib = new SteamLibrary(() => Root, p => { reads++; return f.GetValueOrDefault(p); }, _ => DriveType.Fixed, _ => true);
        lib.Apps(); var after = reads; lib.Apps();
        Assert.Equal(after, reads);
    }

    [Fact]
    public void Parse_DeepNesting_ReturnsEmptyWithoutCrash() =>
        Assert.Empty(Vdf.Parse(string.Concat(Enumerable.Repeat("\"a\"{", 100_000))));

    [Fact]
    public void Parse_EscapedQuoteAndBackslash_Unescaped()
    {
        var v = Vdf.Parse("\"k\" \"a\\\\b\\\"c\"");
        Assert.Equal("a\\b\"c", v["k"]);
    }

    [Fact]
    public void Apps_AppIdMismatch_Skipped()
    {
        var f = Files();
        f[@"C:\Steam\steamapps\appmanifest_730.acf"] = Manifest("999", "X", "1", "1");
        Assert.DoesNotContain("730", Make(f).Apps().Keys);
    }

    [Fact]
    public void Apps_DirExistsFalse_Skipped()
    {
        var f = Files();
        var lib = new SteamLibrary(() => Root, p => f.GetValueOrDefault(p), _ => DriveType.Fixed, p => !p.StartsWith('D'));
        Assert.Equal(["730"], lib.Apps().Keys);
    }

    [Fact]
    public void Apps_ThrowingLibrary_DoesNotDropOthers()
    {
        var f = Files();
        var lib = new SteamLibrary(() => Root, p => f.GetValueOrDefault(p),
            p => p.StartsWith('C') ? throw new InvalidOperationException() : DriveType.Fixed, _ => true);
        Assert.Equal(["578080"], lib.Apps().Keys);
    }

    [Fact]
    public void Apps_ThrowingReader_NotCached()
    {
        var lib = new SteamLibrary(() => throw new InvalidOperationException(), _ => null, _ => null, _ => true);
        Assert.Empty(lib.Apps());
        Assert.Empty(lib.Apps());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("")]
    public void Apps_BadSizeOnDisk_IsNull(string size)
    {
        var f = Files();
        f[@"C:\Steam\steamapps\appmanifest_730.acf"] = Manifest("730", "G", size, "1");
        Assert.Null(Make(f).Apps()["730"].SizeOnDisk);
    }

    [Theory]
    [InlineData("Game.")]
    [InlineData("Game ")]
    [InlineData("...")]
    [InlineData(" . ")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("com1.txt")]
    [InlineData("LPT9")]
    [InlineData("a:b")]
    public void Apps_UnsafeInstallDir_Rejected(string dir)
    {
        var f = Files();
        f[@"C:\Steam\steamapps\appmanifest_730.acf"] = Manifest("730", dir, "1", "1");
        Assert.DoesNotContain("730", Make(f).Apps().Keys);
    }
}

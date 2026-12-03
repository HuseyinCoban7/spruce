using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Tests.Apps;

/// <summary>Groups modelled on real duplicates (EA FC via Steam + EA, Notepad++ / WinRAR / VS Code / Edge identity packages).</summary>
public class AppMergerTests
{
    private const long Gb = 1024L * 1024 * 1024;
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Wow = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string FcFolder = @"C:\Games\Steam\steamapps\common\EA SPORTS FC 27";

    private static readonly Func<string, bool> NeverBroad = _ => false;

    private static AppRecord Classic(string name, string? folder, string? uninstall = "\"C:\\x\\unins.exe\"", string? key = null,
        string? publisher = "Pub", string? version = null, bool msi = false, bool noRemove = false, long? size = null,
        SizeSource source = SizeSource.Unknown, DateTime? lastUsed = null, BlockedReason? blocked = null,
        RegistryHive hive = RegistryHive.LocalMachine, string root = Uninstall)
    {
        var entry = new UninstallEntry(name, publisher, version, folder, null, null, uninstall, msi, null, null, noRemove,
            hive == RegistryHive.CurrentUser ? InstallScope.User : InstallScope.Machine,
            new UninstallKeyRef(hive, RegistryView.Registry64, root + "\\" + (key ?? name)));
        return new AppRecord("", AppKind.Classic, name, publisher, version, entry.Scope, size, source, null, lastUsed, folder, [],
            null, false, blocked, entry, null, []);
    }

    private static AppRecord Store(string name, string family, string? publisher, bool developer = true, long? size = 8192,
        DateTime? lastUsed = null, string? location = null, string? external = null)
    {
        var folder = location ?? @"C:\Program Files\WindowsApps\" + family.Replace("_", "_1.0.0.0_neutral__");
        var pkg = new StorePackageInfo(family.Replace("_", "_1.0.0.0_neutral__"), family, name, publisher, "1.0.0.0", folder, null, developer,
            external);
        return new AppRecord("", AppKind.Store, name, publisher, "1.0.0.0", InstallScope.User, size,
            size is null ? SizeSource.Unknown : SizeSource.Measured, null, lastUsed, folder, [], null, false, null, null, pkg, []);
    }

    private static IReadOnlyList<AppRecord> Merge(params AppRecord[] records) => AppMerger.Merge(records, NeverBroad);

    // ---------------- Rule A: classic + classic, same folder ----------------

    [Fact]
    public void Merge_SameFolderClassics_OneRowKeeperHasUninstaller()
    {
        // The EA installer's key (no uninstaller) comes first in the inventory; Steam's key can uninstall.
        var ea = Classic("FC 27", FcFolder, uninstall: null, key: "{B736B172-0000-0000-0000-000000000001}",
            publisher: "Electronic Arts, Inc.", root: Wow);
        var steam = Classic("EA SPORTS FC™ 27", FcFolder, uninstall: "\"C:\\Games\\Steam\\steam.exe\" steam://uninstall/4080220",
            key: "Steam App 4080220", publisher: "EA CANADA");

        var row = Assert.Single(Merge(ea, steam));

        Assert.Equal("EA SPORTS FC™ 27", row.Name);
        Assert.Same(steam.Entry, row.Entry);
        var sibling = Assert.Single(row.AlsoRegisteredAs);
        Assert.Equal(new SiblingInfo("FC 27", AppKind.Classic, ea.Entry!.Key, null), sibling);
    }

    [Fact]
    public void Merge_SameFolderNoUninstaller_SteamKeyThenMsiThenFirst()
    {
        var plain = Classic("Game", FcFolder, uninstall: null, key: "Game");
        var msi = Classic("Game (MSI)", FcFolder, uninstall: null, key: "{11111111-0000-0000-0000-000000000001}", msi: true);
        var steam = Classic("Game Steam", FcFolder, uninstall: null, key: "Steam App 42");

        Assert.Equal("Game Steam", Assert.Single(Merge(plain, msi, steam)).Name);
        Assert.Equal("Game (MSI)", Assert.Single(Merge(plain, msi)).Name);
        Assert.Equal("Game", Assert.Single(Merge(plain, Classic("Game 2", FcFolder, uninstall: null, key: "Game 2"))).Name);
    }

    [Fact]
    public void Merge_NoRemoveIsNotAnUninstaller()
    {
        var blocked = Classic("Tool A", @"C:\Tools\T", noRemove: true, key: "A");
        var usable = Classic("Tool B", @"C:\Tools\T", key: "B");

        Assert.Equal("Tool B", Assert.Single(Merge(blocked, usable)).Name);
    }

    [Fact]
    public void Merge_KeeperKeepsItsOwnBlocked_ProtectionNeverDropped()
    {
        var devTool = new AppProtection(ProtectionReason.DevTool, "Dev tool", []);
        var protectedSibling = Classic("Sib", FcFolder, uninstall: null, key: "Sib", blocked: BlockedReason.NoUninstaller)
            with { Protection = devTool };
        var keeper = Classic("Keep", FcFolder, key: "Keep", blocked: BlockedReason.NeedsAdmin);

        var row = Assert.Single(Merge(protectedSibling, keeper));

        Assert.Equal(BlockedReason.NeedsAdmin, row.Blocked);
        Assert.Equal(devTool, row.Protection); // the keeper has none: the sibling's is kept
    }

    [Fact]
    public void Merge_KeeperProtectionWinsOverSiblings()
    {
        var keeperRule = new AppProtection(ProtectionReason.EnvironmentVariable, "PATH", ["PATH"]);
        var first = Classic("A", FcFolder, uninstall: null, key: "A") with { Protection = new AppProtection(ProtectionReason.DevTool, "Dev tool", []) };
        var keeper = Classic("Keep", FcFolder, key: "Keep") with { Protection = keeperRule };

        Assert.Equal(keeperRule, Assert.Single(Merge(first, keeper)).Protection);
    }

    [Fact]
    public void Merge_FolderComparedNormalized()
    {
        var a = Classic("A", @"C:\Apps\Foo\", key: "A");
        var b = Classic("B", @"c:\apps\FOO", uninstall: null, key: "B");

        Assert.Single(Merge(a, b));
    }

    [Fact]
    public void Merge_BroadFolder_NotMerged()
    {
        var a = Classic("Tool A", @"C:\Program Files", key: "A");
        var b = Classic("Tool B", @"C:\Program Files", uninstall: null, key: "B");

        var rows = AppMerger.Merge([a, b], p => p.TrimEnd('\\').Equals(@"C:\Program Files", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Empty(r.AlsoRegisteredAs));
    }

    [Fact]
    public void Merge_NoFolder_NotMerged()
    {
        var rows = Merge(Classic("Same", null, key: "A"), Classic("Same", null, key: "B"));

        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void Merge_DifferentBitnessOrVersion_NotMerged()
    {
        // Same (synthetic) folder: bitness and version still keep them apart.
        const string shared = @"C:\Redist\VC";
        var x86 = Classic("Microsoft Visual C++ 2015-2022 Redistributable (x86) - 14.40.33810", shared, key: "x86",
            publisher: "Microsoft Corporation", version: "14.40.33810.0");
        var x64 = Classic("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.40.33810", shared, key: "x64",
            publisher: "Microsoft Corporation", version: "14.40.33810.0");
        var old2012 = Classic("Microsoft Visual C++ 2012 Redistributable (x86) - 11.0.51106", shared, key: "2012a",
            publisher: "Microsoft Corporation", version: "11.0.51106.1");
        var new2012 = Classic("Microsoft Visual C++ 2012 Redistributable (x86) - 11.0.61030", shared, key: "2012b",
            publisher: "Microsoft Corporation", version: "11.0.61030.0");
        Assert.Equal(4, Merge(x86, x64, old2012, new2012).Count);

        var py312 = Classic("Python 3.12.6 (64-bit)", @"C:\Users\u\AppData\Local\Programs\Python\Python312", key: "py312",
            publisher: "Python Software Foundation", version: "3.12.6150.0", hive: RegistryHive.CurrentUser);
        var py313 = Classic("Python 3.13.5 (64-bit)", @"C:\Users\u\AppData\Local\Programs\Python\Python313", key: "py313",
            publisher: "Python Software Foundation", version: "3.13.5150.0", hive: RegistryHive.CurrentUser);
        Assert.Equal(2, Merge(py312, py313).Count);
    }

    [Fact]
    public void Merge_SelfNeverMerges()
    {
        var self = Classic("PC Cleaner", @"C:\Apps\PCCleaner", key: "{AppId}_is1", blocked: BlockedReason.Self);
        var other = Classic("Other", @"C:\Apps\PCCleaner", uninstall: null, key: "Other");

        Assert.Equal(2, Merge(self, other).Count);
    }

    // ---------------- Rule B: classic + Developer-signed Store package ----------------

    [Fact]
    public void Merge_DeveloperStorePackage_JoinsClassic()
    {
        var classic = Classic("Notepad++ (64-bit x64)", @"C:\Program Files\Notepad++", key: "Notepad++", publisher: "Notepad++",
            version: "8.8.2", size: 18 * 1024 * 1024, source: SizeSource.Measured);
        var store = Store("Notepad++", "NotepadPlusPlus_7njy0v32s6xk6", "Notepad++");

        var row = Assert.Single(Merge(store, classic));

        Assert.Equal(AppKind.Classic, row.Kind);
        Assert.Same(classic.Entry, row.Entry);
        Assert.Null(row.Package);
        Assert.Equal(18 * 1024 * 1024, row.SizeBytes);
        Assert.Equal(new SiblingInfo("Notepad++", AppKind.Store, null, "NotepadPlusPlus_7njy0v32s6xk6"), Assert.Single(row.AlsoRegisteredAs));
    }

    [Theory]
    [InlineData("Notepad++ (64-bit x64)", "Notepad++ Team", "Notepad++", "Notepad++")]
    [InlineData("WinRAR 7.01 (64 bit)", "win.rar GmbH", "WinRAR", "win.rar GmbH")]
    [InlineData("Microsoft Visual Studio Code (User)", "Microsoft Corporation", "Visual Studio Code", "Microsoft Corporation")]
    [InlineData("Microsoft Edge", "Microsoft Corporation", "Microsoft Edge", "Microsoft Corporation")]
    [InlineData("Copilot", "Microsoft Corporation", "Copilot", "Microsoft Corporation")]
    public void Merge_DeveloperStorePackage_RealNamesJoin(string classicName, string classicPub, string storeName, string storePub)
    {
        // Exact name matches: no folder link (the package sits under WindowsApps, outside the program's folder) is needed.
        var classic = Classic(classicName, @"C:\Apps\" + storeName, key: classicName, publisher: classicPub);
        var store = Store(storeName, "Pkg_abc", storePub);

        Assert.Single(Merge(classic, store));
    }

    [Fact]
    public void Merge_NonDeveloperStorePackage_NotMerged()
    {
        var classic = Classic("WhatsApp", @"C:\Apps\WhatsApp", key: "WhatsApp", publisher: "WhatsApp Inc.");
        var store = Store("WhatsApp", "WhatsApp_abc", "WhatsApp Inc.", developer: false);

        var rows = Merge(classic, store);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Empty(r.AlsoRegisteredAs));
    }

    [Fact]
    public void Merge_DeveloperStorePackage_OtherPublisherOrProduct_NotMerged()
    {
        var edge = Classic("Microsoft Edge", @"C:\Apps\Edge", key: "Edge", publisher: "Microsoft Corporation");

        Assert.Equal(2, Merge(edge, Store("Microsoft Edge", "Edge_abc", "Someone Else")).Count);
        Assert.Equal(2, Merge(edge, Store("Game Bar için Microsoft Edge", "GameAssist_abc", "Microsoft Corporation")).Count);
    }

    [Fact]
    public void Merge_DeveloperStorePackage_LongerThanClassicName_NotMerged()
    {
        // The Store name may only be the shorter one: a longer package name is another product of the same publisher.
        var edge = Classic("Microsoft Edge", @"C:\Apps\Edge", key: "Edge", publisher: "Microsoft Corporation");
        Assert.Equal(2, Merge(edge, Store("Microsoft Edge Game Assist", "Microsoft.Edge.GameAssist_abc", "Microsoft Corporation")).Count);

        var python = Classic("Python 3.13.5 (64-bit)", @"C:\Users\u\AppData\Local\Programs\Python\Python313", key: "py313",
            publisher: "Python Software Foundation", version: "3.13.5150.0", hive: RegistryHive.CurrentUser);
        Assert.Equal(2, Merge(python, Store("Python Install Manager", "PythonSoftwareFoundation.PythonManager_abc",
            "Python Software Foundation")).Count);
    }

    [Fact]
    public void Merge_DeveloperStorePackage_DifferentNameVersionOrBitness_NotMerged()
    {
        var python = Classic("Python 3.13.5 (64-bit)", @"C:\Users\u\AppData\Local\Programs\Python\Python313", key: "py313",
            publisher: "Python Software Foundation", version: "3.13.5150.0", hive: RegistryHive.CurrentUser);
        Assert.Equal(2, Merge(python, Store("Python 3.12", "PythonSoftwareFoundation.Python.3.12_abc", "Python Software Foundation")).Count);

        var tool = Classic("Tool (x86)", @"C:\Apps\Tool", key: "Tool", publisher: "Pub");
        Assert.Equal(2, Merge(tool, Store("Tool (x64)", "Tool_abc", "Pub")).Count);
    }

    [Fact]
    public void Merge_DeveloperStorePackage_PrefixWithoutFolderLink_NotMerged()
    {
        // Real case: the Teams package must keep its own row (uninstaller, size), not vanish into the Office add-in.
        var addIn = Classic("Microsoft Teams Meeting Add-in for Microsoft Office", @"C:\Users\u\AppData\Local\Microsoft\TeamsMeetingAdd-in\1.0",
            key: "{A7AB73A3-0000-0000-0000-000000000001}", publisher: "Microsoft", msi: true);
        var teams = Store("Microsoft Teams", "MSTeams_8wekyb3d8bbwe", "Microsoft");

        var rows = Merge(addIn, teams);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Empty(r.AlsoRegisteredAs));

        // No known folder on the classic side: no link either.
        Assert.Equal(2, Merge(Classic("Contoso Editor Pro", null, key: "c", publisher: "Contoso"),
            Store("Contoso Editor", "Contoso.Editor_abc", "Contoso", external: @"C:\Apps\Contoso")).Count);
    }

    [Fact]
    public void Merge_DeveloperStorePackage_PrefixWithFolderLink_Merges()
    {
        var classic = Classic("Contoso Editor Pro", @"C:\Apps\Contoso", key: "c", publisher: "Contoso");

        // A sparse package whose external location is the program's folder (or inside it)...
        Assert.Single(Merge(classic, Store("Contoso Editor", "Contoso.Editor_abc", "Contoso", external: @"C:\Apps\Contoso")));
        Assert.Single(Merge(classic, Store("Contoso Editor", "Contoso.Editor_abc", "Contoso", external: @"c:\apps\contoso\Identity\")));
        // ...or a package installed inside it.
        Assert.Single(Merge(classic, Store("Contoso Editor", "Contoso.Editor_abc", "Contoso", location: @"C:\Apps\Contoso\Pkg")));
        // A sibling folder with the same prefix is not inside.
        Assert.Equal(2, Merge(classic, Store("Contoso Editor", "Contoso.Editor_abc", "Contoso", external: @"C:\Apps\ContosoOld")).Count);
    }

    [Fact]
    public void Merge_DeveloperStorePackage_PrefixLink_BroadClassicFolderDoesNotCount()
    {
        var classic = Classic("Contoso Editor Pro", @"C:\Program Files", key: "c", publisher: "Contoso");
        var store = Store("Contoso Editor", "Contoso.Editor_abc", "Contoso", external: @"C:\Program Files\Contoso");

        Assert.Equal(2, AppMerger.Merge([classic, store], p => p.TrimEnd('\\').Equals(@"C:\Program Files", StringComparison.OrdinalIgnoreCase)).Count);
    }

    [Fact]
    public void Merge_DeveloperStorePackage_PrefersExactNameOverPrefix()
    {
        var webView = Classic("Microsoft Edge WebView2 Runtime", @"C:\Apps\WebView2", key: "WebView2", publisher: "Microsoft Corporation");
        var edge = Classic("Microsoft Edge", @"C:\Apps\Edge", key: "Edge", publisher: "Microsoft Corporation");
        var store = Store("Microsoft Edge", "Edge_abc", "Microsoft Corporation");

        var rows = Merge(webView, edge, store);

        Assert.Equal(2, rows.Count);
        Assert.Single(rows.Single(r => r.Name == "Microsoft Edge").AlsoRegisteredAs);
        Assert.Empty(rows.Single(r => r.Name == "Microsoft Edge WebView2 Runtime").AlsoRegisteredAs);
    }

    [Fact]
    public void Merge_TakesNewestLastUsed()
    {
        var older = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var newer = new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc);
        var classic = Classic("Visual Studio Code", @"C:\Apps\Code", key: "Code", publisher: "Microsoft Corporation", lastUsed: older);
        var store = Store("Visual Studio Code", "Code_abc", "Microsoft Corporation", lastUsed: newer);

        Assert.Equal(newer, Assert.Single(Merge(classic, store)).LastUsedUtc);
    }

    // ---------------- size ----------------

    [Fact]
    public void Merge_SizeNotSummed()
    {
        var ea = Classic("FC 27", FcFolder, uninstall: null, key: "ea", size: 72 * Gb, source: SizeSource.Measured);
        var steam = Classic("EA SPORTS FC 27", FcFolder, key: "Steam App 4080220", size: 72 * Gb, source: SizeSource.Measured);

        var row = Assert.Single(Merge(ea, steam));

        Assert.Equal(72 * Gb, row.SizeBytes);
        Assert.Equal(SizeSource.Measured, row.SizeSource);
    }

    [Fact]
    public void Merge_KeeperWithoutSize_TakesMeasuredClassicSibling()
    {
        var sibling = Classic("Sib", FcFolder, uninstall: null, key: "sib", size: 5 * Gb, source: SizeSource.Measured);
        var keeper = Classic("Keep", FcFolder, key: "keep");

        var row = Assert.Single(Merge(sibling, keeper));

        Assert.Equal(5 * Gb, row.SizeBytes);
        Assert.Equal(SizeSource.Measured, row.SizeSource);
    }

    [Fact]
    public void Merge_KeeperWithoutSize_IgnoresIdentityPackageSize()
    {
        var classic = Classic("Notepad++", @"C:\Program Files\Notepad++", key: "Notepad++", publisher: "Notepad++");
        var store = Store("Notepad++", "NotepadPlusPlus_abc", "Notepad++", size: 8192);

        var row = Assert.Single(Merge(classic, store));

        Assert.Null(row.SizeBytes);
        Assert.Equal(SizeSource.Unknown, row.SizeSource);
    }

    [Fact]
    public void Merge_KeepsInputOrderOfFirstMember()
    {
        var a = Classic("Alpha", @"C:\Apps\A", key: "a");
        var b1 = Classic("Beta", @"C:\Apps\B", uninstall: null, key: "b1");
        var c = Classic("Gamma", @"C:\Apps\C", key: "c");
        var b2 = Classic("Beta Steam", @"C:\Apps\B", key: "b2");

        Assert.Equal(["Alpha", "Beta Steam", "Gamma"], Merge(a, b1, c, b2).Select(r => r.Name));
    }

    [Fact]
    public void Merge_UnmergedRowsUnchanged()
    {
        var a = Classic("Alpha", @"C:\Apps\A", key: "a");

        Assert.Same(a, Assert.Single(Merge(a)));
    }
}

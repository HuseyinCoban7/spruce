using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class LeftoverScannerTests : IDisposable
{
    private readonly TempTree _t = new();
    private readonly FakeEnvironmentInfo _env;
    private readonly FakeRegistry _reg = new();
    private readonly FakeServices _services = new();
    private readonly FakeTasks _tasks = new();
    private readonly List<string> _excluded = [];
    private bool _excludedUnreadable;
    private readonly List<string> _userProtected = [];
    private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);

    public LeftoverScannerTests()
    {
        _env = new FakeEnvironmentInfo
        {
            SystemDrive = _t.Root + @"\",
            UserProfile = P(@"Users\u"),
            LocalAppData = P(@"Users\u\AppData\Local"),
            RoamingAppData = P(@"Users\u\AppData\Roaming"),
            WindowsDir = P("Windows"),
            ProgramData = P("ProgramData"),
            ProgramFiles = P("Program Files"),
            ProgramFilesX86 = P("Program Files (x86)"),
            PublicDir = P(@"Users\Public"),
            KnownFolders = new Dictionary<KnownFolder, string>
            {
                [KnownFolder.Documents] = P(@"Users\u\Documents"),
                [KnownFolder.Desktop] = P(@"Users\u\Desktop"),
                [KnownFolder.SavedGames] = P(@"Users\u\Saved Games"),
            },
        };
        foreach (var d in new[] { Local, Roaming, LocalLow, Pf, Pf86, Pd, _env.WindowsDir, Docs, Desktop, PublicDesktop, SavedGames,
                     Path.Combine(Local, "Programs"), Path.Combine(Local, "Packages") })
            Directory.CreateDirectory(d);
    }

    public void Dispose() => _t.Dispose();

    private string P(string rel) => Path.Combine(_t.Root, rel);
    private string Local => _env.LocalAppData;
    private string Roaming => _env.RoamingAppData;
    private string LocalLow => P(@"Users\u\AppData\LocalLow");
    private string Pf => _env.ProgramFiles;
    private string Pf86 => _env.ProgramFilesX86!;
    private string Pd => _env.ProgramData;
    private string Docs => _env.KnownFolders[KnownFolder.Documents];
    private string Desktop => _env.KnownFolders[KnownFolder.Desktop];
    private string SavedGames => _env.KnownFolders[KnownFolder.SavedGames];
    private string PublicDesktop => Path.Combine(_env.PublicDir, "Desktop");
    private string StartMenu => Path.Combine(Roaming, @"Microsoft\Windows\Start Menu\Programs");

    private static string Dir(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    private static string FileAt(string path, long size = 10)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        fs.SetLength(size);
        return path;
    }

    /// <summary>Live .lnk targets the fake shortcut reader returns; a .lnk not in here is unreadable.</summary>
    private readonly Dictionary<string, string?> _lnkTargets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A snapshot shortcut whose live .lnk still points at the same target.</summary>
    private ShortcutRef Ref(string lnk, string target)
    {
        _lnkTargets[lnk] = target;
        return new ShortcutRef(lnk, target);
    }

    private LeftoverScanner Scanner(PersonalDataClassifier? personal = null)
    {
        var protection = new ProtectionService(_env, new SettingsStore(P("settings.json")));
        foreach (var u in _userProtected) protection.AddUserPath(u);
        var markers = new LiveMarkers(_t.Root, new BroadMarkerRoots(_env));
        return new LeftoverScanner(_env, protection, new BroadLocations(_env, markers), markers, personal ?? new PersonalDataClassifier(_env),
            _reg, _services, _tasks, new FakeShortcuts(_lnkTargets), () => _excludedUnreadable ? throw new IOException("unreadable") : _excluded, p => !_missing.Contains(p) && (File.Exists(p) || Directory.Exists(p)));
    }

    private UninstallSnapshot Snap(string? installFolder = null, string display = "Discord", string? publisher = "Discord Inc.",
        string[]? exes = null, IReadOnlyList<ShortcutRef>? shortcuts = null, IReadOnlyList<StartupValueRef>? startup = null,
        IReadOnlyList<ServiceRef>? services = null, IReadOnlyList<TaskRef>? tasks = null, AppKind kind = AppKind.Classic,
        string? family = null, IReadOnlyList<SiblingInfo>? siblings = null) =>
        new(kind, display, OwnershipMatcher.ProductName(display), publisher, "1.0", InstallScope.User, installFolder, null, null,
            null, family, (exes ?? ["Update", "Discord"]).Select(e => Path.Combine(Local, "Discord", e + ".exe")).ToList(),
            shortcuts ?? [], startup ?? [], services ?? [], tasks ?? [], new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc), siblings);

    private IReadOnlyList<LeftoverItem> Scan(UninstallSnapshot snap, IReadOnlyList<InstalledProgram>? remaining = null, bool elevated = true) =>
        Scanner().Scan(snap, remaining ?? [], elevated);

    private static LeftoverItem At(IReadOnlyList<LeftoverItem> items, string path) =>
        Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    private static bool Has(IReadOnlyList<LeftoverItem> items, string path) =>
        items.Any(i => i.Target is FileTarget f && f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    private static bool AtOrUnder(LeftoverItem i, string path) =>
        i.Target is FileTarget f && PathUtil.IsSameOrUnder(f.Path, path);

    // ---------------- files and folders ----------------

    [Fact]
    public void Scan_InstallFolder_CertainSelected()
    {
        var folder = Dir(Path.Combine(Local, "Discord"));
        FileAt(Path.Combine(folder, "app-1.0", "x.dll"), 5000);

        var item = At(Scan(Snap(folder)), folder);

        Assert.Equal(LeftoverLabel.Certain, item.Label);
        Assert.Equal(LeftoverReason.InstallFolder, item.Reason);
        Assert.Equal(LeftoverGroup.Files, item.Group);
        Assert.Equal(LeftoverKind.Folder, item.Kind);
        Assert.True(item.Selectable);
        Assert.True(item.DefaultSelected);
        Assert.False(item.RequiresAdmin);
        Assert.Equal(ProtectionWaiver.None, item.Waiver);
        Assert.Equal(5000, item.SizeBytes);
        Assert.Equal("Discord", item.Name);
    }

    [Fact]
    public void Scan_RoamingFolder_PersonalUnselected_CacheChildrenSelected()
    {
        var roaming = Dir(Path.Combine(Roaming, "discord"));
        foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" }) FileAt(Path.Combine(roaming, c, "data_0"), 100);
        FileAt(Path.Combine(roaming, "settings.json"));

        var items = Scan(Snap());

        var parent = At(items, roaming);
        Assert.Equal(LeftoverLabel.Personal, parent.Label);
        Assert.Equal(LeftoverReason.RoamingSettings, parent.Reason);
        Assert.True(parent.Selectable);
        Assert.False(parent.DefaultSelected);
        foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" })
        {
            var child = At(items, Path.Combine(roaming, c));
            Assert.Equal(LeftoverLabel.Cache, child.Label);
            Assert.Equal(LeftoverReason.CacheSubfolder, child.Reason);
            Assert.True(child.DefaultSelected);
        }
        Assert.False(Has(items, Path.Combine(roaming, "settings.json")));
    }

    [Fact]
    public void Scan_ProgramFilesExact_Certain()
    {
        var folder = Dir(Path.Combine(Pf, "Discord"));

        var item = At(Scan(Snap()), folder);

        Assert.Equal(LeftoverLabel.Certain, item.Label);
        Assert.Equal(LeftoverReason.ExactName, item.Reason);
        Assert.True(item.DefaultSelected);
        Assert.True(item.RequiresAdmin);
    }

    [Fact]
    public void Scan_PublisherProduct_Certain()
    {
        var folder = Dir(Path.Combine(Pf, "Discord Inc", "Discord"));

        var item = At(Scan(Snap()), folder);

        Assert.Equal(LeftoverLabel.Certain, item.Label);
        Assert.Equal(LeftoverReason.ExactName, item.Reason);
    }

    [Fact]
    public void Scan_PublisherProduct_InRoaming_TakesRoamingLabel()
    {
        var folder = Dir(Path.Combine(Roaming, "Discord Inc", "Discord"));
        FileAt(Path.Combine(Roaming, "Discord Inc", "other.txt"));

        var item = At(Scan(Snap()), folder);

        Assert.Equal(LeftoverLabel.Personal, item.Label);
        Assert.False(item.DefaultSelected);
    }

    [Fact]
    public void Scan_PartialName_SuspiciousUnselected()
    {
        var folder = Dir(Path.Combine(Local, "DiscordPTB"));

        var item = At(Scan(Snap()), folder);

        Assert.Equal(LeftoverLabel.Suspicious, item.Label);
        Assert.Equal(LeftoverReason.PartialName, item.Reason);
        Assert.True(item.Selectable);
        Assert.False(item.DefaultSelected);
    }

    [Fact]
    public void Scan_FolderAlsoMatchingRemainingProgram_IsSuspiciousNotSelected()
    {
        var folder = Dir(Path.Combine(Local, "Discord"));
        var roaming = Dir(Path.Combine(Roaming, "discord"));
        Dir(Path.Combine(roaming, "Cache"));
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Discord");
        var remaining = new[] { new InstalledProgram("Discord Canary", "Discord Inc.", null) };

        var items = Scan(Snap(folder), remaining);

        foreach (var item in new[] { At(items, folder), At(items, roaming), At(items, Path.Combine(roaming, "Cache")),
                     Assert.Single(items, i => i.Kind == LeftoverKind.RegKey) })
        {
            Assert.Equal(LeftoverLabel.Suspicious, item.Label);
            Assert.False(item.DefaultSelected);
            Assert.Equal("Discord Canary", item.Note);
        }
    }

    [Fact]
    public void Scan_RemainingProgramSharingLocation_IsSuspicious()
    {
        var folder = Dir(Path.Combine(Pd, "Discord"));
        var remaining = new[] { new InstalledProgram("Other Tool", null, Path.Combine(folder, "shared")) };

        var item = At(Scan(Snap(), remaining), folder);

        Assert.Equal(LeftoverLabel.Suspicious, item.Label);
        Assert.Equal("Other Tool", item.Note);
    }

    [Fact]
    public void Scan_InventoryUnavailable_NameMatchesCappedSuspicious_InstallFolderKept()
    {
        // R53: the registry inventory could not be read, so another program claiming these names cannot be ruled out.
        var install = Dir(Path.Combine(Local, "Programs", "Discord"));
        var named = Dir(Path.Combine(Local, "Discord"));
        var roaming = Dir(Path.Combine(Roaming, "discord"));
        var cache = Dir(Path.Combine(roaming, "Cache"));
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Discord");

        var items = Scanner().Scan(Snap(install), [], elevated: true, inventoryComplete: false);

        foreach (var item in new[] { At(items, named), At(items, roaming), At(items, cache), Assert.Single(items, i => i.Kind == LeftoverKind.RegKey) })
        {
            Assert.Equal(LeftoverLabel.Suspicious, item.Label);
            Assert.False(item.DefaultSelected);
            Assert.Equal("inventory_unavailable", item.Note);
        }
        // The snapshot's own install folder is not a name match: it keeps its label.
        var own = At(items, install);
        Assert.Equal(LeftoverLabel.Certain, own.Label);
        Assert.True(own.DefaultSelected);
    }

    [Fact]
    public void Scan_LocalLowAndDocuments_Personal()
    {
        var low = Dir(Path.Combine(LocalLow, "Discord"));
        var docs = Dir(Path.Combine(Docs, "Discord"));
        var saves = Dir(Path.Combine(SavedGames, "Discord"));

        var items = Scan(Snap());

        var l = At(items, low);
        Assert.Equal(LeftoverLabel.Personal, l.Label);
        Assert.Equal(LeftoverReason.LocalLow, l.Reason);
        Assert.False(l.DefaultSelected);
        foreach (var path in new[] { docs, saves })
        {
            var d = At(items, path);
            Assert.Equal(LeftoverLabel.Personal, d.Label);
            Assert.Equal(LeftoverReason.PersonalFolder, d.Reason);
            Assert.True(d.IsPersonalFolder);
            Assert.False(d.DefaultSelected);
        }
    }

    [Fact]
    public void Scan_EmptyPublisherFolder_Suspicious()
    {
        var publisher = Dir(Path.Combine(Pf, "Discord Inc"));
        Dir(Path.Combine(publisher, "Discord"));

        var item = At(Scan(Snap()), publisher);

        Assert.Equal(LeftoverLabel.Suspicious, item.Label);
        Assert.Equal(LeftoverReason.EmptyPublisher, item.Reason);
        Assert.False(item.DefaultSelected);
    }

    [Fact]
    public void Scan_PublisherFolderWithOtherContent_NoPublisherRow()
    {
        var publisher = Dir(Path.Combine(Pf, "Discord Inc"));
        Dir(Path.Combine(publisher, "Discord"));
        Dir(Path.Combine(publisher, "Other Product"));

        var items = Scan(Snap());

        Assert.False(Has(items, publisher));
        Assert.True(Has(items, Path.Combine(publisher, "Discord")));
    }

    [Fact]
    public void Scan_StorePackage_CacheVsPersonal()
    {
        var pkg = Dir(Path.Combine(Local, "Packages", "Fam_abc"));
        foreach (var c in new[] { "LocalCache", "TempState", "LocalState", "Settings", "AC" }) Dir(Path.Combine(pkg, c));
        var snap = Snap(display: "Fam App", publisher: null, exes: [], kind: AppKind.Store, family: "Fam");

        var items = Scan(snap);

        foreach (var c in new[] { "LocalCache", "TempState" })
        {
            var i = At(items, Path.Combine(pkg, c));
            Assert.Equal(LeftoverLabel.Cache, i.Label);
            Assert.Equal(LeftoverReason.StoreCache, i.Reason);
            Assert.True(i.DefaultSelected);
        }
        foreach (var c in new[] { "LocalState", "Settings" })
        {
            var i = At(items, Path.Combine(pkg, c));
            Assert.Equal(LeftoverLabel.Personal, i.Label);
            Assert.Equal(LeftoverReason.StoreData, i.Reason);
            Assert.False(i.DefaultSelected);
        }
        Assert.False(Has(items, Path.Combine(pkg, "AC")));
        Assert.False(Has(items, pkg));
    }

    [Fact]
    public void Scan_StoreFamilyWithPathCharacters_NotFollowed()
    {
        Dir(Path.Combine(Local, "Packages", "Fam_abc", "LocalCache"));

        var items = Scan(Snap(display: "X", publisher: null, exes: [], kind: AppKind.Store, family: @"..\Packages\Fam"));

        Assert.Empty(items);
    }

    [Fact]
    public void Scan_UnrelatedExeName_DoesNotMatchFolders()
    {
        Dir(Path.Combine(Local, "Update"));

        var items = Scan(Snap());

        Assert.False(Has(items, Path.Combine(Local, "Update")));
    }

    // ---------------- exclusions ----------------

    [Fact]
    public void Scan_ProjectMarkerAnywhere_NotListed()
    {
        var self = Dir(Path.Combine(Local, "Discord"));
        Dir(Path.Combine(self, ".git"));
        var subtree = Dir(Path.Combine(Pf, "Discord"));
        FileAt(Path.Combine(subtree, "src", "deep", "package.json"));
        var proj = Dir(P("proj"));
        Dir(Path.Combine(proj, ".git"));
        var ancestor = Dir(Path.Combine(proj, "Discord"));

        var items = Scan(Snap(ancestor));

        Assert.False(Has(items, self));
        Assert.False(Has(items, subtree));
        Assert.False(Has(items, ancestor));
        Assert.DoesNotContain(items, i => AtOrUnder(i, proj));
    }

    [Fact]
    public void Scan_WindowsNamesAndGeneric_NotListed()
    {
        foreach (var n in new[] { "Microsoft", "Packages", "Data" }) Dir(Path.Combine(Local, n));
        Dir(Path.Combine(Pd, "Microsoft"));
        var snap = Snap(display: "Microsoft Packages Data", publisher: "Microsoft Corporation", exes: ["Microsoft", "Packages", "Data"]);

        var items = Scan(snap);

        Assert.DoesNotContain(items, i => i.Name is "Microsoft" or "Packages" or "Data");
    }

    [Fact]
    public void Scan_CacheRoots_NotListed()
    {
        var holder = Dir(Path.Combine(Local, "Discord"));
        _excluded.Add(Dir(Path.Combine(holder, "npm-cache")));
        var inside = Dir(Path.Combine(Local, "DiscordPTB"));
        _excluded.Add(inside);

        var items = Scan(Snap());

        Assert.False(Has(items, holder));
        Assert.False(Has(items, inside));
    }

    [Fact]
    public void Scan_CacheRootsUnreadable_NoFilesListed()
    {
        Dir(Path.Combine(Local, "Discord"));
        _reg.AddKey(RegistryHive.CurrentUser, @"Software\Discord");
        _excludedUnreadable = true;

        var items = Scan(Snap(Path.Combine(Local, "Discord")));

        Assert.DoesNotContain(items, i => i.Target is FileTarget);
        Assert.Single(items, i => i.Kind == LeftoverKind.RegKey);
    }

    [Fact]
    public void Scan_Reparse_NotListed()
    {
        var target = Dir(P(@"elsewhere\Discord"));
        var link = _t.Junction(@"Users\u\AppData\Local\Discord", @"elsewhere\Discord");
        var roaming = Dir(Path.Combine(Roaming, "discord"));
        Dir(P(@"elsewhere\cache"));
        var cacheLink = _t.Junction(@"Users\u\AppData\Roaming\discord\Cache", @"elsewhere\cache");
        var viaLink = Path.Combine(link, "app");
        Dir(Path.Combine(target, "app"));

        var items = Scan(Snap(viaLink));

        Assert.False(Has(items, link));
        Assert.False(Has(items, cacheLink));
        Assert.False(Has(items, viaLink));
        Assert.True(Has(items, roaming));
    }

    // ---------------- protection ----------------

    [Fact]
    public void Scan_ProtectedFolder_ProtectedUnselectable()
    {
        var folder = Dir(Path.Combine(Local, "Discord"));
        _userProtected.Add(folder);

        var item = At(Scan(Snap(folder)), folder);

        Assert.Equal(LeftoverLabel.Protected, item.Label);
        Assert.False(item.Selectable);
        Assert.False(item.DefaultSelected);
        Assert.Equal(PathUtil.Normalize(folder), item.Note);
    }

    [Fact]
    public void Scan_RuleRootInside_Protected()
    {
        var folder = Dir(Path.Combine(Pd, "Discord"));
        _userProtected.Add(Dir(Path.Combine(folder, "keep")));

        var item = At(Scan(Snap()), folder);

        Assert.Equal(LeftoverLabel.Protected, item.Label);
        Assert.False(item.Selectable);
    }

    [Fact]
    public void Scan_IdeConfig_PersonalWithWaiver()
    {
        var config = Dir(Path.Combine(Roaming, "JetBrains", "IntelliJIdea2024.1"));
        FileAt(Path.Combine(config, "options", "ide.general.xml"));
        Dir(Path.Combine(Roaming, "JetBrains", "PyCharm2024.1"));
        var snap = Snap(display: "IntelliJ IDEA 2024.1", publisher: "JetBrains", exes: ["idea64"]);

        var item = At(Scan(snap), config);

        Assert.Equal(LeftoverLabel.Personal, item.Label);
        Assert.True(item.Selectable);
        Assert.False(item.DefaultSelected);
        Assert.Equal(ProtectionWaiver.IdeConfig, item.Waiver);
    }

    [Fact]
    public void Scan_InstallFolderOnIdeConfig_StaysProtected()
    {
        var vscode = Dir(Path.Combine(_env.UserProfile, ".vscode"));
        var snap = Snap(vscode, display: "Visual Studio Code", publisher: "Microsoft Corporation", exes: ["Code"]);

        var item = At(Scan(snap), vscode);

        Assert.Equal(LeftoverLabel.Protected, item.Label);
        Assert.False(item.Selectable);
        Assert.Equal(ProtectionWaiver.None, item.Waiver);
    }

    [Fact]
    public void Scan_GitUninstall_GitconfigProtected()
    {
        var profile = _env.UserProfile;
        var gitconfig = FileAt(Path.Combine(profile, ".gitconfig"));
        var ssh = Dir(Path.Combine(profile, ".ssh"));
        FileAt(Path.Combine(ssh, "id_ed25519"));
        var codeUser = Dir(Path.Combine(Roaming, "Code", "User"));
        FileAt(Path.Combine(codeUser, "settings.json"));
        Dir(Path.Combine(Roaming, "Git"));
        var snap = Snap(ssh, display: "Git", publisher: "The Git Development Community", exes: ["git", "git-bash", "gitconfig", "ssh"]);

        var items = Scan(snap);

        foreach (var p in new[] { gitconfig, ssh, codeUser })
            Assert.DoesNotContain(items, i => i.Selectable && (AtOrUnder(i, p) || (i.Target is FileTarget f && PathUtil.IsSameOrUnder(p, f.Path))));
        Assert.Equal(LeftoverLabel.Protected, At(items, ssh).Label);
    }

    [ShortNamesFact]
    public void Scan_ShortNameOfProtectedFolder_SeenAsProtected()
    {
        // The snapshot (a user-writable file) names .ssh by its 8.3 alias: the protection rules must still see .ssh.
        var ssh = Dir(Path.Combine(_env.UserProfile, ".ssh"));
        FileAt(Path.Combine(ssh, "id_ed25519"));
        var alias = ShortNames.Of(ssh);
        Assert.Contains("~", Path.GetFileName(alias));

        var items = Scan(Snap(alias, display: "Git", publisher: "The Git Development Community"));

        Assert.DoesNotContain(items, i => i.Selectable && i.Target is FileTarget f
            && (PathUtil.IsSameOrUnder(f.Path, ssh) || PathUtil.IsSameOrUnder(f.Path, alias)));
        // Normalizing (Path.GetFullPath) expands the alias, so the row carries the long path and the .ssh rule.
        Assert.Equal(ssh, PathUtil.Normalize(alias), ignoreCase: true);
        Assert.Equal(LeftoverLabel.Protected, At(items, ssh).Label);
    }

    [Fact]
    public void Scan_StartMenuShortcut_WaiverAndCertain()
    {
        var lnk = FileAt(Path.Combine(StartMenu, "Discord Inc", "Discord.lnk"));
        FileAt(Path.Combine(StartMenu, "Discord Inc", "desktop.ini"));
        var snap = Snap(shortcuts: [Ref(lnk, Path.Combine(Local, "Discord", "Update.exe"))]);

        var items = Scan(snap);

        var s = At(items, lnk);
        Assert.Equal(LeftoverKind.Shortcut, s.Kind);
        Assert.Equal(LeftoverGroup.Other, s.Group);
        Assert.Equal(LeftoverLabel.Certain, s.Label);
        Assert.Equal(LeftoverReason.DanglingShortcut, s.Reason);
        Assert.Equal(ProtectionWaiver.StartMenuEntry, s.Waiver);
        Assert.True(s.DefaultSelected);
        var folder = At(items, Path.Combine(StartMenu, "Discord Inc"));
        Assert.Equal(LeftoverKind.Folder, folder.Kind);
        Assert.Equal(LeftoverLabel.Certain, folder.Label);
        Assert.Equal(ProtectionWaiver.StartMenuEntry, folder.Waiver);
        Assert.True(folder.DefaultSelected);
    }

    [Fact]
    public void Scan_StartMenuFolderWithOtherShortcut_NoFolderRow()
    {
        var lnk = FileAt(Path.Combine(StartMenu, "Discord Inc", "Discord.lnk"));
        FileAt(Path.Combine(StartMenu, "Discord Inc", "Other.lnk"));
        var snap = Snap(shortcuts: [Ref(lnk, Path.Combine(Local, "Discord", "Update.exe"))]);

        var items = Scan(snap);

        Assert.True(Has(items, lnk));
        Assert.False(Has(items, Path.Combine(StartMenu, "Discord Inc")));
    }

    [Fact]
    public void Scan_DesktopShortcuts_PersonalFolder()
    {
        var user = FileAt(Path.Combine(Desktop, "Discord.lnk"));
        var pub = FileAt(Path.Combine(PublicDesktop, "Discord.lnk"));
        var target = Path.Combine(Local, "Discord", "Update.exe");

        var items = Scan(Snap(shortcuts: [Ref(user, target), Ref(pub, target)]));

        Assert.True(At(items, user).IsPersonalFolder);
        Assert.True(At(items, pub).IsPersonalFolder);
        Assert.Equal(ProtectionWaiver.None, At(items, user).Waiver);
    }

    [Fact]
    public void Scan_ShortcutOutsideShortcutFolders_NotListed()
    {
        var lnk = FileAt(Path.Combine(Local, "Some", "Discord.lnk"));
        var notLnk = FileAt(Path.Combine(Desktop, "notes.txt"));
        var target = Path.Combine(Local, "Discord", "Update.exe");

        var items = Scan(Snap(shortcuts: [Ref(lnk, target), Ref(notLnk, target)]));

        Assert.False(Has(items, lnk));
        Assert.False(Has(items, notLnk));
    }

    [Fact]
    public void Scan_TamperedSnapshotFolder_NeverSelectable()
    {
        FileAt(Path.Combine(_env.WindowsDir, "System32", "kernel32.dll"));
        Assert.DoesNotContain(Scan(Snap(_env.WindowsDir)), i => AtOrUnder(i, _env.WindowsDir));
        Assert.DoesNotContain(Scan(Snap(Path.Combine(_env.WindowsDir, "System32"))), i => AtOrUnder(i, _env.WindowsDir));

        var proj = Dir(P("proj"));
        Dir(Path.Combine(proj, ".git"));
        Assert.DoesNotContain(Scan(Snap(proj)), i => AtOrUnder(i, proj));

        foreach (var broad in new[] { Local, Roaming, Pf, _env.UserProfile, "relative\\path", "" })
            Assert.DoesNotContain(Scan(Snap(broad)), i => i.Reason == LeftoverReason.InstallFolder);
    }

    [Fact]
    public void Scan_TamperedSnapshotWithNullElements_Skipped()
    {
        var snap = Snap() with
        {
            ExePaths = [null!, ""],
            Shortcuts = [null!, new ShortcutRef(null!, null!)],
            StartupValues = [null!],
            Services = [null!, new ServiceRef(null!, null!, null)],
            Tasks = [null!, new TaskRef(null!, null!)],
        };

        Assert.Empty(Scan(snap));
    }

    [Fact]
    public void Scan_GuessedInstallFolder_SuspiciousNotPreselected()
    {
        // R12: a folder guessed from the icon / uninstaller exe may be another program's: listed, never preselected.
        var folder = Dir(Path.Combine(Local, "Discord"));
        FileAt(Path.Combine(folder, "x.dll"), 5000);

        var item = At(Scan(Snap(folder) with { InstallFolderGuessed = true }), folder);

        Assert.Equal(LeftoverLabel.Suspicious, item.Label);
        Assert.Equal(LeftoverReason.InstallFolder, item.Reason);
        Assert.True(item.Selectable);
        Assert.False(item.DefaultSelected);
    }

    [Fact]
    public void Scan_GuessedInstallFolder_ExeNamesDoNotIdentify()
    {
        // R35: the exes of a guessed folder may be a host's or a launcher's; a folder named after one is no certain leftover.
        var data = Dir(Path.Combine(Local, "WidgetProHelper"));
        FileAt(Path.Combine(data, "x.json"));
        var snap = Snap(display: "Widget Pro", publisher: "Acme Inc.", exes: ["WidgetProHelper"]);

        var known = At(Scan(snap), data);
        var guessed = Scan(snap with { InstallFolderGuessed = true }).Where(i => i.Target is FileTarget f
            && f.Path.Equals(data, StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Equal(LeftoverLabel.Certain, known.Label);
        Assert.All(guessed, i => Assert.NotEqual(LeftoverLabel.Certain, i.Label));
        Assert.All(guessed, i => Assert.False(i.DefaultSelected));
    }

    [Fact]
    public void Scan_InstallFolderInPersonalFolder_NotPreselected()
    {
        var docs = Dir(Path.Combine(Docs, "Stuff"));
        var roaming = Dir(Path.Combine(Roaming, "Stuff"));

        var d = At(Scan(Snap(docs)), docs);
        var r = At(Scan(Snap(roaming)), roaming);

        Assert.Equal(LeftoverLabel.Personal, d.Label);
        Assert.True(d.IsPersonalFolder);
        Assert.False(d.DefaultSelected);
        Assert.Equal(LeftoverLabel.Personal, r.Label);
        Assert.False(r.DefaultSelected);
    }

    // ---------------- registry ----------------

    [Fact]
    public void Scan_HklmProductKey_Certain()
    {
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Discord", ("v", "1"));
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Discord Inc\Discord");
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Other");

        var items = Scan(Snap());

        var keys = items.Where(i => i.Kind == LeftoverKind.RegKey && i.Label == LeftoverLabel.Certain).ToList();
        Assert.Equal(2, keys.Count);
        Assert.Contains(keys, k => k.Target == new RegKeyTarget(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Discord"));
        Assert.Contains(keys, k => k.Target == new RegKeyTarget(RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SOFTWARE\WOW6432Node\Discord Inc\Discord"));
        Assert.All(keys, k => Assert.Equal(LeftoverGroup.Registry, k.Group));
        Assert.All(keys, k => Assert.True(k.DefaultSelected));
        Assert.All(keys, k => Assert.True(k.RequiresAdmin));
        var publisher = Assert.Single(items, i => i.Target == new RegKeyTarget(RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SOFTWARE\WOW6432Node\Discord Inc"));
        Assert.Equal(LeftoverLabel.Suspicious, publisher.Label);
        Assert.Equal(LeftoverReason.EmptyPublisher, publisher.Reason);
        Assert.Equal(0, _reg.Deletes);
    }

    [Fact]
    public void Scan_RegistryPublisherWithValues_NoPublisherRow()
    {
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Discord Inc", ("InstallDir", "x"));
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Discord Inc\Discord");

        var items = Scan(Snap());

        Assert.Single(items, i => i.Kind == LeftoverKind.RegKey);
    }

    [Fact]
    public void Scan_HkcuProductKey_Personal()
    {
        _reg.AddKey(RegistryHive.CurrentUser, @"Software\Discord");

        var item = Assert.Single(Scan(Snap(), elevated: false), i => i.Kind == LeftoverKind.RegKey);

        Assert.Equal(new RegKeyTarget(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Discord"), item.Target);
        Assert.Equal(LeftoverLabel.Personal, item.Label);
        Assert.True(item.Selectable);
        Assert.False(item.DefaultSelected);
        Assert.False(item.RequiresAdmin);
    }

    private const string WowUninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private static SiblingInfo ClassicSibling(string name, string keyPath, RegistryHive hive = RegistryHive.LocalMachine) =>
        new(name, AppKind.Classic, new UninstallKeyRef(hive, RegistryView.Registry64, keyPath), null);

    [Fact]
    public void Scan_KeeperUninstalled_SiblingKeyWithoutUninstallerIsLeftover()
    {
        // EA FC 27: Steam's key (the keeper) is gone; the EA installer's key without an uninstaller is still there.
        var folder = P(@"Program Files (x86)\Steam\steamapps\common\EA SPORTS FC 27");
        var ea = WowUninstall + @"\{B736B172-0000-0000-0000-000000000001}";
        _reg.AddKey(RegistryHive.LocalMachine, ea, ("DisplayName", "FC 27"), ("InstallLocation", folder));
        var tools = WowUninstall + @"\FC Tools";
        _reg.AddKey(RegistryHive.LocalMachine, tools, ("DisplayName", "FC Tools"), ("UninstallString", "\"C:\\x\\u.exe\""));
        var snap = Snap(folder, display: "EA SPORTS FC 27", publisher: "EA CANADA", exes: [], siblings:
            [ClassicSibling("FC 27", ea), ClassicSibling("FC Tools", tools), new SiblingInfo("FC 27", AppKind.Store, null, "FC_abc")]);

        var items = Scan(snap, [new InstalledProgram("FC 27", "Electronic Arts, Inc.", folder), new InstalledProgram("FC Tools", null, null)]);

        var item = Assert.Single(items, i => i.Target == new RegKeyTarget(RegistryHive.LocalMachine, RegistryView.Registry64, ea));
        Assert.Equal(LeftoverKind.RegKey, item.Kind);
        Assert.Equal(LeftoverGroup.Registry, item.Group);
        Assert.Equal(LeftoverLabel.Certain, item.Label);
        Assert.Equal(LeftoverReason.SiblingEntry, item.Reason);
        Assert.Equal("FC 27", item.Name);
        Assert.Equal(@"HKLM\" + ea, item.Location);
        Assert.True(item.RequiresAdmin);
        Assert.True(item.DefaultSelected);
        Assert.DoesNotContain(items, i => i.Target is RegKeyTarget k && k.KeyPath == tools);
        Assert.Equal(0, _reg.Deletes);
    }

    [Fact]
    public void Scan_SiblingKey_NotLeftoverUnlessStillTheSameEntry()
    {
        var renamed = WowUninstall + @"\Renamed";
        _reg.AddKey(RegistryHive.LocalMachine, renamed, ("DisplayName", "Something Else"));
        var gone = WowUninstall + @"\Gone";
        var outside = @"SOFTWARE\Discord\Uninstall\X";
        _reg.AddKey(RegistryHive.LocalMachine, outside, ("DisplayName", "X"));
        var nested = WowUninstall + @"\A\B";
        _reg.AddKey(RegistryHive.LocalMachine, nested, ("DisplayName", "B"));
        var users = new SiblingInfo("U", AppKind.Classic, new UninstallKeyRef(RegistryHive.Users, RegistryView.Registry64,
            @"S-1-5-21\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\U"), null);
        // A valid entry, but in the Default view (only 64- and 32-bit views are named explicitly).
        var defaultView = WowUninstall + @"\DefaultView";
        _reg.AddKey(RegistryHive.LocalMachine, defaultView, ("DisplayName", "D"));
        var defaultViewSibling = new SiblingInfo("D", AppKind.Classic, new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Default,
            defaultView), null);

        var items = Scan(Snap(siblings: [ClassicSibling("Renamed", renamed), ClassicSibling("Gone", gone),
            ClassicSibling("X", outside), ClassicSibling("B", nested), users, defaultViewSibling]));

        Assert.DoesNotContain(items, i => i.Reason == LeftoverReason.SiblingEntry);
    }

    [Fact]
    public void Scan_HkcuSiblingKey_NoAdminNeeded()
    {
        var key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Helper";
        _reg.AddKey(RegistryHive.CurrentUser, key, ("DisplayName", "Helper"), ("UninstallString", ""));

        var item = Assert.Single(Scan(Snap(siblings: [ClassicSibling("Helper", key, RegistryHive.CurrentUser)]), elevated: false),
            i => i.Reason == LeftoverReason.SiblingEntry);

        Assert.False(item.RequiresAdmin);
        Assert.True(item.DefaultSelected);
    }

    [Fact]
    public void Leftovers_ElevatedLoadedSession_CappedAtSuspicious()
    {
        // F5 (R24): a session file read from disk may have been written by anyone, its names as well as its locations. The
        // elevated copy lists every row of it at most Suspicious: nothing is preselected. The normal copy and a snapshot built
        // in this process are unchanged.
        var folder = Dir(Path.Combine(Pf, "Backup Agent"));
        FileAt(Path.Combine(folder, "agent.dll"));
        var byName = Dir(Path.Combine(Pd, "Backup Agent"));               // found by the session's name
        foreach (var c in new[] { "Cache", "GPUCache" }) FileAt(Path.Combine(Roaming, "Backup Agent", c, "data_0"));
        var key = WowUninstall + @"\{AGENT}";
        _reg.AddKey(RegistryHive.LocalMachine, key, ("DisplayName", "Agent Helper"));
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Backup Agent");  // registry key found by name
        var snap = Snap(folder, display: "Backup Agent", publisher: "Agent Corp", exes: [], siblings: [ClassicSibling("Agent Helper", key)]);
        IEnumerable<LeftoverItem> Watched(IReadOnlyList<LeftoverItem> items) =>
        [
            Assert.Single(items, i => i.Reason == LeftoverReason.InstallFolder),
            Assert.Single(items, i => i.Reason == LeftoverReason.SiblingEntry),
            At(items, byName),
            At(items, Path.Combine(Roaming, "Backup Agent", "Cache")),
            Assert.Single(items, i => i.Target is RegKeyTarget k && k.KeyPath == @"SOFTWARE\Backup Agent"),
        ];

        var own = Scanner().Scan(snap, [], elevated: true, snapshotTrusted: true);
        Assert.All(Watched(own), i => Assert.True(i.DefaultSelected));

        var loaded = Scanner().Scan(snap, [], elevated: true, snapshotTrusted: false);
        Assert.All(Watched(loaded), i =>
        {
            Assert.Equal(LeftoverLabel.Suspicious, i.Label);
            Assert.True(i.Selectable);
        });
        Assert.DoesNotContain(loaded, i => i.DefaultSelected);
        // Not raised either: personal rows stay personal (they ask for confirmation).
        Assert.Equal(LeftoverLabel.Personal, At(loaded, Path.Combine(Roaming, "Backup Agent")).Label);

        // The normal copy cannot select admin rows anyway; its labels stay as they were.
        var normal = Scanner().Scan(snap, [], elevated: false, snapshotTrusted: false);
        Assert.All(Watched(normal), i => Assert.NotEqual(LeftoverLabel.Suspicious, i.Label));
    }

    [Fact]
    public void Scan_RegistryPartial_NotListed()
    {
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\DiscordPTB");

        Assert.DoesNotContain(Scan(Snap()), i => i.Kind == LeftoverKind.RegKey);
    }

    [Fact]
    public void Scan_MicrosoftClassesPolicies_Never()
    {
        foreach (var root in new[] { "SOFTWARE", @"SOFTWARE\WOW6432Node" })
            foreach (var sub in new[] { "Microsoft", "Classes", "Policies" })
                _reg.AddKey(RegistryHive.LocalMachine, $@"{root}\{sub}\Discord");
        foreach (var sub in new[] { "Microsoft", "Classes", "Policies" })
            _reg.AddKey(RegistryHive.CurrentUser, $@"Software\{sub}\Discord");
        var snap = Snap(display: "Discord", publisher: "Microsoft Corporation", exes: ["Classes", "Policies", "Discord"]);

        var items = Scan(snap);

        Assert.DoesNotContain(items, i => i.Kind == LeftoverKind.RegKey);
        Assert.DoesNotContain(_reg.Listed, k => k.Contains(@"\Microsoft", StringComparison.OrdinalIgnoreCase)
            || k.Contains(@"\Classes", StringComparison.OrdinalIgnoreCase) || k.Contains(@"\Policies", StringComparison.OrdinalIgnoreCase));
    }

    // ---------------- other ----------------

    private (ShortcutRef Lnk, StartupValueRef Run, TaskRef Task, ServiceRef Service) Dangling(string exe)
    {
        var lnk = FileAt(Path.Combine(StartMenu, "Discord.lnk"));
        const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var command = $"\"{exe}\" --start";
        _reg.AddKey(RegistryHive.CurrentUser, runKey, ("Discord", command));
        var run = new StartupValueRef(RegistryHive.CurrentUser, RegistryView.Registry64, runKey, "Discord", command, exe);
        var task = new TaskRef(@"\DiscordUpdate", exe);
        _tasks.Actions[task.Path] = [exe];
        var service = new ServiceRef("DiscordSvc", $"\"{exe}\"", exe);
        _services.Images[service.Name] = service.ImagePath;
        return (Ref(lnk, exe), run, task, service);
    }

    [Fact]
    public void Scan_DanglingShortcutRunTaskService()
    {
        var exe = Path.Combine(Local, "Discord", "Update.exe");
        var (lnk, run, task, service) = Dangling(exe);

        var items = Scan(Snap(shortcuts: [lnk], startup: [run, run with { View = RegistryView.Registry32 }], services: [service],
            tasks: [task, task]));

        var s = At(items, lnk.LnkPath);
        Assert.Equal(LeftoverLabel.Certain, s.Label);
        var r = Assert.Single(items, i => i.Kind == LeftoverKind.RegValue);
        Assert.Equal(new RegValueTarget(run), r.Target);
        Assert.Equal(LeftoverReason.DanglingStartup, r.Reason);
        var t = Assert.Single(items, i => i.Kind == LeftoverKind.Task);
        Assert.Equal(new TaskTarget(task), t.Target);
        Assert.Equal(LeftoverReason.DanglingTask, t.Reason);
        var v = Assert.Single(items, i => i.Kind == LeftoverKind.Service);
        Assert.Equal(new ServiceTarget(service), v.Target);
        Assert.Equal(LeftoverReason.DanglingService, v.Reason);
        foreach (var i in new[] { s, r, t, v })
        {
            Assert.Equal(LeftoverGroup.Other, i.Group);
            Assert.Equal(LeftoverLabel.Certain, i.Label);
            Assert.True(i.Selectable);
            Assert.True(i.DefaultSelected);
        }
    }

    [Fact]
    public void Scan_ExeStillThere_NoOtherRows()
    {
        var exe = FileAt(Path.Combine(Local, "Discord", "Update.exe"));
        var (lnk, run, task, service) = Dangling(exe);

        var items = Scan(Snap(shortcuts: [lnk], startup: [run], services: [service], tasks: [task]));

        Assert.DoesNotContain(items, i => i.Group == LeftoverGroup.Other);
    }

    [Fact]
    public void Scan_TaskWithOneLiveAction_NotListed()
    {
        var gone = Path.Combine(Local, "Discord", "Update.exe");
        var live = FileAt(P(@"tools\live.exe"));
        _tasks.Actions[@"\Mixed"] = [gone, live];

        var items = Scan(Snap(tasks: [new TaskRef(@"\Mixed", gone), new TaskRef(@"\Mixed", live)]));

        Assert.DoesNotContain(items, i => i.Kind == LeftoverKind.Task);
    }

    [Fact]
    public void Scan_RunValueChanged_NotListed()
    {
        var exe = Path.Combine(Local, "Discord", "Update.exe");
        var (_, run, _, _) = Dangling(exe);
        _reg.AddKey(RegistryHive.CurrentUser, run.KeyPath, ("Discord", @"""C:\New\Discord.exe"""), ("Other", run.Command + " --x"));

        var items = Scan(Snap(startup: [run, run with { ValueName = "Other" }, run with { KeyPath = @"Software\Other\Run" }]));

        Assert.DoesNotContain(items, i => i.Kind == LeftoverKind.RegValue);
    }

    [Fact]
    public void Scan_TaskNowStartingLiveProgram_NotListed()
    {
        var gone = Path.Combine(Local, "Discord", "Update.exe");
        _tasks.Actions[@"\Changed"] = [FileAt(P(@"tools\live.exe"))];

        var items = Scan(Snap(tasks: [new TaskRef(@"\Changed", gone)]));

        Assert.DoesNotContain(items, i => i.Kind == LeftoverKind.Task);
    }

    [Fact]
    public void Scan_ServiceNowStartingLiveProgramOrUnlisted_NotListed()
    {
        var gone = Path.Combine(Local, "Discord", "Update.exe");
        var live = FileAt(P(@"tools\live.exe"));
        _services.Images["Changed"] = $"\"{live}\" --data {gone}";
        _services.Unlisted.Add("Unlisted");

        var items = Scan(Snap(services: [new ServiceRef("Changed", gone, gone), new ServiceRef("Unlisted", gone, gone)]));

        Assert.DoesNotContain(items, i => i.Kind == LeftoverKind.Service);
    }

    [Fact]
    public void Scan_MicrosoftTaskOrRelativeExe_NotListed()
    {
        _tasks.Actions[@"\Microsoft\Windows\Foo"] = [Path.Combine(Local, "gone.exe")];
        _tasks.Actions[@"\Rel"] = ["gone.exe"];

        var items = Scan(Snap(tasks: [new TaskRef(@"\Microsoft\Windows\Foo", Path.Combine(Local, "gone.exe")), new TaskRef(@"\Rel", "gone.exe")]));

        Assert.DoesNotContain(items, i => i.Kind == LeftoverKind.Task);
    }

    [Fact]
    public void Scan_RunningService_NotSelectable()
    {
        var exe = Path.Combine(Local, "Discord", "Update.exe");
        var (_, _, _, service) = Dangling(exe);
        _services.Running.Add(service.Name);

        var item = Assert.Single(Scan(Snap(services: [service])), i => i.Kind == LeftoverKind.Service);

        Assert.Equal(LeftoverLabel.Certain, item.Label);
        Assert.False(item.Selectable);
        Assert.False(item.DefaultSelected);
        Assert.Equal("running", item.Note);
    }

    // ---------------- admin ----------------

    [Fact]
    public void Scan_NotElevated_MachineItemsRequireAdmin()
    {
        var exe = Path.Combine(Local, "Discord", "Update.exe");
        var (_, _, task, service) = Dangling(exe);
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Discord");
        var pf = Dir(Path.Combine(Pf, "Discord"));
        var pd = Dir(Path.Combine(Pd, "Discord"));
        var local = Dir(Path.Combine(Local, "Discord"));
        var snap = Snap(services: [service], tasks: [task]);

        var items = Scan(snap, elevated: false);

        foreach (var i in new[] { Assert.Single(items, i => i.Kind == LeftoverKind.RegKey), At(items, pf), At(items, pd),
                     Assert.Single(items, i => i.Kind == LeftoverKind.Service), Assert.Single(items, i => i.Kind == LeftoverKind.Task) })
        {
            Assert.True(i.RequiresAdmin);
            Assert.False(i.Selectable);
            Assert.False(i.DefaultSelected);
        }
        var l = At(items, local);
        Assert.False(l.RequiresAdmin);
        Assert.True(l.DefaultSelected);

        var elevatedItems = Scan(snap, elevated: true);
        Assert.All(elevatedItems.Where(i => i.RequiresAdmin), i => Assert.True(i.Selectable && i.DefaultSelected));
        Assert.Equal(5, elevatedItems.Count(i => i.RequiresAdmin));
    }

    // ---------------- rows ----------------

    [Fact]
    public void Scan_SamePathFromTwoRules_OneRow()
    {
        var folder = Dir(Path.Combine(Local, "Discord"));

        var items = Scan(Snap(folder + @"\"));

        var item = At(items, folder);
        Assert.Equal(LeftoverReason.InstallFolder, item.Reason);
    }

    [Fact]
    public void Scan_IdsUniqueAndStable()
    {
        FileAt(Path.Combine(Local, "Discord", "big.bin"), 9000);
        FileAt(Path.Combine(Pd, "Discord", "small.bin"), 100);
        FileAt(Path.Combine(Roaming, "discord", "Cache", "c"), 5000);
        _reg.AddKey(RegistryHive.CurrentUser, @"Software\Discord");
        var exe = Path.Combine(Local, "Discord", "gone.exe");
        var (lnk, run, _, _) = Dangling(exe);
        var snap = Snap(Path.Combine(Local, "Discord"), shortcuts: [lnk], startup: [run]);

        var a = Scan(snap);
        var b = Scan(snap);

        Assert.Equal(a.Select(i => i.Id), Enumerable.Range(1, a.Count).Select(n => "L" + n));
        Assert.Equal(a.Select(i => (i.Id, i.Location)), b.Select(i => (i.Id, i.Location)));
        Assert.Equal(a.Select(i => i.Group).Order(), a.Select(i => i.Group));
        foreach (var g in a.GroupBy(i => i.Group))
            Assert.Equal(g.Select(i => i.SizeBytes ?? -1).OrderDescending(), g.Select(i => i.SizeBytes ?? -1));
        Assert.Equal(LeftoverReason.InstallFolder, a[0].Reason);
    }

    // ---------------- fix round 1 ----------------

    private static string Unc(string path) => @"\\localhost\" + path[0] + "$" + path[2..];

    [Fact]
    public void Scan_UncOrDevicePaths_NeverListed()
    {
        var ssh = Dir(Path.Combine(_env.UserProfile, ".ssh"));
        var folder = Dir(Path.Combine(Local, "Discord"));
        var gone = Path.Combine(Local, "Discord", "Update.exe");
        foreach (var raw in new[] { Unc(ssh), @"\\?\" + ssh, "//?/" + ssh.Replace('\\', '/'), @"\\.\" + folder, Unc(folder) })
            Assert.DoesNotContain(Scan(Snap(raw)), i => i.Reason == LeftoverReason.InstallFolder);

        var lnk = FileAt(Path.Combine(StartMenu, "Discord.lnk"));
        var uncTarget = @"\\localhost\nope$\Update.exe";
        _lnkTargets[@"\\?\" + lnk] = gone;
        _lnkTargets[lnk] = uncTarget;
        const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        _reg.AddKey(RegistryHive.CurrentUser, runKey, ("Discord", $"\"{uncTarget}\""));
        _tasks.Actions[@"\DiscordUpdate"] = [uncTarget];
        _services.Images["DiscordSvc"] = $"\"{uncTarget}\"";
        var snap = Snap(
            shortcuts: [new ShortcutRef(@"\\?\" + lnk, gone), new ShortcutRef(lnk, uncTarget)],
            startup: [new StartupValueRef(RegistryHive.CurrentUser, RegistryView.Registry64, runKey, "Discord", $"\"{uncTarget}\"", uncTarget)],
            services: [new ServiceRef("DiscordSvc", $"\"{uncTarget}\"", uncTarget)],
            tasks: [new TaskRef(@"\DiscordUpdate", uncTarget)]);

        Assert.DoesNotContain(Scan(snap), i => i.Group == LeftoverGroup.Other);
    }

    [Fact]
    public void Scan_FolderContainingPersonalFolder_PersonalNotPreselected()
    {
        var data = Dir(P(@"Drive\Data"));
        var docs = Dir(Path.Combine(data, "Documents"));
        var env = new FakeEnvironmentInfo
        {
            UserProfile = _env.UserProfile, OneDriveDir = docs,
            KnownFolders = new Dictionary<KnownFolder, string>(_env.KnownFolders),
        };

        // The classifier knows the relocated folder, the protection rules do not: still never preselected.
        var item = At(Scanner(new PersonalDataClassifier(env)).Scan(Snap(data), [], true), data);
        Assert.Equal(LeftoverLabel.Personal, item.Label);
        Assert.True(item.IsPersonalFolder);
        Assert.False(item.DefaultSelected);
    }

    [Theory]
    [InlineData(@"User Data\Default\Preferences")]
    [InlineData(@"Profile\prefs.js")]
    [InlineData(@"a\Profiles\x")]
    [InlineData(@"a\b\Saves\slot1")]
    [InlineData(@"a\b\game.sav")]
    public void Scan_FolderHoldingUserData_CappedAtPersonal(string inside)
    {
        var folder = Dir(Path.Combine(Local, "Discord"));
        FileAt(Path.Combine(folder, inside));
        var roaming = Dir(Path.Combine(Roaming, "discord"));
        FileAt(Path.Combine(roaming, "Cache", inside));

        var items = Scan(Snap(folder));

        foreach (var i in new[] { At(items, folder), At(items, Path.Combine(roaming, "Cache")) })
        {
            Assert.Equal(LeftoverLabel.Personal, i.Label);
            Assert.True(i.Selectable);
            Assert.False(i.DefaultSelected);
            Assert.Equal("user_data", i.Note);
        }
    }

    [Fact]
    public void Scan_UserDataDeeperThanThreeLevels_NotCapped()
    {
        var folder = Dir(Path.Combine(Local, "Discord"));
        FileAt(Path.Combine(folder, @"a\b\c\Profile\x"));
        FileAt(Path.Combine(folder, @"a\b\c\game.sav"));

        var item = At(Scan(Snap(folder)), folder);

        Assert.Equal(LeftoverLabel.Certain, item.Label);
        Assert.True(item.DefaultSelected);
    }

    [Fact]
    public void Scan_RemainingWithSameDisplayName_IsSuspicious()
    {
        _reg.AddKey(RegistryHive.LocalMachine, @"SOFTWARE\Python");
        var snap = Snap(display: "Python 3.12", publisher: "Python Software Foundation", exes: ["python"]);

        var item = Assert.Single(Scan(snap, [new InstalledProgram("Python 3.12", "Python Software Foundation", null)]),
            i => i.Kind == LeftoverKind.RegKey);

        Assert.Equal(LeftoverLabel.Suspicious, item.Label);
        Assert.False(item.DefaultSelected);
        Assert.Equal("Python 3.12", item.Note);
    }

    [Fact]
    public void Scan_EmptyStartMenuFolderOfRemainingProgram_Suspicious()
    {
        var lnk = FileAt(Path.Combine(StartMenu, "Discord Inc", "Discord.lnk"));
        var snap = Snap(shortcuts: [Ref(lnk, Path.Combine(Local, "Discord", "Update.exe"))]);

        var folder = At(Scan(snap, [new InstalledProgram("Discord Canary", null, null)]), Path.Combine(StartMenu, "Discord Inc"));

        Assert.Equal(LeftoverLabel.Suspicious, folder.Label);
        Assert.False(folder.DefaultSelected);
        Assert.Equal("Discord Canary", folder.Note);
    }

    [Fact]
    public void Scan_ShortcutLiveTargetExistsOrUnreadable_NotListed()
    {
        var live = FileAt(P(@"tools\Discord.exe"));
        var gone = Path.Combine(Local, "Discord", "Update.exe");
        var retargeted = FileAt(Path.Combine(StartMenu, "Retargeted.lnk"));
        _lnkTargets[retargeted] = live;
        var unreadable = FileAt(Path.Combine(StartMenu, "Unreadable.lnk"));

        var items = Scan(Snap(shortcuts: [new ShortcutRef(retargeted, gone), new ShortcutRef(unreadable, gone)]));

        Assert.DoesNotContain(items, i => i.Group == LeftoverGroup.Other);
    }

    // ---------------- fakes ----------------

    private sealed class FakeShortcuts(Dictionary<string, string?> targets) : IShortcutReader
    {
        public string? TargetOf(string lnkPath) => targets.GetValueOrDefault(lnkPath);
        public string? AppIdOf(string lnkPath) => null;
    }

    private sealed class FakeRegistry : IRegistryAccess
    {
        private readonly Dictionary<string, Dictionary<string, object>> _keys = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Listed { get; } = [];
        public int Deletes { get; private set; }

        private static string K(RegistryHive hive, string path) => hive + "\\" + path;

        /// <summary>Adds the key (and its parents) in the 64-bit view; values replace earlier ones of the same name.</summary>
        public void AddKey(RegistryHive hive, string path, params (string Name, object Value)[] values)
        {
            var parts = path.Split('\\');
            for (var i = 1; i <= parts.Length; i++)
                _keys.TryAdd(K(hive, string.Join('\\', parts[..i])), new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase));
            foreach (var (n, v) in values) _keys[K(hive, path)][n] = v;
        }

        public IReadOnlyList<string> SubKeyNames(RegistryHive hive, RegistryView view, string keyPath)
        {
            Listed.Add(K(hive, keyPath));
            if (view != RegistryView.Registry64) return [];
            var prefix = K(hive, keyPath) + "\\";
            return _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !k[prefix.Length..].Contains('\\'))
                .Select(k => k[prefix.Length..]).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public bool KeyExists(RegistryHive hive, RegistryView view, string keyPath) => _keys.ContainsKey(K(hive, keyPath));

        public (int SubKeys, int Values) Counts(RegistryHive hive, RegistryView view, string keyPath) =>
            _keys.TryGetValue(K(hive, keyPath), out var v)
                ? (_keys.Keys.Count(k => k.StartsWith(K(hive, keyPath) + "\\", StringComparison.OrdinalIgnoreCase)
                    && !k[(K(hive, keyPath).Length + 1)..].Contains('\\')), v.Count)
                : (int.MaxValue, int.MaxValue);

        public (object? Value, RegistryValueKind Kind)? ReadValue(RegistryHive hive, RegistryView view, string keyPath, string name) =>
            _keys.TryGetValue(K(hive, keyPath), out var v) && v.TryGetValue(name, out var value) ? (value, RegistryValueKind.String) : null;

        public void DeleteKeyTree(RegistryHive hive, RegistryView view, string keyPath) => Deletes++;
        public void DeleteValue(RegistryHive hive, RegistryView view, string keyPath, string name) => Deletes++;
    }

    /// <summary>Services by name with their current ImagePath.</summary>
    private sealed class FakeServices : IServiceStore
    {
        public Dictionary<string, string> Images { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Present for Exists but missing from ListWin32 (e.g. the listing could not read it).</summary>
        public HashSet<string> Unlisted { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<ServiceRef> ListWin32() =>
            Images.Select(kv => new ServiceRef(kv.Key, kv.Value, UninstallCommandParser.ExePathOf(kv.Value, File.Exists))).ToList();
        public bool Exists(string name) => Images.ContainsKey(name) || Unlisted.Contains(name);
        public bool IsStopped(string name) => !Running.Contains(name);
        public void Delete(string name) => throw new InvalidOperationException("scanner must not delete");
    }

    /// <summary>Tasks by path with their actions' programs; List() gives the actions whose program exists, like the real store.</summary>
    private sealed class FakeTasks : ITaskStore
    {
        public Dictionary<string, string[]> Actions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<TaskRef> List() =>
            Actions.SelectMany(kv => kv.Value.Where(File.Exists).Select(e => new TaskRef(kv.Key, e))).ToList();
        public bool Exists(string taskPath) => Actions.ContainsKey(taskPath);
        public string ExportXml(string taskPath) => throw new InvalidOperationException("scanner must not export");
        public void Delete(string taskPath) => throw new InvalidOperationException("scanner must not delete");
    }
}

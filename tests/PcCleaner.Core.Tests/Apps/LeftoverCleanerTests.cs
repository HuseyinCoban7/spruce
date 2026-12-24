using Microsoft.Win32;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class LeftoverCleanerTests : IDisposable
{
    private const long MB = 1_048_576;
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly DateTime Now = new(2026, 11, 26, 14, 5, 9);

    private readonly TempTree _t = new();
    private readonly FakeEnvironmentInfo _env;
    private readonly List<string> _log = [];
    private readonly LoggingBin _bin;
    private readonly FakeRecycleBinInfo _binInfo = new() { Bytes = 0, Count = 0 };
    private readonly FakeRegistry _reg;
    private readonly FakeExporter _exporter;
    private readonly FakeServices _services;
    private readonly FakeTasks _tasks;
    private readonly FakeInventory _inventory = new();
    private readonly FakeStore _store = new();
    private int _n;
    private bool _noBackupFolder;
    private bool _elevatedCleaner;

    public LeftoverCleanerTests()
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
            },
        };
        _bin = new LoggingBin(_log);
        _reg = new FakeRegistry(_log);
        _exporter = new FakeExporter(_log);
        _services = new FakeServices(_log);
        _tasks = new FakeTasks(_log);
    }

    public void Dispose() => _t.Dispose();

    private string P(string rel) => Path.Combine(_t.Root, rel);
    private string Local => _env.LocalAppData;
    private string Roaming => _env.RoamingAppData;
    private string Backups => P("Backups");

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

    private LeftoverCleaner Cleaner()
    {
        var protection = new ProtectionService(_env, new SettingsStore(P("settings.json")));
        var actions = new DiskActions(protection, new PersonalDataClassifier(_env), _bin);
        var markers = new LiveMarkers(_t.Root, new BroadMarkerRoots(_env));
        return new LeftoverCleaner(actions, _reg, _exporter, _services, _tasks, markers, _inventory, _store, _bin, _binInfo,
            _noBackupFolder ? null : Backups, @"C:\", () => Now, elevated: _elevatedCleaner);
    }

    private static readonly UninstallKeyRef Key =
        new(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Discord");

    private static UninstallSnapshot Snap(AppKind kind = AppKind.Classic) =>
        new(kind, "Discord", "Discord", "Discord Inc.", "1.0", InstallScope.User, null, null,
            kind == AppKind.Classic ? Key : null, kind == AppKind.Store ? "Discord_1.0_x64__abc" : null,
            kind == AppKind.Store ? "Discord_abc" : null, [], [], [], [], [], Now);

    private LeftoverItem Item(LeftoverKind kind, LeftoverTarget target, string? name = null, long? size = 10, bool selectable = true,
        bool admin = false, bool personal = false, ProtectionWaiver waiver = ProtectionWaiver.None,
        LeftoverLabel label = LeftoverLabel.Certain)
    {
        var group = kind switch
        {
            LeftoverKind.Folder or LeftoverKind.File => LeftoverGroup.Files,
            LeftoverKind.RegKey => LeftoverGroup.Registry,
            _ => LeftoverGroup.Other,
        };
        return new LeftoverItem("L" + ++_n, group, kind, name ?? kind.ToString(), "loc", size, label, LeftoverReason.ExactName,
            selectable, true, admin, personal, waiver, null, target);
    }

    private LeftoverItem FolderItem(string path, long? size = 10, ProtectionWaiver waiver = ProtectionWaiver.None, bool personal = false) =>
        Item(LeftoverKind.Folder, new FileTarget(path), Path.GetFileName(path), size, waiver: waiver, personal: personal);

    /// <summary>A real folder with one file of <paramref name="size"/> bytes.</summary>
    private string LeftoverDir(string path, long size = 10)
    {
        FileAt(Path.Combine(path, "data.bin"), size);
        return path;
    }

    private LeftoverItem RunValueItem(string name = "Discord", RegistryHive hive = RegistryHive.CurrentUser)
    {
        var command = "\"" + P(@"gone\Update.exe") + "\" --start";
        _reg.SetValue(hive, Run, name, command);
        return Item(LeftoverKind.RegValue, new RegValueTarget(new StartupValueRef(hive, RegistryView.Registry64, Run, name, command,
            P(@"gone\Update.exe"))), name, null, admin: hive == RegistryHive.LocalMachine);
    }

    private LeftoverItem KeyItem(string path = @"Software\Discord", RegistryHive hive = RegistryHive.CurrentUser,
        RegistryView view = RegistryView.Registry64)
    {
        _reg.AddKey(hive, path);
        return Item(LeftoverKind.RegKey, new RegKeyTarget(hive, view, path), path, null, admin: hive == RegistryHive.LocalMachine);
    }

    private LeftoverItem TaskItem(string path = @"\DiscordUpdate")
    {
        _tasks.Present.Add(path);
        return Item(LeftoverKind.Task, new TaskTarget(new TaskRef(path, P(@"gone\Update.exe"))), path, null, admin: true);
    }

    private LeftoverItem ServiceItem(string name = "DiscordSvc", bool running = false)
    {
        var exe = P(@"gone\svc.exe");
        _services.Images[name] = "\"" + exe + "\" -k";
        if (running) _services.Running.Add(name);
        return Item(LeftoverKind.Service, new ServiceTarget(new ServiceRef(name, "\"" + exe + "\" -k", exe)), name, null, admin: true);
    }

    private LeftoverCleanResult Clean(IReadOnlyList<LeftoverItem> selected, IReadOnlyList<LeftoverItem>? notSelected = null,
        bool personalConfirmed = true, bool elevated = true, UninstallSnapshot? snap = null) =>
        Cleaner().Clean(snap ?? Snap(), selected, notSelected ?? [], personalConfirmed, elevated, null, CancellationToken.None);

    private static string? Reason(LeftoverCleanResult r, LeftoverItem item) => r.Skipped.SingleOrDefault(s => s.Id == item.Id)?.Reason;

    // ---------------- order ----------------

    [Fact]
    public void Clean_OrderIsOtherRegistryFiles()
    {
        var folder = LeftoverDir(P(@"Users\u\AppData\Local\Discord"));
        var lnk = FileAt(P(@"Users\u\AppData\Local\Links\Discord.lnk"));
        var items = new[]
        {
            FolderItem(folder), KeyItem(), Item(LeftoverKind.Shortcut, new FileTarget(lnk)), RunValueItem(), TaskItem(), ServiceItem(),
        };

        var r = Clean(items);

        Assert.Empty(r.Skipped);
        Assert.Equal(6, r.Cleaned);
        Assert.Equal(["bin:" + lnk, "value:Discord", @"task:\DiscordUpdate", "service:DiscordSvc", @"key:Software\Discord", "bin:" + folder],
            _log.Where(l => !l.StartsWith("export:") && !l.StartsWith("xml:")).ToList());
    }

    // ---------------- backups ----------------

    // R22: the elevated cleaner makes its run folder owned by Administrators (here unelevated, so it cannot): nothing is
    // backed up, so nothing is deleted, and no folder is left behind.
    [UnelevatedFact]
    public void Clean_ElevatedCleaner_AdminOwnedRunFolder_RefusedUnelevated_KeyKept()
    {
        _elevatedCleaner = true;
        var key = KeyItem();

        var r = Clean([key]);

        Assert.Equal("backup_failed", Reason(r, key));
        Assert.Null(r.BackupFolder);
        Assert.True(!Directory.Exists(Backups) || !Directory.EnumerateFileSystemEntries(Backups).Any());
    }

    // The elevated copy does not trust <data>\Yedekler (spec §2.5 F3): nothing is backed up there, so nothing is deleted.
    [Fact]
    public void Clean_NoBackupFolder_KeyNotDeleted_NothingWritten()
    {
        _noBackupFolder = true;
        var key = KeyItem();

        var r = Clean([key]);

        Assert.Equal("backup_failed", Reason(r, key));
        Assert.Empty(_log);
        Assert.Equal(0, r.BackedUp);
        Assert.Null(r.BackupFolder);
        Assert.False(Directory.Exists(Backups));
    }

    [Fact]
    public void Clean_BackupFailed_KeyNotDeleted()
    {
        _exporter.Succeed = false;
        var key = KeyItem();

        var r = Clean([key]);

        Assert.Equal("backup_failed", Reason(r, key));
        Assert.Equal([@"export:CurrentUser|Registry64|Software\Discord"], _log);
        Assert.Equal(0, r.BackedUp);
        Assert.Null(r.BackupFolder);
    }

    [Theory]
    [InlineData("Disc\rord")]
    [InlineData("Disc\nord")]
    [InlineData("Disc\0ord")]
    public void Clean_RunValueNameWithLineBreakOrNul_BackupFailed_NotDeleted(string name)
    {
        // A .reg file cannot restore such a name: the backup would be useless, so nothing is deleted.
        var value = RunValueItem(name);

        var r = Clean([value]);

        Assert.Equal("backup_failed", Reason(r, value));
        Assert.Empty(_log);
        Assert.Equal(0, r.BackedUp);
    }

    [Fact]
    public void Clean_ManifestWriteFails_ValueAndTaskNotDeleted()
    {
        var task = TaskItem();
        var value = RunValueItem();
        // manifest.json becomes a folder once the backup folder exists: every manifest update fails.
        _tasks.OnExport = () => Directory.CreateDirectory(Path.Combine(Assert.Single(Directory.GetDirectories(Backups)), "manifest.json"));

        var r = Clean([task, value]);

        Assert.Equal("backup_failed", Reason(r, task));
        Assert.Equal("backup_failed", Reason(r, value));
        Assert.Equal([@"xml:\DiscordUpdate"], _log);
        Assert.Equal(0, r.BackedUp);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Clean_TaskExportEmptyOrThrowing_TaskNotDeleted(string? xml)
    {
        _tasks.Xml = xml;
        _tasks.ExportThrows = xml is null;
        var task = TaskItem();

        var r = Clean([task]);

        Assert.Equal("backup_failed", Reason(r, task));
        Assert.Equal([@"xml:\DiscordUpdate"], _log);
        Assert.Equal(0, r.BackedUp);
    }

    [Fact]
    public void Clean_ServiceExportFails_ServiceNotDeleted()
    {
        _exporter.Succeed = false;
        var service = ServiceItem();

        var r = Clean([service]);

        Assert.Equal("backup_failed", Reason(r, service));
        Assert.Equal([@"export:LocalMachine|Registry64|SYSTEM\CurrentControlSet\Services\DiscordSvc"], _log);
        Assert.Equal(0, r.BackedUp);
    }

    [Fact]
    public void Clean_KeyBackedUpThenDeleted()
    {
        var key = KeyItem();

        var r = Clean([key]);

        Assert.Equal([@"export:CurrentUser|Registry64|Software\Discord", @"key:Software\Discord"], _log);
        Assert.Equal(1, r.BackedUp);
        Assert.NotNull(r.BackupFolder);
        Assert.StartsWith(Backups, r.BackupFolder);
        Assert.Single(Directory.EnumerateFiles(r.BackupFolder!, "*.reg"));
        Assert.True(File.Exists(Path.Combine(r.BackupFolder!, "manifest.json")));
    }

    [Fact]
    public void Clean_RunValueBackedUpThenDeleted()
    {
        var value = RunValueItem();

        var r = Clean([value]);

        Assert.Equal(["value:Discord"], _log);
        Assert.Equal(1, r.BackedUp);
        Assert.Equal(1, r.Cleaned);
        var file = Assert.Single(Directory.EnumerateFiles(r.BackupFolder!, "*.reg"));
        Assert.Contains("\"Discord\"=", File.ReadAllText(file));
    }

    [Fact]
    public void Clean_RunValueChanged_NotDeleted()
    {
        var value = RunValueItem();
        _reg.SetValue(RegistryHive.CurrentUser, Run, "Discord", "\"C:\\Other\\Other.exe\"");

        var r = Clean([value]);

        Assert.Equal("changed", Reason(r, value));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_RunValueOutsideRunKeys_Protected()
    {
        _reg.SetValue(RegistryHive.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon", "Shell", "explorer.exe");
        var item = Item(LeftoverKind.RegValue, new RegValueTarget(new StartupValueRef(RegistryHive.CurrentUser, RegistryView.Registry64,
            @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon", "Shell", "explorer.exe", null)));

        var r = Clean([item]);

        Assert.Equal("protected", Reason(r, item));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_RunningService_Skipped()
    {
        var running = ServiceItem("Running", running: true);
        var stopped = ServiceItem("Stopped");

        var r = Clean([running, stopped]);

        Assert.Equal("running", Reason(r, running));
        Assert.Null(Reason(r, stopped));
        Assert.Equal([@"export:LocalMachine|Registry64|SYSTEM\CurrentControlSet\Services\Stopped", "service:Stopped"], _log);
        Assert.Equal(1, r.BackedUp);
    }

    [Fact]
    public void Clean_ServiceWhoseProgramExistsAgain_Changed()
    {
        var item = ServiceItem();
        FileAt(P(@"gone\svc.exe"));

        var r = Clean([item]);

        Assert.Equal("changed", Reason(r, item));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_Task_XmlThenDelete()
    {
        var task = TaskItem();

        var r = Clean([task]);

        Assert.Equal([@"xml:\DiscordUpdate", @"task:\DiscordUpdate"], _log);
        Assert.Equal(1, r.BackedUp);
        var xml = Assert.Single(Directory.EnumerateFiles(r.BackupFolder!, "*.xml"));
        Assert.Contains("DiscordUpdate", File.ReadAllText(xml));
    }

    [Fact]
    public void Clean_MicrosoftTask_Protected()
    {
        var task = TaskItem(@"\Microsoft\Windows\Defrag\ScheduledDefrag");

        var r = Clean([task]);

        Assert.Equal("protected", Reason(r, task));
        Assert.Empty(_log);
    }

    [Theory]
    [InlineData(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows")]
    [InlineData(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft")]
    [InlineData(RegistryHive.CurrentUser, @"Software\Classes\Discord")]
    [InlineData(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Discord")]
    [InlineData(RegistryHive.LocalMachine, "SOFTWARE")]
    [InlineData(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node")]
    [InlineData(RegistryHive.LocalMachine, "")]
    [InlineData(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Discord")]
    [InlineData(RegistryHive.CurrentUser, @"Software\\Discord")]
    [InlineData(RegistryHive.Users, @"Software\Discord")]
    public void Clean_ProtectedKey_NeverTouched(RegistryHive hive, string path)
    {
        var key = KeyItem(path, hive, RegistryView.Registry32);

        var r = Clean([key]);

        Assert.Equal("protected", Reason(r, key));
        Assert.Empty(_log);
    }

    private const string WowUninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private static UninstallSnapshot WithSiblings(params string[] keyPaths) => Snap() with
    {
        Siblings = keyPaths.Select(p => new SiblingInfo("FC 27", AppKind.Classic,
            new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64, p), null)).ToList(),
    };

    private LeftoverItem SiblingKeyItem(string path)
    {
        _reg.SetValue(RegistryHive.LocalMachine, path, "DisplayName", "FC 27");
        return Item(LeftoverKind.RegKey, new RegKeyTarget(RegistryHive.LocalMachine, RegistryView.Registry64, path), "FC 27", null, admin: true);
    }

    [Fact]
    public void Clean_SiblingUninstallKey_BackedUpThenDeleted()
    {
        var path = WowUninstall + @"\{B736B172-0000-0000-0000-000000000001}";
        var item = SiblingKeyItem(path);

        var r = Clean([item], snap: WithSiblings(path));

        Assert.Null(Reason(r, item));
        Assert.Equal(["export:LocalMachine|Registry64|" + path, "key:" + path], _log);
        Assert.Equal(1, r.BackedUp);
    }

    [Fact]
    public void Clean_UninstallKey_NotAnUninstallerlessSibling_Protected()
    {
        var notSibling = SiblingKeyItem(WowUninstall + @"\Other");
        var withUninstaller = SiblingKeyItem(WowUninstall + @"\Tools");
        _reg.SetValue(RegistryHive.LocalMachine, WowUninstall + @"\Tools", "UninstallString", "\"C:\\x\\u.exe\"");
        var nested = SiblingKeyItem(WowUninstall + @"\A\B");
        var root = SiblingKeyItem(WowUninstall);

        var r = Clean([notSibling, withUninstaller, nested, root], snap: WithSiblings(WowUninstall + @"\Tools", WowUninstall + @"\A\B", WowUninstall));

        Assert.All(new[] { notSibling, withUninstaller, nested, root }, i => Assert.Equal("protected", Reason(r, i)));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_SiblingKeyRenamedSinceScan_Protected()
    {
        var path = WowUninstall + @"\{B736B172-0000-0000-0000-000000000001}";
        var item = SiblingKeyItem(path);
        _reg.SetValue(RegistryHive.LocalMachine, path, "DisplayName", "Another Program");

        var r = Clean([item], snap: WithSiblings(path));

        Assert.Equal("protected", Reason(r, item));
        Assert.Empty(_log);
    }

    // ---------------- still installed ----------------

    [Fact]
    public void Clean_StillInstalled_SkipsEverything()
    {
        _inventory.Installed = true;
        var folder = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\Discord")));
        var items = new[] { folder, KeyItem(), RunValueItem(), TaskItem(), ServiceItem() };

        var r = Clean(items);

        Assert.Equal(items.Length, r.Skipped.Count);
        Assert.All(r.Skipped, s => Assert.Equal("still_installed", s.Reason));
        Assert.Empty(_log);
        Assert.Equal(0, r.Cleaned);
        Assert.Equal([Key], _inventory.Asked);
    }

    [Fact]
    public void Clean_StoreFamilyStillInstalled_SkipsEverything()
    {
        // Another version of the same package (an update, another architecture) is installed: its data is still in use.
        _store.Installed = true;
        var folder = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\Packages\Discord_abc")));

        var r = Clean([folder], snap: Snap(AppKind.Store));

        Assert.Equal("still_installed", Reason(r, folder));
        Assert.Empty(_log);
        Assert.Equal(["Discord_abc"], _store.Asked);
    }

    [Fact]
    public void Clean_StoreWithoutFamily_SkipsEverything()
    {
        var folder = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\Packages\Discord_abc")));

        var r = Clean([folder], snap: Snap(AppKind.Store) with { PackageFamilyName = null });

        Assert.Equal("still_installed", Reason(r, folder));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_StoreRemoved_Cleans()
    {
        var folder = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\Packages\Discord_abc")));

        var r = Clean([folder], snap: Snap(AppKind.Store));

        Assert.Empty(r.Skipped);
        Assert.Equal(1, r.Cleaned);
    }

    // ---------------- files ----------------

    [Fact]
    public void Clean_FolderBecameProject_Skipped()
    {
        var project = LeftoverDir(P(@"Users\u\AppData\Local\Discord"));
        var linked = Dir(P(@"Users\u\AppData\Local\DiscordLinked"));
        var projectItem = FolderItem(project);
        var linkItem = FolderItem(linked);
        // After the selection: one folder became a project, the other a junction.
        FileAt(Path.Combine(project, "sub", "package.json"));
        Directory.Delete(linked);
        Dir(P("elsewhere"));
        _t.Junction(@"Users\u\AppData\Local\DiscordLinked", "elsewhere");

        var r = Clean([projectItem, linkItem]);

        Assert.Equal("project", Reason(r, projectItem));
        Assert.Equal("link", Reason(r, linkItem));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_MarkerCacheNotReusedAcrossCleans()
    {
        var folder = LeftoverDir(P(@"Users\u\AppData\Local\Vendor\Discord"));
        var cleaner = Cleaner();
        // A first clean reads the (marker-free) ancestors; then the parent becomes a project.
        _bin.Capacity = 0;
        cleaner.Clean(Snap(), [FolderItem(folder)], [], true, true, null, CancellationToken.None);
        FileAt(P(@"Users\u\AppData\Local\Vendor\package.json"));
        _bin.Capacity = long.MaxValue;

        var item = FolderItem(folder);
        var r = cleaner.Clean(Snap(), [item], [], true, true, null, CancellationToken.None);

        Assert.Equal("project", Reason(r, item));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_ProjectAboveFolder_Skipped()
    {
        FileAt(P(@"Users\u\AppData\Local\Repo\package.json"));
        var item = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\Repo\Discord")));

        var r = Clean([item]);

        Assert.Equal("project", Reason(r, item));
    }

    [Fact]
    public void Clean_AncestorIsJunction_Link()
    {
        // The folder itself is real, but a folder above it was turned into a junction after the scan.
        var target = Dir(P("elsewhere"));
        LeftoverDir(Path.Combine(target, "Discord"));
        Dir(Local);
        var vendor = _t.Junction(@"Users\u\AppData\Local\Vendor", "elsewhere");
        var item = FolderItem(Path.Combine(vendor, "Discord"));

        var r = Clean([item]);

        Assert.Equal("link", Reason(r, item));
        Assert.Empty(_log);
        Assert.True(Directory.Exists(Path.Combine(target, "Discord")));
    }

    [ShortNamesFact]
    public void Clean_ShortNameOfProtectedFolder_NotDeleted()
    {
        // The session file (user-writable) names .ssh by its 8.3 alias: the protection rules must still see .ssh.
        var ssh = LeftoverDir(P(@"Users\u\.ssh"));
        var alias = ShortNames.Of(ssh);
        Assert.Contains("~", Path.GetFileName(alias));
        var item = FolderItem(alias);

        var r = Clean([item]);

        Assert.Equal("protected", Reason(r, item));
        Assert.Empty(_log);
        Assert.True(Directory.Exists(ssh));
    }

    [Theory]
    [InlineData(@"\\localhost\c$\Temp\x")]
    [InlineData(@"relative\x")]
    [InlineData(@"C:\x:stream")]
    public void Clean_NonDrivePath_Protected(string path)
    {
        var item = FolderItem(path);

        var r = Clean([item]);

        Assert.Equal("protected", Reason(r, item));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_MissingFolder_NotFound()
    {
        var item = FolderItem(P(@"Users\u\AppData\Local\Gone"));

        Assert.Equal("not_found", Reason(Clean([item]), item));
    }

    [Fact]
    public void Clean_BudgetApplied()
    {
        _bin.Capacity = 10 * MB;
        var a = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\A"), 8 * MB), 8 * MB);
        var b = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\B"), 8 * MB), 8 * MB);

        var r = Clean([a, b]);

        Assert.Equal(1, r.Cleaned);
        Assert.Equal("bin_full", Reason(r, b));
        Assert.Equal(8 * MB, r.RecycledBytes);
    }

    [Fact]
    public void Clean_FailedRecycle_WhatItMovedUsesTheBudget()
    {
        _bin.Capacity = 10 * MB;
        var a = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\A"), 8 * MB), 8 * MB);
        var b = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\B"), 8 * MB), 8 * MB);
        _bin.OnSend = path =>
        {
            if (!path.EndsWith(@"\A", StringComparison.Ordinal)) return true;
            _binInfo.Bytes = 7 * MB; // the shell failed after moving most of the folder
            return false;
        };

        var r = Clean([a, b]);

        Assert.Equal("failed", Reason(r, a));
        Assert.Equal("bin_full", Reason(r, b));
        Assert.Equal(0, r.RecycledBytes);
    }

    [Fact]
    public void Clean_WaiverPassedToDiskActions()
    {
        var jetBrains = FolderItem(LeftoverDir(Path.Combine(Roaming, @"JetBrains\IntelliJIdea2024.1")), waiver: ProtectionWaiver.IdeConfig);
        var lnk = FileAt(Path.Combine(Roaming, @"Microsoft\Windows\Start Menu\Programs\Discord\Discord.lnk"));
        var shortcut = Item(LeftoverKind.Shortcut, new FileTarget(lnk), waiver: ProtectionWaiver.StartMenuEntry);
        var noWaiver = FolderItem(LeftoverDir(Path.Combine(Roaming, @"JetBrains\Rider2024.1")));

        var r = Clean([jetBrains, shortcut, noWaiver]);

        Assert.Null(Reason(r, jetBrains));
        Assert.Null(Reason(r, shortcut));
        Assert.Equal("protected", Reason(r, noWaiver));
        Assert.Equal(2, r.Cleaned);
    }

    [Fact]
    public void Clean_PersonalFolderNeedsConfirmation()
    {
        var item = FolderItem(LeftoverDir(P(@"Users\u\Documents\Discord")), personal: true);

        var r = Clean([item], personalConfirmed: false);

        Assert.Equal("personal", Reason(r, item));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_PersonalConfirmed_Recycled()
    {
        var item = FolderItem(LeftoverDir(P(@"Users\u\Documents\Discord")), personal: true);

        var r = Clean([item], personalConfirmed: true);

        Assert.Empty(r.Skipped);
    }

    // ---------------- admin, selection, kept ----------------

    [Fact]
    public void Clean_NotElevated_AdminItemSkipped()
    {
        var key = KeyItem(@"SOFTWARE\Discord", RegistryHive.LocalMachine);
        var task = TaskItem();
        var folder = Item(LeftoverKind.Folder, new FileTarget(LeftoverDir(P(@"ProgramData\Discord"))), admin: true);

        var r = Clean([key, task, folder], elevated: false);

        Assert.All(r.Skipped, s => Assert.Equal("admin", s.Reason));
        Assert.Equal(3, r.Skipped.Count);
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_NotSelectable_Skipped()
    {
        var admin = Item(LeftoverKind.Folder, new FileTarget(LeftoverDir(P(@"ProgramData\A"))), selectable: false, admin: true);
        var prot = Item(LeftoverKind.Folder, new FileTarget(LeftoverDir(P(@"Users\u\AppData\Local\B"))), selectable: false);
        var protLabel = Item(LeftoverKind.Folder, new FileTarget(LeftoverDir(P(@"Users\u\AppData\Local\C"))), label: LeftoverLabel.Protected);

        var r = Clean([admin, prot, protLabel]);

        Assert.Equal("admin", Reason(r, admin));
        Assert.Equal("protected", Reason(r, prot));
        Assert.Equal("protected", Reason(r, protLabel));
        Assert.Empty(_log);
    }

    [Fact]
    public void Clean_KeptListsUnselected()
    {
        var kept = new[] { FolderItem(P(@"Users\u\Documents\Discord"), 1234), KeyItem() };

        var r = Clean([], kept);

        Assert.Equal([new KeptItem("Discord", 1234), new KeptItem(@"Software\Discord", null)], r.Kept);
        Assert.Empty(_log);
        Assert.Null(r.BackupFolder);
    }

    [Fact]
    public void Clean_Cancelled_StopsBetweenItems()
    {
        using var cts = new CancellationTokenSource();
        var a = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\A")));
        var b = FolderItem(LeftoverDir(P(@"Users\u\AppData\Local\B")));
        var progress = new SyncProgress(_ => cts.Cancel());

        var r = Cleaner().Clean(Snap(), [a, b], [], true, true, progress, cts.Token);

        Assert.Equal(1, r.Cleaned);
        Assert.Single(_log);
    }

    [Fact]
    public void Clean_DeleteThrows_OthersContinue()
    {
        var a = KeyItem(@"Software\Boom");
        var b = KeyItem(@"Software\Discord");
        _reg.ThrowOn = @"Software\Boom";

        var r = Clean([a, b]);

        Assert.Equal("failed", Reason(r, a));
        Assert.Null(Reason(r, b));
        Assert.Equal(1, r.Cleaned);
    }

    // ---------------- fakes ----------------

    private sealed class SyncProgress(Action<(int Done, int Total, string Name)> report) : IProgress<(int Done, int Total, string Name)>
    {
        private int _calls;
        public void Report((int Done, int Total, string Name) value) { if (++_calls == 1) report(value); }
    }

    private sealed class LoggingBin(List<string> log) : IRecycleBin
    {
        public long? Capacity { get; set; } = long.MaxValue;
        public long? GetMaxCapacityBytes(string path) => Capacity;

        public bool TrySend(string path, out string? error)
        {
            log.Add("bin:" + path);
            var ok = OnSend?.Invoke(path) ?? true;
            error = ok ? null : "failed";
            return ok;
        }

        /// <summary>Decides whether a send succeeds; null: every send does.</summary>
        public Func<string, bool>? OnSend { get; set; }
    }

    private sealed class FakeRegistry(List<string> log) : IRegistryAccess
    {
        private readonly Dictionary<string, Dictionary<string, object>> _keys = new(StringComparer.OrdinalIgnoreCase);
        public string? ThrowOn { get; set; }

        private static string K(RegistryHive hive, string path) => hive + "|" + path;

        public void AddKey(RegistryHive hive, string path) => _keys.TryAdd(K(hive, path), new(StringComparer.OrdinalIgnoreCase));

        public void SetValue(RegistryHive hive, string path, string name, object value)
        {
            AddKey(hive, path);
            _keys[K(hive, path)][name] = value;
        }

        public IReadOnlyList<string> SubKeyNames(RegistryHive hive, RegistryView view, string keyPath) => [];
        public bool KeyExists(RegistryHive hive, RegistryView view, string keyPath) => _keys.ContainsKey(K(hive, keyPath));
        public (int SubKeys, int Values) Counts(RegistryHive hive, RegistryView view, string keyPath) => (0, 0);

        public (object? Value, RegistryValueKind Kind)? ReadValue(RegistryHive hive, RegistryView view, string keyPath, string name) =>
            _keys.TryGetValue(K(hive, keyPath), out var v) && v.TryGetValue(name, out var value) ? (value, RegistryValueKind.String) : null;

        public void DeleteKeyTree(RegistryHive hive, RegistryView view, string keyPath)
        {
            if (keyPath == ThrowOn) throw new UnauthorizedAccessException("denied");
            log.Add("key:" + keyPath);
        }

        public void DeleteValue(RegistryHive hive, RegistryView view, string keyPath, string name) => log.Add("value:" + name);
    }

    private sealed class FakeExporter(List<string> log) : IRegExporter
    {
        public bool Succeed { get; set; } = true;

        public bool ExportKey(RegistryHive hive, RegistryView view, string keyPath, string file)
        {
            log.Add($"export:{hive}|{view}|{keyPath}");
            if (!Succeed) return false;
            File.WriteAllText(file, "Windows Registry Editor Version 5.00");
            return true;
        }
    }

    private sealed class FakeServices(List<string> log) : IServiceStore
    {
        public Dictionary<string, string> Images { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<ServiceRef> ListWin32() =>
            Images.Select(kv => new ServiceRef(kv.Key, kv.Value, UninstallCommandParser.ExePathOf(kv.Value, File.Exists))).ToList();

        public bool Exists(string name) => Images.ContainsKey(name);
        public bool IsStopped(string name) => !Running.Contains(name);
        public void Delete(string name) => log.Add("service:" + name);
    }

    private sealed class FakeTasks(List<string> log) : ITaskStore
    {
        public HashSet<string> Present { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Replaces the exported XML (e.g. empty); <see cref="ExportThrows"/> makes the export fail.</summary>
        public string? Xml { get; set; }
        public bool ExportThrows { get; set; }
        /// <summary>Runs during the export, after the backup folder exists.</summary>
        public Action? OnExport { get; set; }
        public IReadOnlyList<TaskRef> List() => [];
        public bool Exists(string taskPath) => Present.Contains(taskPath);

        public string ExportXml(string taskPath)
        {
            log.Add("xml:" + taskPath);
            OnExport?.Invoke();
            if (ExportThrows) throw new InvalidOperationException("schtasks failed");
            return Xml ?? $"<Task><RegistrationInfo><URI>{taskPath}</URI></RegistrationInfo></Task>";
        }

        public void Delete(string taskPath) => log.Add("task:" + taskPath);
    }

    private sealed class FakeInventory : IUninstallInventory
    {
        public bool Installed { get; set; }
        public List<UninstallKeyRef> Asked { get; } = [];
        public IReadOnlyList<UninstallEntry> Read() => [];

        public bool Exists(UninstallKeyRef key)
        {
            Asked.Add(key);
            return Installed;
        }
    }

    /// <summary><see cref="Installed"/>: some package of the family is installed. The snapshot's exact version never is.</summary>
    private sealed class FakeStore : IStorePackages
    {
        public bool Installed { get; set; }
        public List<string> Asked { get; } = [];
        public IReadOnlyList<StorePackageInfo> List() => [];
        public bool IsInstalled(string fullName) => false;

        public bool IsFamilyInstalled(string familyName)
        {
            Asked.Add(familyName);
            return Installed;
        }

        public Task<(bool Ok, string? Error)> RemoveAsync(string fullName, CancellationToken ct) => throw new InvalidOperationException();
    }
}

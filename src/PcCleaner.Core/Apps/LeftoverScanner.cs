using Microsoft.Win32;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

/// <summary>
/// Lists what an uninstalled program left behind (spec §6.7), live from the file system, the registry and the system stores.
/// The snapshot comes from a user-writable file: every path, key, task and service in it passes every rule here again, and
/// anything that cannot be judged is left out. Biased toward silence and toward "not selected".
/// </summary>
public sealed class LeftoverScanner
{
    private static readonly HashSet<string> RoamingCacheNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GrShaderCache", "ShaderCache",
        "Crashpad", "CrashDumps", "logs",
    };

    private static readonly HashSet<string> StoreCacheNames = new(StringComparer.OrdinalIgnoreCase) { "LocalCache", "TempState" };
    private static readonly HashSet<string> StoreDataNames = new(StringComparer.OrdinalIgnoreCase) { "LocalState", "RoamingState", "Settings" };

    /// <summary>Registry subtrees never searched: Windows' own data, file associations, policies; the 32-bit mirror is its own root.</summary>
    private static readonly HashSet<string> RegistryNever = new(StringComparer.OrdinalIgnoreCase) { "Microsoft", "Classes", "Policies", "WOW6432Node" };

    private static readonly string[] RunKeys =
        [@"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\RunOnce"];

    /// <summary>
    /// Folder names that suggest saves, profiles or browser data (Plan 2 R20 list plus "Profile", ruling R44): a folder
    /// holding one within three levels is capped at Personal.
    /// </summary>
    private static readonly HashSet<string> UserDataNames =
        new(LeftoverDetector.UserDataFolderNames.Append("Profile"), StringComparer.OrdinalIgnoreCase);

    private const int UserDataDepth = 3;
    private const string RunningNote = "running";
    private const string UserDataNote = "user_data";
    private const string InventoryUnavailableNote = "inventory_unavailable";
    private const string StartMenuPrograms = @"Microsoft\Windows\Start Menu\Programs";

    private readonly ProtectionService _protection;
    private readonly BroadLocations _broad;
    private readonly LiveMarkers _markers;
    private readonly PersonalDataClassifier _personal;
    private readonly IRegistryAccess _registry;
    private readonly IServiceStore _services;
    private readonly ITaskStore _tasks;
    private readonly IShortcutReader _shortcuts;
    private readonly Func<IEnumerable<string>> _excludedRoots;
    private readonly Func<string, bool> _pathExists;

    private readonly string? _windows;
    private readonly string? _roaming;
    private readonly string? _localLow;
    private readonly string? _packages;
    private readonly string? _publicDesktop;
    private readonly string[] _adminRoots;
    private readonly string[] _startMenuRoots;
    private readonly string[] _desktopRoots;
    private readonly (string Path, LeftoverLabel Label, LeftoverReason Reason)[] _fileRoots;

    /// <param name="excludedRoots">Developer cache roots (R1): a leftover may neither be nor contain one.</param>
    /// <param name="shortcuts">Reads a snapshot shortcut's live target: a shortcut is dangling only when that target is gone too.</param>
    /// <param name="pathExists">Whether an exe or shortcut target still exists.</param>
    public LeftoverScanner(IEnvironmentInfo env, ProtectionService protection, BroadLocations broad, LiveMarkers markers,
        PersonalDataClassifier personal, IRegistryAccess registry, IServiceStore services, ITaskStore tasks, IShortcutReader shortcuts,
        Func<IEnumerable<string>> excludedRoots, Func<string, bool> pathExists)
    {
        _protection = protection;
        _broad = broad;
        _markers = markers;
        _personal = personal;
        _registry = registry;
        _services = services;
        _tasks = tasks;
        _shortcuts = shortcuts;
        _excludedRoots = excludedRoots;
        _pathExists = pathExists;

        var local = Absolute(env.LocalAppData);
        _windows = Absolute(env.WindowsDir);
        _roaming = Absolute(env.RoamingAppData);
        _localLow = Absolute(Sub(env.UserProfile, @"AppData\LocalLow"));
        _packages = Absolute(Sub(local, "Packages"));
        _publicDesktop = Absolute(Sub(env.PublicDir, "Desktop"));
        _adminRoots = Distinct([env.ProgramFiles, env.ProgramFilesX86, env.ProgramData, env.PublicDir]);
        _startMenuRoots = Distinct([Sub(env.RoamingAppData, StartMenuPrograms), Sub(env.ProgramData, StartMenuPrograms)]);
        _desktopRoots = Distinct([env.KnownFolders.GetValueOrDefault(KnownFolder.Desktop), _publicDesktop]);

        const LeftoverLabel Certain = LeftoverLabel.Certain, Personal = LeftoverLabel.Personal;
        var roots = new List<(string?, LeftoverLabel, LeftoverReason)>
        {
            (env.ProgramFiles, Certain, LeftoverReason.ExactName),
            (env.ProgramFilesX86, Certain, LeftoverReason.ExactName),
            (env.ProgramData, Certain, LeftoverReason.ExactName),
            (local, Certain, LeftoverReason.ExactName),
            (Sub(local, "Programs"), Certain, LeftoverReason.ExactName),
            (_roaming, Personal, LeftoverReason.RoamingSettings),
            (_localLow, Personal, LeftoverReason.LocalLow),
            (env.KnownFolders.GetValueOrDefault(KnownFolder.Documents), Personal, LeftoverReason.PersonalFolder),
            (env.KnownFolders.GetValueOrDefault(KnownFolder.SavedGames), Personal, LeftoverReason.PersonalFolder),
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _fileRoots = roots.Select(r => (Path: Absolute(r.Item1), r.Item2, r.Item3))
            .Where(r => r.Path is not null && seen.Add(r.Path)).Select(r => (r.Path!, r.Item2, r.Item3)).ToArray();
    }

    /// <param name="inventoryComplete">
    /// False when the registry inventory could not be read (R53): every row found by a name match is capped at Suspicious.
    /// </param>
    /// <param name="snapshotTrusted">
    /// False when the snapshot was read from a session file (written by an earlier process, or by anyone who can write the
    /// user's data folder) rather than built by this process. The elevated copy then caps the rows the snapshot names by
    /// location (its install folder and sibling uninstall keys) at Suspicious: listed, never preselected (spec §2.5 F5).
    /// </param>
    public IReadOnlyList<LeftoverItem> Scan(UninstallSnapshot snap, IReadOnlyList<InstalledProgram> remaining, bool elevated,
        bool inventoryComplete = true, bool snapshotTrusted = true)
    {
        var pass = new Pass(this, snap, remaining, inventoryComplete, capSnapshotLocations: elevated && !snapshotTrusted);
        pass.Run();
        return pass.Rows
            .OrderBy(r => r.Group)
            .ThenByDescending(r => r.Size ?? -1)
            .ThenBy(r => r.Location, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Kind)
            .Select((r, i) =>
            {
                var selectable = r.Label != LeftoverLabel.Protected && !r.Blocked && (elevated || !r.RequiresAdmin);
                var preselected = selectable && r.Label is LeftoverLabel.Certain or LeftoverLabel.Cache;
                return new LeftoverItem("L" + (i + 1), r.Group, r.Kind, r.Name, r.Location, r.Size, r.Label, r.Reason, selectable,
                    preselected, r.RequiresAdmin, r.IsPersonalFolder, r.Waiver, r.Note, r.Target);
            })
            .ToList();
    }

    /// <summary>A row before ids and selection are decided. <see cref="Blocked"/>: cannot be cleaned now (a running service).</summary>
    private sealed record Row(LeftoverGroup Group, LeftoverKind Kind, string Name, string Location, long? Size, LeftoverLabel Label,
        LeftoverReason Reason, bool RequiresAdmin, bool IsPersonalFolder, ProtectionWaiver Waiver, string? Note, bool Blocked,
        LeftoverTarget Target);

    /// <summary>The state of one scan.</summary>
    private sealed class Pass
    {
        private readonly LeftoverScanner _s;
        private readonly UninstallSnapshot _snap;
        private readonly OwnershipIdentity _id;
        private readonly InstalledProgram[] _others;
        /// <summary>False when the registry inventory was unreadable: <see cref="_others"/> may miss a program sharing a name.</summary>
        private readonly bool _inventoryComplete;
        /// <summary>The elevated copy scans a snapshot it did not build (F5): its install folder and sibling keys are Suspicious.</summary>
        private readonly bool _capSnapshotLocations;
        /// <summary>Null when the developer cache roots could not be read: then no file or folder is listed.</summary>
        private readonly string[]? _excluded;
        private readonly HashSet<string> _seenPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seenKeys = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _reparseAbove = new(StringComparer.OrdinalIgnoreCase);

        public List<Row> Rows { get; } = [];

        public Pass(LeftoverScanner s, UninstallSnapshot snap, IReadOnlyList<InstalledProgram>? remaining, bool inventoryComplete,
            bool capSnapshotLocations)
        {
            _s = s;
            _snap = snap;
            _inventoryComplete = inventoryComplete;
            _capSnapshotLocations = capSnapshotLocations;
            var product = string.IsNullOrWhiteSpace(snap.ProductName) ? OwnershipMatcher.ProductName(snap.DisplayName ?? "") : snap.ProductName;
            var bare = new OwnershipIdentity(product, snap.Publisher, []);
            // An exe name identifies the program only when it is related to the product or publisher name: "Update.exe",
            // "unins000.exe" or "helper.exe" would otherwise make any same-named folder a certain leftover.
            var exes = (snap.ExePaths ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => Path.GetFileNameWithoutExtension(p.Trim()))
                .Where(n => !string.IsNullOrWhiteSpace(n)
                    && (OwnershipMatcher.Match(n, bare) != OwnershipMatch.None || OwnershipMatcher.IsPublisher(n, bare)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            _id = bare with { ExeNames = exes };
            // R45: the inventory is read after the removal was verified, so an entry with the same name is another install
            // (per-user and all-users) and caps what it may share like any other program.
            _others = (remaining ?? []).Where(p => p is not null).ToArray();
            var excluded = Safe(() => s._excludedRoots().ToList());
            _excluded = excluded is null ? null : Distinct(excluded);
        }

        public void Run()
        {
            // Strongest rule first: a path found again by a weaker rule keeps its first row.
            Section(InstallFolder);
            Section(NameRoots);
            Section(StorePackage);
            Section(Registry);
            Section(SiblingEntries);
            Section(Shortcuts);
            Section(StartupValues);
            Section(Tasks);
            Section(Services);
        }

        private static void Section(Action scan)
        {
            try { scan(); }
            catch (Exception) { /* fail closed: this part lists nothing more */ }
        }

        // ---------------- files ----------------

        private void InstallFolder()
        {
            if (string.IsNullOrWhiteSpace(_snap.InstallFolder) || Absolute(_snap.InstallFolder) is not { } path) return;
            // An install folder among the user's settings or game data is never preselected; nor is one only guessed from the
            // icon / uninstaller exe (R12): it may be another program's; nor one the elevated copy read from a session file (F5).
            var label = Under(path, _s._roaming) || Under(path, _s._localLow) ? LeftoverLabel.Personal
                : _snap.InstallFolderGuessed || _capSnapshotLocations ? LeftoverLabel.Suspicious
                : LeftoverLabel.Certain;
            TryFile(path, isDir: true, label, LeftoverReason.InstallFolder, LeftoverGroup.Files, LeftoverKind.Folder,
                owner: Path.GetFileName(path), checkWindowsName: true, ideWaiver: false);
        }

        private void NameRoots()
        {
            foreach (var root in _s._fileRoots)
            {
                foreach (var dir in Directories(root.Path))
                {
                    var name = dir.Name;
                    if (LeftoverDetector.IsWindowsName(name)) continue;
                    var match = OwnershipMatcher.Match(name, _id);
                    if (match == OwnershipMatch.Exact) ProductFolder(dir, root.Label, root.Reason, exact: true);
                    else if (OwnershipMatcher.IsPublisher(name, _id)) PublisherFolder(dir, root.Label, root.Reason);
                    else if (match == OwnershipMatch.Partial) ProductFolder(dir, root.Label, root.Reason, exact: false);
                }
            }
        }

        private void ProductFolder(DirectoryInfo dir, LeftoverLabel label, LeftoverReason reason, bool exact)
        {
            if (!exact)
            {
                TryFile(dir.FullName, true, LeftoverLabel.Suspicious, LeftoverReason.PartialName, LeftoverGroup.Files, LeftoverKind.Folder,
                    dir.Name, checkWindowsName: true, ideWaiver: true);
                return;
            }
            TryFile(dir.FullName, true, label, reason, LeftoverGroup.Files, LeftoverKind.Folder, dir.Name, checkWindowsName: true, ideWaiver: true);
            if (!Under(dir.FullName, _s._roaming)) return;
            // Caches inside a Roaming program folder; a still-installed program sharing the folder caps them too.
            foreach (var child in Directories(dir.FullName))
                if (RoamingCacheNames.Contains(child.Name))
                    TryFile(child.FullName, true, LeftoverLabel.Cache, LeftoverReason.CacheSubfolder, LeftoverGroup.Files, LeftoverKind.Folder,
                        dir.Name, checkWindowsName: false, ideWaiver: true);
        }

        /// <summary><c>&lt;Publisher&gt;\&lt;Product&gt;</c>, and the publisher folder itself when nothing but the product is in it.</summary>
        private void PublisherFolder(DirectoryInfo dir, LeftoverLabel label, LeftoverReason reason)
        {
            List<FileSystemInfo> entries;
            try { entries = dir.EnumerateFileSystemInfos("*", CacheDetector.ListAll).ToList(); }
            catch (Exception) { return; }

            var onlyProducts = true;
            foreach (var e in entries)
            {
                if (e is DirectoryInfo sub && !CacheDetector.IsReparse(sub) && !LeftoverDetector.IsWindowsName(sub.Name))
                {
                    var match = OwnershipMatcher.Match(sub.Name, _id);
                    if (match != OwnershipMatch.None) ProductFolder(sub, label, reason, match == OwnershipMatch.Exact);
                    if (match == OwnershipMatch.Exact) continue;
                }
                onlyProducts = false;
            }
            if (onlyProducts)
                TryFile(dir.FullName, true, LeftoverLabel.Suspicious, LeftoverReason.EmptyPublisher, LeftoverGroup.Files, LeftoverKind.Folder,
                    dir.Name, checkWindowsName: true, ideWaiver: true);
        }

        private void StorePackage()
        {
            var family = _snap.PackageFamilyName?.Trim();
            if (string.IsNullOrEmpty(family) || _s._packages is null || family is "." or ".."
                || family.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
            foreach (var pkg in Directories(_s._packages))
            {
                if (!pkg.Name.Equals(family, StringComparison.OrdinalIgnoreCase)
                    && !pkg.Name.StartsWith(family + "_", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var child in Directories(pkg.FullName))
                {
                    if (StoreCacheNames.Contains(child.Name))
                        TryFile(child.FullName, true, LeftoverLabel.Cache, LeftoverReason.StoreCache, LeftoverGroup.Files, LeftoverKind.Folder,
                            pkg.Name, checkWindowsName: false, ideWaiver: false);
                    else if (StoreDataNames.Contains(child.Name))
                        TryFile(child.FullName, true, LeftoverLabel.Personal, LeftoverReason.StoreData, LeftoverGroup.Files, LeftoverKind.Folder,
                            pkg.Name, checkWindowsName: false, ideWaiver: false);
                }
            }
        }

        /// <summary>
        /// Adds the path as a row when it passes every rule: exists, no link on or above it, not a Windows name, no developer
        /// cache root, not broad, no project marker in it, above it or below it. Then caps the label (another installed program,
        /// personal folder) and applies protection. A path already seen (by a stronger rule) is not added again.
        /// </summary>
        /// <param name="owner">Name compared with the remaining programs, or null for snapshot items.</param>
        /// <param name="ideWaiver">
        /// Found by name matching (spec §6.7): a folder only the IDE settings rules protect is listed as personal with the
        /// IdeConfig waiver. Anything else (install folder, Store data, snapshot items) stays protected.
        /// </param>
        /// <param name="startMenu">A snapshot shortcut or a Start Menu folder it leaves empty: may take the StartMenuEntry waiver.</param>
        private void TryFile(string rawPath, bool isDir, LeftoverLabel label, LeftoverReason reason, LeftoverGroup group, LeftoverKind kind,
            string? owner, bool checkWindowsName, bool ideWaiver = false, bool startMenu = false)
        {
            if (_excluded is null) return;
            if (Absolute(rawPath) is not { } path || path.IndexOf(':', 2) >= 0) return; // alternate data streams
            if (!_seenPaths.Add(path)) return;
            try
            {
                FileSystemInfo info = isDir ? new DirectoryInfo(path) : new FileInfo(path);
                if (!info.Exists || CacheDetector.IsReparse(info) || ReparseAbove(path)) return;
                var leaf = Path.GetFileName(path);
                if (checkWindowsName && LeftoverDetector.IsWindowsName(leaf)) return;
                if (_excluded.Any(r => PathUtil.IsSameOrUnder(path, r) || PathUtil.IsSameOrUnder(r, path))) return;
                if (Under(path, _s._windows)) return;
                if (isDir ? _s._broad.IsBroad(path) || _s._markers.AnyInSubtree(path) : _s._markers.AnyInAncestors(path, isFile: true)) return;

                string? note = null;
                var other = owner is null ? null : OtherOwner(owner, path);
                // R53: with the inventory unreadable, any row found by its name may be another program's. The snapshot's own
                // install folder and Start Menu entries are not name matches.
                var unknownOwners = owner is not null && !_inventoryComplete && reason != LeftoverReason.InstallFolder && !startMenu;
                if (other is not null) (label, note) = (LeftoverLabel.Suspicious, other);
                else if (unknownOwners) (label, note) = (LeftoverLabel.Suspicious, InventoryUnavailableNote);
                var inPersonalFolder = _s._personal.IsPersonal(path) || (isDir && _s._personal.ContainsPersonal(path));
                if (isDir && inPersonalFolder && label is LeftoverLabel.Certain or LeftoverLabel.Cache) label = LeftoverLabel.Personal;
                // R44: settings are personal. A folder that may hold saves, profiles or browser data is never preselected.
                if (isDir && label is LeftoverLabel.Certain or LeftoverLabel.Cache && MayHoldUserData(path))
                    (label, note) = (LeftoverLabel.Personal, UserDataNote);

                var waiver = ProtectionWaiver.None;
                var hit = _s._protection.Check(path) ?? (isDir ? _s._protection.FindRuleRootWithin(path) : null);
                if (hit is not null)
                {
                    if (startMenu && StartMenuWaivable(path, isDir)) waiver = ProtectionWaiver.StartMenuEntry;
                    else if (ideWaiver && _s._protection.IsIdeConfigOnly(path))
                        (waiver, label) = (ProtectionWaiver.IdeConfig,
                            other is null && !unknownOwners ? LeftoverLabel.Personal : LeftoverLabel.Suspicious);
                    else (label, note) = (LeftoverLabel.Protected, hit.MatchedRule);
                }

                Rows.Add(new Row(group, kind, leaf, path, Measure(path), label, reason,
                    RequiresAdmin: _s._adminRoots.Any(r => PathUtil.IsSameOrUnder(path, r)),
                    IsPersonalFolder: inPersonalFolder || Under(path, _s._publicDesktop),
                    waiver, note, Blocked: false, new FileTarget(path)));
            }
            catch (Exception) { /* cannot be judged: not listed */ }
        }

        /// <summary>
        /// True when, within three levels, the folder holds a folder named like user data or a <c>*.sav</c> file, or cannot be
        /// read. Links are not entered. Same walk as <see cref="LeftoverDetector"/>'s on-disk check (R20), plus "Profile".
        /// </summary>
        private static bool MayHoldUserData(string path)
        {
            try
            {
                var stack = new Stack<(DirectoryInfo Dir, int Depth)>();
                stack.Push((new DirectoryInfo(path), 0));
                while (stack.Count > 0)
                {
                    var (d, depth) = stack.Pop();
                    foreach (var c in d.EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                    {
                        if (c is DirectoryInfo sub)
                        {
                            if (UserDataNames.Contains(sub.Name)) return true;
                            if (depth + 1 < UserDataDepth && !CacheDetector.IsReparse(sub)) stack.Push((sub, depth + 1));
                        }
                        else if (c.Name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                return false;
            }
            catch (Exception) { return true; }
        }

        private bool StartMenuWaivable(string path, bool isDir) =>
            _s._protection.IsStartMenuEntry(path)
            && _s._protection.CheckWaiving(path, ProtectionWaiver.StartMenuEntry) is null
            && (!isDir || _s._protection.FindProtectedWithinWaiving(path, ProtectionWaiver.StartMenuEntry) is null);

        /// <summary>The first other installed program that also claims the name or shares the location, or null.</summary>
        private string? OtherOwner(string name, string? path)
        {
            foreach (var p in _others)
            {
                var probe = path is null ? p with { InstallLocation = null } : p;
                if (ProgramMatcher.IsInstalled(name, path ?? "", [probe])) return p.DisplayName ?? "";
            }
            return null;
        }

        /// <summary>True when a folder above the path is a link (or cannot be read): the path is not what it seems.</summary>
        private bool ReparseAbove(string path) => ReparsePoints.AnyAbove(path, _reparseAbove);

        private static long? Measure(string path)
        {
            try { return DiskActions.MeasureOnDisk(path); }
            catch (Exception) { return null; }
        }

        // ---------------- registry ----------------

        private void Registry()
        {
            foreach (var (hive, root, label) in new[]
                     {
                         (RegistryHive.LocalMachine, "SOFTWARE", LeftoverLabel.Certain),
                         (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node", LeftoverLabel.Certain),
                         (RegistryHive.CurrentUser, "Software", LeftoverLabel.Personal),
                     })
            {
                foreach (var name in _s._registry.SubKeyNames(hive, RegistryView.Registry64, root))
                {
                    if (!IsSearchableKey(name)) continue;
                    var path = root + "\\" + name;
                    if (OwnershipMatcher.Match(name, _id) == OwnershipMatch.Exact) { AddKey(hive, path, name, label, LeftoverReason.ExactName); continue; }
                    if (!OwnershipMatcher.IsPublisher(name, _id)) continue;

                    var subs = _s._registry.SubKeyNames(hive, RegistryView.Registry64, path);
                    var onlyProducts = true;
                    foreach (var sub in subs)
                    {
                        if (IsSearchableKey(sub) && OwnershipMatcher.Match(sub, _id) == OwnershipMatch.Exact)
                            AddKey(hive, path + "\\" + sub, sub, label, LeftoverReason.ExactName);
                        else onlyProducts = false;
                    }
                    var (subKeys, values) = _s._registry.Counts(hive, RegistryView.Registry64, path);
                    if (onlyProducts && values == 0 && subKeys == subs.Count)
                        AddKey(hive, path, name, LeftoverLabel.Suspicious, LeftoverReason.EmptyPublisher);
                }
            }
        }

        private static bool IsSearchableKey(string? name) =>
            !string.IsNullOrWhiteSpace(name) && !name.Contains('\\') && !RegistryNever.Contains(name) && !LeftoverDetector.IsWindowsName(name);

        private void AddKey(RegistryHive hive, string path, string name, LeftoverLabel label, LeftoverReason reason)
        {
            if (!_seenKeys.Add(hive + "\\" + path)) return;
            var note = OtherOwner(name, null);
            if (note is not null) label = LeftoverLabel.Suspicious;
            else if (!_inventoryComplete) (label, note) = (LeftoverLabel.Suspicious, InventoryUnavailableNote);
            var machine = hive == RegistryHive.LocalMachine;
            Rows.Add(new Row(LeftoverGroup.Registry, LeftoverKind.RegKey, name, HiveName(hive) + "\\" + path, null, label, reason,
                RequiresAdmin: machine, IsPersonalFolder: false, ProtectionWaiver.None, note, Blocked: false,
                new RegKeyTarget(hive, RegistryView.Registry64, path)));
        }

        /// <summary>
        /// The removed program's merged uninstall keys (spec §2.2) that have no uninstaller of their own: identified by key, not
        /// by name, so another program sharing the name does not cap them.
        /// </summary>
        private void SiblingEntries()
        {
            foreach (var s in _snap.Siblings ?? [])
            {
                if (s?.Key is not { } k || SiblingKeys.Leftover(_snap.Siblings, k.Hive, k.View, k.SubKeyPath, _s._registry) is null) continue;
                if (!_seenKeys.Add(k.Hive + "\\" + k.SubKeyPath)) continue;
                Rows.Add(new Row(LeftoverGroup.Registry, LeftoverKind.RegKey, s.Name.Trim(), HiveName(k.Hive) + "\\" + k.SubKeyPath, null,
                    _capSnapshotLocations ? LeftoverLabel.Suspicious : LeftoverLabel.Certain, LeftoverReason.SiblingEntry,
                    RequiresAdmin: k.Hive == RegistryHive.LocalMachine, IsPersonalFolder: false, ProtectionWaiver.None, null, Blocked: false,
                    new RegKeyTarget(k.Hive, k.View, k.SubKeyPath)));
            }
        }

        // ---------------- snapshot items ----------------

        private void Shortcuts()
        {
            var dangling = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in _snap.Shortcuts ?? [])
            {
                if (s is null || Absolute(s.LnkPath) is not { } lnk || !lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                var inStartMenu = _s._startMenuRoots.Any(r => StrictlyUnder(lnk, r));
                if (!inStartMenu && !_s._desktopRoots.Any(r => StrictlyUnder(lnk, r))) continue;
                // The snapshot's target is not trusted alone: the live .lnk must point at a missing target too (unreadable: kept).
                if (!IsGone(s.TargetPath) || !File.Exists(lnk) || !IsGone(Safe(() => _s._shortcuts.TargetOf(lnk)))) continue;
                dangling.Add(lnk);
                TryFile(lnk, isDir: false, LeftoverLabel.Certain, LeftoverReason.DanglingShortcut, LeftoverGroup.Other, LeftoverKind.Shortcut,
                    owner: null, checkWindowsName: false, startMenu: inStartMenu);
            }

            // The topmost Start Menu folder that holds nothing but these shortcuts (and desktop.ini).
            foreach (var lnk in dangling)
            {
                var root = _s._startMenuRoots.FirstOrDefault(r => StrictlyUnder(lnk, r));
                if (root is null) continue;
                string? top = null;
                for (var d = Path.GetDirectoryName(lnk); d is not null && StrictlyUnder(d, root); d = Path.GetDirectoryName(d))
                {
                    if (!HoldsOnly(d, dangling)) break;
                    top = d;
                }
                if (top is not null)
                    TryFile(top, isDir: true, LeftoverLabel.Certain, LeftoverReason.DanglingShortcut, LeftoverGroup.Other, LeftoverKind.Folder,
                        owner: Path.GetFileName(top), checkWindowsName: false, startMenu: true);
            }
        }

        private static bool HoldsOnly(string dir, HashSet<string> shortcuts)
        {
            try
            {
                var info = new DirectoryInfo(dir);
                if (CacheDetector.IsReparse(info)) return false;
                foreach (var e in info.EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                {
                    if (CacheDetector.IsReparse(e)) return false;
                    if (e is DirectoryInfo) { if (!HoldsOnly(e.FullName, shortcuts)) return false; }
                    else if (!e.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && !shortcuts.Contains(e.FullName)) return false;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        private void StartupValues()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in _snap.StartupValues ?? [])
            {
                if (v is null || string.IsNullOrEmpty(v.ValueName) || v.Command is null || v.KeyPath is null) continue;
                if (v.Hive is not (RegistryHive.CurrentUser or RegistryHive.LocalMachine)) continue;
                if (v.View is not (RegistryView.Registry64 or RegistryView.Registry32)) continue;
                if (!RunKeys.Any(k => k.Equals(v.KeyPath, StringComparison.OrdinalIgnoreCase)) || !IsGone(v.ExePath)) continue;
                // HKCU\Software is shared by both views: one row per value.
                var view = v.Hive == RegistryHive.CurrentUser ? "" : v.View.ToString();
                if (!seen.Add($"{v.Hive}|{view}|{v.KeyPath}|{v.ValueName}")) continue;

                // The value must still be the one in the snapshot, and nothing it starts may exist now.
                if (_s._registry.ReadValue(v.Hive, v.View, v.KeyPath, v.ValueName)?.Value is not string current || current != v.Command) continue;
                var expanded = Environment.ExpandEnvironmentVariables(current);
                if (!expanded.Contains(v.ExePath!, StringComparison.OrdinalIgnoreCase)
                    || UninstallCommandParser.ExePathOf(expanded, _s._pathExists) is not null) continue;

                var machine = v.Hive == RegistryHive.LocalMachine;
                Rows.Add(new Row(LeftoverGroup.Other, LeftoverKind.RegValue, v.ValueName, HiveName(v.Hive) + "\\" + v.KeyPath, null,
                    LeftoverLabel.Certain, LeftoverReason.DanglingStartup, RequiresAdmin: machine, IsPersonalFolder: false,
                    ProtectionWaiver.None, null, Blocked: false, new RegValueTarget(v)));
            }
        }

        private void Tasks()
        {
            var groups = (_snap.Tasks ?? []).Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Path))
                .GroupBy(t => t.Path.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
            if (groups.Count == 0) return;
            // Tasks with at least one action whose program exists now.
            var live = new HashSet<string>(_s._tasks.List().Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
            foreach (var g in groups)
            {
                var path = g.Key;
                if (!path.StartsWith('\\') || path.Contains("..") || path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)) continue;
                if (!g.All(t => IsGone(t.ExePath)) || live.Contains(path) || !_s._tasks.Exists(path)) continue;
                var name = path[(path.LastIndexOf('\\') + 1)..];
                Rows.Add(new Row(LeftoverGroup.Other, LeftoverKind.Task, name, path, null, LeftoverLabel.Certain, LeftoverReason.DanglingTask,
                    RequiresAdmin: true, IsPersonalFolder: false, ProtectionWaiver.None, null, Blocked: false, new TaskTarget(g.First())));
            }
        }

        private void Services()
        {
            var refs = (_snap.Services ?? []).Where(v => v is not null && !string.IsNullOrWhiteSpace(v.Name)
                    && v.Name.IndexOfAny(['\\', '/']) < 0 && IsGone(v.ExePath))
                .DistinctBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (refs.Count == 0) return;
            var current = _s._services.ListWin32().Where(c => c?.Name is not null)
                .DistinctBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var v in refs)
            {
                // Still the same binary in the service's ImagePath, and nothing it starts exists now; an unlisted service cannot be judged.
                if (!current.TryGetValue(v.Name, out var now) || now.ImagePath is null
                    || !now.ImagePath.Contains(v.ExePath!, StringComparison.OrdinalIgnoreCase)
                    || UninstallCommandParser.ExePathOf(now.ImagePath, _s._pathExists) is not null
                    || !_s._services.Exists(v.Name)) continue;
                var running = !_s._services.IsStopped(v.Name);
                Rows.Add(new Row(LeftoverGroup.Other, LeftoverKind.Service, v.Name, now.ImagePath, null, LeftoverLabel.Certain,
                    LeftoverReason.DanglingService, RequiresAdmin: true, IsPersonalFolder: false, ProtectionWaiver.None,
                    running ? RunningNote : null, Blocked: running, new ServiceTarget(v)));
            }
        }

        /// <summary>True when the path is absolute and nothing exists there now. Anything else cannot prove the item dangling.</summary>
        private bool IsGone(string? path) => IsDriveRooted(path) && !_s._pathExists(path!);
    }

    // ---------------- helpers ----------------

    private static IEnumerable<DirectoryInfo> Directories(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateDirectories("*", CacheDetector.ListAll).Where(d => !CacheDetector.IsReparse(d)).ToList();
        }
        catch (Exception) { return []; }
    }

    private static string HiveName(RegistryHive hive) => hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";

    private static bool Under(string path, string? root) => root is not null && PathUtil.IsSameOrUnder(path, root);

    private static bool StrictlyUnder(string path, string root) =>
        !path.Equals(root, StringComparison.OrdinalIgnoreCase) && PathUtil.IsSameOrUnder(path, root);

    private static string? Sub(string? parent, string rel) => string.IsNullOrWhiteSpace(parent) ? null : Path.Combine(parent, rel);

    private static T? Safe<T>(Func<T?> f) where T : class
    {
        try { return f(); }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Normalized absolute path, or null when empty, relative, malformed, or not rooted at a drive letter. UNC and device
    /// paths (<c>\\server\share</c>, <c>\\localhost\c$</c>, <c>\\?\</c>, <c>\\.\</c>) are refused: they would name a protected
    /// folder under a spelling the protection, Windows, broad-location and admin checks do not recognise.
    /// </summary>
    private static string? Absolute(string? p)
    {
        if (!IsDriveRooted(p)) return null;
        try { return PathUtil.Normalize(p!); }
        catch (Exception) { return null; }
    }

    /// <summary><c>X:\…</c> (or <c>X:/…</c>) and fully qualified; nothing starting with two separators.</summary>
    private static bool IsDriveRooted(string? p) =>
        !string.IsNullOrWhiteSpace(p) && p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] is ('\\' or '/')
        && Path.IsPathFullyQualified(p);

    private static string[] Distinct(IEnumerable<string?> paths) =>
        paths.Select(Absolute).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}

using System.Text.RegularExpressions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

public enum SizeSource { Measured, Estimated, Unknown }

/// <summary>
/// Why an app cannot be removed from this window. <see cref="UserScopeElevated"/>: a per-user (HKCU) classic entry in the
/// elevated copy, whose user-writable uninstall command would run as administrator (spec §2.5 F4); the normal window removes it.
/// </summary>
public enum BlockedReason { NoUninstaller, NeedsAdmin, OtherAccount, Self, UserScopeElevated }

/// <summary>Why an app must not be removed lightly; <see cref="Dependents"/> are the env variables that point into its folder, e.g. ["JAVA_HOME","PATH"].</summary>
public sealed record AppProtection(ProtectionReason Reason, string Rule, IReadOnlyList<string> Dependents);

/// <param name="AlsoRegisteredAs">The app's other registrations, merged into this row (spec §2.2); empty for most apps.</param>
/// <param name="InstallFolderGuessed">
/// <see cref="InstallFolder"/> was guessed from the icon / uninstaller exe (<see cref="InstallFolderResolver.ExeFolder"/>): good
/// enough for a size, never for a preselected deletion (R12).
/// </param>
public sealed record AppRecord(
    string Id, AppKind Kind, string Name, string? Publisher, string? Version, InstallScope Scope,
    long? SizeBytes, SizeSource SizeSource, DateTime? InstalledOn, DateTime? LastUsedUtc, string? InstallFolder,
    IReadOnlyList<string> ExePaths, AppProtection? Protection, bool OlderVersion, BlockedReason? Blocked,
    UninstallEntry? Entry, StorePackageInfo? Package, IReadOnlyList<SiblingInfo> AlsoRegisteredAs, bool InstallFolderGuessed = false);

public sealed record AppList(int Generation, IReadOnlyList<AppRecord> Apps);

public sealed class StaleAppException() : Exception("Application list is out of date; reload it");

/// <summary>The "Uygulamalar" list: one record per installed program / Store app. Ids are only valid within their generation.</summary>
/// <param name="steam">A fresh Steam library reader per refresh: folder and size of <c>Steam App &lt;id&gt;</c> rows; null = none.</param>
/// <param name="packageSizes">Installed size of Store packages not in the scan tree; null = unknown.</param>
public sealed class AppCatalog(
    IUninstallInventory inventory, IStorePackages store, InstallFolderResolver folders,
    Func<LastUsedResolver> lastUsed, ProtectionService protection, Func<IEnvironmentInfo> env,
    Func<ScanResult?> lastScan, Func<bool> isElevated, Func<bool> isOtherAccount,
    string? selfFolder = null, Func<SteamLibrary>? steam = null, PackageSizes? packageSizes = null)
{
    private sealed record Snapshot(AppList List, IReadOnlyDictionary<string, AppRecord> Index);

    private readonly object _gate = new();
    private int _generation;
    private volatile Snapshot? _current;

    public AppList? Current => _current?.List;

    public AppRecord Resolve(string id) =>
        _current is { } s && s.Index.TryGetValue(id, out var app) ? app : throw new StaleAppException();

    public AppList Refresh()
    {
        lock (_gate)
        {
            var generation = _generation + 1;
            // A failing source degrades to "unknown" (no env vars, no tree, no dates, not elevated), never to a failed refresh.
            var environment = Safe(env, null);
            var root = Safe(lastScan, null)?.Root;
            var elevated = Safe(isElevated, false);
            var other = Safe(isOtherAccount, false);
            // R35: elevated as another administrator, UserAssist, shortcuts and Steam are that account's, not the user's:
            // no last-used dates at all rather than another person's (the resolver is not even built).
            var usage = other ? null : Safe(lastUsed, null);

            var drafts = new List<AppRecord>();
            IReadOnlyList<UninstallEntry> entries;
            try { entries = inventory.Read(); }
            catch (Exception) { entries = []; }
            IReadOnlyList<StorePackageInfo> packages;
            try { packages = store.List(); }
            catch (Exception) { packages = []; }

            var steamApps = steam is null ? null : Safe(() => steam().Apps(), null);
            var located = Locate(entries, packages, steamApps);
            for (var i = 0; i < entries.Count; i++)
            {
                try { drafts.Add(Classic(entries[i], located[i], environment, root, usage, elevated, other)); }
                catch (Exception) { /* one bad entry never hides the rest */ }
            }

            foreach (var p in packages)
            {
                try { drafts.Add(Store(p, environment, root, usage, elevated, other)); }
                catch (Exception) { }
            }

            // Merged before ids are given: one row, one id, whatever number of registrations it stands for.
            try { drafts = [.. AppMerger.Merge(drafts, folders.IsBroad)]; }
            catch (Exception e)
            {
                // Merging failed: every registration keeps its own row, nothing is hidden.
                System.Diagnostics.Debug.WriteLine($"App merge failed: {e}");
            }

            var older = DevToolVersions.OlderIds(drafts.Select((d, i) => (i.ToString(), d.Name, d.Version)));
            var apps = new List<AppRecord>(drafts.Count);
            for (var i = 0; i < drafts.Count; i++)
                apps.Add(drafts[i] with { Id = $"a{generation}-{i + 1}", OlderVersion = older.Contains(i.ToString()) });

            var list = new AppList(generation, apps);
            _current = new Snapshot(list, apps.ToDictionary(a => a.Id));
            _generation = generation;
            return list;
        }
    }

    private static T? Safe<T>(Func<T> f, T? fallback)
    {
        try { return f(); }
        catch (Exception) { return fallback; }
    }

    private record struct Located(string? Folder, bool Guessed, SteamApp? Steam);

    /// <summary>
    /// Each entry's install folder and Steam game. The folder is the entry's own (<see cref="InstallFolderResolver.Resolve"/>),
    /// else its Steam manifest's, else the guess from its icon / uninstaller (<see cref="InstallFolderResolver.ExeFolder"/>),
    /// taken only when no other entry's folder or Store package's folder is the same, inside it or around it: a launcher,
    /// browser, package or shared uninstaller folder belongs to another program, and a shared guess would merge two programs
    /// into one row. A kept guess is marked: it never becomes a preselected leftover (R12).
    /// </summary>
    private Located[] Locate(IReadOnlyList<UninstallEntry> entries, IReadOnlyList<StorePackageInfo> packages,
        IReadOnlyDictionary<string, SteamApp>? steamApps)
    {
        var located = new Located[entries.Count];
        var guesses = new string?[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            try
            {
                var e = entries[i];
                var game = steamApps is not null && SteamLibrary.SteamAppIdOf(e.Key) is { } id && steamApps.TryGetValue(id, out var g) ? g : null;
                var folder = folders.Resolve(e);
                if (folder is null && game is not null && !folders.IsBroad(game.InstallFolder)) folder = game.InstallFolder;
                located[i] = new Located(folder, false, game);
                if (folder is null) guesses[i] = folders.ExeFolder(e);
            }
            catch (Exception) { /* left without a folder */ }
        }

        var packageFolders = packages.Select(p => p.InstalledLocation).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        for (var i = 0; i < entries.Count; i++)
        {
            if (guesses[i] is not { } guess) continue;
            var claimed = packageFolders.Any(p => Overlap(guess, p!));
            for (var j = 0; j < entries.Count && !claimed; j++)
                if (j != i && (located[j].Folder ?? guesses[j]) is { } taken) claimed = Overlap(guess, taken);
            if (!claimed) located[i] = located[i] with { Folder = guess, Guessed = true };
        }
        return located;
    }

    private static bool Overlap(string a, string b)
    {
        try { return PathUtil.IsSameOrUnder(a, b) || PathUtil.IsSameOrUnder(b, a); }
        catch (ArgumentException) { return true; } // cannot be judged: claimed
    }

    private AppRecord Classic(UninstallEntry e, Located located, IEnvironmentInfo? environment, DirNode? root,
        LastUsedResolver? usage, bool elevated, bool other)
    {
        var (folder, guessed, game) = located;
        var exes = ExeFinder.Find(folder);
        long? size = null;
        var source = SizeSource.Unknown;
        if (folder is not null && root is not null && TreeQueries.Find(root, folder) is { } node)
            (size, source) = (node.SizeBytes, SizeSource.Measured);
        else if (game?.SizeOnDisk is > 0)
            (size, source) = (game.SizeOnDisk, SizeSource.Estimated);
        else if (e.EstimatedSizeBytes is > 0)
            (size, source) = (e.EstimatedSizeBytes, SizeSource.Estimated);

        BlockedReason? blocked = IsSelf(e, folder) ? BlockedReason.Self
            : string.IsNullOrWhiteSpace(e.UninstallString) || e.NoRemove ? BlockedReason.NoUninstaller
            : BlockedOf(e.Scope, elevated, other)
            // F4: a per-user entry lives in the user-writable HKCU; elevated, its command would run as administrator.
            ?? (elevated && e.Scope == InstallScope.User ? BlockedReason.UserScopeElevated : null);

        return new AppRecord("", AppKind.Classic, e.DisplayName, e.Publisher, e.DisplayVersion, e.Scope,
            size, source, e.InstallDate, LastUsed(usage, folder, exes, _ => game?.LastPlayedUtc), folder, exes,
            ProtectionOf(e.DisplayName, folder, environment, useRules: true), false, blocked, e, null, [], guessed);
    }

    /// <summary>PC Cleaner's own install: its Inno uninstall key, or an install folder at / under the running app's folder.</summary>
    private bool IsSelf(UninstallEntry e, string? folder)
    {
        var path = e.Key.SubKeyPath.TrimEnd('\\');
        var name = path[(path.LastIndexOf('\\') + 1)..];
        if (name.Equals(SelfIdentity.InnoUninstallKeyName, StringComparison.OrdinalIgnoreCase)) return true;
        return !string.IsNullOrWhiteSpace(selfFolder) && !string.IsNullOrWhiteSpace(folder) && Under(folder, selfFolder);
    }

    private AppRecord Store(StorePackageInfo p, IEnvironmentInfo? environment, DirNode? root, LastUsedResolver? usage, bool elevated, bool other)
    {
        var folder = string.IsNullOrWhiteSpace(p.InstalledLocation) ? null : p.InstalledLocation;
        var exes = ExeFinder.Find(folder);
        // The installed size (spec §2.3): the package folder, from the scan tree (an elevated scan reaches WindowsApps) or
        // measured directly, unless the folder itself cannot be judged (missing, a project, a shared root; its parents are not
        // looked at: a standard user cannot list WindowsApps, R13). The app's data under
        // Packages\<family> is not added.
        long? size = null;
        var source = SizeSource.Unknown;
        if (folder is not null && root is not null && TreeQueries.Find(root, folder) is { } own)
            (size, source) = (own.SizeBytes, SizeSource.Measured);
        else if (folder is not null && packageSizes is not null && !folders.IsBroadItself(folder) && packageSizes.Get(p.FullName, folder) is { } bytes)
            (size, source) = (bytes, SizeSource.Measured);

        return new AppRecord("", AppKind.Store, p.DisplayName, p.Publisher, p.Version, InstallScope.User,
            size, source, p.InstalledOn, LastUsed(usage, folder, exes, u => u.ForPackageFamily(p.FamilyName)), folder, exes,
            ProtectionOf(p.DisplayName, folder, environment, useRules: false), false, BlockedOf(InstallScope.User, elevated, other), null, p, []);
    }

    /// <summary>
    /// The newest use of the app's exes and of its <paramref name="extra"/> source (a Steam game's LastPlayed, a Store
    /// package's app ids). A usage source failing for this app costs only its date, never its row.
    /// </summary>
    private static DateTime? LastUsed(LastUsedResolver? usage, string? folder, IReadOnlyList<string> exes, Func<LastUsedResolver, DateTime?> extra)
    {
        try { return usage?.Resolve(folder, exes, extra(usage)); }
        catch (Exception) { return null; }
    }

    private static BlockedReason? BlockedOf(InstallScope scope, bool elevated, bool other) =>
        elevated && other ? BlockedReason.OtherAccount
        : scope == InstallScope.Machine && !elevated ? BlockedReason.NeedsAdmin
        : null;

    /// <summary>
    /// Store apps skip <see cref="ProtectionService"/> rules: every package sits under the protected WindowsApps tree, which
    /// says nothing about the app itself. Their tags come only from the dev-tool name and env-variable dependents.
    /// </summary>
    private AppProtection? ProtectionOf(string name, string? folder, IEnvironmentInfo? environment, bool useRules)
    {
        ProtectionInfo? info = null;
        if (folder is not null && useRules)
        {
            try { info = protection.Check(folder); }
            catch (ArgumentException) { }
        }
        var dependents = folder is null || environment is null ? [] : DependentsOf(folder, environment);
        if (info is not null) return new AppProtection(info.Reason, info.MatchedRule, dependents);
        if (DevToolMatcher.IsDevTool(name)) return new AppProtection(ProtectionReason.DevTool, "Dev tool", dependents);
        if (dependents.Count > 0)
            return new AppProtection(ProtectionReason.EnvironmentVariable,
                dependents[0].Equals("PATH", StringComparison.OrdinalIgnoreCase) ? "PATH" : "%" + dependents[0] + "%", dependents);
        return null;
    }

    /// <summary>Names of the variables whose value (or, for PATH, any entry) is the folder or lies under it.</summary>
    private static IReadOnlyList<string> DependentsOf(string folder, IEnvironmentInfo environment)
    {
        var names = new List<string>();
        foreach (var (name, value) in environment.EnvironmentVariables)
        {
            var hit = name.Equals("PATH", StringComparison.OrdinalIgnoreCase)
                ? value.Split(';').Any(entry => Under(entry, folder))
                : Under(value, folder);
            if (hit && !names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
        }
        return names;
    }

    private static bool Under(string? value, string folder)
    {
        var v = value?.Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(v)) return false;
        try { return PathUtil.IsSameOrUnder(v, folder); }
        catch (ArgumentException) { return false; }
    }
}

/// <summary>Marks installs of a developer-tool family that have a newer sibling installed.</summary>
public static partial class DevToolVersions
{
    private enum Family { None, Jdk, Node, Python, DotNetSdk }

    [GeneratedRegex(@"(?<![A-Za-z\d])\d+(?:\.\d+)*")]
    private static partial Regex VersionPattern();

    public static IReadOnlySet<string> OlderIds(IEnumerable<(string Id, string DisplayName, string? Version)> apps)
    {
        var groups = new Dictionary<Family, List<(string Id, long Key)>>();
        foreach (var (id, name, version) in apps)
        {
            var family = FamilyOf(name);
            if (family == Family.None) continue;
            if (KeyOf(family, VersionOf(name, version)) is not { } key) continue;
            if (!groups.TryGetValue(family, out var list)) groups[family] = list = [];
            list.Add((id, key));
        }

        var older = new HashSet<string>();
        foreach (var list in groups.Values)
        {
            var newest = list.Max(x => x.Key);
            foreach (var (id, key) in list)
                if (key < newest) older.Add(id);
        }
        return older;
    }

    private static Family FamilyOf(string name)
    {
        bool Has(string s) => name.Contains(s, StringComparison.OrdinalIgnoreCase);
        // "Development Kit" alone also names the Windows SDK, so it counts only together with Java.
        if (Has("JDK") || Has("Temurin") || (Has("Development Kit") && Has("Java"))) return Family.Jdk;
        if (Has("Node.js")) return Family.Node;
        // Only "Microsoft .NET SDK 8" / ".NET Core SDK"; not ".NET Framework 4.x SDK".
        if (Regex.IsMatch(name, @"\.NET\s+(Core\s+)?SDK\b", RegexOptions.IgnoreCase)) return Family.DotNetSdk;
        if (Regex.IsMatch(name, @"\bPython\b", RegexOptions.IgnoreCase)) return Family.Python;
        return Family.None;
    }

    /// <summary>The first version number in the name ("JDK 11.0.2"), else the version field.</summary>
    private static int[]? VersionOf(string name, string? version)
    {
        foreach (var text in new[] { name, version })
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var m = VersionPattern().Match(text);
            if (!m.Success) continue;
            var parts = m.Value.Split('.').Select(p => int.TryParse(p, out var n) ? n : -1).ToArray();
            if (parts.All(p => p >= 0)) return parts;
        }
        return null;
    }

    /// <summary>JDK, Node and .NET compare on the major version, Python on major.minor. Null = not comparable.</summary>
    private static long? KeyOf(Family family, int[]? v)
    {
        if (v is null) return null;
        switch (family)
        {
            case Family.Python:
                return v.Length >= 2 && v[0] == 3 ? v[0] * 1000L + v[1] : null;
            case Family.Jdk:
                // Java 8 and older call themselves 1.8
                return v[0] == 1 && v.Length >= 2 ? v[1] : v[0];
            default:
                return v[0];
        }
    }
}

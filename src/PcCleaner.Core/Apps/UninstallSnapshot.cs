using Microsoft.Win32;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

public sealed record ShortcutRef(string LnkPath, string TargetPath);

/// <summary>What identifies an app, taken before its uninstaller runs so leftovers can be found afterwards.</summary>
/// <param name="Siblings">The other registrations merged into the app's row; null in sessions saved before merging existed.</param>
/// <param name="InstallFolderGuessed">
/// <see cref="InstallFolder"/> was only guessed (<see cref="AppRecord.InstallFolderGuessed"/>); false in sessions saved before it existed.
/// </param>
public sealed record UninstallSnapshot(
    AppKind Kind, string DisplayName, string ProductName, string? Publisher, string? Version,
    InstallScope Scope, string? InstallFolder, string? UninstallString, UninstallKeyRef? Key, string? PackageFullName,
    string? PackageFamilyName, IReadOnlyList<string> ExePaths, IReadOnlyList<ShortcutRef> Shortcuts,
    IReadOnlyList<StartupValueRef> StartupValues, IReadOnlyList<ServiceRef> Services, IReadOnlyList<TaskRef> Tasks, DateTime TakenUtc,
    IReadOnlyList<SiblingInfo>? Siblings = null, bool InstallFolderGuessed = false);

public sealed class SnapshotBuilder(IShortcutReader shortcuts, IStartupEntries startup, IServiceStore services,
    ITaskStore tasks, IEnvironmentInfo env, Func<DateTime> clock)
{
    public UninstallSnapshot Build(AppRecord app)
    {
        var folder = app.InstallFolder;
        return new UninstallSnapshot(
            app.Kind, app.Name, OwnershipMatcher.ProductName(app.Name), app.Publisher, app.Version, app.Scope, folder,
            app.Entry?.UninstallString, app.Entry?.Key, app.Package?.FullName, app.Package?.FamilyName, app.ExePaths,
            folder is null ? [] : Collect(() => FindShortcuts(folder)),
            folder is null ? [] : Collect(() => startup.List().Where(v => Under(v.ExePath, folder)).ToList()),
            folder is null ? [] : Collect(() => services.ListWin32().Where(s => Under(s.ExePath, folder)).ToList()),
            folder is null ? [] : Collect(() => tasks.List().Where(t => Under(t.ExePath, folder)).ToList()),
            clock(), app.AlsoRegisteredAs, app.InstallFolderGuessed);
    }

    private static IReadOnlyList<T> Collect<T>(Func<IReadOnlyList<T>> source)
    {
        try { return source(); }
        catch (Exception) { return []; }
    }

    private IReadOnlyList<ShortcutRef> FindShortcuts(string folder)
    {
        var roots = new List<string>();
        void Add(string? p) { if (!string.IsNullOrWhiteSpace(p)) roots.Add(p); }
        Add(Path.Combine(env.RoamingAppData, @"Microsoft\Windows\Start Menu\Programs"));
        Add(Path.Combine(env.ProgramData, @"Microsoft\Windows\Start Menu\Programs"));
        if (env.KnownFolders.TryGetValue(KnownFolder.Desktop, out var desktop)) Add(desktop);
        Add(Path.Combine(env.PublicDir, "Desktop"));

        var result = new List<ShortcutRef>();
        foreach (var lnk in roots.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(LinkFiles))
        {
            try
            {
                if (shortcuts.TargetOf(lnk) is { } target && Under(target, folder)) result.Add(new ShortcutRef(lnk, target));
            }
            catch (Exception) { /* unreadable shortcut: skip */ }
        }
        return result;
    }

    /// <summary>The .lnk files below a root, links to other folders not followed; a missing or unreadable root gives none.</summary>
    private static IEnumerable<string> LinkFiles(string root)
    {
        var found = new List<string>();
        if (!Directory.Exists(root)) return found;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            try
            {
                foreach (var c in new DirectoryInfo(pending.Pop()).EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                {
                    if (c is DirectoryInfo) { if (!CacheDetector.IsReparse(c)) pending.Push(c.FullName); }
                    else if (c.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) found.Add(c.FullName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    private static bool Under(string? path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return PathUtil.IsSameOrUnder(path, folder); }
        catch (ArgumentException) { return false; }
    }
}

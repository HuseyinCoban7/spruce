using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Apps;

/// <summary>
/// The folder that belongs to one app: its InstallLocation when that is not a broad location, else the nearest ancestor
/// of its icon / uninstaller whose name is exactly the product name. Null when neither can be shown.
/// </summary>
public sealed class InstallFolderResolver(BroadLocations broad, Func<string, bool> fileExists)
{
    private static readonly string[] SharedSegments = ["Common Files", "Windows", "Installer"];

    public string? Resolve(UninstallEntry e)
    {
        if (Absolute(e.InstallLocation) is { } location && !broad.IsBroad(location)) return location;

        var id = new OwnershipIdentity(OwnershipMatcher.ProductName(e.DisplayName), e.Publisher, []);
        foreach (var exe in new[] { UninstallCommandParser.ExePathOf(e.DisplayIcon, fileExists),
                     UninstallCommandParser.ExePathOf(e.UninstallString, fileExists) })
        {
            if (exe is null || Path.GetDirectoryName(exe) is not { } dir || Absolute(dir) is not { } start) continue;
            if (HasSharedSegment(start)) continue;
            for (var a = start; !string.IsNullOrEmpty(a) && !broad.IsBroad(a); a = Path.GetDirectoryName(a))
                if (OwnershipMatcher.Match(Path.GetFileName(a), id) == OwnershipMatch.Exact) return a;
        }
        return null;
    }

    /// <summary>A folder shared by many programs (or one that cannot be judged): never one app's own.</summary>
    public bool IsBroad(string path) => broad.IsBroad(path);

    private static string? Absolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim().Trim('"');
        return Path.IsPathFullyQualified(p) ? PathUtil.Normalize(p) : null;
    }

    private static bool HasSharedSegment(string path) =>
        path.Split('\\', '/').Any(s => SharedSegments.Contains(s, StringComparer.OrdinalIgnoreCase));
}

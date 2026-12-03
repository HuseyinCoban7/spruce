using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Apps;

/// <summary>
/// The folder that belongs to one app: its InstallLocation when that is not a broad location, else the nearest ancestor
/// of its icon / uninstaller whose name is exactly the product name. Null when neither can be shown.
/// </summary>
public sealed class InstallFolderResolver(BroadLocations broad, Func<string, bool> fileExists, PersonalDataClassifier personal)
{
    private static readonly string[] SharedSegments = ["Common Files", "Windows", "Installer"];

    /// <summary>Also the bundle caches that keep the setup programs of many products (Visual C++, .NET, Visual Studio).</summary>
    private static readonly string[] GuessSharedSegments = [.. SharedSegments, "Package Cache"];

    public string? Resolve(UninstallEntry e)
    {
        if (Absolute(e.InstallLocation) is { } location && !broad.IsBroad(location)) return location;

        var id = new OwnershipIdentity(OwnershipMatcher.ProductName(e.DisplayName), e.Publisher, []);
        foreach (var exe in new[] { UninstallCommandParser.ExePathOf(e.DisplayIcon, fileExists),
                     UninstallCommandParser.ExePathOf(e.UninstallString, fileExists) })
        {
            if (exe is null || Path.GetDirectoryName(exe) is not { } dir || Absolute(dir) is not { } start) continue;
            if (HasSharedSegment(start, SharedSegments)) continue;
            for (var a = start; !string.IsNullOrEmpty(a) && !broad.IsBroad(a); a = Path.GetDirectoryName(a))
                if (OwnershipMatcher.Match(Path.GetFileName(a), id) == OwnershipMatch.Exact) return a;
        }
        return null;
    }

    /// <summary>
    /// Second chance for an entry that states no install location (spec §2.3): the folder of its icon's exe, else of its
    /// uninstaller, whatever its name. Never a broad or shared folder (Common Files, Windows, Installer, Package Cache), never
    /// one of the user's own folders (Downloads, Desktop, Documents...) or one holding them, never a network path, and never
    /// for a <c>Steam App</c> key (its icon and uninstaller are Steam's own). Only a guess: the caller must still make sure no
    /// other program claims the folder.
    /// </summary>
    public string? ExeFolder(UninstallEntry e)
    {
        if (Absolute(e.InstallLocation) is not null || SteamLibrary.SteamAppIdOf(e.Key) is not null) return null;
        foreach (var exe in new[] { UninstallCommandParser.ExePathOf(e.DisplayIcon, fileExists),
                     UninstallCommandParser.ExePathOf(e.UninstallString, fileExists) })
        {
            if (exe is null || Path.GetDirectoryName(exe) is not { } dir || Absolute(dir) is not { } folder) continue;
            if (folder.StartsWith(@"\\", StringComparison.Ordinal) || HasSharedSegment(folder, GuessSharedSegments) || broad.IsBroad(folder)
                || personal.IsPersonal(folder) || personal.ContainsPersonal(folder))
                continue;
            return folder;
        }
        return null;
    }

    /// <summary>A folder shared by many programs (or one that cannot be judged): never one app's own.</summary>
    public bool IsBroad(string path) => broad.IsBroad(path);

    /// <summary>Judges only the folder itself, not its parents (<see cref="BroadLocations.IsBroadItself"/>).</summary>
    public bool IsBroadItself(string path) => broad.IsBroadItself(path);

    private static string? Absolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim().Trim('"');
        return Path.IsPathFullyQualified(p) ? PathUtil.Normalize(p) : null;
    }

    private static bool HasSharedSegment(string path, string[] shared) =>
        path.Split('\\', '/').Any(s => shared.Contains(s, StringComparer.OrdinalIgnoreCase));
}

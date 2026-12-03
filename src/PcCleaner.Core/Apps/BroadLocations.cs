using PcCleaner.Core.Safety;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

/// <summary>
/// Folders that hold many programs' files (program roots, AppData roots, the profile, Windows) or a project: never
/// "the install folder of one app". Anything that cannot be judged (not absolute, missing, unreadable) is broad.
/// </summary>
public sealed class BroadLocations
{
    private readonly string[] _exact;
    private readonly string? _windows;
    private readonly LiveMarkers _markers;

    public BroadLocations(IEnvironmentInfo env, LiveMarkers markers)
    {
        _markers = markers;
        var users = string.IsNullOrWhiteSpace(env.SystemDrive) ? null : Path.Combine(env.SystemDrive, "Users");
        var programs = string.IsNullOrWhiteSpace(env.LocalAppData) ? null : Path.Combine(env.LocalAppData, "Programs");
        // Common Files holds shared components of many programs.
        _exact = Normalize([env.ProgramFiles, env.ProgramFilesX86, Sub(env.ProgramFiles, "Common Files"),
            Sub(env.ProgramFilesX86, "Common Files"), env.ProgramData, env.RoamingAppData, env.LocalAppData, programs,
            env.UserProfile, users]);
        _windows = Normalize([env.WindowsDir]).FirstOrDefault();
    }

    public bool IsBroad(string path) => Judge(path, ancestors: true);

    /// <summary>
    /// As <see cref="IsBroad"/>, but judges only the folder itself: no project marker is looked for above it (R13). For a Store
    /// package folder, whose parent (WindowsApps) a standard user cannot list: an unlistable parent must not make it broad.
    /// </summary>
    public bool IsBroadItself(string path) => Judge(path, ancestors: false);

    private bool Judge(string path, bool ancestors)
    {
        try
        {
            var n = PathUtil.Normalize(path);
            if (PathUtil.IsDriveRoot(n)) return true;
            if (_exact.Any(r => r.Equals(n, StringComparison.OrdinalIgnoreCase))) return true;
            if (_windows is not null && PathUtil.IsSameOrUnder(n, _windows)) return true;
            if (!ancestors) return !Directory.Exists(n) || _markers.InSelf(n);
            return _markers.InSelf(n) || _markers.AnyInAncestors(n, isFile: false);
        }
        catch (Exception)
        {
            return true; // cannot be judged: broad (fail closed)
        }
    }

    private static string? Sub(string? parent, string child) => string.IsNullOrWhiteSpace(parent) ? null : Path.Combine(parent, child);

    private static string[] Normalize(IEnumerable<string?> paths) =>
        paths.Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
            .Select(p => PathUtil.Normalize(p!)).ToArray();
}

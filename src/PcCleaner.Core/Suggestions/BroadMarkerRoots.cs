using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Folders too broad to make everything below them a project (ruling R14): the user profile root, the Users folder and
/// any drive root. A project marker directly in one of them (e.g. an accidental <c>.git</c> in the home folder) still
/// makes that folder's own files part of a project, but is ignored when deciding whether a deeper folder or file lies
/// inside a project. Markers anywhere else keep their full effect.
/// </summary>
public sealed class BroadMarkerRoots
{
    private readonly string[] _roots;

    public BroadMarkerRoots(IEnvironmentInfo env)
    {
        var users = string.IsNullOrWhiteSpace(env.SystemDrive) ? null : Path.Combine(env.SystemDrive, "Users");
        _roots = new[] { env.UserProfile, users }
            .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
            .Select(p => PathUtil.Normalize(p!))
            .ToArray();
    }

    /// <summary>True when <paramref name="path"/> is the profile root, the Users folder or a drive root.</summary>
    public bool Contains(string path)
    {
        try
        {
            var n = PathUtil.Normalize(path);
            return PathUtil.IsDriveRoot(n) || _roots.Any(r => r.Equals(n, StringComparison.OrdinalIgnoreCase));
        }
        catch (ArgumentException)
        {
            return false; // not absolute: never treated as broad (the marker keeps its effect)
        }
    }
}

using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Per-operation cache of "does this folder directly hold a project marker" (unreadable = yes). A broad root's marker
/// (R14) counts only for a file directly inside it, the same way the detectors read the scan tree.
/// </summary>
/// <param name="holdsMarker">
/// Test seam: answers "does this folder directly hold a marker (or cannot be listed)" instead of listing the disk.
/// </param>
public sealed class LiveMarkers(string? floor, BroadMarkerRoots broadRoots, Func<string, bool>? holdsMarker = null)
{
    private readonly Dictionary<string, bool> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _rawFloor = floor;
    private readonly string? _floor = floor is null ? null : PathUtil.Normalize(floor);
    private readonly Func<string, bool> _holdsMarker = holdsMarker ?? HoldsMarker;

    /// <summary>A new instance with the same floor and broad roots and an empty cache (for a later, separate operation).</summary>
    public LiveMarkers Fresh() => new(_rawFloor, broadRoots, holdsMarker);

    public bool AnyInAncestors(string fullPath, bool isFile)
    {
        var parent = Path.GetDirectoryName(fullPath);
        for (var a = parent; !string.IsNullOrEmpty(a); a = Path.GetDirectoryName(a))
        {
            if (_floor is not null && !PathUtil.IsSameOrUnder(a, _floor)) break;
            if (broadRoots.Contains(a) && !(isFile && a == parent)) continue;
            if (!_known.TryGetValue(a, out var has)) _known[a] = has = _holdsMarker(a);
            if (has) return true;
        }
        return false;
    }

    /// <summary>True when the folder itself directly holds a project marker. Unreadable (or missing) = true.</summary>
    public bool InSelf(string directory)
    {
        if (!_known.TryGetValue(directory, out var has)) _known[directory] = has = _holdsMarker(directory);
        return has;
    }

    /// <summary>
    /// True when a project marker lies anywhere below the folder. Links are never entered. Unreadable, missing, or
    /// more than <paramref name="maxEntries"/> entries seen (cannot vouch for the rest) = true.
    /// </summary>
    public bool AnyInSubtree(string directory, int maxEntries = 200_000)
    {
        try
        {
            var root = new DirectoryInfo(directory);
            if (CacheDetector.IsReparse(root)) return true;
            var seen = 0;
            var stack = new Stack<DirectoryInfo>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                foreach (var c in stack.Pop().EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                {
                    if (++seen > maxEntries) return true;
                    var isDir = c is DirectoryInfo;
                    if (ProjectMarkers.IsMarker(c.Name, isDir)) return true;
                    if (isDir && !CacheDetector.IsReparse(c)) stack.Push((DirectoryInfo)c);
                }
            }
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static bool HoldsMarker(string dir)
    {
        try
        {
            foreach (var c in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                if (ProjectMarkers.IsMarker(c.Name, c is DirectoryInfo)) return true;
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }
}

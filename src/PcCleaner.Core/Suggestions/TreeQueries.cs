using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Suggestions;

public static class TreeQueries
{
    /// <summary>
    /// The node at <paramref name="fullPath"/>, found by case-insensitive descent one segment at a time from
    /// <paramref name="root"/>. Null when the path is not absolute, lies outside the tree, or is missing from it.
    /// </summary>
    public static DirNode? Find(DirNode root, string fullPath)
    {
        string target, rootPath;
        try
        {
            target = PathUtil.Normalize(fullPath);
            rootPath = PathUtil.Normalize(root.FullPath);
        }
        catch (ArgumentException) { return null; }

        if (target.Equals(rootPath, StringComparison.OrdinalIgnoreCase)) return root;
        var prefix = rootPath.EndsWith('\\') ? rootPath : rootPath + "\\";
        if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;

        var node = root;
        foreach (var seg in target[prefix.Length..].Split('\\'))
        {
            DirNode? next = null;
            foreach (var c in node.Children)
                if (c.Name.Equals(seg, StringComparison.OrdinalIgnoreCase)) { next = c; break; }
            if (next is null) return null;
            node = next;
        }
        return node;
    }

    /// <summary>
    /// True when the node itself, any ancestor, or any folder in its subtree has a project marker. The subtree is
    /// searched too because the MFT scanner marks only one parent of a hard-linked marker file. Ancestors that are
    /// <paramref name="broadRoots"/> (profile root, Users folder, drive root) do not count (R14).
    /// </summary>
    public static bool AnyMarkerInAncestorsOrSubtree(DirNode node, BroadMarkerRoots? broadRoots = null)
    {
        for (var a = node.Parent; a is not null; a = a.Parent)
            if (a.HasProjectMarker && broadRoots?.Contains(a.FullPath) != true) return true;

        var stack = new Stack<DirNode>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (n.HasProjectMarker) return true;
            foreach (var c in n.Children) stack.Push(c);
        }
        return false;
    }

    /// <summary>
    /// True when a skipped (unreadable) path is <paramref name="fullPath"/> itself or lies below it. Also true when
    /// <paramref name="fullPath"/> is not absolute: it cannot be verified, so it is treated as incomplete.
    /// </summary>
    public static bool HasSkippedUnder(string fullPath, IReadOnlyList<string> skippedPaths)
    {
        try { fullPath = PathUtil.Normalize(fullPath); }
        catch (ArgumentException) { return true; }

        foreach (var s in skippedPaths)
        {
            try
            {
                if (PathUtil.IsSameOrUnder(s, fullPath)) return true;
            }
            catch (ArgumentException) { /* not an absolute path: cannot lie below an absolute folder */ }
        }
        return false;
    }
}

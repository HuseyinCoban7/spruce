namespace PcCleaner.Core.Safety;

public static class PathUtil
{
    /// <summary>
    /// Full path with no trailing separator (drive roots keep theirs, e.g. <c>C:\</c>).
    /// Input must be fully qualified: a relative path would silently resolve against the process
    /// working directory, which is never what a safety check wants.
    /// </summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException($"Path must be absolute: '{path}'", nameof(path));

        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length <= root.Length ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    /// <summary>True when <paramref name="path"/> equals <paramref name="root"/> or lies below it. Ordinal ignore-case, boundary is '\'.</summary>
    public static bool IsSameOrUnder(string path, string root)
    {
        var p = Normalize(path);
        var r = Normalize(root);
        if (p.Equals(r, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = r.EndsWith('\\') ? r : r + "\\";
        return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsDriveRoot(string normalizedPath) =>
        normalizedPath.Length <= 3 && Path.GetPathRoot(normalizedPath) is { } r && r.Equals(normalizedPath, StringComparison.OrdinalIgnoreCase);
}

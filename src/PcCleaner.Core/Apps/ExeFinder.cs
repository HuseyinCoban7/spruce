using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

public static class ExeFinder
{
    /// <summary>
    /// The .exe files in the folder and up to <paramref name="maxDepth"/> levels below it, shallowest first, at most
    /// <paramref name="maxCount"/>. Links are never entered; unreadable folders are skipped.
    /// </summary>
    public static IReadOnlyList<string> Find(string? folder, int maxDepth = 3, int maxCount = 500)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return found;

        var level = new List<string> { folder };
        for (var depth = 0; depth <= maxDepth && level.Count > 0; depth++)
        {
            var next = new List<string>();
            foreach (var dir in level)
            {
                try
                {
                    foreach (var c in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                    {
                        if (c is DirectoryInfo) { if (!CacheDetector.IsReparse(c)) next.Add(c.FullName); }
                        else if (c.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            found.Add(c.FullName);
                            if (found.Count >= maxCount) return found;
                        }
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            level = next;
        }
        return found;
    }
}

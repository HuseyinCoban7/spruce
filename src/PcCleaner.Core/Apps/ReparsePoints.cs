namespace PcCleaner.Core.Apps;

/// <summary>Link checks shared by the leftover scanner and the leftover cleaner.</summary>
internal static class ReparsePoints
{
    /// <summary>
    /// True when a folder above the path (up to the drive root) is a link (junction, symlink, mount point) or cannot be
    /// read: the path is not what it seems. <paramref name="cache"/> keeps answers for one operation; null reads live.
    /// </summary>
    public static bool AnyAbove(string path, IDictionary<string, bool>? cache = null)
    {
        for (var d = Path.GetDirectoryName(path); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
        {
            if (cache is null || !cache.TryGetValue(d, out var link))
            {
                try { link = (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0; }
                catch (Exception) { link = true; }
                if (cache is not null) cache[d] = link;
            }
            if (link) return true;
        }
        return false;
    }
}

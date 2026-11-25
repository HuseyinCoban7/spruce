using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>In-memory <see cref="DirNode"/> tree rooted at <c>C:\</c> for detector tests. Sizes are not rolled up.</summary>
public sealed class TreeBuilder
{
    public DirNode Root { get; } = new() { Name = @"C:\", FullPath = @"C:\" };

    /// <summary>Creates (or finds) the folder and every missing ancestor, then sets the given properties on it.</summary>
    public DirNode Dir(string fullPath, long sizeBytes = 0, DateTime? newestWriteUtc = null, bool projectMarker = false)
    {
        var node = Ensure(fullPath);
        node.SizeBytes = sizeBytes;
        if (newestWriteUtc is { } w) node.NewestWriteUtc = w;
        node.HasProjectMarker = projectMarker;
        return node;
    }

    public FileEntry File(string fullPath, long sizeBytes, DateTime lastUsedUtc)
    {
        var dir = Ensure(Path.GetDirectoryName(fullPath)!);
        var entry = new FileEntry(Path.GetFileName(fullPath), fullPath, sizeBytes) { LastUsedUtc = lastUsedUtc };
        dir.LargeFiles.Add(entry);
        return entry;
    }

    public ScanResult Scan(params string[] skippedPaths) => new(Root, skippedPaths, TimeSpan.Zero, "fake");

    private DirNode Ensure(string fullPath)
    {
        var node = Root;
        foreach (var seg in fullPath[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var child = node.Children.FirstOrDefault(c => c.Name.Equals(seg, StringComparison.OrdinalIgnoreCase));
            if (child is null)
            {
                child = new DirNode { Name = seg, FullPath = Path.Combine(node.FullPath, seg), Parent = node };
                node.Children.Add(child);
            }
            node = child;
        }
        return node;
    }
}

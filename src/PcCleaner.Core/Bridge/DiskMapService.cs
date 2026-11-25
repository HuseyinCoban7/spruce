using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Bridge;

/// <summary>Holds the last scan tree. All access goes through one lock: scan completion and UI requests interleave.</summary>
public sealed class DiskMapService
{
    private readonly object _gate = new();
    private ScanResult? _last;

    public ScanResult? Last { get { lock (_gate) return _last; } }

    public void SetResult(ScanResult r) { lock (_gate) _last = r; }

    /// <summary>Directory node for the path, or null (also null for files and unknown paths).</summary>
    public DirNode? Find(string fullPath)
    {
        lock (_gate) return Locate(fullPath)?.Dir;
    }

    /// <summary>Size of the directory or large file at the path, per the scanned tree.</summary>
    public long? FindSize(string fullPath)
    {
        lock (_gate)
        {
            var hit = Locate(fullPath);
            return hit is null ? null : hit.Value.File?.SizeBytes ?? hit.Value.Dir!.SizeBytes;
        }
    }

    /// <summary>Sorted (size descending) snapshot of a directory's subfolders and large files, or null when not found.</summary>
    public ChildListing? ListChildren(string fullPath)
    {
        lock (_gate)
        {
            var dir = Locate(fullPath)?.Dir;
            if (dir is null) return null;
            var items = dir.Children.Select(c => new ChildItem(c.Name, c.FullPath, c.SizeBytes, true, c.FileCount, c.NewestWriteUtc))
                .Concat(dir.LargeFiles.Select(f => new ChildItem(f.Name, f.FullPath, f.SizeBytes, false, 1, f.LastUsedUtc)))
                .OrderByDescending(i => i.SizeBytes)
                .ToList();
            return new ChildListing(dir.FullPath, dir.SizeBytes, dir.SmallFilesBytes, dir.SmallFilesCount, items,
                dir.CategoryBytes.ToArray(), dir.AgeBytes.ToArray());
        }
    }

    private readonly record struct Hit(DirNode? Dir, FileEntry? File, List<DirNode> Ancestors);

    // Caller holds the lock. Walks from the root by path segment; Ancestors = root..parent (excludes the item itself).
    private Hit? Locate(string fullPath)
    {
        if (_last is null) return null;
        string p;
        try { p = PathUtil.Normalize(fullPath); } catch (ArgumentException) { return null; }
        var root = _last.Root;
        if (!PathUtil.IsSameOrUnder(p, root.FullPath)) return null;

        var rootNorm = PathUtil.Normalize(root.FullPath);
        var rel = p.Length <= rootNorm.Length ? "" : p[rootNorm.Length..].Trim('\\');
        var ancestors = new List<DirNode>();
        var cur = root;
        if (rel.Length == 0) return new Hit(cur, null, ancestors);

        var segs = rel.Split('\\');
        for (var i = 0; i < segs.Length; i++)
        {
            var last = i == segs.Length - 1;
            var next = cur.Children.FirstOrDefault(c => c.Name.Equals(segs[i], StringComparison.OrdinalIgnoreCase));
            if (next is null)
            {
                if (!last) return null;
                var file = cur.LargeFiles.FirstOrDefault(f => f.Name.Equals(segs[i], StringComparison.OrdinalIgnoreCase));
                if (file is null) return null;
                ancestors.Add(cur);
                return new Hit(null, file, ancestors);
            }
            ancestors.Add(cur);
            cur = next;
        }
        return new Hit(cur, null, ancestors);
    }
}

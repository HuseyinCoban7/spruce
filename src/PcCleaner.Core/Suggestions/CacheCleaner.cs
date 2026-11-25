using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// The only permanent-delete path of the app. Deletes cache entries strictly below an allow-listed
/// <see cref="CacheLocations"/> root, never the root itself and never anything a <see cref="ProtectionService"/> rule
/// covers. Reparse points are removed as links and never entered. Locked files are skipped. Never throws.
/// </summary>
public sealed class CacheCleaner
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    private readonly CacheLocations _locations;
    private readonly ProtectionService _protection;

    public CacheCleaner(CacheLocations locations, ProtectionService protection)
    {
        _locations = locations;
        _protection = protection;
    }

    /// <summary>
    /// Skip reasons: <c>failed</c> (outside the root, root not allow-listed, or an error), <c>protected</c>,
    /// <c>in_use</c> (a locked file; the rest of the entry is still deleted). A cancelled token stops before the next
    /// entry; entries not reached are not reported. An entry already gone counts as cleaned (0 bytes).
    /// </summary>
    public CleanResult Clean(CacheRoot root, IReadOnlyList<CacheEntry> entries, CancellationToken ct)
    {
        long freed = 0;
        var cleaned = 0;
        var skipped = new List<CleanSkip>();

        string? rootPath;
        try { rootPath = _locations.IsAllowListed(root) ? PathUtil.Normalize(root.Path) : null; }
        catch (Exception) { rootPath = null; }

        foreach (var entry in entries)
        {
            if (ct.IsCancellationRequested) break;
            var name = entry.Path ?? "";
            try
            {
                if (rootPath is null) { skipped.Add(new CleanSkip(name, "failed")); continue; }

                var outcome = CleanEntry(rootPath, name, ref freed);
                if (outcome is null) cleaned++;
                else skipped.Add(new CleanSkip(name, outcome));
            }
            catch (Exception)
            {
                skipped.Add(new CleanSkip(name, "failed"));
            }
        }

        return new CleanResult(freed, cleaned, skipped);
    }

    /// <summary>Null when the entry is gone afterwards, otherwise the skip reason.</summary>
    private string? CleanEntry(string rootPath, string entryPath, ref long freed)
    {
        if (string.IsNullOrWhiteSpace(entryPath) || !Path.IsPathFullyQualified(entryPath)) return "failed";
        var path = PathUtil.Normalize(entryPath);
        if (path.Equals(rootPath, StringComparison.OrdinalIgnoreCase) || !PathUtil.IsSameOrUnder(path, rootPath)) return "failed";
        if (_protection.Check(path) is not null) return "protected";

        FileAttributes attrs;
        try { attrs = File.GetAttributes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }

        // A link entry: remove the link only (for a junction this never touches the target).
        if ((attrs & FileAttributes.ReparsePoint) != 0)
        {
            // Attributes are left alone: changing them on a link could reach its target.
            if ((attrs & FileAttributes.Directory) != 0) Directory.Delete(path, recursive: false);
            else File.Delete(path);
            return null;
        }

        if ((attrs & FileAttributes.Directory) == 0)
        {
            var len = new FileInfo(path).Length;
            var r = DeleteFile(path, attrs);
            if (r is null) freed += len;
            return r;
        }

        if (_protection.FindProtectedWithin(path) is not null) return "protected";

        var state = new TreeState();
        DeleteTree(new DirectoryInfo(path), state, ref freed);
        if (state.InUse) return "in_use";
        if (state.Failed) return "failed";
        return null;
    }

    private sealed class TreeState
    {
        public bool InUse;
        public bool Failed;
    }

    /// <summary>Deletes the folder's contents depth-first, then the folder. Reparse points are unlinked, never entered.</summary>
    private static void DeleteTree(DirectoryInfo dir, TreeState state, ref long freed)
    {
        List<FileSystemInfo> children;
        try { children = dir.EnumerateFileSystemInfos("*", CacheDetector.ListAll).ToList(); }
        catch (Exception) { state.Failed = true; return; }

        foreach (var c in children)
        {
            try
            {
                // Fresh read (not the enumeration's cached value): a folder swapped for a link since the listing is
                // still only unlinked.
                var attrs = File.GetAttributes(c.FullName);
                var isDir = (attrs & FileAttributes.Directory) != 0;
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    if (isDir) Directory.Delete(c.FullName, recursive: false);
                    else File.Delete(c.FullName);
                }
                else if (isDir)
                {
                    DeleteTree(new DirectoryInfo(c.FullName), state, ref freed);
                }
                else
                {
                    var len = new FileInfo(c.FullName).Length;
                    switch (DeleteFile(c.FullName, attrs))
                    {
                        case null: freed += len; break;
                        case "in_use": state.InUse = true; break;
                        default: state.Failed = true; break;
                    }
                }
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // vanished meanwhile: nothing left to delete
            }
            catch (Exception e)
            {
                if (IsLock(e)) state.InUse = true; else state.Failed = true;
            }
        }

        if (state.InUse || state.Failed) return; // something is left inside: the folder stays
        try
        {
            ClearReadOnly(dir.FullName, dir.Attributes);
            Directory.Delete(dir.FullName, recursive: false);
        }
        catch (Exception e)
        {
            if (e is DirectoryNotFoundException) return;
            if (IsLock(e)) state.InUse = true; else state.Failed = true;
        }
    }

    /// <summary>Null when deleted (or already gone), "in_use" when locked, "failed" otherwise.</summary>
    private static string? DeleteFile(string path, FileAttributes attrs)
    {
        try
        {
            ClearReadOnly(path, attrs);
            File.Delete(path);
            return null;
        }
        catch (Exception e)
        {
            return IsLock(e) ? "in_use" : "failed";
        }
    }

    private static void ClearReadOnly(string path, FileAttributes attrs)
    {
        if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
    }

    private static bool IsLock(Exception e) => e is IOException && e.HResult is SharingViolation or LockViolation;
}

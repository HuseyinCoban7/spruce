using Microsoft.Win32.SafeHandles;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Actions;

/// <summary>
/// One item held for a Recycle Bin call (spec §6.5): where it was asked for, where it really is and whether a folder on the
/// way is a link. Disposing releases the handles; until then no folder above the item can be renamed or deleted.
/// </summary>
internal sealed class PinnedPath(string expectedPath, string? finalPath, bool anyReparseAbove, IReadOnlyList<IDisposable>? handles = null)
    : IDisposable
{
    /// <summary>The requested path, 8.3 segments expanded where they resolve.</summary>
    public string ExpectedPath { get; } = expectedPath;

    /// <summary>
    /// The handle's final path (<c>\\?\C:\…</c>); null when the item or a folder above it could not be opened, or the parent
    /// could not be sealed.
    /// </summary>
    public string? FinalPath { get; } = finalPath;

    public bool AnyReparseAbove { get; } = anyReparseAbove;

    public bool IsDisposed { get; private set; }

    public void Dispose()
    {
        IsDisposed = true;
        if (handles is null) return;
        foreach (var h in handles) h.Dispose();
    }
}

/// <summary>Opens an item and the folders above it without following links (spec §2.5 F2, §6.5).</summary>
internal static class WindowsFinalPath
{
    /// <summary>
    /// Opens every folder above <paramref name="path"/> (outermost first, the drive root aside) without following links and
    /// without <c>FILE_SHARE_DELETE</c>, so none of them can be renamed, deleted or swapped for a link while the result is
    /// held; a folder that is itself a link sets <see cref="PinnedPath.AnyReparseAbove"/>. Then opens the item itself
    /// without following a link and reads its final path (<c>GetFinalPathNameByHandle</c>, DOS volume name). The item's own
    /// handle reads attributes only and shares delete: the shell must still be able to move the item into the bin.
    /// With <paramref name="sealParent"/> (the elevated copy, R18) the parent also gets a <see cref="FolderSentinel"/>: the
    /// item could still be moved out of it, but the emptied parent cannot be turned into a link in place. Not when a folder
    /// above is a link: that result is refused anyway, and the sentinel would land wherever the link leads.
    /// A folder or item that cannot be opened, or a parent that cannot be sealed, leaves <see cref="PinnedPath.FinalPath"/> null.
    /// </summary>
    public static PinnedPath Pin(string path, bool sealParent = false)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return new PinnedPath(path, null, false); }
        var expected = NoFollowFs.LongPath(full) ?? full;

        var above = new List<string>();
        for (var d = Path.GetDirectoryName(full); !string.IsNullOrEmpty(d) && !PathUtil.IsDriveRoot(d); d = Path.GetDirectoryName(d)) above.Add(d);
        above.Reverse();

        var handles = new List<IDisposable>();
        try
        {
            var reparseAbove = false;
            SafeFileHandle? parent = null;
            foreach (var dir in above)
            {
                var h = NoFollowFs.OpenPinnedDirectory(dir, out _);
                if (h.IsInvalid)
                {
                    h.Dispose();
                    return new PinnedPath(expected, null, reparseAbove, handles);
                }
                handles.Add(h);
                parent = h;
                if (NoFollowFs.Attributes(h) is not { } attrs || (attrs & FileAttributes.ReparsePoint) != 0) reparseAbove = true;
            }

            // A link above already means "changed" (RecycleGuard): nothing is planted, least of all where the link leads.
            if (sealParent && parent is not null && !reparseAbove)
            {
                if (FolderSentinel.Plant(parent, above[^1]) is not { } sentinel)
                    return new PinnedPath(expected, null, reparseAbove, handles);
                handles.Add(sentinel);
            }

            var item = NoFollowFs.OpenProbe(full, out _);
            if (item.IsInvalid)
            {
                item.Dispose();
                return new PinnedPath(expected, null, reparseAbove, handles);
            }
            handles.Add(item);
            return new PinnedPath(expected, NoFollowFs.FinalPath(item), reparseAbove, handles);
        }
        catch
        {
            foreach (var h in handles) h.Dispose();
            throw;
        }
    }
}

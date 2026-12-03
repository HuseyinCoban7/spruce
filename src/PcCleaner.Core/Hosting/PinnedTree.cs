using Microsoft.Win32.SafeHandles;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// Empties a folder that may lie in a user-writable place from an elevated process without following links (R21, R30):
/// the caller pins the folder, every entry is opened with <see cref="NoFollowFs"/> and checked to lie directly in it, links
/// are deleted as links and never entered, and deletion goes through the verified handle, never by path.
/// </summary>
internal static class PinnedTree
{
    /// <summary>The final path of <paramref name="h"/> when it is a plain folder (not a link, not a file); else null.</summary>
    public static string? PlainFolderFinalPath(SafeFileHandle h) =>
        !h.IsInvalid && NoFollowFs.Attributes(h) is { } a
        && (a & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory
            ? NoFollowFs.FinalPath(h) : null;

    /// <summary>
    /// <paramref name="dir"/> is pinned by the caller and really is <paramref name="dirFinal"/>. Each entry is opened without
    /// following links and must still lie directly in it. Files and links (whatever they point to) are deleted through
    /// that handle; a plain folder is pinned, emptied the same way, then deleted through its own handle. Entries of
    /// <paramref name="dir"/> itself whose name <paramref name="keep"/> accepts are left alone (not looked into either).
    /// True when everything else is gone.
    /// </summary>
    public static bool ClearInside(string dir, string dirFinal, Func<string, bool>? keep = null)
    {
        List<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

        var ok = true;
        foreach (var entry in entries)
        {
            if (keep is not null && keep(Path.GetFileName(entry))) continue;

            using (var probe = NoFollowFs.OpenForDelete(entry, out var error))
            {
                if (probe.IsInvalid)
                {
                    ok &= NoFollowFs.IsNotFound(error);
                    continue;
                }
                if (!InDir(probe, dirFinal) || NoFollowFs.Attributes(probe) is not { } attrs)
                {
                    ok = false;
                    continue;
                }
                if ((attrs & FileAttributes.ReparsePoint) != 0 || (attrs & FileAttributes.Directory) == 0)
                {
                    ok &= NoFollowFs.DeleteByHandle(probe) == 0;
                    continue;
                }
            }

            // A plain folder: re-opened pinned (the probe shared delete, so it is closed first) and checked again.
            using var sub = NoFollowFs.OpenPinnedDirectory(entry, out _, delete: true);
            if (PlainFolderFinalPath(sub) is not { } subFinal
                || !string.Equals(Path.GetDirectoryName(subFinal), dirFinal, StringComparison.OrdinalIgnoreCase))
            {
                ok = false;
                continue;
            }
            ok &= ClearInside(entry, subFinal) && NoFollowFs.DeleteByHandle(sub) == 0;
        }
        return ok;
    }

    private static bool InDir(SafeFileHandle h, string dirFinal) =>
        NoFollowFs.FinalPath(h) is { } f && string.Equals(Path.GetDirectoryName(f), dirFinal, StringComparison.OrdinalIgnoreCase);
}

using Microsoft.Win32.SafeHandles;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Keeps a pinned folder from being turned into a link in place (R18). A pinned folder (no <c>FILE_SHARE_DELETE</c>) cannot be
/// renamed or deleted, but once emptied it could still get a reparse point set on it; NTFS refuses that on a folder that is
/// not empty. So a hidden, uniquely named file is created in it and held open with no sharing (it can be neither moved nor
/// deleted by anyone else) and delete-on-close (it goes away with the handle, even if the process dies).
/// </summary>
internal static class FolderSentinel
{
    /// <summary>
    /// Plants the sentinel in <paramref name="folder"/>, whose pinned handle is <paramref name="pinnedFolder"/>. Null (nothing
    /// left behind) when the folder is a link or not a folder, the file cannot be created, or it did not land in the pinned
    /// folder. Dispose the result to release it.
    /// </summary>
    public static FileStream? Plant(SafeFileHandle pinnedFolder, string folder)
    {
        if (pinnedFolder.IsInvalid || !IsPlainFolder(pinnedFolder) || NoFollowFs.FinalPath(pinnedFolder) is not { } folderFinal) return null;

        FileStream stream;
        try
        {
            stream = new FileStream(Path.Combine(folder, ".pccleaner-" + Guid.NewGuid().ToString("N") + ".lock"), new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None, Options = FileOptions.DeleteOnClose,
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }

        try
        {
            File.SetAttributes(stream.SafeFileHandle, FileAttributes.Hidden);
            // It must sit in the pinned folder itself, and that folder must still be a plain folder.
            if (NoFollowFs.FinalPath(stream.SafeFileHandle) is { } own
                && string.Equals(Path.GetDirectoryName(own), folderFinal, StringComparison.OrdinalIgnoreCase)
                && IsPlainFolder(pinnedFolder))
                return stream;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        stream.Dispose();
        return null;
    }

    private static bool IsPlainFolder(SafeFileHandle h) =>
        NoFollowFs.Attributes(h) is { } a && (a & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
}

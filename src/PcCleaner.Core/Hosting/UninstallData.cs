using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// The uninstaller's "delete history and settings too" answer (R29, R30). It runs in the elevated <c>--uninstall-cleanup</c>
/// copy, inside a folder the user can write to, so nothing is deleted by path: the data folder is pinned through one
/// handle (it can be neither renamed nor swapped for a link while it is emptied), it must be a plain folder at exactly the
/// expected path and owned by the current account or Administrators (<see cref="DataDirectory.IsTrusted"/>), and its
/// contents go through <see cref="PinnedTree.ClearInside"/>.
/// </summary>
public static class UninstallData
{
    /// <summary>
    /// Deletes everything in <paramref name="dataDir"/> except the <see cref="DataDirectory.Backups"/> folder (registry
    /// backups of removed programs), then the folder itself through the same handle if that left it empty. A data folder
    /// that is a link, lies elsewhere than <paramref name="dataDir"/> says, or belongs to another account is not touched.
    /// True when nothing but the backups is left (also when there is no data folder at all).
    /// </summary>
    public static bool DeleteExceptBackups(string dataDir, string currentSid)
    {
        var full = Path.GetFullPath(dataDir);
        using var pin = NoFollowFs.OpenPinnedDirectory(full, out var error, readControl: true, delete: true);
        if (pin.IsInvalid) return NoFollowFs.IsNotFound(error);

        var final = PinnedTree.PlainFolderFinalPath(pin);
        if (final is null || !NoFollowFs.IsFinalPath(pin, full)
            || !DataDirectory.IsTrusted(full, _ => false, _ => DataFolderPins.Owner(pin), currentSid))
            return false;

        if (!PinnedTree.ClearInside(full, final, IsBackups)) return false;
        // Fails harmlessly (the folder is not empty) while the backups are kept.
        NoFollowFs.DeleteByHandle(pin);
        return true;
    }

    private static bool IsBackups(string name) => name.Equals(DataDirectory.Backups, StringComparison.OrdinalIgnoreCase);
}

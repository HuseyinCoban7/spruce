using PcCleaner.Core.Scanning.Mft;

namespace PcCleaner.Core.Scanning;

/// <summary>
/// Picks the fast MFT scanner (wrapped so any MFT failure falls back to the folder walk) when the
/// process is elevated and the root is under an NTFS-formatted C:\; otherwise the folder walk.
/// </summary>
public static class ScannerSelector
{
    public const string FallbackName = "FolderWalk (MFT unavailable)";
    private const string MftVolume = @"C:\";

    public static IDiskScanner Select(bool isElevated, string rootPath) => Select(isElevated, rootPath, GetDriveFormat);

    internal static IDiskScanner Select(bool isElevated, string rootPath, Func<string, string?> driveFormat)
    {
        if (isElevated && TryGetDriveRoot(rootPath) is { } root &&
            string.Equals(root, MftVolume, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(driveFormat(root), "NTFS", StringComparison.OrdinalIgnoreCase))
            return new FallbackScanner(new MftScanner(), new FolderWalkScanner(), FallbackName);
        return new FolderWalkScanner();
    }

    /// <summary>"X:\" for a path on a lettered drive; null for UNC or invalid paths.</summary>
    private static string? TryGetDriveRoot(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return root is { Length: 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':' && root[2] == '\\' ? root : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string? GetDriveFormat(string root)
    {
        try
        {
            return new DriveInfo(root).DriveFormat;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

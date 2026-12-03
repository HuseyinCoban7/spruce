using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Hosting;

/// <summary>Where the running copy is installed, as far as elevating it is concerned (spec §2.5 F1).</summary>
public static class InstallLocation
{
    /// <summary>
    /// True when <paramref name="exePath"/> lies below <paramref name="programFiles"/>: only administrators can change the exe
    /// and the DLLs next to it, so an elevated relaunch runs what was installed. A copy anywhere else (the development build,
    /// an old per-user install) is user-writable and is never elevated. Paths that are not plain drive paths count as outside.
    /// </summary>
    public static bool IsProtected(string? exePath, string? programFiles)
    {
        if (!IsDrivePath(exePath) || !IsDrivePath(programFiles)) return false;
        try
        {
            var root = PathUtil.Normalize(programFiles!);
            var exe = PathUtil.Normalize(exePath!);
            return !PathUtil.IsDriveRoot(root) && !exe.Equals(root, StringComparison.OrdinalIgnoreCase) && PathUtil.IsSameOrUnder(exe, root);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary><c>X:\…</c>, fully qualified; no UNC or device path.</summary>
    private static bool IsDrivePath(string? p) =>
        !string.IsNullOrWhiteSpace(p) && p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\' && Path.IsPathFullyQualified(p);
}

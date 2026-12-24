using Microsoft.Win32;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// The file operations Windows will carry out at the next boot (<c>PendingFileRenameOperations</c> and
/// <c>PendingFileRenameOperations2</c> under <c>HKLM\SYSTEM\CurrentControlSet\Control\Session Manager</c>). Installers
/// and updates park files in Windows\Temp and schedule them to be moved into place (or deleted) at reboot; such a file
/// must never be deleted early (R23).
/// </summary>
public static class PendingFileRenames
{
    private const string SessionManager = @"SYSTEM\CurrentControlSet\Control\Session Manager";
    private const int MaxLinks = 32;
    private static readonly string[] ValueNames = ["PendingFileRenameOperations", "PendingFileRenameOperations2"];

    /// <summary>
    /// Production source: the raw strings of both values (sources and targets alternate; an empty target means
    /// "delete"). A missing value contributes nothing; anything else that goes wrong throws (callers fail closed).
    /// </summary>
    public static IReadOnlyList<string> ReadRegistry()
    {
        using var key = Registry.LocalMachine.OpenSubKey(SessionManager, writable: false)
                        ?? throw new InvalidOperationException("Session Manager key could not be opened");
        var present = new HashSet<string>(key.GetValueNames(), StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var name in ValueNames)
        {
            if (!present.Contains(name)) continue; // value missing: nothing pending
            if (key.GetValueKind(name) != RegistryValueKind.MultiString)
                throw new InvalidOperationException(name + " is not REG_MULTI_SZ");
            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string[]
                        ?? throw new InvalidOperationException(name + " could not be read");
            result.AddRange(value);
        }
        return result;
    }

    /// <summary>
    /// Every non-empty source / target as a normalized drive-letter path, resolved (links followed and 8.3 segments
    /// expanded in the existing part). The NT prefix <c>\??\</c> (or <c>\\?\</c>) and the replace-flag <c>!</c> are stripped. Null when any
    /// entry cannot be placed on a local drive letter (volume GUID, device or UNC path, relative, or a link to one): it could name a Windows
    /// Temp entry the caller cannot compare against, so the caller offers nothing.
    /// </summary>
    public static IReadOnlyList<string>? ToPaths(IEnumerable<string?> raw) => ToPaths(raw, null);

    internal static IReadOnlyList<string>? ToPaths(IEnumerable<string?> raw, Func<string, string?>? linkTarget)
    {
        var result = new List<string>();
        foreach (var s in raw)
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            var p = s.Trim();
            if (p.StartsWith('!')) p = p[1..];
            if (p.StartsWith(@"\??\", StringComparison.Ordinal) || p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
            if (!IsDriveLetterPath(p)) return null;
            string normalized;
            try { normalized = PathUtil.Normalize(p); }
            catch (Exception) { return null; }
            if (LongForm(normalized, linkTarget ?? ReadLinkTarget) is not { } real) return null;
            result.Add(real);
        }
        return result;
    }

    private static bool IsDriveLetterPath(string p) =>
        p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\';

    /// <summary>
    /// Where the path really lands: links in its existing part are followed one at a time and 8.3 segments expanded; the
    /// rest (not on disk, so it can be neither a link nor a short name) is kept as written. Each target is looked at
    /// before anything behind it is opened: this runs as administrator, and opening a link to another computer would sign
    /// in there. Null when a target is not on a local drive letter, cannot be read, or the links form a loop.
    /// </summary>
    private static string? LongForm(string path, Func<string, string?> linkTarget)
    {
        for (var hops = 0; hops <= MaxLinks; hops++)
        {
            if (IsNetworkDrive(path)) return null;
            var current = Path.GetPathRoot(path)!;
            var segments = path[current.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            string? redirected = null;
            var i = 0;
            for (; i < segments.Length; i++)
            {
                var next = Path.Combine(current, segments[i]);
                string? target;
                bool reparse;
                try
                {
                    target = linkTarget(next);
                    reparse = target is null && (File.GetAttributes(next) & FileAttributes.ReparsePoint) != 0;
                }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { break; }
                catch (Exception) { return null; }

                if (target is not null)
                {
                    if (LocalTarget(target, current) is not { } local) return null;
                    redirected = Path.Combine([local, .. segments[(i + 1)..]]);
                    break;
                }
                // Neither a symlink nor a junction (a mounted volume, a cloud file): always on this computer.
                current = reparse ? NoFollowFs.ResolvedPath(next) ?? next : next;
            }
            if (redirected is not null)
            {
                path = PathUtil.Normalize(redirected);
                continue;
            }
            return Path.Combine([NoFollowFs.LongPath(current) ?? current, .. segments[i..]]);
        }
        return null;
    }

    /// <summary>The immediate target of a symlink or junction, read without opening it; null for anything else.</summary>
    private static string? ReadLinkTarget(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 ? null : new DirectoryInfo(path).LinkTarget;

    /// <summary>The target as a drive-letter path, or null when it is (or may be) on another computer or a raw device.</summary>
    private static string? LocalTarget(string target, string linkFolder)
    {
        if (target.StartsWith(@"\??\", StringComparison.Ordinal) || target.StartsWith(@"\\?\", StringComparison.Ordinal)) target = target[4..];
        if (IsDriveLetterPath(target)) return target;
        if (target.StartsWith('\\') || target.Contains(':') || target.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFullPath(target, linkFolder);
    }

    private static bool IsNetworkDrive(string path)
    {
        try { return new DriveInfo(path[..1]).DriveType == DriveType.Network; }
        catch (Exception) { return true; }
    }
}

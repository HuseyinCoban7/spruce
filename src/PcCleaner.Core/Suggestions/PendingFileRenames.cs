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
    /// entry cannot be placed on a drive letter (volume GUID, device or UNC path, relative): it could name a Windows
    /// Temp entry the caller cannot compare against, so the caller offers nothing.
    /// </summary>
    public static IReadOnlyList<string>? ToPaths(IEnumerable<string?> raw)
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
            result.Add(LongForm(normalized));
        }
        return result;
    }

    private static bool IsDriveLetterPath(string p) =>
        p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\';

    /// <summary>
    /// The path with its deepest existing ancestor replaced by where it really lands (junctions / symlinks followed and
    /// 8.3 segments expanded, via the handle's final path; the long-name expansion alone when it cannot be opened); the
    /// rest (not on disk, so it can be neither a link nor a short name) is kept as written.
    /// </summary>
    private static string LongForm(string path)
    {
        var rest = new Stack<string>();
        for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            string? resolved = null;
            try { resolved = NoFollowFs.ResolvedPath(current) ?? NoFollowFs.LongPath(current); }
            catch (Exception) { /* not resolvable */ }
            if (resolved is not null && Path.IsPathFullyQualified(resolved))
            {
                var full = PathUtil.Normalize(resolved);
                while (rest.Count > 0) full = Path.Combine(full, rest.Pop());
                return full;
            }
            var name = Path.GetFileName(current);
            if (string.IsNullOrEmpty(name)) break; // reached the drive root
            rest.Push(name);
        }
        return path;
    }
}

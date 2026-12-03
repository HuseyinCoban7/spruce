namespace PcCleaner.Core.Actions;

/// <summary>The guard's answer for one item: go ahead, or skip it with a reason (<see cref="RecycleGuard"/> constants).</summary>
public readonly record struct GuardResult(bool Proceed, string? Reason)
{
    public static GuardResult Go { get; } = new(true, null);
    public static GuardResult Skip(string reason) => new(false, reason);
}

/// <summary>
/// The last check before the Recycle Bin call (spec §2.5 F2), judged on where the item really is: the final path of a
/// handle opened without following links, not the path string the scan reported.
/// </summary>
public static class RecycleGuard
{
    public const string Changed = "changed";
    public const string Protected = "protected";
    public const string Personal = "personal";

    /// <summary>
    /// <see cref="Changed"/> when the item could not be opened (<paramref name="finalPath"/> null), really lives somewhere
    /// else than <paramref name="expectedPath"/> (compared normalized, ignoring case) or a folder on the way is a link;
    /// then <see cref="Protected"/> / <see cref="Personal"/> (unconfirmed) as judged on the final path; else go.
    /// </summary>
    public static GuardResult Decide(string expectedPath, string? finalPath, bool anyReparseAbove, Func<string, bool> isProtected,
        Func<string, bool> isPersonal, bool personalConfirmed)
    {
        if (anyReparseAbove || Plain(finalPath) is not { } real || Plain(expectedPath) is not { } expected
            || !real.Equals(expected, StringComparison.OrdinalIgnoreCase))
            return GuardResult.Skip(Changed);
        if (isProtected(real)) return GuardResult.Skip(Protected);
        if (!personalConfirmed && isPersonal(real)) return GuardResult.Skip(Personal);
        return GuardResult.Go;
    }

    /// <summary>
    /// <c>\\?\C:\a\b\</c> or <c>C:\a\b</c> → <c>C:\a\b</c> (drive roots keep their separator). Null for anything that is
    /// not a plain drive-letter path: UNC (<c>\\?\UNC\…</c>), volume GUID paths, relative paths.
    /// </summary>
    internal static string? Plain(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\') return null;
        try
        {
            var full = Path.GetFullPath(path);
            return full.Length <= 3 ? full : full.TrimEnd('\\');
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
}

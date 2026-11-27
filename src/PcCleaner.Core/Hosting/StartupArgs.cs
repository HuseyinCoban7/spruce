using System.Text.RegularExpressions;

namespace PcCleaner.Core.Hosting;

public static partial class StartupArgs
{
    [GeneratedRegex(@"^S-1-[0-9]+(-[0-9]+)+\z")]
    private static partial Regex SidPattern();

    /// <summary>
    /// Parses <c>--user-sid S-1-…</c>: the account that asked for the elevated relaunch. False (and "") when absent or
    /// not a plain SID string.
    /// </summary>
    public static bool TryGetUserSid(string[] args, out string sid)
    {
        sid = "";
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], "--user-sid", StringComparison.Ordinal)) continue;
            if (!SidPattern().IsMatch(args[i + 1])) return false;
            sid = args[i + 1];
            return true;
        }
        return false;
    }

    /// <summary>True only for the exact <c>--scan-headless</c> argument.</summary>
    public static bool IsHeadless(string[] args) => args.Contains("--scan-headless", StringComparer.Ordinal);

    private const string ScreenScheme = "pccleaner:";
    private const int MaxScreenArgLength = 64;

    /// <summary>
    /// Finds the first <c>pccleaner:&lt;screen&gt;</c> argument (scheme case-insensitive, one trailing "/" tolerated).
    /// Only names in <see cref="Screens"/> pass; the result is lower-cased. Anything else is false and "".
    /// </summary>
    public static bool TryGetScreen(string[] args, out string screen)
    {
        screen = "";
        var arg = args.FirstOrDefault(a => a.StartsWith(ScreenScheme, StringComparison.OrdinalIgnoreCase));
        if (arg is null || arg.Length > MaxScreenArgLength) return false;
        var name = arg[ScreenScheme.Length..];
        if (name.EndsWith('/')) name = name[..^1];
        name = name.ToLowerInvariant();
        if (!Screens.IsAllowed(name)) return false;
        screen = name;
        return true;
    }

    /// <summary>Parses <c>--wait-pid N</c>. False when absent, malformed or non-positive.</summary>
    public static bool TryGetWaitPid(string[] args, out int pid)
    {
        pid = 0;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], "--wait-pid", StringComparison.Ordinal)) continue;
            return int.TryParse(args[i + 1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out pid) && pid > 0;
        }
        return false;
    }
}

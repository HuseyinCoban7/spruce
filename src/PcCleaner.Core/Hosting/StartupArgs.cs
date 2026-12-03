using System.Text.RegularExpressions;

namespace PcCleaner.Core.Hosting;

public static partial class StartupArgs
{
    [GeneratedRegex(@"^S-1-[0-9]+(-[0-9]+)+\z")]
    private static partial Regex SidPattern();

    /// <summary>
    /// Parses <c>--user-sid S-1-…</c>: the account that asked for the elevated relaunch. False (and "") when absent,
    /// not a plain SID string, or on a protocol launch.
    /// </summary>
    public static bool TryGetUserSid(string[] args, out string sid)
    {
        sid = "";
        if (IsProtocolLaunch(args)) return false;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], "--user-sid", StringComparison.Ordinal)) continue;
            if (!SidPattern().IsMatch(args[i + 1])) return false;
            sid = args[i + 1];
            return true;
        }
        return false;
    }

    /// <summary>True only for the exact <c>--scan-headless</c> argument, and never on a protocol launch.</summary>
    public static bool IsHeadless(string[] args) =>
        !IsProtocolLaunch(args) && args.Contains("--scan-headless", StringComparer.Ordinal);

    /// <summary>True only for the exact <c>--uninstall-cleanup</c> argument (the uninstaller), and never on a protocol launch.</summary>
    public static bool IsUninstallCleanup(string[] args) =>
        !IsProtocolLaunch(args) && args.Contains("--uninstall-cleanup", StringComparer.Ordinal);

    /// <summary>
    /// True for <c>--uninstall-cleanup --delete-data</c>: the user answered yes to the uninstaller's data question. The exact
    /// <c>--delete-data</c> argument counts only together with <see cref="IsUninstallCleanup"/>.
    /// </summary>
    public static bool IsUninstallDeleteData(string[] args) =>
        IsUninstallCleanup(args) && args.Contains("--delete-data", StringComparer.Ordinal);

    private const string ScreenScheme = "pccleaner:";
    private const int MaxScreenArgLength = 64;

    /// <summary>
    /// A <c>pccleaner:</c> argument means the shell started us for a URL from outside: other flags on that
    /// command line are never honoured.
    /// </summary>
    private static bool IsProtocolLaunch(string[] args) =>
        args.Any(a => a.StartsWith(ScreenScheme, StringComparison.OrdinalIgnoreCase));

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

    /// <summary>Parses <c>--wait-pid N</c>. False when absent, malformed, non-positive, or on a protocol launch.</summary>
    public static bool TryGetWaitPid(string[] args, out int pid)
    {
        pid = 0;
        if (IsProtocolLaunch(args)) return false;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], "--wait-pid", StringComparison.Ordinal)) continue;
            return int.TryParse(args[i + 1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out pid) && pid > 0;
        }
        return false;
    }
}

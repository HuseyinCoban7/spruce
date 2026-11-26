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

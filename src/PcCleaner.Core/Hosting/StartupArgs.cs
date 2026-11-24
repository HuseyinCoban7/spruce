namespace PcCleaner.Core.Hosting;

public static class StartupArgs
{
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

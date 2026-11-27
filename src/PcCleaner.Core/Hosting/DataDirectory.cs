using System.Text.RegularExpressions;

namespace PcCleaner.Core.Hosting;

public static partial class DataDirectory
{
    public const string EnvVar = "PCCLEANER_DATA_DIR";

    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex DriveRooted();

    /// <summary>
    /// <c>&lt;localAppData&gt;\PCCleaner</c> when <c>PCCLEANER_DATA_DIR</c> is unset or empty; the variable's value
    /// when it is a fully qualified drive-letter path (no UNC, no device paths, nothing relative, no forward
    /// slashes). Null when it is set to anything else: callers must fail closed rather than use the real folder.
    /// </summary>
    public static string? Resolve(Func<string, string?> getEnv, string localAppData)
    {
        var v = getEnv(EnvVar);
        if (string.IsNullOrEmpty(v)) return Path.Combine(localAppData, "PCCleaner");
        return Path.IsPathFullyQualified(v) && DriveRooted().IsMatch(v) ? v : null;
    }
}

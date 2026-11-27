using System.Text.RegularExpressions;

namespace PcCleaner.Core.Hosting;

public static partial class DataDirectory
{
    public const string EnvVar = "PCCLEANER_DATA_DIR";

    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex DriveRooted();

    /// <summary>
    /// <c>PCCLEANER_DATA_DIR</c> when it is a fully qualified drive-letter path (no UNC, no device paths, nothing
    /// relative); otherwise <c>&lt;localAppData&gt;\PCCleaner</c>.
    /// </summary>
    public static string Resolve(Func<string, string?> getEnv, string localAppData)
    {
        var v = getEnv(EnvVar);
        return !string.IsNullOrEmpty(v) && Path.IsPathFullyQualified(v) && DriveRooted().IsMatch(v)
            ? v
            : Path.Combine(localAppData, "PCCleaner");
    }
}

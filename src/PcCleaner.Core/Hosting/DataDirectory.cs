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

    /// <summary>Subfolders of the data folder (spec §2.5 F3).</summary>
    public const string Icons = "IkonOnbellegi";
    public const string Backups = "Yedekler";
    public const string Sessions = "Kaldirma";
    public const string Logs = "Kayitlar";

    /// <summary>BUILTIN\Administrators: the owner of what an elevated process creates.</summary>
    public const string AdministratorsSid = "S-1-5-32-544";

    /// <summary>
    /// True when <paramref name="dir"/> is not a link (junction, symlink, mount point) and is owned by
    /// <paramref name="currentSid"/> or by Administrators. A probe that fails (throws, or no owner) means untrusted.
    /// </summary>
    public static bool IsTrusted(string dir, Func<string, bool> isReparse, Func<string, string?> ownerSid, string currentSid)
    {
        try
        {
            if (isReparse(dir)) return false;
            var owner = ownerSid(dir);
            return owner is not null
                && (owner.Equals(currentSid, StringComparison.OrdinalIgnoreCase) || owner.Equals(AdministratorsSid, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// The elevated copy's check of its data folder (spec §2.5 F3): the folder itself first; only when it is trusted is each
    /// of <paramref name="subfolders"/> created (<paramref name="create"/>) and checked, then sealed with
    /// <paramref name="seal"/> when given (R18: kept non-empty so it cannot become a link in place). A subfolder that cannot
    /// be created or sealed is untrusted too.
    /// </summary>
    public static DataFolderTrust Check(string dataDir, IReadOnlyList<string> subfolders, Func<string, bool> isReparse,
        Func<string, string?> ownerSid, string currentSid, Action<string> create, Func<string, bool>? seal = null)
    {
        if (!IsTrusted(dataDir, isReparse, ownerSid, currentSid)) return new DataFolderTrust(false, subfolders);
        var untrusted = new List<string>();
        foreach (var name in subfolders)
        {
            var dir = Path.Combine(dataDir, name);
            bool ok;
            try
            {
                create(dir);
                ok = IsTrusted(dir, isReparse, ownerSid, currentSid) && (seal is null || seal(dir));
            }
            catch (Exception) { ok = false; }
            if (!ok) untrusted.Add(name);
        }
        return new DataFolderTrust(true, untrusted);
    }
}

/// <param name="RootTrusted">False: nothing in the data folder may be used.</param>
/// <param name="Untrusted">The subfolders that must not be used (all of them when the root is untrusted).</param>
public sealed record DataFolderTrust(bool RootTrusted, IReadOnlyList<string> Untrusted)
{
    /// <summary>The normal copy: its own folder, no checks.</summary>
    public static DataFolderTrust All { get; } = new(true, []);

    public bool Trusts(string subfolder) => RootTrusted && !Untrusted.Contains(subfolder, StringComparer.OrdinalIgnoreCase);
}

using System.Text.RegularExpressions;
using PcCleaner.Core.Suggestions;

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

public static partial class DataDirectory
{
    /// <summary>Files directly in the data folder that are opened by name (R35).</summary>
    public const string HistoryFile = "gecmis.db";
    public const string SettingsFile = "settings.json";
    public const string PackageSizesFile = "paket-boyutlari.json";

    /// <summary>The history database and the two files SQLite keeps beside it.</summary>
    public static IReadOnlyList<string> HistoryFiles { get; } = [HistoryFile, HistoryFile + "-wal", HistoryFile + "-shm"];

    /// <summary>
    /// The elevated copy's check of the fixed-name files it would open in a trusted data folder (R35): which of them are links
    /// (<paramref name="isLinked"/>, e.g. <see cref="IsLinkedFile"/>). Opening one by name would read or write wherever the
    /// user pointed it, as administrator; the feature behind it is turned off for the session instead. <paramref name="logFile"/>
    /// is relative to the data folder (e.g. <c>Kayitlar\sessiz-tarama.log</c>); null: no log is checked. A probe that throws
    /// counts as a link.
    /// </summary>
    public static DataFileLinks CheckFiles(string dataDir, string? logFile, Func<string, bool> isLinked)
    {
        bool Linked(string name)
        {
            try { return isLinked(Path.Combine(dataDir, name)); }
            catch (Exception) { return true; }
        }

        return new DataFileLinks(HistoryFiles.Any(Linked), Linked(SettingsFile), Linked(PackageSizesFile),
            logFile is not null && Linked(logFile));
    }

    /// <summary>
    /// True when <paramref name="path"/> is anything but a plain file with one name, or nothing: a symbolic link or other
    /// reparse point, a folder, a file with more than one hard link, or something that cannot be probed. Opened without
    /// following links, attributes only. A missing file is false: the app creates it as a plain file.
    /// </summary>
    public static bool IsLinkedFile(string path)
    {
        using var h = NoFollowFs.OpenProbe(Path.GetFullPath(path), out var error);
        if (h.IsInvalid) return !NoFollowFs.IsNotFound(error);
        if (NoFollowFs.Attributes(h) is not { } attributes || (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            return true;
        return NoFollowFs.LinkCount(h) != 1;
    }
}

/// <summary>Which fixed-name data files are links (<see cref="DataDirectory.CheckFiles"/>): their features are off for the session.</summary>
/// <param name="History">gecmis.db, -wal or -shm: no history (not read, not recorded).</param>
/// <param name="Settings">settings.json: settings kept in memory only, starting from the defaults.</param>
/// <param name="PackageSizes">paket-boyutlari.json: Store package sizes measured but not cached.</param>
/// <param name="Log">The log file: no log.</param>
public sealed record DataFileLinks(bool History, bool Settings, bool PackageSizes, bool Log)
{
    /// <summary>The normal copy: its own files, no checks.</summary>
    public static DataFileLinks None { get; } = new(false, false, false, false);
}

/// <param name="RootTrusted">False: nothing in the data folder may be used.</param>
/// <param name="Untrusted">The subfolders that must not be used (all of them when the root is untrusted).</param>
public sealed record DataFolderTrust(bool RootTrusted, IReadOnlyList<string> Untrusted)
{
    /// <summary>The normal copy: its own folder, no checks.</summary>
    public static DataFolderTrust All { get; } = new(true, []);

    public bool Trusts(string subfolder) => RootTrusted && !Untrusted.Contains(subfolder, StringComparer.OrdinalIgnoreCase);
}

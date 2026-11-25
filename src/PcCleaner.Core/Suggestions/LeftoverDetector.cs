using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Top-level AppData / ProgramData folders that look like leftovers of uninstalled programs. Biased toward silence:
/// any doubt (recent write, unknown time, unreadable subtree, project, protection, matching program) hides the folder.
/// </summary>
public sealed class LeftoverDetector
{
    private const long MinSizeBytes = 1_048_576;
    private static readonly TimeSpan UnusedFor = TimeSpan.FromDays(30);

    private static readonly HashSet<string> WindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Packages", "Temp", "Programs", "Comms", "ConnectedDevicesPlatform", "CrashDumps", "D3DSCache",
        "Publishers", "PeerDistRepub", "VirtualStore", "Package Cache", "IsolatedStorage", "PlaceholderTileLogoFolder",
        "Windows", "USOPrivate", "USOShared", "SoftwareDistribution", "ssh", "PCCleaner",
    };

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Data", "Logs", "Cache", "Config", "Local", "Roaming", "Settings", "Backup", "Temp2",
    };

    /// <summary>Folder names that suggest saves or profiles (R20): such leftovers are never preselected.</summary>
    private static readonly HashSet<string> UserDataFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Saved", "SaveGames", "Saves", "Profiles", "User Data",
    };

    private const int SaveSearchDepth = 3;

    private readonly ProtectionService _protection;
    private readonly IInstalledPrograms _programs;
    private readonly string? _localLow;
    private readonly string[] _roots;
    private readonly string[] _excludedRoots;
    private readonly string? _programData;

    /// <summary>Folders whose own project marker does not make the folders below them projects (R14).</summary>
    internal BroadMarkerRoots MarkerRoots { get; }

    /// <param name="excludedRoots">Folders (e.g. developer cache roots) that a leftover may neither be nor contain.</param>
    public LeftoverDetector(IEnvironmentInfo env, ProtectionService protection, IInstalledPrograms programs,
        IEnumerable<string>? excludedRoots = null)
    {
        _protection = protection;
        _programs = programs;
        var localLow = string.IsNullOrWhiteSpace(env.UserProfile) ? null : Path.Combine(env.UserProfile, "AppData", "LocalLow");
        _roots = NormalizeAll([env.RoamingAppData, env.LocalAppData, localLow, env.ProgramData]);
        _excludedRoots = NormalizeAll(excludedRoots ?? []);
        _programData = NormalizeAll([env.ProgramData]).FirstOrDefault();
        _localLow = NormalizeAll([localLow]).FirstOrDefault();
        MarkerRoots = new BroadMarkerRoots(env);
    }

    public IReadOnlyList<Candidate> Find(ScanResult scan, DateTime nowUtc)
    {
        IReadOnlyList<InstalledProgram> installed;
        try { installed = _programs.List(); }
        catch (Exception) { return []; } // inventory unreadable (R17): nothing can be proven uninstalled
        // An empty inventory means the registry read failed: nothing can be proven uninstalled.
        if (installed.Count == 0) return [];
        var recentSince = nowUtc - UnusedFor;
        var result = new List<Candidate>();

        foreach (var rootPath in _roots)
        {
            var root = TreeQueries.Find(scan.Root, rootPath);
            if (root is null) continue;
            foreach (var dir in root.Children)
            {
                if (dir.SizeBytes < MinSizeBytes) continue;
                if (!AgeBuckets.IsValid(dir.NewestWriteUtc) || dir.NewestWriteUtc >= recentSince) continue;
                if (dir.AgeBytes[0] > 0) continue; // some bytes used (write or access) within 30 days
                if (IsWindowsName(dir.Name)) continue;
                if (TouchesExcludedRoot(dir.FullPath)) continue;
                if (TreeQueries.HasSkippedUnder(dir.FullPath, scan.SkippedPaths)) continue;
                if (TreeQueries.AnyMarkerInAncestorsOrSubtree(dir, MarkerRoots)) continue;
                if (_protection.Check(dir.FullPath) is not null || _protection.FindRuleRootWithin(dir.FullPath) is not null) continue;
                if (ContainsProtectedFile(dir)) continue;
                if (ProgramMatcher.IsInstalled(dir.Name, dir.FullPath, installed)) continue;

                var confidence = MatcherCanVouchFor(dir.Name) && !MayHoldUserData(rootPath, dir)
                    ? Confidence.Certain : Confidence.Suspicious;
                result.Add(new Candidate(SuggestionCategory.Leftovers, dir.Name, dir.FullPath, dir.SizeBytes, dir.NewestWriteUtc,
                    ReasonCode.NotInstalled, confidence, DefaultSelected: confidence == Confidence.Certain,
                    // Recycling below ProgramData usually needs elevation (R6); the engine decides what that means now.
                    IsPersonal: false, RequiresAdmin: rootPath.Equals(_programData, StringComparison.OrdinalIgnoreCase)));
            }
        }

        return result.OrderByDescending(c => c.SizeBytes).ThenBy(c => c.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// True when the folder may hold saves or profiles (R20): it is under LocalLow (games), or within three levels it
    /// holds a folder named like save / profile data or a <c>*.sav</c> file. Checked in the scan tree and, for small
    /// files the tree does not list, on disk without entering reparse points; an unreadable folder counts as "may".
    /// </summary>
    private bool MayHoldUserData(string rootPath, DirNode dir)
    {
        if (_localLow is not null && rootPath.Equals(_localLow, StringComparison.OrdinalIgnoreCase)) return true;

        var stack = new Stack<(DirNode Node, int Depth)>();
        stack.Push((dir, 0));
        while (stack.Count > 0)
        {
            var (n, depth) = stack.Pop();
            if (depth > 0 && UserDataFolderNames.Contains(n.Name)) return true;
            if (depth < SaveSearchDepth)
                foreach (var f in n.LargeFiles)
                    if (IsSaveFile(f.Name)) return true;
            if (depth < SaveSearchDepth)
                foreach (var c in n.Children) stack.Push((c, depth + 1));
        }
        return MayHoldUserDataOnDisk(dir.FullPath);
    }

    private static bool MayHoldUserDataOnDisk(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false; // gone: the clean step reports it as not found
            var stack = new Stack<(DirectoryInfo Dir, int Depth)>();
            stack.Push((new DirectoryInfo(path), 0));
            while (stack.Count > 0)
            {
                var (d, depth) = stack.Pop();
                if (CacheDetector.IsReparse(d)) continue;
                foreach (var c in d.EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                {
                    if (c is DirectoryInfo sub)
                    {
                        if (UserDataFolderNames.Contains(sub.Name)) return true;
                        if (depth + 1 < SaveSearchDepth && !CacheDetector.IsReparse(sub)) stack.Push((sub, depth + 1));
                    }
                    else if (IsSaveFile(c.Name)) return true;
                }
            }
            return false;
        }
        catch (Exception)
        {
            return true; // cannot tell: do not preselect
        }
    }

    private static bool IsSaveFile(string name) => name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase);

    private static bool IsWindowsName(string name) =>
        WindowsNames.Contains(name) || name.StartsWith("regid.", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// False for short or generic names and for names the matcher cannot compare (no tokens, or fewer than 4
    /// letters/digits): "not installed" is then unproven, so the folder is only suspicious.
    /// </summary>
    private static bool MatcherCanVouchFor(string name)
    {
        if (name.Length <= 3 || GenericNames.Contains(name)) return false;
        if (ProgramMatcher.Tokens(name).Count == 0) return false;
        return name.Count(char.IsLetterOrDigit) >= 4;
    }

    /// <summary>
    /// True when a large file in the subtree is protected by a name rule (e.g. <c>ext4.vhdx</c>), which
    /// <see cref="ProtectionService.FindRuleRootWithin"/> does not see. Such files are always at least 1 MB.
    /// </summary>
    private bool ContainsProtectedFile(DirNode dir)
    {
        var stack = new Stack<DirNode>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            foreach (var f in n.LargeFiles)
                if (_protection.Check(f.FullPath) is not null) return true;
            foreach (var c in n.Children) stack.Push(c);
        }
        return false;
    }

    private bool TouchesExcludedRoot(string fullPath)
    {
        foreach (var r in _excludedRoots)
            if (PathUtil.IsSameOrUnder(r, fullPath) || PathUtil.IsSameOrUnder(fullPath, r)) return true;
        return false;
    }

    private static string[] NormalizeAll(IEnumerable<string?> paths)
    {
        var result = new List<string>();
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            try
            {
                var n = PathUtil.Normalize(p);
                if (!result.Contains(n, StringComparer.OrdinalIgnoreCase)) result.Add(n);
            }
            catch (ArgumentException) { /* not absolute: ignore */ }
        }
        return result.ToArray();
    }
}

using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Big files not used for a long time. Never selected by default: the user decides each one. Program, system,
/// AppData and OneDrive locations (personal and business), other users' profiles, disk images / mailboxes and game
/// libraries are never suggested. Neither are
/// developer internals (R18): dot-folders and toolchain roots directly in the profile, developer cache roots, and
/// anything inside a project or Python environment.
/// </summary>
public sealed class StaleFileDetector
{
    private const long MinSizeBytes = 104_857_600;

    private static readonly HashSet<string> ExcludedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".vhd", ".vhdx", ".vmdk", ".vdi", ".qcow2", ".pst", ".ost",
    };

    private static readonly HashSet<string> ExcludedSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "steamapps", "Epic Games", "XboxGames",
    };

    /// <summary>Toolchain folders that live directly in the profile (R18); a dot-folder there is excluded too.</summary>
    private static readonly HashSet<string> ProfileToolchainRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "miniconda3", "anaconda3", "miniforge3", "mambaforge", "scoop", "go", ".conda",
    };

    private readonly ProtectionService _protection;
    private readonly PersonalDataClassifier _personal;
    private readonly string[] _excludedLocations;
    private readonly BroadMarkerRoots _broadRoots;
    private readonly string? _profile;
    private readonly string? _public;
    private readonly string[] _usersDirs;

    /// <param name="excludedRoots">Folders (developer cache roots) whose files are never suggested; relative paths are ignored.</param>
    public StaleFileDetector(IEnvironmentInfo env, ProtectionService protection, PersonalDataClassifier personal,
        IEnumerable<string>? excludedRoots = null)
    {
        _protection = protection;
        _personal = personal;
        _broadRoots = new BroadMarkerRoots(env);
        var appData = string.IsNullOrWhiteSpace(env.UserProfile) ? null : Path.Combine(env.UserProfile, "AppData");
        _excludedLocations = new[]
            {
                env.ProgramFiles, env.ProgramFilesX86, env.WindowsDir, env.ProgramData, env.RoamingAppData,
                env.LocalAppData, appData, env.OneDriveDir, EnvVar(env, "OneDriveCommercial"), EnvVar(env, "OneDriveConsumer"),
            }
            .Concat(excludedRoots ?? [])
            .Concat(DevDataFolders.FromEnvironment(env))
            .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
            .Select(p => PathUtil.Normalize(p!))
            .ToArray();
        _profile = Absolute(env.UserProfile);
        _public = Absolute(env.PublicDir);
        // Folders that hold profiles: <system drive>\Users, and the folder holding the current profile when it is also
        // named Users (profiles moved to another drive, e.g. D:\Users\u).
        var profileParent = _profile is null ? null : Path.GetDirectoryName(_profile);
        var usersDirs = new[]
        {
            string.IsNullOrWhiteSpace(env.SystemDrive) ? null : Path.Combine(env.SystemDrive, "Users"),
            profileParent is not null && Path.GetFileName(profileParent).Equals("Users", StringComparison.OrdinalIgnoreCase)
                ? profileParent : null,
        };
        _usersDirs = usersDirs.Select(Absolute).OfType<string>().Where(d => !PathUtil.IsDriveRoot(d))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? EnvVar(IEnvironmentInfo env, string name) =>
        env.EnvironmentVariables.TryGetValue(name, out var v) ? v : null;

    public IReadOnlyList<Candidate> Find(ScanResult scan, int staleThresholdMonths, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(staleThresholdMonths, 1);
        var usedBefore = nowUtc - TimeSpan.FromDays(staleThresholdMonths * 30);
        var result = new List<Candidate>();

        // Nothing at or below a project marker is suggested, so a marked folder's whole subtree is skipped. A marker
        // in a broad root (profile, Users, drive root; R14) only excludes that folder's own files.
        for (var a = scan.Root.Parent; a is not null; a = a.Parent)
            if (a.HasProjectMarker && !_broadRoots.Contains(a.FullPath)) return [];

        var stack = new Stack<DirNode>();
        stack.Push(scan.Root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.HasProjectMarker && !_broadRoots.Contains(node.FullPath)) continue;
            foreach (var c in node.Children) stack.Push(c);
            if (node.HasProjectMarker) continue; // broad root: its own files are in the project

            foreach (var f in node.LargeFiles)
            {
                if (f.SizeBytes < MinSizeBytes) continue;
                if (!AgeBuckets.IsValid(f.LastUsedUtc) || f.LastUsedUtc >= usedBefore) continue;
                if (IsExcluded(f.FullPath)) continue;
                if (_protection.Check(f.FullPath) is not null) continue;

                result.Add(new Candidate(SuggestionCategory.StaleFiles, f.Name, f.FullPath, f.SizeBytes, f.LastUsedUtc,
                    ReasonCode.StaleFile, Confidence.Certain, DefaultSelected: false,
                    IsPersonal: _personal.IsPersonal(f.FullPath), RequiresAdmin: false));
            }
        }

        return result.OrderByDescending(c => c.SizeBytes).ThenBy(c => c.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private bool IsExcluded(string fullPath)
    {
        if (ExcludedExtensions.Contains(Path.GetExtension(fullPath))) return true;
        foreach (var seg in fullPath.Split('\\'))
            if (ExcludedSegments.Contains(seg)) return true;
        foreach (var loc in _excludedLocations)
            if (PathUtil.IsSameOrUnder(fullPath, loc)) return true;
        return InExcludedProfileFolder(fullPath);
    }

    /// <summary>
    /// True when the file lies (at any depth) in a folder directly below the profile that belongs to developer tooling
    /// (any dot-folder such as <c>.gradle</c> / <c>.expo</c>, or a toolchain root such as <c>miniconda3</c> / <c>scoop</c>)
    /// or to OneDrive (<c>OneDrive</c>, <c>OneDrive - Company</c>), or in another user's profile (R22).
    /// </summary>
    private bool InExcludedProfileFolder(string fullPath)
    {
        var p = PathUtil.Normalize(fullPath);
        if (_profile is not null && TopFolderBelow(p, _profile) is { } top)
        {
            return top.StartsWith('.') || ProfileToolchainRoots.Contains(top)
                || top.Equals("OneDrive", StringComparison.OrdinalIgnoreCase)
                || top.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase);
        }
        foreach (var users in _usersDirs)
        {
            if (TopFolderBelow(p, users) is null) continue;
            // Some profile folder other than the current one: never ours to judge. Public is shared and stays in.
            var own = (_profile is not null && PathUtil.IsSameOrUnder(p, _profile))
                      || (_public is not null && PathUtil.IsSameOrUnder(p, _public));
            if (!own) return true;
        }
        return false;
    }

    /// <summary>Name of the folder directly below <paramref name="root"/> that holds <paramref name="path"/>; null when the path is not below a folder there.</summary>
    private static string? TopFolderBelow(string path, string root)
    {
        var prefix = root.EndsWith('\\') ? root : root + "\\";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = path[prefix.Length..];
        var sep = rest.IndexOf('\\');
        return sep <= 0 ? null : rest[..sep]; // a file directly in the root: no folder to judge
    }

    private static string? Absolute(string? p) =>
        string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p) ? null : PathUtil.Normalize(p);
}

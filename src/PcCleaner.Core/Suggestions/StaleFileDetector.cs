using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Big files not used for a long time. Never selected by default: the user decides each one. Program, system,
/// AppData and OneDrive locations, disk images / mailboxes and game libraries are never suggested.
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

    private readonly ProtectionService _protection;
    private readonly PersonalDataClassifier _personal;
    private readonly string[] _excludedLocations;
    private readonly BroadMarkerRoots _broadRoots;

    public StaleFileDetector(IEnvironmentInfo env, ProtectionService protection, PersonalDataClassifier personal)
    {
        _protection = protection;
        _personal = personal;
        _broadRoots = new BroadMarkerRoots(env);
        var appData = string.IsNullOrWhiteSpace(env.UserProfile) ? null : Path.Combine(env.UserProfile, "AppData");
        _excludedLocations = new[]
            {
                env.ProgramFiles, env.ProgramFilesX86, env.WindowsDir, env.ProgramData, env.RoamingAppData,
                env.LocalAppData, appData, env.OneDriveDir,
            }
            .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
            .Select(p => PathUtil.Normalize(p!))
            .ToArray();
    }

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
        return false;
    }
}

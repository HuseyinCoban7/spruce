using PcCleaner.Core.Apps;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.History;

public static class ProgramKeys
{
    /// <summary>Stable key across app-list generations; null when the program has no durable identity.</summary>
    public static string? Of(AppRecord a)
    {
        if (a.Entry is { } e)
            return $"{e.Key.Hive}|{e.Key.View}|{e.Key.SubKeyPath}".ToLowerInvariant();
        if (a.Package is { } p)
            return "store|" + p.FamilyName.ToLowerInvariant();
        return null;
    }
}

public static class SnapshotFactory
{
    public const long MinFolderBytes = 50L * 1024 * 1024;

    /// <param name="otherProfiles">
    /// Elevated scans only (design note 2026-12-04, E): other accounts' profiles are recorded as their root alone, nothing
    /// below; the history file is this user's own.
    /// </param>
    public static Snapshot Create(ScanResult scan, long freeBytes, long totalBytes, SnapshotKind kind, bool elevated,
                                  IReadOnlyList<AppRecord>? apps, DateTime takenUtc, OtherProfiles? otherProfiles = null)
    {
        var folders = new List<FolderSize>();
        Collect(scan.Root, folders, otherProfiles);
        var skipped = otherProfiles is null ? scan.SkippedPaths : scan.SkippedPaths.Where(p => !otherProfiles.IsInside(p)).ToList();

        List<ProgramUsage>? programs = null;
        if (apps is not null)
        {
            programs = [];
            foreach (var a in apps)
                // PC Cleaner itself is never offered as an unused program.
                if (a.Blocked != BlockedReason.Self && ProgramKeys.Of(a) is { } key)
                    programs.Add(new ProgramUsage(key, a.Name, a.LastUsedUtc));
        }

        return new Snapshot(takenUtc, scan.Root.FullPath, totalBytes - freeBytes, totalBytes, scan.Root.SizeBytes,
                            scan.ScannerName, kind, elevated, folders, skipped, programs);
    }

    private static void Collect(DirNode parent, List<FolderSize> into, OtherProfiles? otherProfiles)
    {
        foreach (var child in parent.Children)
        {
            if (child.SizeBytes < MinFolderBytes) continue;
            if (otherProfiles?.IsInside(child.FullPath) == true) continue;
            into.Add(new FolderSize(child.FullPath, child.SizeBytes));
            // Another account's profile: its root and total only.
            if (otherProfiles?.RootOf(child.FullPath) is null) Collect(child, into, otherProfiles);
        }
    }
}

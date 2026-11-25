using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Suggestions;

/// <summary>A deletable item below a cache root: a file or a whole folder.</summary>
public sealed record CacheEntry(string Path, long SizeBytes, DateTime LastUsedUtc);

/// <summary>
/// Lists the deletable entries of each cache root and turns each root with bytes to free into one suggestion.
/// Walks never enter reparse points; an entry whose subtree cannot be fully read, or that is protected or holds a
/// protected path, is never an entry.
/// </summary>
public sealed class CacheDetector
{
    private static readonly TimeSpan TempAge = TimeSpan.FromDays(7);
    private static readonly TimeSpan GradleAge = TimeSpan.FromDays(90);
    private static readonly TimeSpan MavenAge = TimeSpan.FromDays(180);

    internal static readonly EnumerationOptions ListAll = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    private readonly CacheLocations _locations;
    private readonly ProtectionService _protection;
    private readonly Func<IReadOnlyList<string>>? _pendingRenames;

    /// <param name="pendingRenames">
    /// Source of the raw <c>PendingFileRenameOperations(2)</c> strings (production:
    /// <see cref="PendingFileRenames.ReadRegistry"/>); it throws when they cannot be read. Without a source, or when it
    /// fails, Windows Temp offers nothing (fail closed, R23).
    /// </param>
    public CacheDetector(CacheLocations locations, ProtectionService protection, Func<IReadOnlyList<string>>? pendingRenames = null)
    {
        _locations = locations;
        _protection = protection;
        _pendingRenames = pendingRenames;
    }

    public IReadOnlyList<Candidate> Find(bool isElevated, DateTime nowUtc)
    {
        var result = new List<Candidate>();
        foreach (var root in _locations.Roots())
        {
            if (root.Reason == ReasonCode.WindowsTemp && !isElevated)
            {
                // Windows\Temp cannot be listed without elevation: show the row, size unknown, never selected (R23).
                if (_locations.IsWindowsTempRoot(root))
                    result.Add(new Candidate(SuggestionCategory.Caches, Label(root.Reason), root.Path, 0, null, root.Reason,
                        Confidence.Certain, DefaultSelected: false, IsPersonal: false, RequiresAdmin: true, SizeUnknown: true));
                continue;
            }

            var entries = Entries(root, nowUtc);
            var total = entries.Sum(e => e.SizeBytes);
            if (total <= 0) continue;

            var newest = entries.Select(e => e.LastUsedUtc).Where(AgeBuckets.IsValid).DefaultIfEmpty(DateTime.MinValue).Max();
            result.Add(new Candidate(SuggestionCategory.Caches, Label(root.Reason), root.Path, total,
                AgeBuckets.IsValid(newest) ? newest : null, root.Reason, Confidence.Certain,
                DefaultSelected: !root.RequiresAdmin || isElevated, IsPersonal: false,
                RequiresAdmin: root.RequiresAdmin && !isElevated));
        }
        return result;
    }

    public IReadOnlyList<CacheEntry> Entries(CacheRoot root, DateTime nowUtc)
    {
        try
        {
            var rootDir = new DirectoryInfo(PathUtil.Normalize(root.Path));
            // The Windows Temp carve-out (R23) is decided by the reason AND the exact <WindowsDir>\Temp path from the
            // environment; a Windows Temp reason on any other path is refused.
            var windowsTemp = root.Reason == ReasonCode.WindowsTemp;
            if (windowsTemp && !_locations.IsWindowsTempRoot(root)) return [];
            if (!NoFollowFs.IsExactDirectory(rootDir.FullName) || Check(rootDir.FullName, windowsTemp) is not null) return [];
            IReadOnlyList<string>? pending = null;
            if (windowsTemp && (pending = ReadPendingRenames()) is null) return [];
            // A pending operation on the Windows Temp folder itself or a folder above it: offer nothing (fail closed).
            if (pending is not null && pending.Any(p => PathUtil.IsSameOrUnder(rootDir.FullName, p))) return [];

            IEnumerable<FileSystemInfo> candidates;
            TimeSpan? maxAge;
            var skipProjects = false;
            switch (root.Reason)
            {
                case ReasonCode.TempOld:
                case ReasonCode.WindowsTemp:
                    var children = Children(rootDir);
                    // Temp entries are deleted permanently: a Temp folder that itself holds a project / environment
                    // marker offers nothing, and an entry holding one anywhere below is skipped (I3, R22).
                    if (children.Any(c => ProjectMarkers.IsMarker(c.Name, c is DirectoryInfo))) return [];
                    candidates = children; maxAge = TempAge; skipProjects = true; break;
                case ReasonCode.NpmCache:
                case ReasonCode.PipCache:
                    candidates = Children(rootDir); maxAge = null; break;
                case ReasonCode.GradleDistUnused:
                    candidates = Children(rootDir).OfType<DirectoryInfo>().Where(d => !IsReparse(d)); maxAge = GradleAge; break;
                case ReasonCode.GradleCacheUnused:
                    var files = new DirectoryInfo(Path.Combine(rootDir.FullName, "files-2.1"));
                    candidates = files.Exists && !IsReparse(files)
                        ? Children(files).OfType<DirectoryInfo>().Where(d => !IsReparse(d)) : [];
                    maxAge = GradleAge; break;
                case ReasonCode.MavenUnused:
                    candidates = MavenVersionFolders(rootDir); maxAge = MavenAge; break;
                default:
                    return [];
            }

            var result = new List<CacheEntry>();
            foreach (var item in candidates)
            {
                if (!TryMeasure(item, out var size, out var lastUsed, out var holdsMarker)) continue;
                if (skipProjects && holdsMarker) continue;
                if (maxAge is { } age && (!AgeBuckets.IsValid(lastUsed) || lastUsed > nowUtc - age)) continue;
                if (IsProtected(item, windowsTemp)) continue;
                // Scheduled to be moved / replaced at the next boot: the entry is, or contains, a source or target.
                if (pending is not null && pending.Any(p => PathUtil.IsSameOrUnder(p, item.FullName))) continue;
                result.Add(new CacheEntry(item.FullName, size, lastUsed));
            }
            return result.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception)
        {
            return []; // root unreadable: nothing to suggest
        }
    }

    /// <summary>Raw pending operations as comparable paths, read once per call; null (offer nothing) on any failure.</summary>
    private IReadOnlyList<string>? ReadPendingRenames()
    {
        if (_pendingRenames is null) return null;
        try { return PendingFileRenames.ToPaths(_pendingRenames() ?? throw new InvalidOperationException("no list")); }
        catch (Exception) { return null; }
    }

    private ProtectionInfo? Check(string path, bool windowsTemp) =>
        windowsTemp ? _protection.CheckInWindowsTemp(path) : _protection.Check(path);

    private bool IsProtected(FileSystemInfo item, bool windowsTemp)
    {
        if (Check(item.FullName, windowsTemp) is not null) return true;
        return item is DirectoryInfo && !IsReparse(item) && _protection.FindRuleRootWithin(item.FullName) is not null;
    }

    private static string Label(ReasonCode reason) => reason switch
    {
        ReasonCode.TempOld => "Temp",
        ReasonCode.WindowsTemp => "Windows Temp",
        ReasonCode.NpmCache => "npm",
        ReasonCode.PipCache => "pip",
        ReasonCode.GradleDistUnused => "Gradle (dists)",
        ReasonCode.GradleCacheUnused => "Gradle (modules)",
        ReasonCode.MavenUnused => "Maven",
        _ => reason.ToString(),
    };

    internal static bool IsReparse(FileSystemInfo i) => (i.Attributes & FileAttributes.ReparsePoint) != 0;

    private static IEnumerable<FileSystemInfo> Children(DirectoryInfo dir) => dir.EnumerateFileSystemInfos("*", ListAll).ToList();

    /// <summary>Folders (below the root) that directly hold a <c>.pom</c> file; not searched further down, nor into reparse points.</summary>
    private static List<DirectoryInfo> MavenVersionFolders(DirectoryInfo root)
    {
        var found = new List<DirectoryInfo>();
        var stack = new Stack<DirectoryInfo>();
        foreach (var d in Children(root).OfType<DirectoryInfo>()) if (!IsReparse(d)) stack.Push(d);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            List<FileSystemInfo> children;
            try { children = dir.EnumerateFileSystemInfos("*", ListAll).ToList(); }
            catch (Exception) { continue; }

            if (children.Any(c => c is FileInfo && !IsReparse(c) && c.Extension.Equals(".pom", StringComparison.OrdinalIgnoreCase)))
            {
                // Locally installed (`mvn install`): not re-downloadable, never offered (R22). The marker file sits in
                // the version folder (snapshots) or in the artifact folder above it.
                if (!children.Any(IsLocalInstallMarker) && !ArtifactFolderInstalledLocally(dir)) found.Add(dir);
                continue;
            }
            foreach (var d in children.OfType<DirectoryInfo>()) if (!IsReparse(d)) stack.Push(d);
        }
        return found;
    }

    private const string MavenLocalMetadata = "maven-metadata-local.xml";

    private static bool IsLocalInstallMarker(FileSystemInfo c) =>
        c.Name.Equals(MavenLocalMetadata, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the version folder's parent holds the local-install metadata, or cannot be checked.</summary>
    private static bool ArtifactFolderInstalledLocally(DirectoryInfo versionDir)
    {
        try
        {
            var parent = versionDir.Parent;
            return parent is null || File.Exists(Path.Combine(parent.FullName, MavenLocalMetadata))
                   || Directory.Exists(Path.Combine(parent.FullName, MavenLocalMetadata));
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Total size and newest use of an entry. Files count max(LastWrite, LastAccess); folders count their LastWrite only
    /// (listing a folder updates its LastAccess, so any scan would make every folder look "used now"). Reparse points
    /// are neither entered nor counted. False when any part of the subtree cannot be read (the values would be a
    /// lower bound). <paramref name="holdsMarker"/>: some folder of the subtree directly holds a project / environment
    /// marker (<see cref="ProjectMarkers"/>; link names count, links are not entered).
    /// </summary>
    internal static bool TryMeasure(FileSystemInfo entry, out long size, out DateTime lastUsed, out bool holdsMarker)
    {
        size = 0;
        lastUsed = DateTime.MinValue;
        holdsMarker = false;
        try
        {
            if (IsReparse(entry))
            {
                lastUsed = Newer(DateTime.MinValue, entry.LastWriteTimeUtc);
                return true;
            }
            if (entry is FileInfo f)
            {
                size = f.Length;
                lastUsed = AgeBuckets.LastUsed(f.LastWriteTimeUtc, f.LastAccessTimeUtc);
                return true;
            }

            var stack = new Stack<DirectoryInfo>();
            stack.Push((DirectoryInfo)entry);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                lastUsed = Newer(lastUsed, dir.LastWriteTimeUtc);
                foreach (var c in dir.EnumerateFileSystemInfos("*", ListAll))
                {
                    if (ProjectMarkers.IsMarker(c.Name, c is DirectoryInfo)) holdsMarker = true;
                    if (IsReparse(c)) continue;
                    if (c is DirectoryInfo d) { stack.Push(d); continue; }
                    var file = (FileInfo)c;
                    size += file.Length;
                    lastUsed = Newer(lastUsed, AgeBuckets.LastUsed(file.LastWriteTimeUtc, file.LastAccessTimeUtc));
                }
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static DateTime Newer(DateTime a, DateTime b) => !AgeBuckets.IsValid(b) || (AgeBuckets.IsValid(a) && a >= b) ? a : b;
}

using System.Diagnostics;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Suggestions;

/// <summary>A clean request named an id that is not in the current suggestion set (unknown, or from an older generation).</summary>
public sealed class StaleSuggestionsException : Exception
{
    public StaleSuggestionsException() : base("Suggestions are out of date; reload them") { }
}

/// <summary>
/// Joins the detectors into one id-keyed <see cref="SuggestionSet"/> and cleans by id. The client only ever sends ids;
/// every item is re-verified live right before it is touched, so anything used, changed or turned into a project since
/// the scan is skipped as <c>changed</c>. Leftovers and stale files only ever go to the Recycle Bin (through
/// <see cref="DiskActions"/>, which re-checks protection, personal data and capacity); cache entries go through
/// <see cref="CacheCleaner"/>. <see cref="Build"/> never throws: a failing detector yields an empty category.
/// </summary>
public sealed class SuggestionEngine
{
    private static readonly TimeSpan LeftoverUnusedFor = TimeSpan.FromDays(30);
    private const string DriveRoot = @"C:\";

    private readonly LeftoverDetector _leftovers;
    private readonly StaleFileDetector _stale;
    private readonly CacheDetector _caches;
    private readonly CacheLocations _cacheLocations;
    private readonly CacheCleaner _cacheCleaner;
    private readonly DiskActions _actions;
    private readonly IRecycleBin _bin;
    private readonly IRecycleBinInfo _binInfo;
    private readonly Func<int> _staleMonths;
    private readonly Func<bool> _isElevated;
    private readonly Func<DateTime> _clock;

    private readonly object _gate = new();
    private int _generation;
    private SuggestionSet? _current;
    private Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private int _buildMonths;

    /// <summary>An item plus what the client never sees: whether it needs elevation regardless of the current process.</summary>
    private sealed record Entry(SuggestionItem Item, bool NeedsAdmin);

    public SuggestionEngine(LeftoverDetector leftovers, StaleFileDetector stale, CacheDetector caches, CacheLocations cacheLocations,
        CacheCleaner cacheCleaner, DiskActions actions, IRecycleBin bin, IRecycleBinInfo binInfo,
        Func<int> staleMonths, Func<bool> isElevated, Func<DateTime> clock)
    {
        _leftovers = leftovers;
        _stale = stale;
        _caches = caches;
        _cacheLocations = cacheLocations;
        _cacheCleaner = cacheCleaner;
        _actions = actions;
        _bin = bin;
        _binInfo = binInfo;
        _staleMonths = staleMonths;
        _isElevated = isElevated;
        _clock = clock;
    }

    /// <summary>
    /// Test seam: live project-marker checks of ancestors stop above this folder (production: null = up to the drive
    /// root). The test machine's own profile may be a repository, which would make every sandbox item "changed".
    /// </summary>
    internal string? LiveMarkerFloor { get; init; }

    public SuggestionSet? Current { get { lock (_gate) return _current; } }

    public SuggestionSet Build(ScanResult scan)
    {
        var now = _clock();
        var elevated = Safe(_isElevated, false, "isElevated");
        var months = Safe(_staleMonths, 0, "staleMonths");

        var leftovers = Detect("leftovers", () => _leftovers.Find(scan, now));
        var caches = Detect("caches", () => _caches.Find(elevated, now));
        var stale = Detect("stale files", () => _stale.Find(scan, months, now));
        var (binBytes, binCount, budget) = QueryBin();

        var generation = Interlocked.Increment(ref _generation);
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var items = new List<SuggestionItem>();
        var n = 0;
        foreach (var c in leftovers.Concat(caches).Concat(stale))
        {
            var recycled = c.Category != SuggestionCategory.Caches;
            var tooLarge = recycled && !RecycleCapacity.Fits(c.SizeBytes, Safe<long?>(() => _bin.GetMaxCapacityBytes(c.FullPath), null, "bin capacity"));
            var lacksAdmin = c.RequiresAdmin && !elevated;
            var item = new SuggestionItem($"g{generation}-{++n}", c.Category, c.Name, c.FullPath, c.SizeBytes, c.LastUsedUtc,
                c.Reason, c.Confidence, DefaultSelected: c.DefaultSelected && !tooLarge && !lacksAdmin, c.IsPersonal,
                TooLargeForRecycleBin: tooLarge, RequiresAdmin: lacksAdmin, SizeUnknown: c.SizeUnknown);
            items.Add(item);
            entries[item.Id] = new Entry(item, c.RequiresAdmin);
        }

        var set = new SuggestionSet(generation, items, binBytes, binCount, budget);
        lock (_gate)
        {
            // A slower, older build never replaces a newer one.
            if (_current is null || _current.Generation < generation)
            {
                _current = set;
                _entries = entries;
                _buildMonths = months;
            }
        }
        return set;
    }

    /// <summary>Throws <see cref="StaleSuggestionsException"/> unless every id belongs to the current set.</summary>
    public void Validate(IReadOnlyList<string> ids)
    {
        lock (_gate) Resolve(ids);
    }

    public CleanResult Clean(IReadOnlyList<string> ids, bool personalConfirmed, IProgress<(int Done, int Total, string Name)>? progress,
        CancellationToken ct)
    {
        List<Entry> work;
        int generation, buildMonths;
        lock (_gate)
        {
            work = Resolve(ids);
            generation = _current!.Generation;
            buildMonths = _buildMonths;
        }

        var freed = 0L;
        var cleaned = 0;
        var skipped = new List<CleanSkip>();
        var markers = new MarkerCache(LiveMarkerFloor, _leftovers.MarkerRoots);

        // R19: the bin is read once; every recycled item pays from what is left, so a batch never makes the shell purge
        // the bin's oldest items (the user's earlier deletions). Unknown (query failed) = per-item capacity check only.
        long? budget = null;
        if (work.Any(e => e.Item.Category != SuggestionCategory.Caches))
        {
            budget = QueryBin().Budget;
            if (budget is null) Debug.WriteLine("Recycle Bin budget unknown: only the per-item capacity check applies");
        }
        try
        {
            for (var i = 0; i < work.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                var (item, needsAdmin) = (work[i].Item, work[i].NeedsAdmin);
                progress?.Report((i, work.Count, item.Name));
                try
                {
                    var now = _clock();
                    var elevated = _isElevated();
                    if (needsAdmin && !elevated) { skipped.Add(new CleanSkip(item.Name, "admin")); continue; }

                    switch (item.Category)
                    {
                        case SuggestionCategory.Caches:
                        {
                            var (bytes, ok, skips) = CleanCache(item, elevated, now, ct);
                            freed += bytes;
                            if (ok) cleaned++;
                            skipped.AddRange(skips);
                            break;
                        }
                        default:
                        {
                            var reason = item.Category == SuggestionCategory.Leftovers
                                ? LeftoverChanged(item.FullPath, now, markers)
                                : StaleFileChanged(item.FullPath, now, Math.Max(buildMonths, Safe(_staleMonths, 0, "staleMonths")), markers);
                            if (reason is null)
                            {
                                var result = _actions.SendToRecycleBin(item.FullPath, item.SizeBytes, personalConfirmed, budget);
                                reason = SkipReason(result.Outcome);
                                if (result.Outcome == DeleteOutcome.Recycled && budget is { } left)
                                    budget = Math.Max(0, left - Math.Max(result.MeasuredBytes, item.SizeBytes));
                            }
                            if (reason is null) { cleaned++; freed += item.SizeBytes; }
                            else skipped.Add(new CleanSkip(item.Name, reason));
                            break;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.WriteLine($"Clean {item.FullPath} failed: {e}");
                    skipped.Add(new CleanSkip(item.Name, "failed"));
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                if (_current?.Generation == generation)
                {
                    _current = null;
                    _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
                }
            }
        }

        return new CleanResult(freed, cleaned, skipped);
    }

    public bool EmptyRecycleBin(out string? error)
    {
        bool ok;
        try { ok = _binInfo.Empty(DriveRoot, out error); }
        catch (Exception e) { error = e.Message; ok = false; }

        var (bytes, count, budget) = QueryBin();
        lock (_gate)
            if (_current is not null)
                _current = _current with { RecycleBinBytes = bytes, RecycleBinCount = count, RecycleBudgetBytes = budget };
        return ok;
    }

    /// <summary>
    /// Current bin contents (0, 0 when the query fails) and the room left: capacity − contents, never negative; null
    /// when the query fails or the capacity is unknown / disabled.
    /// </summary>
    private (long Bytes, long Count, long? Budget) QueryBin()
    {
        var (ok, bytes, count) = Safe(() =>
        {
            var queried = _binInfo.TryQuery(DriveRoot, out var b, out var c);
            return (queried, b, c);
        }, (false, 0L, 0L), "recycle bin query");
        var capacity = Safe<long?>(() => _bin.GetMaxCapacityBytes(DriveRoot), null, "bin capacity");
        long? budget = ok && capacity is > 0 ? Math.Max(0, capacity.Value - bytes) : null;
        return (ok ? bytes : 0, ok ? count : 0, budget);
    }

    // ---- clean helpers ----

    /// <summary>Entries of the current set for the ids, in set order, duplicates removed. Caller holds the lock.</summary>
    private List<Entry> Resolve(IReadOnlyList<string> ids)
    {
        if (_current is null) throw new StaleSuggestionsException();
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (id is null || !_entries.ContainsKey(id)) throw new StaleSuggestionsException();
            wanted.Add(id);
        }
        return _current.Items.Where(i => wanted.Contains(i.Id)).Select(i => _entries[i.Id]).ToList();
    }

    private static string? SkipReason(DeleteOutcome outcome) => outcome switch
    {
        DeleteOutcome.Recycled => null,
        DeleteOutcome.RefusedProtected => "protected",
        DeleteOutcome.TooLargeForRecycleBin => "too_large",
        DeleteOutcome.BinFull => "bin_full",
        DeleteOutcome.NotFound => "not_found",
        DeleteOutcome.NeedsPersonalConfirmation => "personal",
        _ => "failed",
    };

    private (long Freed, bool Cleaned, List<CleanSkip> Skips) CleanCache(SuggestionItem item, bool elevated, DateTime now, CancellationToken ct)
    {
        var skips = new List<CleanSkip>();
        var root = _cacheLocations.Roots().FirstOrDefault(r =>
            r.Reason == item.Reason && r.Path.Equals(item.FullPath, StringComparison.OrdinalIgnoreCase));
        if (root is null)
        {
            // Gone, or no longer an acceptable root (e.g. replaced by a link).
            skips.Add(new CleanSkip(item.Name, Directory.Exists(item.FullPath) ? "changed" : "not_found"));
            return (0, false, skips);
        }
        if (root.RequiresAdmin && !elevated)
        {
            skips.Add(new CleanSkip(item.Name, "admin"));
            return (0, false, skips);
        }

        var entries = _caches.Entries(root, now); // live: only what is deletable right now
        var r = _cacheCleaner.Clean(root, entries, ct);
        foreach (var reason in r.Skipped.Select(s => s.Reason).Distinct(StringComparer.Ordinal))
            skips.Add(new CleanSkip(item.Name, reason));
        return (r.FreedBytes, r.Cleaned > 0 || r.Skipped.Count == 0, skips);
    }

    /// <summary>
    /// Null when the leftover folder is still unused and not part of a project; otherwise the skip reason
    /// (<c>not_found</c> or <c>changed</c>). Walks the live subtree without entering reparse points; any read error is
    /// treated as a change (fail closed).
    /// </summary>
    private static string? LeftoverChanged(string path, DateTime now, MarkerCache markers)
    {
        try
        {
            if (!Directory.Exists(path)) return File.Exists(path) ? "changed" : "not_found";
            var dir = new DirectoryInfo(path);
            if (CacheDetector.IsReparse(dir)) return "changed";
            if (markers.AnyInAncestors(dir.FullName, isFile: false)) return "changed";

            var since = now - LeftoverUnusedFor;
            var stack = new Stack<DirectoryInfo>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                foreach (var c in d.EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                {
                    var isDir = c is DirectoryInfo;
                    if (ProjectMarkers.IsMarker(c.Name, isDir)) return "changed";
                    if (CacheDetector.IsReparse(c))
                    {
                        if (c.LastWriteTimeUtc >= since) return "changed"; // a fresh link: used; never entered
                        continue;
                    }
                    if (isDir) { stack.Push((DirectoryInfo)c); continue; }
                    var used = AgeBuckets.LastUsed(c.LastWriteTimeUtc, c.LastAccessTimeUtc);
                    if (!AgeBuckets.IsValid(used) || used >= since) return "changed";
                }
            }
            return null;
        }
        catch (Exception)
        {
            return "changed";
        }
    }

    /// <summary>Null when the file is still unused for the threshold and not in a project; otherwise the skip reason.</summary>
    private static string? StaleFileChanged(string path, DateTime now, int months, MarkerCache markers)
    {
        try
        {
            if (!File.Exists(path)) return Directory.Exists(path) ? "changed" : "not_found";
            var f = new FileInfo(path);
            if (CacheDetector.IsReparse(f)) return "changed";
            var used = AgeBuckets.LastUsed(f.LastWriteTimeUtc, f.LastAccessTimeUtc);
            if (months < 1 || !AgeBuckets.IsValid(used) || used >= now - TimeSpan.FromDays(months * 30)) return "changed";
            return markers.AnyInAncestors(f.FullName, isFile: true) ? "changed" : null;
        }
        catch (Exception)
        {
            return "changed";
        }
    }

    /// <summary>
    /// Per-clean cache of "does this folder directly hold a project marker" (unreadable = yes). A broad root's marker
    /// (R14) counts only for a file directly inside it, the same way the detectors read the scan tree.
    /// </summary>
    private sealed class MarkerCache(string? floor, BroadMarkerRoots broadRoots)
    {
        private readonly Dictionary<string, bool> _known = new(StringComparer.OrdinalIgnoreCase);
        private readonly string? _floor = floor is null ? null : PathUtil.Normalize(floor);

        public bool AnyInAncestors(string fullPath, bool isFile)
        {
            var parent = Path.GetDirectoryName(fullPath);
            for (var a = parent; !string.IsNullOrEmpty(a); a = Path.GetDirectoryName(a))
            {
                if (_floor is not null && !PathUtil.IsSameOrUnder(a, _floor)) break;
                if (broadRoots.Contains(a) && !(isFile && a == parent)) continue;
                if (!_known.TryGetValue(a, out var has)) _known[a] = has = HoldsMarker(a);
                if (has) return true;
            }
            return false;
        }

        private static bool HoldsMarker(string dir)
        {
            try
            {
                foreach (var c in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                    if (ProjectMarkers.IsMarker(c.Name, c is DirectoryInfo)) return true;
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    // ---- build helpers ----

    private static IReadOnlyList<Candidate> Detect(string what, Func<IReadOnlyList<Candidate>> find)
    {
        try { return find() ?? []; }
        catch (Exception e)
        {
            Debug.WriteLine($"Suggestion detector '{what}' failed: {e}");
            return [];
        }
    }

    private static T Safe<T>(Func<T> f, T fallback, string what)
    {
        try { return f(); }
        catch (Exception e)
        {
            Debug.WriteLine($"Suggestion engine: {what} failed: {e.Message}");
            return fallback;
        }
    }
}

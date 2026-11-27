using PcCleaner.Core.Safety;

namespace PcCleaner.Core.History;

public enum GrowthNote { None, Single, NoComparable }

public record GrowthRow(string Path, long DeltaBytes);

public static class GrowthCalculator
{
    public const long MinDeltaBytes = 100L * 1024 * 1024;
    public const int Top = 10;
    public const double DominantShare = 0.8;

    /// <summary>
    /// B is the newest snapshot; A is the oldest earlier one with the same scanner family and elevation.
    /// </summary>
    public static (SnapshotHeader A, SnapshotHeader B)? PickPair(IReadOnlyList<SnapshotHeader> inPeriodAscending, out GrowthNote note)
    {
        if (inPeriodAscending.Count < 2)
        {
            note = GrowthNote.Single;
            return null;
        }

        var b = inPeriodAscending[^1];
        for (var i = 0; i < inPeriodAscending.Count - 1; i++)
        {
            var a = inPeriodAscending[i];
            if (a.Family == b.Family && a.Elevated == b.Elevated)
            {
                note = GrowthNote.None;
                return (a, b);
            }
        }

        note = GrowthNote.NoComparable;
        return null;
    }

    public static IReadOnlyList<GrowthRow> Compute(SnapshotData a, SnapshotData b, string volumeRoot)
    {
        var root = PathUtil.Normalize(volumeRoot);
        var skippedA = a.SkippedPaths.Select(PathUtil.Normalize).ToList();
        var skippedB = b.SkippedPaths.Select(PathUtil.Normalize).ToList();

        var paths = a.Folders.Keys.Concat(b.Folders.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => !p.Equals(root, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var delta = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
            delta[p] = b.Folders.GetValueOrDefault(p) - a.Folders.GetValueOrDefault(p);

        var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            var parent = Path.GetDirectoryName(p);
            if (parent is null) continue;
            if (!children.TryGetValue(parent, out var list)) children[parent] = list = [];
            list.Add(p);
        }

        var comparableCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool Comparable(string p)
        {
            if (comparableCache.TryGetValue(p, out var known)) return known;
            var sa = SkippedRelated(skippedA, p);
            var sb = SkippedRelated(skippedB, p);
            return comparableCache[p] = sa.SetEquals(sb);
        }

        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in paths)
        {
            if (delta[start] < MinDeltaBytes || !Comparable(start)) continue;

            var p = start;
            while (true)
            {
                string? best = null;
                if (children.TryGetValue(p, out var kids))
                {
                    foreach (var c in kids)
                    {
                        if (delta[c] > DominantShare * delta[p] && Comparable(c) && (best is null || delta[c] > delta[best]))
                            best = c;
                    }
                }
                if (best is null) break;
                p = best;
            }
            selected.Add(p);
        }

        return selected
            .Where(s => !selected.Any(t => !t.Equals(s, StringComparison.OrdinalIgnoreCase) && PathUtil.IsSameOrUnder(t, s)))
            .Select(s => new GrowthRow(s, delta[s]))
            .OrderByDescending(r => r.DeltaBytes)
            .Take(Top)
            .ToList();
    }

    private static HashSet<string> SkippedRelated(List<string> skipped, string path) =>
        skipped.Where(s => PathUtil.IsSameOrUnder(s, path) || PathUtil.IsSameOrUnder(path, s)).ToHashSet(StringComparer.OrdinalIgnoreCase);
}

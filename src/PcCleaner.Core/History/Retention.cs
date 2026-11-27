using System.Globalization;

namespace PcCleaner.Core.History;

public static class Retention
{
    private static readonly TimeSpan KeepAll = TimeSpan.FromDays(30);
    private static readonly TimeSpan KeepWeekly = TimeSpan.FromDays(730);

    /// <summary>Ids to delete: everything within 30 days stays; up to 2 years the last record and last scheduled record of each ISO week stay; the newest scheduled record always stays.</summary>
    public static IReadOnlyList<long> ToDelete(IReadOnlyList<SnapshotHeader> all, DateTime nowUtc)
    {
        var keep = new HashSet<long>();
        if (all.Where(h => h.Kind == SnapshotKind.Scheduled).MaxBy(h => h.TakenUtc) is { } latest)
            keep.Add(latest.Id);

        foreach (var h in all.Where(h => nowUtc - h.TakenUtc <= KeepAll))
            keep.Add(h.Id);

        var weeks = all.Where(h => nowUtc - h.TakenUtc > KeepAll && nowUtc - h.TakenUtc <= KeepWeekly)
            .GroupBy(h => (ISOWeek.GetYear(h.TakenUtc), ISOWeek.GetWeekOfYear(h.TakenUtc)));
        foreach (var week in weeks)
        {
            keep.Add(week.MaxBy(h => h.TakenUtc)!.Id);
            if (week.Where(h => h.Kind == SnapshotKind.Scheduled).MaxBy(h => h.TakenUtc) is { } sched)
                keep.Add(sched.Id);
        }

        return all.Where(h => !keep.Contains(h.Id)).Select(h => h.Id).ToList();
    }
}
